using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20261223061923_AddFuelLoadRelease : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ReleaseReason",
            table: "FuelLoads",
            type: "nvarchar(140)",
            maxLength: 140,
            nullable: true);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReleasedAt",
            table: "FuelLoads",
            type: "datetimeoffset",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ReleasedBy",
            table: "FuelLoads",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ReleaseReason",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "ReleasedAt",
            table: "FuelLoads");

        migrationBuilder.DropColumn(
            name: "ReleasedBy",
            table: "FuelLoads");
    }
}