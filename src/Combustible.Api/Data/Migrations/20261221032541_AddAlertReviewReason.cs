using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261221032541_AddAlertReviewReason : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks");

        migrationBuilder.AddColumn<string>(
            name: "ReviewReason",
            table: "LoadChecks",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: true);

        // Reviews made before the reason existed count as justified (spec 07).
        migrationBuilder.Sql("UPDATE [LoadChecks] SET [ReviewReason] = 'Justified' WHERE [ReviewStatus] = 'Reviewed'");

        migrationBuilder.AddCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks",
            sql: "([ReviewStatus] = 'Open' AND [ReviewReason] IS NULL AND [ReviewNote] IS NULL AND [ReviewedAt] IS NULL AND [ReviewedBy] IS NULL) OR ([ReviewStatus] = 'Reviewed' AND [Result] = 'Alert' AND [ReviewReason] IS NOT NULL AND [ReviewNote] IS NOT NULL AND LEN([ReviewNote]) > 0 AND [ReviewedAt] IS NOT NULL AND [ReviewedBy] IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks");

        migrationBuilder.DropColumn(
            name: "ReviewReason",
            table: "LoadChecks");

        migrationBuilder.AddCheckConstraint(
            name: "CK_LoadChecks_Review",
            table: "LoadChecks",
            sql: "([ReviewStatus] = 'Open' AND [ReviewNote] IS NULL AND [ReviewedAt] IS NULL AND [ReviewedBy] IS NULL) OR ([ReviewStatus] = 'Reviewed' AND [Result] = 'Alert' AND [ReviewNote] IS NOT NULL AND LEN([ReviewNote]) > 0 AND [ReviewedAt] IS NOT NULL AND [ReviewedBy] IS NOT NULL)");
    }
}