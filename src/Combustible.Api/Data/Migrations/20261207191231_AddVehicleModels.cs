using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddVehicleModels : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "VehicleModels",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Brand = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Model = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Year = table.Column<int>(type: "int", nullable: false),
                FuelTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CombinedKmPerLiter = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                TankLiters = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                Origin = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                VehicleReferenceDataId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VehicleModels", x => x.Id);
                table.CheckConstraint("CK_VehicleModels_CombinedKmPerLiter", "[CombinedKmPerLiter] > 0");
                table.CheckConstraint("CK_VehicleModels_ConueeHasReference", "[Origin] <> 'Conuee' OR [VehicleReferenceDataId] IS NOT NULL");
                table.CheckConstraint("CK_VehicleModels_TankLiters", "[TankLiters] > 0");
                table.ForeignKey(
                    name: "FK_VehicleModels_FuelTypes_FuelTypeId",
                    column: x => x.FuelTypeId,
                    principalTable: "FuelTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_VehicleModels_VehicleReferenceData_VehicleReferenceDataId",
                    column: x => x.VehicleReferenceDataId,
                    principalTable: "VehicleReferenceData",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_VehicleModels_Brand_Model_Year_FuelTypeId",
            table: "VehicleModels",
            columns: new[] { "Brand", "Model", "Year", "FuelTypeId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_VehicleModels_FuelTypeId",
            table: "VehicleModels",
            column: "FuelTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_VehicleModels_VehicleReferenceDataId",
            table: "VehicleModels",
            column: "VehicleReferenceDataId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "VehicleModels");
    }
}