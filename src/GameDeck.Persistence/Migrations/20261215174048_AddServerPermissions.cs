using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261215174048_AddServerPermissions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ServerPermissions",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                ServerId = table.Column<Guid>(type: "TEXT", nullable: false),
                Permissions = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ServerPermissions", x => new { x.UserId, x.ServerId });
                table.ForeignKey(
                    name: "FK_ServerPermissions_Servers_ServerId",
                    column: x => x.ServerId,
                    principalTable: "Servers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ServerPermissions_ServerId",
            table: "ServerPermissions",
            column: "ServerId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ServerPermissions");
    }
}
