using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddStationGeolocation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<decimal>(
            name: "Longitude",
            table: "FuelStations",
            type: "decimal(9,6)",
            precision: 9,
            scale: 6,
            nullable: true,
            oldClrType: typeof(decimal),
            oldType: "decimal(9,6)",
            oldPrecision: 9,
            oldScale: 6);

        migrationBuilder.AlterColumn<decimal>(
            name: "Latitude",
            table: "FuelStations",
            type: "decimal(9,6)",
            precision: 9,
            scale: 6,
            nullable: true,
            oldClrType: typeof(decimal),
            oldType: "decimal(9,6)",
            oldPrecision: 9,
            oldScale: 6);

        migrationBuilder.AddColumn<Guid>(
            name: "MunicipalityId",
            table: "FuelStations",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "GeoMunicipalities",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CveMun = table.Column<string>(type: "nchar(3)", fixedLength: true, maxLength: 3, nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GeoMunicipalities", x => x.Id);
                table.ForeignKey(
                    name: "FK_GeoMunicipalities_States_StateId",
                    column: x => x.StateId,
                    principalTable: "States",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.InsertData(
            table: "ExternalDataSources",
            columns: new[] { "Id", "Code", "DailyAt", "Name", "RetryCount", "RetryIntervalMinutes" },
            values: new object[] { new Guid("c0a0e000-0000-0000-0000-000000000003"), "inegi-mgn", null, "INEGI – Marco Geoestadístico", 0, 0 });

        migrationBuilder.Sql("ALTER TABLE [GeoMunicipalities] ADD [Polygon] geography NOT NULL;");
        migrationBuilder.Sql("CREATE SPATIAL INDEX [IX_GeoMunicipalities_Polygon] ON [GeoMunicipalities] ([Polygon]) USING GEOGRAPHY_AUTO_GRID;");

        // The station point is derived from its coordinates, and is null without them; EF Core only handles Latitude and Longitude.
        migrationBuilder.Sql("ALTER TABLE [FuelStations] ADD [Point] AS (CASE WHEN [Latitude] IS NOT NULL AND [Longitude] IS NOT NULL THEN geography::Point([Latitude], [Longitude], 4326) END) PERSISTED;");
        migrationBuilder.Sql("CREATE SPATIAL INDEX [IX_FuelStations_Point] ON [FuelStations] ([Point]) USING GEOGRAPHY_AUTO_GRID;");

        migrationBuilder.CreateIndex(
            name: "IX_FuelStations_MunicipalityId",
            table: "FuelStations",
            column: "MunicipalityId");

        migrationBuilder.CreateIndex(
            name: "IX_GeoMunicipalities_StateId_CveMun",
            table: "GeoMunicipalities",
            columns: new[] { "StateId", "CveMun" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_FuelStations_GeoMunicipalities_MunicipalityId",
            table: "FuelStations",
            column: "MunicipalityId",
            principalTable: "GeoMunicipalities",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX [IX_FuelStations_Point] ON [FuelStations];");
        migrationBuilder.Sql("ALTER TABLE [FuelStations] DROP COLUMN [Point];");
        migrationBuilder.Sql("DROP INDEX [IX_GeoMunicipalities_Polygon] ON [GeoMunicipalities];");

        migrationBuilder.DropForeignKey(
            name: "FK_FuelStations_GeoMunicipalities_MunicipalityId",
            table: "FuelStations");

        migrationBuilder.DropTable(
            name: "GeoMunicipalities");

        migrationBuilder.DropIndex(
            name: "IX_FuelStations_MunicipalityId",
            table: "FuelStations");

        migrationBuilder.DeleteData(
            table: "ExternalDataSources",
            keyColumn: "Id",
            keyValue: new Guid("c0a0e000-0000-0000-0000-000000000003"));

        migrationBuilder.DropColumn(
            name: "MunicipalityId",
            table: "FuelStations");

        migrationBuilder.AlterColumn<decimal>(
            name: "Longitude",
            table: "FuelStations",
            type: "decimal(9,6)",
            precision: 9,
            scale: 6,
            nullable: false,
            defaultValue: 0m,
            oldClrType: typeof(decimal),
            oldType: "decimal(9,6)",
            oldPrecision: 9,
            oldScale: 6,
            oldNullable: true);

        migrationBuilder.AlterColumn<decimal>(
            name: "Latitude",
            table: "FuelStations",
            type: "decimal(9,6)",
            precision: 9,
            scale: 6,
            nullable: false,
            defaultValue: 0m,
            oldClrType: typeof(decimal),
            oldType: "decimal(9,6)",
            oldPrecision: 9,
            oldScale: 6,
            oldNullable: true);
    }
}