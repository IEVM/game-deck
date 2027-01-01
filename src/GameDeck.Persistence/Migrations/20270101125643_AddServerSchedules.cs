using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20270101125643_AddServerSchedules : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ServerSchedules",
            columns: table => new
            {
                ServerId = table.Column<Guid>(type: "TEXT", nullable: false),
                BackupHour = table.Column<int>(type: "INTEGER", nullable: true),
                BackupEvery = table.Column<int>(type: "INTEGER", nullable: false),
                RestartHour = table.Column<int>(type: "INTEGER", nullable: true),
                LastBackup = table.Column<DateTime>(type: "TEXT", nullable: true),
                LastRestart = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ServerSchedules", x => x.ServerId);
                table.CheckConstraint("CK_ServerSchedules_BackupEvery", "BackupEvery IN (24, 12, 6)");
                table.CheckConstraint("CK_ServerSchedules_BackupHour", "BackupHour IS NULL OR BackupHour BETWEEN 0 AND 23");
                table.CheckConstraint("CK_ServerSchedules_RestartHour", "RestartHour IS NULL OR RestartHour BETWEEN 0 AND 23");
                table.ForeignKey(
                    name: "FK_ServerSchedules_Servers_ServerId",
                    column: x => x.ServerId,
                    principalTable: "Servers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ServerSchedules");
    }
}
