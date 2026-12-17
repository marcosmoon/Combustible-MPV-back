using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddLoadChecks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LoadChecks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                FuelLoadId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Control = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                Result = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Severity = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoadChecks", x => x.Id);
                table.CheckConstraint("CK_LoadChecks_Reason", "([Result] = 'NotEvaluated' AND [Reason] IS NOT NULL AND LEN([Reason]) > 0) OR ([Result] <> 'NotEvaluated' AND [Reason] IS NULL)");
                table.CheckConstraint("CK_LoadChecks_Severity", "([Result] = 'Alert' AND [Severity] IS NOT NULL) OR ([Result] <> 'Alert' AND [Severity] IS NULL)");
                table.ForeignKey(
                    name: "FK_LoadChecks_Clients_CompanyId",
                    column: x => x.CompanyId,
                    principalTable: "Clients",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_LoadChecks_FuelLoads_FuelLoadId",
                    column: x => x.FuelLoadId,
                    principalTable: "FuelLoads",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LoadChecks_CompanyId",
            table: "LoadChecks",
            column: "CompanyId");

        migrationBuilder.CreateIndex(
            name: "IX_LoadChecks_FuelLoadId_Control",
            table: "LoadChecks",
            columns: new[] { "FuelLoadId", "Control" },
            unique: true);

        // Loads captured before the controls existed get three NotEvaluated rows so every load keeps the invariant.
        migrationBuilder.Sql(@"
            INSERT INTO [LoadChecks] ([Id], [CompanyId], [FuelLoadId], [Control], [Result], [Severity], [Reason], [CreatedAt])
            SELECT NEWID(), l.[CompanyId], l.[Id], c.[Control], 'NotEvaluated', NULL, N'Carga anterior a los controles.', SYSDATETIMEOFFSET()
            FROM [FuelLoads] l
            CROSS JOIN (VALUES ('TankCapacity'), ('FuelPrice'), ('ExpectedConsumption')) AS c([Control]);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LoadChecks");
    }
}