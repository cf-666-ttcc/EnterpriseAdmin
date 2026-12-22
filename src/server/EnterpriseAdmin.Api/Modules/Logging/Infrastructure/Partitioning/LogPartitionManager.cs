using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Partitioning;

/// <summary>
/// Manages PostgreSQL 18 declarative monthly range partitions (PARTITION BY RANGE ("CreatedAtUtc"))
/// for all 9 structured logging tables: pre-creates current + next 3 months on startup/schedule,
/// and drops fully expired monthly partitions with zero table bloat during retention cleanup.
/// </summary>
public sealed partial class LogPartitionManager(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<LogPartitionManager> logger)
{
    public const int MonthsAhead = 3;

    public static string FormatPartitionName(string parentTable, int year, int month) =>
        string.Create(CultureInfo.InvariantCulture, $"{parentTable}_y{year:D4}m{month:D2}");

    public async Task EnsurePartitionsAsync(DateTime? referenceUtc = null, CancellationToken ct = default)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!db.Database.IsNpgsql())
        {
            return;
        }

        var now = referenceUtc ?? timeProvider.GetUtcNow().UtcDateTime;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        foreach (var table in LogTableNames.All)
        {
            if (!await IsPartitionedTableAsync(db, table, ct))
            {
                continue;
            }

            // Ensure default partition exists (table name comes exclusively from static LogTableNames.All)
            var defaultPart = $"{table}_default";
#pragma warning disable EF1002
            await db.Database.ExecuteSqlRawAsync(
                string.Create(CultureInfo.InvariantCulture, $"CREATE TABLE IF NOT EXISTS \"{defaultPart}\" PARTITION OF \"{table}\" DEFAULT;"),
                ct);
#pragma warning restore EF1002

            // Ensure previous month (for clock skew / late writes), current month, and next N months
            for (var offset = -1; offset <= MonthsAhead; offset++)
            {
                var start = monthStart.AddMonths(offset);
                var end = start.AddMonths(1);
                var partName = FormatPartitionName(table, start.Year, start.Month);
                var sql = string.Create(
                    CultureInfo.InvariantCulture,
                    $"CREATE TABLE IF NOT EXISTS \"{partName}\" PARTITION OF \"{table}\" FOR VALUES FROM ('{start:yyyy-MM-dd HH:mm:ss+00}') TO ('{end:yyyy-MM-dd HH:mm:ss+00}');");
#pragma warning disable EF1002
                await db.Database.ExecuteSqlRawAsync(sql, ct);
#pragma warning restore EF1002
            }
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            var baseMonthText = monthStart.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            LogPartitionsEnsured(logger, LogTableNames.All.Count, baseMonthText, MonthsAhead);
        }
    }

    /// <summary>
    /// Drops any child monthly partition whose exclusive upper bound is &lt;= cutoffUtc.
    /// Returns the total row count reclaimed from dropped partitions.
    /// </summary>
    public async Task<long> DropExpiredPartitionsAsync(
        AppDbContext db,
        string parentTable,
        DateTime cutoffUtc,
        CancellationToken ct = default)
    {
        if (!db.Database.IsNpgsql() || !await IsPartitionedTableAsync(db, parentTable, ct))
        {
            return 0;
        }

        var prefix = $"{parentTable}_y";
        var childNames = await db.Database
            .SqlQueryRaw<string>(
                """
                SELECT c.relname AS "Value"
                FROM pg_inherits i
                JOIN pg_class p ON i.inhparent = p.oid
                JOIN pg_class c ON i.inhrelid = c.oid
                JOIN pg_namespace n ON c.relnamespace = n.oid
                WHERE n.nspname = current_schema() AND p.relname = {0}
                ORDER BY c.relname
                """,
                parentTable)
            .ToListAsync(ct);

        long reclaimed = 0;
        foreach (var child in childNames)
        {
            if (!child.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var match = PartitionSuffixRegex().Match(child[parentTable.Length..]);
            if (!match.Success)
            {
                continue;
            }

            var year = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var month = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            if (month is < 1 or > 12)
            {
                continue;
            }

            var partitionEndUtc = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);
            if (partitionEndUtc > cutoffUtc)
            {
                continue;
            }

            // Re-format from verified parentTable + parsed ints so identifier is strictly safe.
            var safeChild = FormatPartitionName(parentTable, year, month);
            if (!string.Equals(safeChild, child, StringComparison.Ordinal))
            {
                continue;
            }

            // Count rows before dropping so retention reports reflect reclaimed records accurately
#pragma warning disable EF1002
            var countList = await db.Database
                .SqlQueryRaw<long>(string.Create(CultureInfo.InvariantCulture, $"SELECT COUNT(*)::bigint AS \"Value\" FROM \"{safeChild}\""))
                .ToListAsync(ct);
            var rows = countList.Count > 0 ? countList[0] : 0L;

            await db.Database.ExecuteSqlRawAsync(
                string.Create(CultureInfo.InvariantCulture, $"DROP TABLE IF EXISTS \"{safeChild}\";"),
                ct);
#pragma warning restore EF1002
            reclaimed += rows;
            LogPartitionDropped(logger, safeChild, rows);
        }

        return reclaimed;
    }

    private static async Task<bool> IsPartitionedTableAsync(AppDbContext db, string tableName, CancellationToken ct)
    {
        var result = await db.Database
            .SqlQueryRaw<string>(
                """
                SELECT c.relkind::text AS "Value"
                FROM pg_class c
                JOIN pg_namespace n ON c.relnamespace = n.oid
                WHERE n.nspname = current_schema() AND c.relname = {0}
                """,
                tableName)
            .ToListAsync(ct);

        return result.Count > 0 && string.Equals(result[0], "p", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^_y(\d{4})m(\d{2})$")]
    private static partial Regex PartitionSuffixRegex();

    [LoggerMessage(Level = LogLevel.Information, Message = "Verified monthly PostgreSQL log partitions for {TableCount} tables (base={BaseMonth}, ahead={MonthsAhead}).")]
    private static partial void LogPartitionsEnsured(ILogger logger, int tableCount, string baseMonth, int monthsAhead);

    [LoggerMessage(Level = LogLevel.Information, Message = "Dropped expired monthly log partition '{PartitionName}' ({Rows} rows reclaimed).")]
    private static partial void LogPartitionDropped(ILogger logger, string partitionName, long rows);
}

public sealed partial class LogPartitionBootstrapService(
    LogPartitionManager manager,
    ILogger<LogPartitionBootstrapService> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await manager.EnsurePartitionsAsync(ct: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogBootstrapSkipped(logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping startup log partition bootstrap because database is not yet migrated or unavailable.")]
    private static partial void LogBootstrapSkipped(ILogger logger, Exception ex);
}

/// <summary>
/// Migration DDL helper creating PostgreSQL 18 monthly range-partitioned log tables,
/// local inherited indexes, initial monthly partitions, and a default catch-all partition.
/// </summary>
public static class LoggingPartitionMigrationSql
{
    public static void CreateMonthlyPartitionedTable(
        MigrationBuilder migrationBuilder,
        string tableName,
        string columnsSql,
        IReadOnlyList<string> indexSqlStatements,
        int startYear = 2026,
        int startMonth = 11,
        int monthCount = 8)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"CREATE TABLE \"{tableName}\" (");
        sb.AppendLine(columnsSql);
        sb.AppendLine(CultureInfo.InvariantCulture, $"    CONSTRAINT \"PK_{tableName}\" PRIMARY KEY (\"Id\", \"CreatedAtUtc\")");
        sb.AppendLine(") PARTITION BY RANGE (\"CreatedAtUtc\");");

        foreach (var indexSql in indexSqlStatements)
        {
            sb.AppendLine(indexSql);
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"CREATE TABLE \"{tableName}_default\" PARTITION OF \"{tableName}\" DEFAULT;");

        var baseMonth = new DateTime(startYear, startMonth, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < monthCount; i++)
        {
            var start = baseMonth.AddMonths(i);
            var end = start.AddMonths(1);
            var part = LogPartitionManager.FormatPartitionName(tableName, start.Year, start.Month);
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"CREATE TABLE \"{part}\" PARTITION OF \"{tableName}\" FOR VALUES FROM ('{start:yyyy-MM-dd HH:mm:ss+00}') TO ('{end:yyyy-MM-dd HH:mm:ss+00}');");
        }

        migrationBuilder.Sql(sb.ToString());
    }

    public static void CreateAllPartitionedTables(MigrationBuilder migrationBuilder)
    {
        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.Access,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "SpanId" character varying(64),
                "HttpMethod" character varying(16) NOT NULL,
                "RequestPath" character varying(512) NOT NULL,
                "RouteTemplate" character varying(256),
                "QueryString" character varying(1000),
                "StatusCode" integer NOT NULL,
                "DurationMs" bigint NOT NULL,
                "IsSlow" boolean NOT NULL,
                "RequestBytes" bigint,
                "ResponseBytes" bigint,
                "Referer" character varying(512),
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
                "IpLocation" character varying(128),
                "UserAgent" character varying(512),
                "Browser" character varying(64),
                "OperatingSystem" character varying(64),
                "DeviceType" character varying(32),
            """,
            [
                """CREATE INDEX "IX_log_access_created_id" ON "log_access" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_access_trace_created" ON "log_access" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_access_actor_created" ON "log_access" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_access_session_created" ON "log_access" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_access_ip_created" ON "log_access" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_access_status_created" ON "log_access" ("StatusCode", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_access_slow_created" ON "log_access" ("IsSlow", "CreatedAtUtc" DESC);"""
            ]);

        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.Operations,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "SpanId" character varying(64),
                "Action" character varying(128) NOT NULL,
                "TitleKey" character varying(128) NOT NULL,
                "LocalizedTitle" character varying(200) NOT NULL,
                "ModuleKey" character varying(64) NOT NULL,
                "ResourceType" character varying(100) NOT NULL,
                "ResourceId" character varying(128),
                "HttpMethod" character varying(16) NOT NULL,
                "RequestPath" character varying(512) NOT NULL,
                "StatusCode" integer NOT NULL,
                "DurationMs" bigint NOT NULL,
                "Outcome" character varying(32) NOT NULL,
                "FailureCode" character varying(100),
                "RequestSummary" character varying(2000),
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
                "IpLocation" character varying(128),
                "UserAgent" character varying(512),
                "Browser" character varying(64),
                "OperatingSystem" character varying(64),
                "DeviceType" character varying(32),
            """,
            [
                """CREATE INDEX "IX_log_operations_created_id" ON "log_operations" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_operations_trace_created" ON "log_operations" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_operations_actor_created" ON "log_operations" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_operations_session_created" ON "log_operations" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_operations_ip_created" ON "log_operations" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_operations_module_created" ON "log_operations" ("ModuleKey", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_operations_action_created" ON "log_operations" ("Action", "CreatedAtUtc" DESC);"""
            ]);

        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.Auth,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "ActorId" uuid,
                "UserName" character varying(100) NOT NULL,
                "DisplayName" character varying(100),
                "EventType" character varying(32) NOT NULL,
                "IsSuccess" boolean NOT NULL,
                "FailureCode" character varying(100),
                "Reason" character varying(500),
                "SessionId" uuid,
                "ClientIp" character varying(64),
                "IpLocation" character varying(128),
                "UserAgent" character varying(512),
                "Browser" character varying(64),
                "OperatingSystem" character varying(64),
                "DeviceType" character varying(32),
            """,
            [
                """CREATE INDEX "IX_log_auth_created_id" ON "log_auth" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_auth_trace_created" ON "log_auth" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_auth_actor_created" ON "log_auth" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_auth_session_created" ON "log_auth" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_auth_ip_created" ON "log_auth" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_auth_event_created" ON "log_auth" ("EventType", "CreatedAtUtc" DESC);"""
            ]);

        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.Exceptions,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "SpanId" character varying(64),
                "Source" character varying(32) NOT NULL,
                "Severity" character varying(16) NOT NULL,
                "HttpMethod" character varying(16),
                "RequestPath" character varying(512),
                "QueryString" character varying(1000),
                "StatusCode" integer,
                "ErrorCode" character varying(100),
                "ExceptionType" character varying(256) NOT NULL,
                "Message" character varying(2000) NOT NULL,
                "StackTrace" character varying(8000),
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
                "IpLocation" character varying(128),
                "UserAgent" character varying(512),
            """,
            [
                """CREATE INDEX "IX_log_exceptions_created_id" ON "log_exceptions" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_exceptions_trace_created" ON "log_exceptions" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_exceptions_actor_created" ON "log_exceptions" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_exceptions_session_created" ON "log_exceptions" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_exceptions_ip_created" ON "log_exceptions" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_exceptions_source_created" ON "log_exceptions" ("Source", "CreatedAtUtc" DESC);"""
            ]);

        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.DataChanges,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "EntityType" character varying(128) NOT NULL,
                "TableName" character varying(128) NOT NULL,
                "EntityId" character varying(128) NOT NULL,
                "Operation" character varying(24) NOT NULL,
                "ChangedFieldCount" integer NOT NULL,
                "SummaryJson" character varying(8000) NOT NULL,
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
            """,
            [
                """CREATE INDEX "IX_log_data_changes_created_id" ON "log_data_changes" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_data_changes_trace_created" ON "log_data_changes" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_data_changes_actor_created" ON "log_data_changes" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_data_changes_session_created" ON "log_data_changes" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_data_changes_ip_created" ON "log_data_changes" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_data_changes_entity_created" ON "log_data_changes" ("EntityType", "EntityId", "CreatedAtUtc" DESC);"""
            ]);

        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.FieldChanges,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "ChangeLogId" uuid NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "EntityType" character varying(128) NOT NULL,
                "TableName" character varying(128) NOT NULL,
                "EntityId" character varying(128) NOT NULL,
                "Operation" character varying(24) NOT NULL,
                "FieldName" character varying(128) NOT NULL,
                "FieldDisplayName" character varying(128),
                "BeforeValue" character varying(2000),
                "AfterValue" character varying(2000),
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
            """,
            [
                """CREATE INDEX "IX_log_field_changes_created_id" ON "log_field_changes" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_field_changes_trace_created" ON "log_field_changes" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_field_changes_actor_created" ON "log_field_changes" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_field_changes_session_created" ON "log_field_changes" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_field_changes_ip_created" ON "log_field_changes" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_field_changes_changelog_created" ON "log_field_changes" ("ChangeLogId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_field_changes_entity_field_created" ON "log_field_changes" ("EntityType", "EntityId", "FieldName", "CreatedAtUtc" DESC);"""
            ]);

        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.PermissionChanges,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "ChangeCategory" character varying(48) NOT NULL,
                "Operation" character varying(24) NOT NULL,
                "TargetType" character varying(64) NOT NULL,
                "TargetId" character varying(128) NOT NULL,
                "TargetName" character varying(160),
                "PermissionCode" character varying(128),
                "ScopeBefore" character varying(500),
                "ScopeAfter" character varying(500),
                "BeforeJson" character varying(4000),
                "AfterJson" character varying(4000),
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
            """,
            [
                """CREATE INDEX "IX_log_permission_changes_created_id" ON "log_permission_changes" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_permission_changes_trace_created" ON "log_permission_changes" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_permission_changes_actor_created" ON "log_permission_changes" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_permission_changes_session_created" ON "log_permission_changes" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_permission_changes_ip_created" ON "log_permission_changes" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_permission_changes_target_created" ON "log_permission_changes" ("TargetType", "TargetId", "CreatedAtUtc" DESC);"""
            ]);

        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.PolicyHits,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "PolicyType" character varying(48) NOT NULL,
                "PolicyName" character varying(160) NOT NULL,
                "RequiredPermissions" character varying(500),
                "MatchedPermission" character varying(128),
                "DataScopeType" character varying(32),
                "AllowedDepartmentCount" integer,
                "IncludeSelf" boolean,
                "Decision" character varying(16) NOT NULL,
                "DenyReasonCode" character varying(100),
                "HttpMethod" character varying(16),
                "RequestPath" character varying(512),
                "ResourceType" character varying(100),
                "ResourceId" character varying(128),
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
            """,
            [
                """CREATE INDEX "IX_log_policy_hits_created_id" ON "log_policy_hits" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_policy_hits_trace_created" ON "log_policy_hits" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_policy_hits_actor_created" ON "log_policy_hits" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_policy_hits_session_created" ON "log_policy_hits" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_policy_hits_ip_created" ON "log_policy_hits" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_policy_hits_type_decision_created" ON "log_policy_hits" ("PolicyType", "Decision", "CreatedAtUtc" DESC);"""
            ]);

        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.OutboundHttp,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "SpanId" character varying(64),
                "ClientName" character varying(100) NOT NULL,
                "HttpMethod" character varying(16) NOT NULL,
                "TargetUrl" character varying(1000) NOT NULL,
                "TargetHost" character varying(256) NOT NULL,
                "StatusCode" integer,
                "IsSuccess" boolean NOT NULL,
                "DurationMs" bigint NOT NULL,
                "RequestHeadersSummary" character varying(2000),
                "RequestBodySummary" character varying(8192),
                "ResponseBodySummary" character varying(8192),
                "ErrorType" character varying(160),
                "ErrorMessage" character varying(2000),
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
            """,
            [
                """CREATE INDEX "IX_log_outbound_http_created_id" ON "log_outbound_http" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_outbound_http_trace_created" ON "log_outbound_http" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_outbound_http_actor_created" ON "log_outbound_http" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_outbound_http_session_created" ON "log_outbound_http" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_outbound_http_ip_created" ON "log_outbound_http" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_outbound_http_host_status_created" ON "log_outbound_http" ("TargetHost", "StatusCode", "CreatedAtUtc" DESC);"""
            ]);
    }

    public static void CreateSystemEventLogTable(MigrationBuilder migrationBuilder)
    {
        CreateMonthlyPartitionedTable(
            migrationBuilder,
            LogTableNames.SystemEvents,
            """
                "Id" uuid NOT NULL,
                "CreatedAtUtc" timestamp with time zone NOT NULL,
                "TraceId" character varying(128) NOT NULL,
                "SpanId" character varying(64),
                "EventCategory" character varying(32) NOT NULL,
                "EventName" character varying(160) NOT NULL,
                "Direction" character varying(24) NOT NULL,
                "Status" character varying(24) NOT NULL,
                "DurationMs" bigint,
                "Target" character varying(256),
                "Summary" character varying(2000),
                "ErrorCode" character varying(100),
                "ErrorMessage" character varying(2000),
                "ActorId" uuid,
                "ActorName" character varying(100),
                "SessionId" uuid,
                "ClientIp" character varying(64),
            """,
            [
                """CREATE INDEX "IX_log_system_events_created_id" ON "log_system_events" ("CreatedAtUtc" DESC, "Id" DESC);""",
                """CREATE INDEX "IX_log_system_events_trace_created" ON "log_system_events" ("TraceId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_system_events_actor_created" ON "log_system_events" ("ActorId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_system_events_session_created" ON "log_system_events" ("SessionId", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_system_events_ip_created" ON "log_system_events" ("ClientIp", "CreatedAtUtc" DESC);""",
                """CREATE INDEX "IX_log_system_events_cat_status_created" ON "log_system_events" ("EventCategory", "Status", "CreatedAtUtc" DESC);"""
            ]);
    }
}
