using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddFullLoadCapture : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "CardNumber",
            table: "FuelLoads",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(50)",
            oldMaxLength: 50);

        migrationBuilder.AddColumn<bool>(
            name: "FaceMatch",
            table: "FuelLoads",
            type: "bit",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<bool>(
            name: "GpsOnStation",
            table: "FuelLoads",
            type: "bit",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<TimeOnly>(
            name: "LoadTime",
            table: "FuelLoads",
            type: "time",
            nullable: false,
            defaultValue: new TimeOnly(12, 0, 0));

        migrationBuilder.AddColumn<int>(
            name: "Odometer",
            table: "FuelLoads",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "OdometerPhoto",
            table: "FuelLoads",
            type: "bit",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<decimal>(
            name: "RouteKm",
            table: "FuelLoads",
            type: "decimal(7,2)",
            precision: 7,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "TicketAmount",
            table: "FuelLoads",
            type: "decimal(10,2)",
            precision: 10,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TicketUuid",
            table: "FuelLoads",
            type: "nvarchar(36)",
            maxLength: 36,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_FuelLoads_Odometer",
            table: "FuelLoads",
            sql: "[Odometer] > 0");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FuelLoads_RouteKm",
            table: "FuelLoads",
            sql: "[RouteKm] > 0");

        migrationBuilder.AddCheckConstraint(
            name: "CK_FuelLoads_TicketAmount",
            table: "FuelLoads",
            sql: "[TicketAmount] > 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Loads captured by vehicle have no card; give them a placeholder so the column can be required again.
        migrationBuilder.Sql("UPDATE [FuelLoads] SET [CardNumber] = 'SIN-TARJETA' WHERE [CardNumber] IS NULL");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FuelLoads_Odometer",
            table: "FuelLoads");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FuelLoads_RouteKm",
            table: "FuelLoads");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FuelLoads_TicketAmount",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "FaceMatch",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "GpsOnStation",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "LoadTime",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "Odometer",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "OdometerPhoto",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "RouteKm",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "TicketAmount",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "TicketUuid",
            table: "FuelLoads");

        migrationBuilder.AlterColumn<string>(
            name: "CardNumber",
            table: "FuelLoads",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: false,
            defaultValue: "SIN-TARJETA",
            oldClrType: typeof(string),
            oldType: "nvarchar(50)",
            oldMaxLength: 50,
            oldNullable: true);
    }
}