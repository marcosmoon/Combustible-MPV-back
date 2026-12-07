using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddCneStationsAndPrices : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<TimeOnly>(
            name: "DailyAt",
            table: "ExternalDataSources",
            type: "time",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "RetryCount",
            table: "ExternalDataSources",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "RetryIntervalMinutes",
            table: "ExternalDataSources",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<int>(
            name: "AttemptNumber",
            table: "DataSyncHistory",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<DateOnly>(
            name: "ScheduledFor",
            table: "DataSyncHistory",
            type: "date",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Summary",
            table: "DataSyncHistory",
            type: "nvarchar(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Trigger",
            table: "DataSyncHistory",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: false,
            defaultValue: "Manual");

        migrationBuilder.CreateTable(
            name: "FuelStations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                PlaceId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                CreId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                Name = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                Latitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                Longitude = table.Column<decimal>(type: "decimal(9,6)", precision: 9, scale: 6, nullable: false),
                StateId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                Origin = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                LastDataSyncRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FuelStations", x => x.Id);
                table.ForeignKey(
                    name: "FK_FuelStations_DataSyncHistory_LastDataSyncRunId",
                    column: x => x.LastDataSyncRunId,
                    principalTable: "DataSyncHistory",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FuelStations_States_StateId",
                    column: x => x.StateId,
                    principalTable: "States",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FuelPriceHistory",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FuelStationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FuelTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Price = table.Column<decimal>(type: "decimal(9,3)", precision: 9, scale: 3, nullable: false),
                EffectiveAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                DataSyncRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FuelPriceHistory", x => x.Id);
                table.ForeignKey(
                    name: "FK_FuelPriceHistory_DataSyncHistory_DataSyncRunId",
                    column: x => x.DataSyncRunId,
                    principalTable: "DataSyncHistory",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FuelPriceHistory_FuelStations_FuelStationId",
                    column: x => x.FuelStationId,
                    principalTable: "FuelStations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FuelPriceHistory_FuelTypes_FuelTypeId",
                    column: x => x.FuelTypeId,
                    principalTable: "FuelTypes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.UpdateData(
            table: "ExternalDataSources",
            keyColumn: "Id",
            keyValue: new Guid("c0a0e000-0000-0000-0000-000000000001"),
            columns: new[] { "DailyAt", "RetryCount", "RetryIntervalMinutes" },
            values: new object[] { null, 0, 0 });

        migrationBuilder.InsertData(
            table: "ExternalDataSources",
            columns: new[] { "Id", "Code", "DailyAt", "Name", "RetryCount", "RetryIntervalMinutes" },
            values: new object[] { new Guid("c0a0e000-0000-0000-0000-000000000002"), "cne", new TimeOnly(19, 0, 0), "CNE – Estaciones y precios", 3, 30 });

        migrationBuilder.CreateIndex(
            name: "IX_DataSyncHistory_ExternalDataSourceId_ScheduledFor_AttemptNumber",
            table: "DataSyncHistory",
            columns: new[] { "ExternalDataSourceId", "ScheduledFor", "AttemptNumber" },
            unique: true,
            filter: "[Trigger] = 'Scheduled'");

        migrationBuilder.CreateIndex(
            name: "IX_FuelPriceHistory_DataSyncRunId",
            table: "FuelPriceHistory",
            column: "DataSyncRunId");

        migrationBuilder.CreateIndex(
            name: "IX_FuelPriceHistory_FuelStationId_FuelTypeId_EffectiveAt",
            table: "FuelPriceHistory",
            columns: new[] { "FuelStationId", "FuelTypeId", "EffectiveAt" },
            descending: new[] { false, false, true });

        migrationBuilder.CreateIndex(
            name: "IX_FuelPriceHistory_FuelTypeId",
            table: "FuelPriceHistory",
            column: "FuelTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_FuelStations_LastDataSyncRunId",
            table: "FuelStations",
            column: "LastDataSyncRunId");

        migrationBuilder.CreateIndex(
            name: "IX_FuelStations_Name",
            table: "FuelStations",
            column: "Name");

        migrationBuilder.CreateIndex(
            name: "IX_FuelStations_PlaceId",
            table: "FuelStations",
            column: "PlaceId",
            unique: true,
            filter: "[PlaceId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_FuelStations_StateId",
            table: "FuelStations",
            column: "StateId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FuelPriceHistory");

        migrationBuilder.DropTable(
            name: "FuelStations");

        migrationBuilder.DropIndex(
            name: "IX_DataSyncHistory_ExternalDataSourceId_ScheduledFor_AttemptNumber",
            table: "DataSyncHistory");

        migrationBuilder.DeleteData(
            table: "ExternalDataSources",
            keyColumn: "Id",
            keyValue: new Guid("c0a0e000-0000-0000-0000-000000000002"));

        migrationBuilder.DropColumn(
            name: "DailyAt",
            table: "ExternalDataSources");

        migrationBuilder.DropColumn(
            name: "RetryCount",
            table: "ExternalDataSources");

        migrationBuilder.DropColumn(
            name: "RetryIntervalMinutes",
            table: "ExternalDataSources");

        migrationBuilder.DropColumn(
            name: "AttemptNumber",
            table: "DataSyncHistory");

        migrationBuilder.DropColumn(
            name: "ScheduledFor",
            table: "DataSyncHistory");

        migrationBuilder.DropColumn(
            name: "Summary",
            table: "DataSyncHistory");

        migrationBuilder.DropColumn(
            name: "Trigger",
            table: "DataSyncHistory");
    }
}