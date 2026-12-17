using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddFuelLoadLiters : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "Liters",
            table: "FuelLoads",
            type: "decimal(9,2)",
            precision: 9,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        // Backfill existing loads from their stored amount and price; never below 0.01 so the check holds.
        migrationBuilder.Sql(
            """
            UPDATE [FuelLoads]
            SET [Liters] = CASE
                WHEN ROUND(CAST([Amount] AS decimal(18, 6)) / CAST([PricePerLiter] AS decimal(18, 6)), 2) < 0.01 THEN 0.01
                ELSE ROUND(CAST([Amount] AS decimal(18, 6)) / CAST([PricePerLiter] AS decimal(18, 6)), 2)
            END
            """);

        migrationBuilder.AddCheckConstraint(
            name: "CK_FuelLoads_Liters",
            table: "FuelLoads",
            sql: "[Liters] > 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_FuelLoads_Liters",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "Liters",
            table: "FuelLoads");
    }
}