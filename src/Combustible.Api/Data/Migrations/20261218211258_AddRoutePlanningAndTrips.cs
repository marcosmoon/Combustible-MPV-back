using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261218211258_AddRoutePlanningAndTrips : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "AvoidedTolls",
            table: "Routes",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CalculatedAt",
            table: "Routes",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "DistanceSource",
            table: "Routes",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: false,
            defaultValue: "Manual");

        migrationBuilder.AddColumn<decimal>(
            name: "TollAmount",
            table: "Routes",
            type: "decimal(10,2)",
            precision: 10,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "Latitude",
            table: "Locations",
            type: "decimal(9,6)",
            precision: 9,
            scale: 6,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "Longitude",
            table: "Locations",
            type: "decimal(9,6)",
            precision: 9,
            scale: 6,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PlaceId",
            table: "Locations",
            type: "nvarchar(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "AllowTollRoads",
            table: "ClientSettings",
            type: "bit",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<decimal>(
            name: "DeviationMarginPercent",
            table: "ClientSettings",
            type: "decimal(5,2)",
            precision: 5,
            scale: 2,
            nullable: false,
            defaultValue: 10m);

        migrationBuilder.AddColumn<decimal>(
            name: "FixedPricePerLiter",
            table: "ClientSettings",
            type: "decimal(6,2)",
            precision: 6,
            scale: 2,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Assignments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Date = table.Column<DateOnly>(type: "date", nullable: false),
                DriverId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                VehicleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RouteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PlannedKm = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                OdometerStart = table.Column<int>(type: "int", nullable: true),
                OdometerEnd = table.Column<int>(type: "int", nullable: true),
                MarginPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                Explanation = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Assignments", x => x.Id);
                table.CheckConstraint("CK_Assignments_Odometer", "[OdometerEnd] IS NULL OR ([OdometerStart] IS NOT NULL AND [OdometerEnd] >= [OdometerStart])");
                table.ForeignKey(
                    name: "FK_Assignments_Clients_CompanyId",
                    column: x => x.CompanyId,
                    principalTable: "Clients",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Assignments_Drivers_DriverId",
                    column: x => x.DriverId,
                    principalTable: "Drivers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Assignments_Routes_RouteId",
                    column: x => x.RouteId,
                    principalTable: "Routes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Assignments_Vehicles_VehicleId",
                    column: x => x.VehicleId,
                    principalTable: "Vehicles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RouteLegs",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RouteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Order = table.Column<int>(type: "int", nullable: false),
                FromLocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ToLocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DistanceKm = table.Column<decimal>(type: "decimal(8,2)", precision: 8, scale: 2, nullable: false),
                Minutes = table.Column<int>(type: "int", nullable: false),
                TollAmount = table.Column<decimal>(type: "decimal(10,2)", precision: 10, scale: 2, nullable: true),
                TollSource = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RouteLegs", x => x.Id);
                table.ForeignKey(
                    name: "FK_RouteLegs_Locations_FromLocationId",
                    column: x => x.FromLocationId,
                    principalTable: "Locations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RouteLegs_Locations_ToLocationId",
                    column: x => x.ToLocationId,
                    principalTable: "Locations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RouteLegs_Routes_RouteId",
                    column: x => x.RouteId,
                    principalTable: "Routes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RouteStops",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                RouteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Order = table.Column<int>(type: "int", nullable: false),
                LocationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Overnight = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RouteStops", x => x.Id);
                table.ForeignKey(
                    name: "FK_RouteStops_Locations_LocationId",
                    column: x => x.LocationId,
                    principalTable: "Locations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RouteStops_Routes_RouteId",
                    column: x => x.RouteId,
                    principalTable: "Routes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_DeviationMarginPercent",
            table: "ClientSettings",
            sql: "[DeviationMarginPercent] >= 0 AND [DeviationMarginPercent] <= 100");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_FixedPricePerLiter",
            table: "ClientSettings",
            sql: "[FixedPricePerLiter] IS NULL OR [FixedPricePerLiter] > 0");

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_CompanyId_Date_DriverId",
            table: "Assignments",
            columns: new[] { "CompanyId", "Date", "DriverId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_CompanyId_Date_VehicleId",
            table: "Assignments",
            columns: new[] { "CompanyId", "Date", "VehicleId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_DriverId",
            table: "Assignments",
            column: "DriverId");

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_RouteId",
            table: "Assignments",
            column: "RouteId");

        migrationBuilder.CreateIndex(
            name: "IX_Assignments_VehicleId",
            table: "Assignments",
            column: "VehicleId");

        migrationBuilder.CreateIndex(
            name: "IX_RouteLegs_FromLocationId",
            table: "RouteLegs",
            column: "FromLocationId");

        migrationBuilder.CreateIndex(
            name: "IX_RouteLegs_RouteId_Order",
            table: "RouteLegs",
            columns: new[] { "RouteId", "Order" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RouteLegs_ToLocationId",
            table: "RouteLegs",
            column: "ToLocationId");

        migrationBuilder.CreateIndex(
            name: "IX_RouteStops_LocationId",
            table: "RouteStops",
            column: "LocationId");

        migrationBuilder.CreateIndex(
            name: "IX_RouteStops_RouteId_Order",
            table: "RouteStops",
            columns: new[] { "RouteId", "Order" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Assignments");

        migrationBuilder.DropTable(
            name: "RouteLegs");

        migrationBuilder.DropTable(
            name: "RouteStops");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_DeviationMarginPercent",
            table: "ClientSettings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_FixedPricePerLiter",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "AvoidedTolls",
            table: "Routes");

        migrationBuilder.DropColumn(
            name: "CalculatedAt",
            table: "Routes");

        migrationBuilder.DropColumn(
            name: "DistanceSource",
            table: "Routes");

        migrationBuilder.DropColumn(
            name: "TollAmount",
            table: "Routes");

        migrationBuilder.DropColumn(
            name: "Latitude",
            table: "Locations");

        migrationBuilder.DropColumn(
            name: "Longitude",
            table: "Locations");

        migrationBuilder.DropColumn(
            name: "PlaceId",
            table: "Locations");

        migrationBuilder.DropColumn(
            name: "AllowTollRoads",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "DeviationMarginPercent",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "FixedPricePerLiter",
            table: "ClientSettings");
    }
}