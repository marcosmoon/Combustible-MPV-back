using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class InitialFuelTypes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FuelTypes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                CneCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FuelTypes", x => x.Id);
            });

        migrationBuilder.InsertData(
            table: "FuelTypes",
            columns: new[] { "Id", "CneCode", "Name" },
            values: new object[,]
            {
                { new Guid("7c1b6f0e-3a52-4d8e-9f21-1a6c0b5e8d01"), "regular", "Magna" },
                { new Guid("7c1b6f0e-3a52-4d8e-9f21-1a6c0b5e8d02"), "premium", "Premium" },
                { new Guid("7c1b6f0e-3a52-4d8e-9f21-1a6c0b5e8d03"), "diesel", "Diésel" }
            });

        migrationBuilder.CreateIndex(
            name: "IX_FuelTypes_CneCode",
            table: "FuelTypes",
            column: "CneCode",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FuelTypes_Name",
            table: "FuelTypes",
            column: "Name",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FuelTypes");
    }
}