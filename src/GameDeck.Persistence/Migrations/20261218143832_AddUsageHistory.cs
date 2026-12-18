using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218143832_AddUsageHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UsageMinutes",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                Minute = table.Column<long>(type: "INTEGER", nullable: false),
                ServerId = table.Column<Guid>(type: "TEXT", nullable: true),
                MemoryAverage = table.Column<double>(type: "REAL", nullable: false),
                MemoryPeak = table.Column<double>(type: "REAL", nullable: false),
                MemorySeconds = table.Column<double>(type: "REAL", nullable: false),
                CpuAverage = table.Column<double>(type: "REAL", nullable: true),
                CpuPeak = table.Column<double>(type: "REAL", nullable: true),
                CpuSeconds = table.Column<double>(type: "REAL", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UsageMinutes", x => x.Id);
                table.ForeignKey(
                    name: "FK_UsageMinutes_Servers_ServerId",
                    column: x => x.ServerId,
                    principalTable: "Servers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_UsageMinutes_Minute",
            table: "UsageMinutes",
            column: "Minute");

        migrationBuilder.CreateIndex(
            name: "IX_UsageMinutes_ServerId",
            table: "UsageMinutes",
            column: "ServerId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UsageMinutes");
    }
}
