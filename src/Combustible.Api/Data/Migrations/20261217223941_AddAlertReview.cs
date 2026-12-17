using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddAlertReview : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ReviewNote",
            table: "LoadChecks",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ReviewStatus",
            table: "LoadChecks",
            type: "nvarchar(10)",
            maxLength: 10,
            nullable: false,
            defaultValue: "Open");

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReviewedAt",
            table: "LoadChecks",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ReviewedBy",
            table: "LoadChecks",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_LoadChecks_CompanyId_ReviewStatus_Severity",
            table: "LoadChecks",
            columns: new[] { "CompanyId", "ReviewStatus", "Severity" },
            filter: "[Result] = 'Alert'");

        migrationBuilder.AddCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks",
            sql: "([ReviewStatus] = 'Open' AND [ReviewNote] IS NULL AND [ReviewedAt] IS NULL AND [ReviewedBy] IS NULL) OR ([ReviewStatus] = 'Reviewed' AND [Result] = 'Alert' AND [ReviewNote] IS NOT NULL AND LEN([ReviewNote]) > 0 AND [ReviewedAt] IS NOT NULL AND [ReviewedBy] IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_LoadChecks_CompanyId_ReviewStatus_Severity",
            table: "LoadChecks");

        migrationBuilder.DropCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks");

        migrationBuilder.DropColumn(
            name: "ReviewNote",
            table: "LoadChecks");

        migrationBuilder.DropColumn(
            name: "ReviewStatus",
            table: "LoadChecks");

        migrationBuilder.DropColumn(
            name: "ReviewedAt",
            table: "LoadChecks");

        migrationBuilder.DropColumn(
            name: "ReviewedBy",
            table: "LoadChecks");
    }
}