using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Combustible.Api.Data.Migrations;

/// <inheritdoc />
public partial class AddLocations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Locations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                CompanyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                State = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Municipality = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Address = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Locations", x => x.Id);
                table.CheckConstraint("CK_Locations_Name", "LEN([Name]) > 0");
                table.ForeignKey(
                    name: "FK_Locations_Clients_CompanyId",
                    column: x => x.CompanyId,
                    principalTable: "Clients",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Locations_CompanyId_Name",
            table: "Locations",
            columns: new[] { "CompanyId", "Name" },
            unique: true);

        migrationBuilder.AddColumn<Guid>(
            name: "OriginId",
            table: "Routes",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "DestinationId",
            table: "Routes",
            type: "uniqueidentifier",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "EstimatedMinutes",
            table: "Routes",
            type: "int",
            nullable: true);

        // One location per distinct (company, trimmed text); the database collation is case-insensitive,
        // so GROUP BY merges texts that differ only in case.
        migrationBuilder.Sql("""
            INSERT INTO [Locations] ([Id], [CompanyId], [Name], [IsActive], [CreatedAt], [CreatedBy])
            SELECT NEWID(), [CompanyId], MIN([Place]), 1, SYSDATETIMEOFFSET(), N'migration'
            FROM (
                SELECT [CompanyId], LTRIM(RTRIM([Origin])) AS [Place] FROM [Routes]
                UNION ALL
                SELECT [CompanyId], LTRIM(RTRIM([Destination])) FROM [Routes]
            ) AS [Places]
            WHERE LEN([Place]) > 0
            GROUP BY [CompanyId], [Place];
            """);

        migrationBuilder.Sql("""
            UPDATE r
            SET r.[OriginId] = o.[Id], r.[DestinationId] = d.[Id]
            FROM [Routes] AS r
            INNER JOIN [Locations] AS o ON o.[CompanyId] = r.[CompanyId] AND o.[Name] = LTRIM(RTRIM(r.[Origin]))
            INNER JOIN [Locations] AS d ON d.[CompanyId] = r.[CompanyId] AND d.[Name] = LTRIM(RTRIM(r.[Destination]));
            """);

        migrationBuilder.AlterColumn<Guid>(
            name: "OriginId",
            table: "Routes",
            type: "uniqueidentifier",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uniqueidentifier",
            oldNullable: true);

        migrationBuilder.AlterColumn<Guid>(
            name: "DestinationId",
            table: "Routes",
            type: "uniqueidentifier",
            nullable: false,
            oldClrType: typeof(Guid),
            oldType: "uniqueidentifier",
            oldNullable: true);

        migrationBuilder.DropColumn(
            name: "Origin",
            table: "Routes");

        migrationBuilder.DropColumn(
            name: "Destination",
            table: "Routes");

        migrationBuilder.CreateIndex(
            name: "IX_Routes_CompanyId_OriginId_DestinationId",
            table: "Routes",
            columns: new[] { "CompanyId", "OriginId", "DestinationId" });

        migrationBuilder.CreateIndex(
            name: "IX_Routes_DestinationId",
            table: "Routes",
            column: "DestinationId");

        migrationBuilder.CreateIndex(
            name: "IX_Routes_OriginId",
            table: "Routes",
            column: "OriginId");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Routes_EstimatedMinutes",
            table: "Routes",
            sql: "[EstimatedMinutes] IS NULL OR [EstimatedMinutes] BETWEEN 1 AND 14400");

        migrationBuilder.AddForeignKey(
            name: "FK_Routes_Locations_DestinationId",
            table: "Routes",
            column: "DestinationId",
            principalTable: "Locations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Routes_Locations_OriginId",
            table: "Routes",
            column: "OriginId",
            principalTable: "Locations",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Origin",
            table: "Routes",
            type: "nvarchar(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Destination",
            table: "Routes",
            type: "nvarchar(150)",
            maxLength: 150,
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE r
            SET r.[Origin] = o.[Name], r.[Destination] = d.[Name]
            FROM [Routes] AS r
            INNER JOIN [Locations] AS o ON o.[Id] = r.[OriginId]
            INNER JOIN [Locations] AS d ON d.[Id] = r.[DestinationId];
            """);

        migrationBuilder.AlterColumn<string>(
            name: "Origin",
            table: "Routes",
            type: "nvarchar(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(150)",
            oldMaxLength: 150,
            oldNullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "Destination",
            table: "Routes",
            type: "nvarchar(150)",
            maxLength: 150,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(150)",
            oldMaxLength: 150,
            oldNullable: true);

        migrationBuilder.DropForeignKey(
            name: "FK_Routes_Locations_DestinationId",
            table: "Routes");

        migrationBuilder.DropForeignKey(
            name: "FK_Routes_Locations_OriginId",
            table: "Routes");

        migrationBuilder.DropIndex(
            name: "IX_Routes_CompanyId_OriginId_DestinationId",
            table: "Routes");

        migrationBuilder.DropIndex(
            name: "IX_Routes_DestinationId",
            table: "Routes");

        migrationBuilder.DropIndex(
            name: "IX_Routes_OriginId",
            table: "Routes");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Routes_EstimatedMinutes",
            table: "Routes");

        migrationBuilder.DropColumn(
            name: "DestinationId",
            table: "Routes");

        migrationBuilder.DropColumn(
            name: "OriginId",
            table: "Routes");

        migrationBuilder.DropColumn(
            name: "EstimatedMinutes",
            table: "Routes");

        migrationBuilder.DropTable(
            name: "Locations");
    }
}