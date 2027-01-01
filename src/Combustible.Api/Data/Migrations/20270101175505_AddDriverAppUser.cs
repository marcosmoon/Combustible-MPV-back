using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20270101175505_AddDriverAppUser : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AppUserId",
            table: "Drivers",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Drivers_AppUserId",
            table: "Drivers",
            column: "AppUserId",
            unique: true,
            filter: "[AppUserId] IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Drivers_AppUserId",
            table: "Drivers");

        migrationBuilder.DropColumn(
            name: "AppUserId",
            table: "Drivers");
    }
}