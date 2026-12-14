using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddDriverCardNumber : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CardNumber",
            table: "Drivers",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Drivers_CompanyId_CardNumber",
            table: "Drivers",
            columns: new[] { "CompanyId", "CardNumber" },
            unique: true,
            filter: "[CardNumber] IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Drivers_CompanyId_CardNumber",
            table: "Drivers");

        migrationBuilder.DropColumn(
            name: "CardNumber",
            table: "Drivers");
    }
}