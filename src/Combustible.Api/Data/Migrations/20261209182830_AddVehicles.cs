using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddVehicles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Vehicles",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Plate = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                VehicleModelId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FuelTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TankLiters = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                TankLitersAdjusted = table.Column<bool>(type: "bit", nullable: false),
                CombinedKmPerLiter = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                CombinedKmPerLiterAdjusted = table.Column<bool>(type: "bit", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Vehicles", x => x.Id);
                table.CheckConstraint("CK_Vehicles_CombinedKmPerLiter", "[CombinedKmPerLiter] > 0");
                table.CheckConstraint("CK_Vehicles_Plate", "LEN([Plate]) > 0");
                table.CheckConstraint("CK_Vehicles_TankLiters", "[TankLiters] > 0");
                table.ForeignKey(
                    name: "FK_Vehicles_Clients_CompanyId",
                    column: x => x.CompanyId,
                    principalTable: "Clients",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Vehicles_FuelTypes_FuelTypeId",
                    column: x => x.FuelTypeId,
                    principalTable: "FuelTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Vehicles_VehicleModels_VehicleModelId",
                    column: x => x.VehicleModelId,
                    principalTable: "VehicleModels",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Vehicles_CompanyId_Plate",
            table: "Vehicles",
            columns: new[] { "CompanyId", "Plate" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Vehicles_FuelTypeId",
            table: "Vehicles",
            column: "FuelTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_Vehicles_VehicleModelId",
            table: "Vehicles",
            column: "VehicleModelId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Vehicles");
    }
}