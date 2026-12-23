using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261222234622_AddFuelStationCoordinatesIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_FuelStations_Latitude_Longitude",
            table: "FuelStations",
            columns: new[] { "Latitude", "Longitude" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_FuelStations_Latitude_Longitude",
            table: "FuelStations");
    }
}