using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.FrameworkMigrations
{
    /// <inheritdoc />
    public partial class FrameworkNotificationMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MessageJson",
                table: "notifications",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MessageJson",
                table: "notifications");
        }
    }
}
