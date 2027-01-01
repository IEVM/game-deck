using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20270101141158_AddServerScheduleUpdates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "LastUpdate",
            table: "ServerSchedules",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "UpdateHour",
            table: "ServerSchedules",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "CK_ServerSchedules_UpdateHour",
            table: "ServerSchedules",
            sql: "UpdateHour IS NULL OR UpdateHour BETWEEN 0 AND 23");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_ServerSchedules_UpdateHour",
            table: "ServerSchedules");

        migrationBuilder.DropColumn(
            name: "LastUpdate",
            table: "ServerSchedules");

        migrationBuilder.DropColumn(
            name: "UpdateHour",
            table: "ServerSchedules");
    }
}
