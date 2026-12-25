using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261225063913_MakeAlertReviewNoteOptional : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks");

        migrationBuilder.AddCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks",
            sql: "([ReviewStatus] = 'Open' AND [ReviewReason] IS NULL AND [ReviewNote] IS NULL AND [ReviewedAt] IS NULL AND [ReviewedBy] IS NULL) OR ([ReviewStatus] = 'Reviewed' AND [Result] = 'Alert' AND [ReviewReason] IS NOT NULL AND ([ReviewNote] IS NULL OR LEN([ReviewNote]) > 0) AND [ReviewedAt] IS NOT NULL AND [ReviewedBy] IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks");

        migrationBuilder.AddCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks",
            sql: "([ReviewStatus] = 'Open' AND [ReviewReason] IS NULL AND [ReviewNote] IS NULL AND [ReviewedAt] IS NULL AND [ReviewedBy] IS NULL) OR ([ReviewStatus] = 'Reviewed' AND [Result] = 'Alert' AND [ReviewReason] IS NOT NULL AND [ReviewNote] IS NOT NULL AND LEN([ReviewNote]) > 0 AND [ReviewedAt] IS NOT NULL AND [ReviewedBy] IS NOT NULL)");
    }
}