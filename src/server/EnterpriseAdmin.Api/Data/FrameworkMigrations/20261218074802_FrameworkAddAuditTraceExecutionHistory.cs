using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.FrameworkMigrations
{
    /// <inheritdoc />
    public partial class FrameworkAddAuditTraceExecutionHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LastRetryById",
                table: "jobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RetryGeneration",
                table: "jobs",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "announcement_schedule_runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AnnouncementId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScheduledVersion = table.Column<Guid>(type: "uuid", nullable: false),
                    PublishedVersion = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ScheduledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    HangfireJobId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ScheduledById = table.Column<Guid>(type: "uuid", nullable: false),
                    ScheduleTraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ExecutionTraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    DeliveryJobId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecipientCount = table.Column<int>(type: "integer", nullable: true),
                    FailureCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FailureSummary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExecutedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_announcement_schedule_runs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_announcement_schedule_runs_announcements_AnnouncementId",
                        column: x => x.AnnouncementId,
                        principalTable: "announcements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "job_executions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    RetryGeneration = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    AttemptNumber = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    TriggerKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TriggeredById = table.Column<Guid>(type: "uuid", nullable: true),
                    HangfireJobId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ResultFileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ErrorSummary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_job_executions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_job_executions_jobs_JobId",
                        column: x => x.JobId,
                        principalTable: "jobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_announcement_schedule_runs_AnnouncementId_CreatedAtUtc_Id",
                table: "announcement_schedule_runs",
                columns: new[] { "AnnouncementId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_announcement_schedule_runs_AnnouncementId_ScheduledVersion",
                table: "announcement_schedule_runs",
                columns: new[] { "AnnouncementId", "ScheduledVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_announcement_schedule_runs_DeliveryJobId",
                table: "announcement_schedule_runs",
                column: "DeliveryJobId");

            migrationBuilder.CreateIndex(
                name: "IX_job_executions_JobId_RetryGeneration_AttemptNumber",
                table: "job_executions",
                columns: new[] { "JobId", "RetryGeneration", "AttemptNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_job_executions_JobId_StartedAtUtc_Id",
                table: "job_executions",
                columns: new[] { "JobId", "StartedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_job_executions_TraceId",
                table: "job_executions",
                column: "TraceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "announcement_schedule_runs");

            migrationBuilder.DropTable(
                name: "job_executions");

            migrationBuilder.DropColumn(
                name: "LastRetryById",
                table: "jobs");

            migrationBuilder.DropColumn(
                name: "RetryGeneration",
                table: "jobs");
        }
    }
}
