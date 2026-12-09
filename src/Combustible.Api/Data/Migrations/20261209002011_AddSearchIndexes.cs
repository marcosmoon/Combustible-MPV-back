using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddSearchIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_ReferencePrices_CutoffDate",
            table: "ReferencePrices",
            column: "CutoffDate");

        migrationBuilder.CreateIndex(
            name: "IX_FuelStations_CreId",
            table: "FuelStations",
            column: "CreId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ReferencePrices_CutoffDate",
            table: "ReferencePrices");

        migrationBuilder.DropIndex(
            name: "IX_FuelStations_CreId",
            table: "FuelStations");
    }
}