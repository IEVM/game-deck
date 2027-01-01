using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20270101173744_AddOldBackupFlag : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NewestBackups",
            columns: table => new
            {
                ServerId = table.Column<Guid>(type: "TEXT", nullable: false),
                At = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NewestBackups", x => x.ServerId);
                table.ForeignKey(
                    name: "FK_NewestBackups_Servers_ServerId",
                    column: x => x.ServerId,
                    principalTable: "Servers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "OldBackupFlag",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Days = table.Column<int>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OldBackupFlag", x => x.Id);
                table.CheckConstraint("CK_OldBackupFlag_Days", "Days IS NULL OR Days BETWEEN 1 AND 365");
                table.CheckConstraint("CK_OldBackupFlag_OneRow", "Id = 1");
            });

        // Backups made before: the newest backup, or update that backed up, of each server
        // in the activity log, by the name the server has now. Times are stored alike there.
        migrationBuilder.Sql("""
            INSERT INTO NewestBackups (ServerId, At)
            SELECT Servers.Id, MAX(Activity.OccurredAt)
            FROM Activity JOIN Servers ON Servers.Name = Activity.SubjectName
            WHERE Activity.Action = 'ServerBackedUp'
               OR (Activity.Action = 'GameUpdated' AND Activity.Details LIKE '%backed up %')
            GROUP BY Servers.Id;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "NewestBackups");

        migrationBuilder.DropTable(
            name: "OldBackupFlag");
    }
}
