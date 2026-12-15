using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddJobReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "job_receipts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DeduplicationKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    MaxAttempts = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_receipts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_job_receipts_OwnerId_JobType_DeduplicationKey",
                table: "job_receipts",
                columns: new[] { "OwnerId", "JobType", "DeduplicationKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Keep completed batch keys available to the previous queue implementation on rollback.
            migrationBuilder.Sql("""
                INSERT INTO jobs ("Id", "OwnerId", "JobType", "DeduplicationKey", "Status", "Progress",
                                  "Attempts", "MaxAttempts", "CreatedAtUtc", "UpdatedAtUtc", "RowVersion")
                SELECT "Id", "OwnerId", "JobType", "DeduplicationKey", 2, 100,
                       "Attempts", "MaxAttempts", "CreatedAtUtc", "UpdatedAtUtc", gen_random_uuid()
                FROM job_receipts
                """);

            migrationBuilder.DropTable(
                name: "job_receipts");
        }
    }
}
