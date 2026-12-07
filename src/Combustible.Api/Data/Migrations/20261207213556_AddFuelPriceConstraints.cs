using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddFuelPriceConstraints : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_FuelPriceHistory_FuelStationId_FuelTypeId_EffectiveAt",
            table: "FuelPriceHistory");

        migrationBuilder.CreateIndex(
            name: "IX_FuelPriceHistory_FuelStationId_FuelTypeId_EffectiveAt",
            table: "FuelPriceHistory",
            columns: new[] { "FuelStationId", "FuelTypeId", "EffectiveAt" },
            unique: true,
            descending: new[] { false, false, true });

        migrationBuilder.AddCheckConstraint(
            name: "CK_FuelPriceHistory_Price",
            table: "FuelPriceHistory",
            sql: "[Price] > 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_FuelPriceHistory_FuelStationId_FuelTypeId_EffectiveAt",
            table: "FuelPriceHistory");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FuelPriceHistory_Price",
            table: "FuelPriceHistory");

        migrationBuilder.CreateIndex(
            name: "IX_FuelPriceHistory_FuelStationId_FuelTypeId_EffectiveAt",
            table: "FuelPriceHistory",
            columns: new[] { "FuelStationId", "FuelTypeId", "EffectiveAt" },
            descending: new[] { false, false, true });
    }
}