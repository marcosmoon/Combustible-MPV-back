using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddAmountCapModesAndAuthorization : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Authorization",
            table: "FuelLoads",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Authorized");

        migrationBuilder.AddColumn<string>(
            name: "AmountCapMode",
            table: "ClientSettings",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Blocking");

        migrationBuilder.AddColumn<decimal>(
            name: "CapMarginPercent",
            table: "ClientSettings",
            type: "decimal(5,2)",
            precision: 5,
            scale: 2,
            nullable: false,
            defaultValue: 15m);

        migrationBuilder.AddColumn<decimal>(
            name: "DefaultDistanceKm",
            table: "ClientSettings",
            type: "decimal(7,2)",
            precision: 7,
            scale: 2,
            nullable: false,
            defaultValue: 120m);

        migrationBuilder.AddColumn<string>(
            name: "GpsMode",
            table: "ClientSettings",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Informative");

        migrationBuilder.AddColumn<string>(
            name: "IdentityMode",
            table: "ClientSettings",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Blocking");

        migrationBuilder.AddColumn<string>(
            name: "OdometerPhotoMode",
            table: "ClientSettings",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Informative");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_CapMarginPercent",
            table: "ClientSettings",
            sql: "[CapMarginPercent] >= 0 AND [CapMarginPercent] <= 100");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_DefaultDistanceKm",
            table: "ClientSettings",
            sql: "[DefaultDistanceKm] > 0");

        // Loads captured before these controls existed get four NotEvaluated rows so every load keeps the invariant.
        migrationBuilder.Sql(@"
            INSERT INTO [LoadChecks] ([Id], [CompanyId], [FuelLoadId], [Control], [Result], [Severity], [Reason], [CreatedAt])
            SELECT NEWID(), l.[CompanyId], l.[Id], c.[Control], 'NotEvaluated', NULL, N'Carga anterior a este control.', SYSDATETIMEOFFSET()
            FROM [FuelLoads] l
            CROSS JOIN (VALUES ('Identity'), ('Gps'), ('OdometerPhoto'), ('AmountCap')) AS c([Control]);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            DELETE FROM [LoadChecks]
            WHERE [Control] IN ('Identity', 'Gps', 'OdometerPhoto', 'AmountCap');");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_CapMarginPercent",
            table: "ClientSettings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_DefaultDistanceKm",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "Authorization",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "AmountCapMode",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "CapMarginPercent",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "DefaultDistanceKm",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "GpsMode",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "IdentityMode",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "OdometerPhotoMode",
            table: "ClientSettings");
    }
}