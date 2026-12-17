using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddFuelLoadDriverAndVehicle : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "DriverId",
            table: "FuelLoads",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "VehicleId",
            table: "FuelLoads",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_FuelLoads_DriverId",
            table: "FuelLoads",
            column: "DriverId");

        migrationBuilder.CreateIndex(
            name: "IX_FuelLoads_VehicleId",
            table: "FuelLoads",
            column: "VehicleId");

        migrationBuilder.AddForeignKey(
            name: "FK_FuelLoads_Drivers_DriverId",
            table: "FuelLoads",
            column: "DriverId",
            principalTable: "Drivers",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_FuelLoads_Vehicles_VehicleId",
            table: "FuelLoads",
            column: "VehicleId",
            principalTable: "Vehicles",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_FuelLoads_Drivers_DriverId",
            table: "FuelLoads");

        migrationBuilder.DropForeignKey(
            name: "FK_FuelLoads_Vehicles_VehicleId",
            table: "FuelLoads");

        migrationBuilder.DropIndex(
            name: "IX_FuelLoads_DriverId",
            table: "FuelLoads");

        migrationBuilder.DropIndex(
            name: "IX_FuelLoads_VehicleId",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "DriverId",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "VehicleId",
            table: "FuelLoads");
    }
}