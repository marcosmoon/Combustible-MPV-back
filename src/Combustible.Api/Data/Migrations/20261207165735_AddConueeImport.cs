using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddConueeImport : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ExternalDataSources",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ExternalDataSources", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "DataSyncHistory",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ExternalDataSourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                TotalRows = table.Column<int>(type: "int", nullable: false),
                ImportedCount = table.Column<int>(type: "int", nullable: false),
                NotApplicableCount = table.Column<int>(type: "int", nullable: false),
                DiscardedCount = table.Column<int>(type: "int", nullable: false),
                ErrorMessage = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DataSyncHistory", x => x.Id);
                table.ForeignKey(
                    name: "FK_DataSyncHistory_ExternalDataSources_ExternalDataSourceId",
                    column: x => x.ExternalDataSourceId,
                    principalTable: "ExternalDataSources",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DataSyncErrors",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                DataSyncRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                RowNumber = table.Column<int>(type: "int", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                RawLine = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DataSyncErrors", x => x.Id);
                table.ForeignKey(
                    name: "FK_DataSyncErrors_DataSyncHistory_DataSyncRunId",
                    column: x => x.DataSyncRunId,
                    principalTable: "DataSyncHistory",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "VehicleCatalogVersions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Year = table.Column<int>(type: "int", nullable: false),
                Sha256 = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                SourceUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ImportedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                DataSyncRunId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                TotalRows = table.Column<int>(type: "int", nullable: false),
                ImportedCount = table.Column<int>(type: "int", nullable: false),
                NotApplicableCount = table.Column<int>(type: "int", nullable: false),
                DiscardedCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VehicleCatalogVersions", x => x.Id);
                table.ForeignKey(
                    name: "FK_VehicleCatalogVersions_DataSyncHistory_DataSyncRunId",
                    column: x => x.DataSyncRunId,
                    principalTable: "DataSyncHistory",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "VehicleReferenceData",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                VehicleCatalogVersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Year = table.Column<int>(type: "int", nullable: false),
                Brand = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Model = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                FuelTypeText = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                CombinedKmPerLiter = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: true),
                IsApplicable = table.Column<bool>(type: "bit", nullable: false),
                NotApplicableReason = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VehicleReferenceData", x => x.Id);
                table.ForeignKey(
                    name: "FK_VehicleReferenceData_VehicleCatalogVersions_VehicleCatalogVersionId",
                    column: x => x.VehicleCatalogVersionId,
                    principalTable: "VehicleCatalogVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "ExternalDataSources",
            columns: new[] { "Id", "Code", "Name" },
            values: new object[] { new Guid("c0a0e000-0000-0000-0000-000000000001"), "conuee", "CONUEE – Catálogo de rendimientos" });

        migrationBuilder.CreateIndex(
            name: "IX_DataSyncErrors_DataSyncRunId",
            table: "DataSyncErrors",
            column: "DataSyncRunId");

        migrationBuilder.CreateIndex(
            name: "IX_DataSyncHistory_ExternalDataSourceId_RequestedAt",
            table: "DataSyncHistory",
            columns: new[] { "ExternalDataSourceId", "RequestedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_ExternalDataSources_Code",
            table: "ExternalDataSources",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_VehicleCatalogVersions_DataSyncRunId",
            table: "VehicleCatalogVersions",
            column: "DataSyncRunId");

        migrationBuilder.CreateIndex(
            name: "IX_VehicleCatalogVersions_Year_Sha256",
            table: "VehicleCatalogVersions",
            columns: new[] { "Year", "Sha256" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_VehicleReferenceData_VehicleCatalogVersionId",
            table: "VehicleReferenceData",
            column: "VehicleCatalogVersionId");

        migrationBuilder.CreateIndex(
            name: "IX_VehicleReferenceData_Year_Brand_Model",
            table: "VehicleReferenceData",
            columns: new[] { "Year", "Brand", "Model" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DataSyncErrors");

        migrationBuilder.DropTable(
            name: "VehicleReferenceData");

        migrationBuilder.DropTable(
            name: "VehicleCatalogVersions");

        migrationBuilder.DropTable(
            name: "DataSyncHistory");

        migrationBuilder.DropTable(
            name: "ExternalDataSources");
    }
}