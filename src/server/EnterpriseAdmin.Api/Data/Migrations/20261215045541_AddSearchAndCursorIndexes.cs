using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSearchAndCursorIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The extension is shared by all schemas. Keep table names relative to SearchPath.
            migrationBuilder.Sql("""
                SELECT pg_advisory_xact_lock(712461529);
                CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;
                CREATE INDEX "IX_users_UserName_trgm" ON users USING gin ("UserName" public.gin_trgm_ops);
                CREATE INDEX "IX_users_DisplayName_trgm" ON users USING gin ("DisplayName" public.gin_trgm_ops);
                CREATE INDEX "IX_assets_AssetCode_trgm" ON assets USING gin ("AssetCode" public.gin_trgm_ops);
                CREATE INDEX "IX_assets_Name_trgm" ON assets USING gin ("Name" public.gin_trgm_ops);
                CREATE INDEX "IX_assets_Category_trgm" ON assets USING gin ("Category" public.gin_trgm_ops);
                CREATE INDEX "IX_expense_requests_Reason_trgm" ON expense_requests USING gin ("Reason" public.gin_trgm_ops);
                CREATE INDEX "IX_audit_events_Action_trgm" ON audit_events USING gin ("Action" public.gin_trgm_ops);
                """);

            migrationBuilder.DropIndex(
                name: "IX_jobs_OwnerId_CreatedAtUtc",
                table: "jobs");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_RecipientId_CreatedAtUtc_Id",
                table: "notifications",
                columns: new[] { "RecipientId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_jobs_OwnerId_CreatedAtUtc_Id",
                table: "jobs",
                columns: new[] { "OwnerId", "CreatedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX "IX_users_UserName_trgm";
                DROP INDEX "IX_users_DisplayName_trgm";
                DROP INDEX "IX_assets_AssetCode_trgm";
                DROP INDEX "IX_assets_Name_trgm";
                DROP INDEX "IX_assets_Category_trgm";
                DROP INDEX "IX_expense_requests_Reason_trgm";
                DROP INDEX "IX_audit_events_Action_trgm";
                """);

            migrationBuilder.DropIndex(
                name: "IX_notifications_RecipientId_CreatedAtUtc_Id",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "IX_jobs_OwnerId_CreatedAtUtc_Id",
                table: "jobs");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_OwnerId_CreatedAtUtc",
                table: "jobs",
                columns: new[] { "OwnerId", "CreatedAtUtc" });
        }
    }
}
