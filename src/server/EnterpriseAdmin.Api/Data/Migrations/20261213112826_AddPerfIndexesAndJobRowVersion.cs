using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPerfIndexesAndJobRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_jobs_DeduplicationKey",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_jobs_OwnerId",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_jobs_Status_LeaseUntilUtc",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_audit_events_CreatedAtUtc",
                table: "audit_events");

            migrationBuilder.AddColumn<Guid>(
                name: "RowVersion",
                table: "jobs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_users_DepartmentId_IsActive",
                table: "users",
                columns: new[] { "DepartmentId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_users_IsActive",
                table: "users",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_role_permission_scopes_PermissionCode",
                table: "role_permission_scopes",
                column: "PermissionCode");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_OwnerId_CreatedAtUtc",
                table: "jobs",
                columns: new[] { "OwnerId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_jobs_OwnerId_JobType_DeduplicationKey",
                table: "jobs",
                columns: new[] { "OwnerId", "JobType", "DeduplicationKey" },
                unique: true,
                filter: "\"DeduplicationKey\" IS NOT NULL AND \"Status\" <> 3");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_Status_LeaseUntilUtc_CreatedAtUtc",
                table: "jobs",
                columns: new[] { "Status", "LeaseUntilUtc", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_files_Status_ExpiresAtUtc",
                table: "files",
                columns: new[] { "Status", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_expense_requests_CreatedAtUtc_Id",
                table: "expense_requests",
                columns: new[] { "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_expense_requests_Currency_Status",
                table: "expense_requests",
                columns: new[] { "Currency", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_Action",
                table: "audit_events",
                column: "Action");

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_ActorId",
                table: "audit_events",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_CreatedAtUtc_Id",
                table: "audit_events",
                columns: new[] { "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_ResourceType_ResourceId",
                table: "audit_events",
                columns: new[] { "ResourceType", "ResourceId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_users_DepartmentId_IsActive",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_users_IsActive",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_role_permission_scopes_PermissionCode",
                table: "role_permission_scopes");

            migrationBuilder.DropIndex(
                name: "IX_jobs_OwnerId_CreatedAtUtc",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_jobs_OwnerId_JobType_DeduplicationKey",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_jobs_Status_LeaseUntilUtc_CreatedAtUtc",
                table: "jobs");

            migrationBuilder.DropIndex(
                name: "IX_files_Status_ExpiresAtUtc",
                table: "files");

            migrationBuilder.DropIndex(
                name: "IX_expense_requests_CreatedAtUtc_Id",
                table: "expense_requests");

            migrationBuilder.DropIndex(
                name: "IX_expense_requests_Currency_Status",
                table: "expense_requests");

            migrationBuilder.DropIndex(
                name: "IX_audit_events_Action",
                table: "audit_events");

            migrationBuilder.DropIndex(
                name: "IX_audit_events_ActorId",
                table: "audit_events");

            migrationBuilder.DropIndex(
                name: "IX_audit_events_CreatedAtUtc_Id",
                table: "audit_events");

            migrationBuilder.DropIndex(
                name: "IX_audit_events_ResourceType_ResourceId",
                table: "audit_events");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "jobs");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_DeduplicationKey",
                table: "jobs",
                column: "DeduplicationKey");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_OwnerId",
                table: "jobs",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_Status_LeaseUntilUtc",
                table: "jobs",
                columns: new[] { "Status", "LeaseUntilUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_audit_events_CreatedAtUtc",
                table: "audit_events",
                column: "CreatedAtUtc");
        }
    }
}
