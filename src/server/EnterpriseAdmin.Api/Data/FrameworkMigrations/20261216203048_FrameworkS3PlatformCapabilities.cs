using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.FrameworkMigrations
{
    /// <inheritdoc />
    public partial class FrameworkS3PlatformCapabilities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "positions",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PayloadVersion",
                table: "jobs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ScheduleRunId",
                table: "jobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishExpiresAtUtc",
                table: "announcements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PublishFailedAtUtc",
                table: "announcements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PublishFailedReason",
                table: "announcements",
                type: "character varying(500)",
                maxLength: 500,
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

            migrationBuilder.AddColumn<string>(
                name: "ScheduleTimezone",
                table: "announcements",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScheduledAtUtc",
                table: "announcements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ScheduledById",
                table: "announcements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScheduledCancelledAtUtc",
                table: "announcements",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "job_schedules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    JobType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PayloadVersion = table.Column<int>(type: "integer", nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: true),
                    ScheduleKind = table.Column<int>(type: "integer", nullable: false),
                    CronExpression = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    OneShotAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExecutionIdentity = table.Column<int>(type: "integer", nullable: false),
                    OverlapPolicy = table.Column<int>(type: "integer", nullable: false),
                    MisfirePolicy = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    PauseReason = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    NeedsHandover = table.Column<bool>(type: "boolean", nullable: false),
                    NextRunAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastRunAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastRunStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SourceModuleKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SourceResourceType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceResourceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedById = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_schedules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "module_states",
                columns: table => new
                {
                    ModuleKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    DesiredStatus = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DiagnosticsJson = table.Column<string>(type: "jsonb", nullable: true),
                    UpdatedById = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedByName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_module_states", x => x.ModuleKey);
                });

            migrationBuilder.CreateTable(
                name: "setting_revisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Group = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    ValuesJson = table.Column<string>(type: "jsonb", nullable: false),
                    DiffJson = table.Column<string>(type: "jsonb", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    RestoredFromRevisionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_setting_revisions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "schedule_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScheduleId = table.Column<Guid>(type: "uuid", nullable: false),
                    TriggerType = table.Column<int>(type: "integer", nullable: false),
                    ScheduledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RequestKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RetryOfRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    SkipReason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    JobId = table.Column<Guid>(type: "uuid", nullable: true),
                    PayloadVersion = table.Column<int>(type: "integer", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FinishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ErrorMessage = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    TriggeredById = table.Column<Guid>(type: "uuid", nullable: true),
                    CorrelationId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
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
                name: "IX_positions_Category",
                table: "positions",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "IX_positions_CreatedAtUtc",
                table: "positions",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_ScheduleRunId",
                table: "jobs",
                column: "ScheduleRunId");

            migrationBuilder.CreateIndex(
                name: "IX_announcements_ScheduleId",
                table: "announcements",
                column: "ScheduleId");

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

            migrationBuilder.CreateIndex(
                name: "IX_setting_revisions_CreatedAtUtc_Id",
                table: "setting_revisions",
                columns: new[] { "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_setting_revisions_Group_CreatedAtUtc_Id",
                table: "setting_revisions",
                columns: new[] { "Group", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_setting_revisions_Group_VersionNumber",
                table: "setting_revisions",
                columns: new[] { "Group", "VersionNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "module_states");

            migrationBuilder.DropTable(
                name: "schedule_runs");

            migrationBuilder.DropTable(
                name: "setting_revisions");

            migrationBuilder.DropTable(
                name: "job_schedules");

            migrationBuilder.DropIndex(
                name: "IX_positions_Category",
                table: "positions");

            migrationBuilder.DropIndex(
                name: "IX_positions_CreatedAtUtc",
                table: "positions");

            migrationBuilder.DropIndex(
                name: "IX_jobs_ScheduleRunId",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_announcements_ScheduleId",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "positions");

            migrationBuilder.DropColumn(
                name: "PayloadVersion",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "ScheduleRunId",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "PublishExpiresAtUtc",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "PublishFailedAtUtc",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "PublishFailedReason",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "ScheduleId",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "ScheduleRunId",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "ScheduleTimezone",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "ScheduledAtUtc",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "ScheduledById",
                table: "announcements");

            migrationBuilder.DropColumn(
                name: "ScheduledCancelledAtUtc",
                table: "announcements");
        }
    }
}
