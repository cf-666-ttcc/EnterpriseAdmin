using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EnterpriseAdmin.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSoftDeleteSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_expense_requests_ImportJobId_ImportRowNumber",
                table: "expense_requests");

            migrationBuilder.DropIndex(
                name: "IX_assets_AssetCode",
                table: "assets");

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "expense_requests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeletedByUserId",
                table: "expense_requests",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "expense_requests",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "assets",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DeletedByUserId",
                table: "assets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDeleted",
                table: "assets",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_expense_requests_ImportJobId_ImportRowNumber",
                table: "expense_requests",
                columns: new[] { "ImportJobId", "ImportRowNumber" },
                unique: true,
                filter: "\"ImportJobId\" IS NOT NULL AND \"IsDeleted\" = false");

            migrationBuilder.CreateIndex(
                name: "IX_assets_AssetCode",
                table: "assets",
                column: "AssetCode",
                unique: true,
                filter: "\"IsDeleted\" = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_expense_requests_ImportJobId_ImportRowNumber",
                table: "expense_requests");

            migrationBuilder.DropIndex(
                name: "IX_assets_AssetCode",
                table: "assets");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "expense_requests");

            migrationBuilder.DropColumn(
                name: "DeletedByUserId",
                table: "expense_requests");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "expense_requests");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "assets");

            migrationBuilder.DropColumn(
                name: "DeletedByUserId",
                table: "assets");

            migrationBuilder.DropColumn(
                name: "IsDeleted",
                table: "assets");

            migrationBuilder.CreateIndex(
                name: "IX_expense_requests_ImportJobId_ImportRowNumber",
                table: "expense_requests",
                columns: new[] { "ImportJobId", "ImportRowNumber" },
                unique: true,
                filter: "\"ImportJobId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_assets_AssetCode",
                table: "assets",
                column: "AssetCode",
                unique: true);
        }
    }
}
