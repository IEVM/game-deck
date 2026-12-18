using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218170241_AddCombinations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Combinations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false, collation: "NOCASE")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Combinations", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CombinationServers",
            columns: table => new
            {
                CombinationId = table.Column<Guid>(type: "TEXT", nullable: false),
                ServerId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CombinationServers", x => new { x.CombinationId, x.ServerId });
                table.ForeignKey(
                    name: "FK_CombinationServers_Combinations_CombinationId",
                    column: x => x.CombinationId,
                    principalTable: "Combinations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_CombinationServers_Servers_ServerId",
                    column: x => x.ServerId,
                    principalTable: "Servers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Combinations_Name",
            table: "Combinations",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CombinationServers_ServerId",
            table: "CombinationServers",
            column: "ServerId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CombinationServers");

        migrationBuilder.DropTable(
            name: "Combinations");
    }
}
