using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.FrameworkMigrations
{
    /// <inheritdoc />
    public partial class FrameworkHangfireAndCapMigration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "job_receipts");

            migrationBuilder.DropTable(
                name: "outbox_messages");

            migrationBuilder.DropTable(
                name: "schedule_runs");

            migrationBuilder.DropTable(
                name: "job_schedules");

            migrationBuilder.DropIndex(
                name: "IX_jobs_ScheduleRunId",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_jobs_Status_LeaseUntilUtc_CreatedAtUtc",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_announcements_ScheduleId",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "Attempts",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "LeaseUntilUtc",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "MaxAttempts",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "PayloadVersion",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "ScheduleRunId",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "TraceParent",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "ScheduleId",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "ScheduleRunId",
                table: "announcements");

            migrationBuilder.AddColumn<string>(
                name: "HangfireJobId",
                table: "jobs",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScheduledJobId",
                table: "announcements",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_announcements_ScheduledJobId",
                table: "announcements",
                column: "ScheduledJobId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_announcements_ScheduledJobId",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "HangfireJobId",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "ScheduledJobId",
                table: "announcements");

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                table: "jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "LeaseUntilUtc",
                table: "jobs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxAttempts",
                table: "jobs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PayloadVersion",
                table: "jobs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RowVersion",
                table: "jobs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ScheduleRunId",
                table: "jobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TraceParent",
                table: "jobs",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ScheduleId",
                table: "announcements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ScheduleRunId",
                table: "announcements",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "job_receipts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DeduplicationKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    JobType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MaxAttempts = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_receipts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "job_schedules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: false),
                    CronExpression = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ExecutionIdentity = table.Column<int>(type: "integer", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    JobType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    LastRunAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastRunStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    MisfirePolicy = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    NeedsHandover = table.Column<bool>(type: "boolean", nullable: false),
                    NextRunAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OneShotAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OverlapPolicy = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    PauseReason = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: true),
                    PayloadVersion = table.Column<int>(type: "integer", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false),
                    ScheduleKind = table.Column<int>(type: "integer", nullable: false),
                    SourceModuleKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SourceResourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    SourceResourceType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_schedules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    AvailableAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EventType = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    LeaseToken = table.Column<Guid>(type: "uuid", nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    ProcessedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TraceParent = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outbox_messages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "schedule_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScheduleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    FinishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    JobId = table.Column<Guid>(type: "uuid", nullable: true),
                    PayloadVersion = table.Column<int>(type: "integer", nullable: false),
                    RequestKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RetryOfRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    ScheduledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SkipReason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    TriggerType = table.Column<int>(type: "integer", nullable: false),
                    TriggeredById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_schedule_runs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_schedule_runs_job_schedules_ScheduleId",
                        column: x => x.ScheduleId,
                        principalTable: "job_schedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_jobs_ScheduleRunId",
                table: "jobs",
                column: "ScheduleRunId");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_Status_LeaseUntilUtc_CreatedAtUtc",
                table: "jobs",
                columns: new[] { "Status", "LeaseUntilUtc", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_announcements_ScheduleId",
                table: "announcements",
                column: "ScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_job_receipts_OwnerId_JobType_DeduplicationKey",
                table: "job_receipts",
                columns: new[] { "OwnerId", "JobType", "DeduplicationKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_job_schedules_OwnerId_Status_NeedsHandover",
                table: "job_schedules",
                columns: new[] { "OwnerId", "Status", "NeedsHandover" });

            migrationBuilder.CreateIndex(
                name: "IX_job_schedules_SourceModuleKey_Status",
                table: "job_schedules",
                columns: new[] { "SourceModuleKey", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_job_schedules_SourceResourceType_SourceResourceId",
                table: "job_schedules",
                columns: new[] { "SourceResourceType", "SourceResourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_job_schedules_Status_NextRunAtUtc",
                table: "job_schedules",
                columns: new[] { "Status", "NextRunAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_outbox_messages_AvailableAtUtc_Id",
                table: "outbox_messages",
                columns: new[] { "AvailableAtUtc", "Id" },
                filter: "\"ProcessedAtUtc\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_schedule_runs_JobId",
                table: "schedule_runs",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_schedule_runs_ScheduleId_CreatedAtUtc_Id",
                table: "schedule_runs",
                columns: new[] { "ScheduleId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_schedule_runs_ScheduleId_RequestKey",
                table: "schedule_runs",
                columns: new[] { "ScheduleId", "RequestKey" },
                unique: true,
                filter: "\"RequestKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_schedule_runs_ScheduleId_ScheduledAtUtc",
                table: "schedule_runs",
                columns: new[] { "ScheduleId", "ScheduledAtUtc" },
                unique: true);
        }
    }
}
