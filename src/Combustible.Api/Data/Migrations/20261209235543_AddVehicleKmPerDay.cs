using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddVehicleKmPerDay : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "KmPerDay",
            table: "Vehicles",
            type: "decimal(8,2)",
            precision: 8,
            scale: 2,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_Vehicles_KmPerDay",
            table: "Vehicles",
            sql: "[KmPerDay] IS NULL OR [KmPerDay] > 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_Vehicles_KmPerDay",
            table: "Vehicles");

        migrationBuilder.DropColumn(
            name: "KmPerDay",
            table: "Vehicles");
    }
}