using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261214142226_AddServers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Servers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false, collation: "NOCASE"),
                ContainerName = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                AdoptedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Servers", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Servers_ContainerName",
            table: "Servers",
            column: "ContainerName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Servers_Name",
            table: "Servers",
            column: "Name",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Servers");
    }
}
