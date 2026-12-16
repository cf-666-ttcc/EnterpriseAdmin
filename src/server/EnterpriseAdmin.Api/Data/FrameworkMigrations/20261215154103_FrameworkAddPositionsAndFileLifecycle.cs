using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.FrameworkMigrations
{
    /// <inheritdoc />
    public partial class FrameworkAddPositionsAndFileLifecycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PositionId",
                table: "users",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "files",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeletedById",
                table: "files",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "positions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RowVersion = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    DepartmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_positions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_positions_departments_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "departments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_assignment_history",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromDepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    FromDepartmentName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ToDepartmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    ToDepartmentName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FromPositionId = table.Column<Guid>(type: "uuid", nullable: true),
                    FromPositionName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ToPositionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ToPositionName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    OperatorId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperatorName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_assignment_history", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_users_PositionId",
                table: "users",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_users_PositionId_IsActive",
                table: "users",
                columns: new[] { "PositionId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_files_OwnerId_Status_CreatedAtUtc",
                table: "files",
                columns: new[] { "OwnerId", "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_positions_Code",
                table: "positions",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_positions_DepartmentId_IsActive",
                table: "positions",
                columns: new[] { "DepartmentId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_positions_DepartmentId_SortOrder",
                table: "positions",
                columns: new[] { "DepartmentId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_user_assignment_history_BatchId",
                table: "user_assignment_history",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_user_assignment_history_UserId_CreatedAtUtc",
                table: "user_assignment_history",
                columns: new[] { "UserId", "CreatedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_users_positions_PositionId",
                table: "users",
                column: "PositionId",
                principalTable: "positions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_users_positions_PositionId",
                table: "users");

            migrationBuilder.DropTable(
                name: "positions");

            migrationBuilder.DropTable(
                name: "user_assignment_history");

            migrationBuilder.DropIndex(
                name: "IX_users_PositionId",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_users_PositionId_IsActive",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_files_OwnerId_Status_CreatedAtUtc",
                table: "files");

            migrationBuilder.DropColumn(
                name: "PositionId",
                table: "users");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "files");

            migrationBuilder.DropColumn(
                name: "DeletedById",
                table: "files");
        }
    }
}
