using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddTicketControls : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "TicketAmountTolerancePercent",
            table: "ClientSettings",
            type: "decimal(5,2)",
            precision: 5,
            scale: 2,
            nullable: false,
            defaultValue: 1m);

        migrationBuilder.AddColumn<int>(
            name: "TicketDeadlineDays",
            table: "ClientSettings",
            type: "int",
            nullable: false,
            defaultValue: 5);

        migrationBuilder.CreateIndex(
            name: "IX_FuelLoads_CompanyId_TicketUuid",
            table: "FuelLoads",
            columns: new[] { "CompanyId", "TicketUuid" },
            filter: "[TicketUuid] IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_TicketAmountTolerancePercent",
            table: "ClientSettings",
            sql: "[TicketAmountTolerancePercent] >= 0 AND [TicketAmountTolerancePercent] <= 100");

        migrationBuilder.AddCheckConstraint(
            name: "CK_ClientSettings_TicketDeadlineDays",
            table: "ClientSettings",
            sql: "[TicketDeadlineDays] >= 1 AND [TicketDeadlineDays] <= 90");

        // Loads captured before these controls existed get three NotEvaluated rows so every load keeps the invariant;
        // attaching a ticket or the deadline sweep rewrites them.
        migrationBuilder.Sql(@"
            INSERT INTO [LoadChecks] ([Id], [CompanyId], [FuelLoadId], [Control], [Result], [Severity], [Reason], [CreatedAt])
            SELECT NEWID(), l.[CompanyId], l.[Id], c.[Control], 'NotEvaluated', NULL, N'Carga anterior a este control.', SYSDATETIMEOFFSET()
            FROM [FuelLoads] l
            CROSS JOIN (VALUES ('TicketDuplicate'), ('TicketAmount'), ('TicketDeadline')) AS c([Control]);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(@"
            DELETE FROM [LoadChecks]
            WHERE [Control] IN ('TicketDuplicate', 'TicketAmount', 'TicketDeadline');");

        migrationBuilder.DropIndex(
            name: "IX_FuelLoads_CompanyId_TicketUuid",
            table: "FuelLoads");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_TicketAmountTolerancePercent",
            table: "ClientSettings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_ClientSettings_TicketDeadlineDays",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "TicketAmountTolerancePercent",
            table: "ClientSettings");

        migrationBuilder.DropColumn(
            name: "TicketDeadlineDays",
            table: "ClientSettings");
    }
}