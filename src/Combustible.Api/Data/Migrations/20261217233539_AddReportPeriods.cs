using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddReportPeriods : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReportPeriods",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Scope = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Days = table.Column<int>(type: "int", nullable: false),
                IsDefault = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReportPeriods", x => x.Id);
                table.CheckConstraint("CK_ReportPeriods_Days", "[Days] >= 1 AND [Days] <= 365");
                table.ForeignKey(
                    name: "FK_ReportPeriods_Clients_CompanyId",
                    column: x => x.CompanyId,
                    principalTable: "Clients",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ReportPeriods_CompanyId_Scope_Days",
            table: "ReportPeriods",
            columns: new[] { "CompanyId", "Scope", "Days" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ReportPeriods_CompanyId_Scope_Default",
            table: "ReportPeriods",
            columns: new[] { "CompanyId", "Scope" },
            unique: true,
            filter: "[IsDefault] = 1");

        // Every existing client starts with the default periods of each report.
        migrationBuilder.Sql(
            """
            INSERT INTO [ReportPeriods] ([Id], [CompanyId], [Scope], [Days], [IsDefault], [CreatedAt])
            SELECT NEWID(), c.[Id], d.[Scope], d.[Days], d.[IsDefault], SYSDATETIMEOFFSET()
            FROM [Clients] c
            CROSS JOIN (VALUES
                (N'Dashboard', 7, CAST(0 AS bit)), (N'Dashboard', 30, CAST(1 AS bit)), (N'Dashboard', 90, CAST(0 AS bit)),
                (N'Performance', 30, CAST(0 AS bit)), (N'Performance', 90, CAST(1 AS bit)), (N'Performance', 180, CAST(0 AS bit))
            ) AS d([Scope], [Days], [IsDefault]);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReportPeriods");
    }
}