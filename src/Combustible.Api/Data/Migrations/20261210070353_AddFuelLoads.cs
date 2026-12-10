using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddFuelLoads : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FuelLoads",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CardNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                FuelStationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                LoadDate = table.Column<DateOnly>(type: "date", nullable: false),
                Amount = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                PricePerLiter = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FuelLoads", x => x.Id);
                table.CheckConstraint("CK_FuelLoads_Amount", "[Amount] > 0");
                table.CheckConstraint("CK_FuelLoads_CardNumber", "LEN([CardNumber]) > 0");
                table.CheckConstraint("CK_FuelLoads_PricePerLiter", "[PricePerLiter] > 0");
                table.ForeignKey(
                    name: "FK_FuelLoads_Clients_CompanyId",
                    column: x => x.CompanyId,
                    principalTable: "Clients",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_FuelLoads_FuelStations_FuelStationId",
                    column: x => x.FuelStationId,
                    principalTable: "FuelStations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FuelLoads_CompanyId_LoadDate",
            table: "FuelLoads",
            columns: new[] { "CompanyId", "LoadDate" });

        migrationBuilder.CreateIndex(
            name: "IX_FuelLoads_FuelStationId",
            table: "FuelLoads",
            column: "FuelStationId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FuelLoads");
    }
}