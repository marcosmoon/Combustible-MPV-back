using Combustible.Api.Data.Scripts;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddStoredProcedures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var batch in SqlScripts.Batches("20261209001332_AddStoredProcedures.sql"))
        {
            migrationBuilder.Sql(batch);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP PROCEDURE IF EXISTS dbo.usp_RecalculateReferencePrices;");
        migrationBuilder.Sql("DROP PROCEDURE IF EXISTS dbo.usp_LocateCneStations;");
        migrationBuilder.Sql("DROP PROCEDURE IF EXISTS dbo.usp_ApplyCnePrices;");
        migrationBuilder.Sql("DROP PROCEDURE IF EXISTS dbo.usp_ApplyCneStations;");
        // Created by an earlier revision of this migration; they must go before the table types.
        migrationBuilder.Sql("DROP PROCEDURE IF EXISTS dbo.usp_GetCneOrphanPrices;");
        migrationBuilder.Sql("DROP PROCEDURE IF EXISTS dbo.usp_TryAcquireSourceLock;");
        migrationBuilder.Sql("DROP TYPE IF EXISTS dbo.CnePriceImport;");
        migrationBuilder.Sql("DROP TYPE IF EXISTS dbo.CneStationImport;");
    }
}