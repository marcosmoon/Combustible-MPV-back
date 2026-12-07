using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddStates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "States",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CveEnt = table.Column<string>(type: "nchar(2)", fixedLength: true, maxLength: 2, nullable: false),
                Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_States", x => x.Id);
            });

        migrationBuilder.InsertData(
            table: "States",
            columns: new[] { "Id", "CveEnt", "Name" },
            values: new object[,]
            {
                { new Guid("5a7e0000-0000-0000-0000-000000000001"), "01", "Aguascalientes" },
                { new Guid("5a7e0000-0000-0000-0000-000000000002"), "02", "Baja California" },
                { new Guid("5a7e0000-0000-0000-0000-000000000003"), "03", "Baja California Sur" },
                { new Guid("5a7e0000-0000-0000-0000-000000000004"), "04", "Campeche" },
                { new Guid("5a7e0000-0000-0000-0000-000000000005"), "05", "Coahuila de Zaragoza" },
                { new Guid("5a7e0000-0000-0000-0000-000000000006"), "06", "Colima" },
                { new Guid("5a7e0000-0000-0000-0000-000000000007"), "07", "Chiapas" },
                { new Guid("5a7e0000-0000-0000-0000-000000000008"), "08", "Chihuahua" },
                { new Guid("5a7e0000-0000-0000-0000-000000000009"), "09", "Ciudad de México" },
                { new Guid("5a7e0000-0000-0000-0000-000000000010"), "10", "Durango" },
                { new Guid("5a7e0000-0000-0000-0000-000000000011"), "11", "Guanajuato" },
                { new Guid("5a7e0000-0000-0000-0000-000000000012"), "12", "Guerrero" },
                { new Guid("5a7e0000-0000-0000-0000-000000000013"), "13", "Hidalgo" },
                { new Guid("5a7e0000-0000-0000-0000-000000000014"), "14", "Jalisco" },
                { new Guid("5a7e0000-0000-0000-0000-000000000015"), "15", "México" },
                { new Guid("5a7e0000-0000-0000-0000-000000000016"), "16", "Michoacán de Ocampo" },
                { new Guid("5a7e0000-0000-0000-0000-000000000017"), "17", "Morelos" },
                { new Guid("5a7e0000-0000-0000-0000-000000000018"), "18", "Nayarit" },
                { new Guid("5a7e0000-0000-0000-0000-000000000019"), "19", "Nuevo León" },
                { new Guid("5a7e0000-0000-0000-0000-000000000020"), "20", "Oaxaca" },
                { new Guid("5a7e0000-0000-0000-0000-000000000021"), "21", "Puebla" },
                { new Guid("5a7e0000-0000-0000-0000-000000000022"), "22", "Querétaro" },
                { new Guid("5a7e0000-0000-0000-0000-000000000023"), "23", "Quintana Roo" },
                { new Guid("5a7e0000-0000-0000-0000-000000000024"), "24", "San Luis Potosí" },
                { new Guid("5a7e0000-0000-0000-0000-000000000025"), "25", "Sinaloa" },
                { new Guid("5a7e0000-0000-0000-0000-000000000026"), "26", "Sonora" },
                { new Guid("5a7e0000-0000-0000-0000-000000000027"), "27", "Tabasco" },
                { new Guid("5a7e0000-0000-0000-0000-000000000028"), "28", "Tamaulipas" },
                { new Guid("5a7e0000-0000-0000-0000-000000000029"), "29", "Tlaxcala" },
                { new Guid("5a7e0000-0000-0000-0000-000000000030"), "30", "Veracruz de Ignacio de la Llave" },
                { new Guid("5a7e0000-0000-0000-0000-000000000031"), "31", "Yucatán" },
                { new Guid("5a7e0000-0000-0000-0000-000000000032"), "32", "Zacatecas" }
            });

        migrationBuilder.CreateIndex(
            name: "IX_States_CveEnt",
            table: "States",
            column: "CveEnt",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "States");
    }
}