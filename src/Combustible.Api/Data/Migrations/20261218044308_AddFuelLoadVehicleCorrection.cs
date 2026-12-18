using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261218044308_AddFuelLoadVehicleCorrection : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "OriginalVehicleId",
            table: "FuelLoads",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "VehicleCorrectedAt",
            table: "FuelLoads",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "VehicleCorrectedBy",
            table: "FuelLoads",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "OriginalVehicleId",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "VehicleCorrectedAt",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "VehicleCorrectedBy",
            table: "FuelLoads");
    }
}