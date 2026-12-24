using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261224164912_AddClientCountryCode : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CountryCode",
            table: "Clients",
            type: "varchar(2)",
            unicode: false,
            maxLength: 2,
            nullable: false,
            defaultValue: "MX");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "CountryCode",
            table: "Clients");
    }
}