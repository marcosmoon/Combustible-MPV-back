using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddActiveRunUniqueIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_DataSyncHistory_ActiveRun",
            table: "DataSyncHistory",
            column: "ExternalDataSourceId",
            unique: true,
            filter: "[Status] IN ('Requested', 'Running')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_DataSyncHistory_ActiveRun",
            table: "DataSyncHistory");
    }
}