using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExpenseImportSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ImportJobId",
                table: "expense_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ImportRowNumber",
                table: "expense_requests",
                type: "integer",
                nullable: true);

            // Include imported drafts whose marker was removed by an edit. A marker alone may be user text.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE legacy_imports ON COMMIT DROP AS
                WITH created AS (
                    SELECT "ExpenseRequestId", count(*) AS actions, array_agg("ActorId") AS actors
                    FROM expense_actions
                    WHERE "Action" = 'Created' AND "Reason" = '批量导入创建草稿'
                    GROUP BY "ExpenseRequestId"
                ), marked AS (
                    SELECT e.*, a.actions, a.actors,
                           substring(e."Reason" from '^\[IMP:[0-9a-f]{32}:[0-9]+\] ') AS prefix
                    FROM expense_requests e LEFT JOIN created a ON a."ExpenseRequestId" = e."Id"
                    WHERE a.actions IS NOT NULL OR e."Reason" LIKE '[IMP:%'
                ), candidates AS (
                    SELECT m.*, count(*) OVER (PARTITION BY prefix) AS copies
                    FROM marked m
                ), payloads AS MATERIALIZED (
                    SELECT j."Id", j."Status", j."OwnerId",
                           CASE WHEN pg_input_is_valid(j."PayloadJson", 'jsonb')
                                THEN j."PayloadJson"::jsonb END AS payload
                    FROM jobs j
                    WHERE j."JobType" = 'ExpenseImport'
                      AND j."Id" IN (SELECT substring(prefix, 6, 32)::uuid FROM candidates)
                ), source_rows AS (
                    SELECT j."Id", p.item, p.item->>'RowNumber' AS num,
                           count(*) OVER (PARTITION BY j."Id", p.item->>'RowNumber') AS matches
                    FROM payloads j CROSS JOIN LATERAL jsonb_array_elements(
                        CASE WHEN jsonb_typeof(j.payload) = 'array' THEN j.payload END
                    ) AS p(item)
                ), normalized AS (
                    -- Match the whitespace stripped by .NET String.Trim(), including U+3000.
                    SELECT s.*, btrim(item->>'Amount', ws) AS amount,
                           btrim(item->>'Currency', ws) AS currency, btrim(item->>'Reason', ws) AS reason
                    FROM source_rows s CROSS JOIN (VALUES (
                        U&'\0009\000A\000B\000C\000D\0020\0085\00A0\1680\2000\2001\2002\2003\2004\2005\2006\2007\2008\2009\200A\2028\2029\202F\205F\3000'
                    )) AS whitespace(ws)
                    WHERE matches = 1
                )
                SELECT c."Id", j."Id" AS job_id, r.num AS row_num, c.prefix,
                       j."Status" <> 2 OR (c.actions IS NOT NULL AND (j."Id" IS NULL OR j."OwnerId" <> c."ApplicantId")
                           AND EXISTS (SELECT 1 FROM jobs pending
                               WHERE pending."JobType" = 'ExpenseImport' AND pending."Status" <> 2
                                 AND (pending."OwnerId" = c."ApplicantId" OR pending."OwnerId" = ANY(c.actors))))
                           AS replayable,
                       CASE
                           WHEN c.prefix IS NULL THEN 'missing or invalid marker'
                           WHEN c.copies <> 1 THEN 'duplicate marker'
                           WHEN j."Id" IS NULL THEN 'missing job'
                           WHEN j."OwnerId" <> c."ApplicantId" OR c.actions IS DISTINCT FROM 1
                                OR c.actors[1] <> c."ApplicantId" THEN 'owner or creation mismatch'
                           WHEN jsonb_typeof(j.payload) IS DISTINCT FROM 'array' THEN 'invalid payload'
                           WHEN r.num IS NULL OR r.num !~ '^[1-9][0-9]*$' OR NOT pg_input_is_valid(r.num, 'integer')
                                OR jsonb_typeof(r.item->'RowNumber') <> 'number' THEN 'missing or ambiguous row'
                           WHEN jsonb_typeof(r.item->'Amount') IS DISTINCT FROM 'string'
                                OR r.amount !~ '^([0-9]+[.]?[0-9]*|[.][0-9]+)$'
                                OR NOT pg_input_is_valid(r.amount, 'numeric') THEN 'invalid amount'
                           WHEN r.amount::numeric <> c."Amount" OR c."Amount" NOT BETWEEN 0.01 AND 100000000
                                OR r.currency NOT IN ('CNY', 'EUR', 'USD') OR c."Currency" IS DISTINCT FROM r.currency
                                OR jsonb_typeof(r.item->'Reason') IS DISTINCT FROM 'string' OR r.reason = ''
                                OR c."Reason" IS DISTINCT FROM c.prefix || r.reason THEN 'content mismatch'
                       END AS issue
                FROM candidates c
                LEFT JOIN payloads j ON j."Id" = substring(c.prefix, 6, 32)::uuid
                LEFT JOIN normalized r ON r."Id" = j."Id" AND split_part(c.prefix, ':', 3) = r.num || '] ';

                DO $$
                DECLARE conflict record;
                BEGIN
                    SELECT * INTO conflict FROM legacy_imports WHERE issue IS NOT NULL AND replayable ORDER BY "Id" LIMIT 1;
                    IF FOUND THEN
                        RAISE EXCEPTION 'Resolve replayable import before migration: expense %, job %, %',
                            conflict."Id", conflict.job_id, conflict.issue;
                    END IF;
                    FOR conflict IN SELECT issue, count(*) AS total, min("Id"::text) AS sample
                                    FROM legacy_imports WHERE issue IS NOT NULL GROUP BY issue LOOP
                        RAISE WARNING 'Preserving % expenses: %, example %', conflict.total, conflict.issue, conflict.sample;
                    END LOOP;
                END $$;

                UPDATE expense_requests e SET "ImportJobId" = l.job_id, "ImportRowNumber" = l.row_num::integer,
                    "Reason" = substring(e."Reason" from length(l.prefix) + 1),
                    "RowVersion" = gen_random_uuid(), "UpdatedAtUtc" = now()
                FROM legacy_imports l WHERE e."Id" = l."Id" AND l.issue IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_expense_requests_ImportJobId_ImportRowNumber",
                table: "expense_requests",
                columns: new[] { "ImportJobId", "ImportRowNumber" },
                unique: true,
                filter: "\"ImportJobId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_expense_requests_import_source",
                table: "expense_requests",
                sql: "(\"ImportJobId\" IS NULL AND \"ImportRowNumber\" IS NULL) OR (\"ImportJobId\" IS NOT NULL AND \"ImportRowNumber\" IS NOT NULL AND \"ImportRowNumber\" > 0)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Rebuild the legacy key without truncating edited business text.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE restored_reasons ON COMMIT DROP AS
                SELECT "Id", '[IMP:' || replace("ImportJobId"::text, '-', '')
                    || ':' || "ImportRowNumber"::text || '] ' || "Reason" AS reason
                FROM expense_requests WHERE "ImportJobId" IS NOT NULL;

                DO $$
                DECLARE conflicts bigint; sample text;
                BEGIN
                    SELECT count(*), min("Id"::text) INTO conflicts, sample
                    FROM restored_reasons WHERE length(reason) > 1000;
                    IF conflicts > 0 THEN
                        RAISE EXCEPTION 'Cannot downgrade: % reasons exceed 1000 characters, example expense %', conflicts, sample;
                    END IF;
                END $$;

                UPDATE expense_requests e SET "Reason" = r.reason, "RowVersion" = gen_random_uuid(), "UpdatedAtUtc" = now()
                FROM restored_reasons r WHERE r."Id" = e."Id";
                """);

            migrationBuilder.DropIndex(
                name: "IX_expense_requests_ImportJobId_ImportRowNumber",
                table: "expense_requests");

            migrationBuilder.DropCheckConstraint(
                name: "CK_expense_requests_import_source",
                table: "expense_requests");

            migrationBuilder.DropColumn(
                name: "ImportJobId",
                table: "expense_requests");

            migrationBuilder.DropColumn(
                name: "ImportRowNumber",
                table: "expense_requests");
        }
    }
}
