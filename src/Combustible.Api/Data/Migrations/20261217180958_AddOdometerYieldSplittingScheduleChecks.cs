using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddOdometerYieldSplittingScheduleChecks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte>(
            name: "RestrictedHoursEnd",
            table: "ClientSettings",
            type: "tinyint",
            nullable: false,
            defaultValue: (byte)6);

        migrationBuilder.AddColumn<byte>(
            name: "RestrictedHoursStart",
            table: "ClientSettings",
            type: "tinyint",
            nullable: false,
            defaultValue: (byte)22);

        migrationBuilder.AddColumn<decimal>(
            name: "SplittingWindowHours",
            table: "ClientSettings",
            type: "decimal(4,1)",
            precision: 4,
            scale: 1,
            nullable: false,
            defaultValue: 2.0m);

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_RestrictedHoursEnd",
            table: "ClientSettings",
            sql: "[RestrictedHoursEnd] >= 0 AND [RestrictedHoursEnd] <= 23");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_RestrictedHoursStart",
            table: "ClientSettings",
            sql: "[RestrictedHoursStart] >= 0 AND [RestrictedHoursStart] <= 23");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_SplittingWindowHours",
            table: "ClientSettings",
            sql: "[SplittingWindowHours] > 0 AND [SplittingWindowHours] <= 168");

        // Loads captured before these controls existed get four NotEvaluated rows so every load keeps the invariant.
        migrationBuilder.Sql(@"
            INSERT INTO [LoadChecks] ([Id], [CompanyId], [FuelLoadId], [Control], [Result], [Severity], [Reason], [CreatedAt])
            SELECT NEWID(), l.[CompanyId], l.[Id], c.[Control], 'NotEvaluated', NULL, N'Carga anterior a este control.', SYSDATETIMEOFFSET()
            FROM [FuelLoads] l
            CROSS JOIN (VALUES ('OdometerConsistency'), ('ActualYield'), ('Splitting'), ('Schedule')) AS c([Control]);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            DELETE FROM [LoadChecks]
            WHERE [Control] IN ('OdometerConsistency', 'ActualYield', 'Splitting', 'Schedule');");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_RestrictedHoursEnd",
            table: "ClientSettings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_RestrictedHoursStart",
            table: "ClientSettings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_SplittingWindowHours",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "RestrictedHoursEnd",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "RestrictedHoursStart",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "SplittingWindowHours",
            table: "ClientSettings");
    }
}