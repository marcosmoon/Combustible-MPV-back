using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddReferencePrices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReferencePrices",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FuelTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CutoffDate = table.Column<DateOnly>(type: "date", nullable: false),
                Price = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false),
                StationCount = table.Column<int>(type: "int", nullable: false),
                Origin = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReferencePrices", x => x.Id);
                table.CheckConstraint("CK_ReferencePrices_Price", "[Price] > 0");
                table.ForeignKey(
                    name: "FK_ReferencePrices_FuelTypes_FuelTypeId",
                    column: x => x.FuelTypeId,
                    principalTable: "FuelTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReferencePrices_States_StateId",
                    column: x => x.StateId,
                    principalTable: "States",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ReferencePrices_FuelTypeId",
            table: "ReferencePrices",
            column: "FuelTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_ReferencePrices_StateId_FuelTypeId_CutoffDate",
            table: "ReferencePrices",
            columns: new[] { "StateId", "FuelTypeId", "CutoffDate" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReferencePrices");
    }
}