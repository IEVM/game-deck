using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261230182509_AddBackupRetention : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BackupRetention",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Last = table.Column<int>(type: "INTEGER", nullable: false),
                Daily = table.Column<int>(type: "INTEGER", nullable: false),
                Weekly = table.Column<int>(type: "INTEGER", nullable: false),
                Monthly = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BackupRetention", x => x.Id);
                table.CheckConstraint("CK_BackupRetention_Counts", "Last BETWEEN 0 AND 1000 AND Daily BETWEEN 0 AND 1000 AND Weekly BETWEEN 0 AND 1000 AND Monthly BETWEEN 0 AND 1000 AND Last + Daily + Weekly + Monthly > 0");
                table.CheckConstraint("CK_BackupRetention_OneRow", "Id = 1");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BackupRetention");
    }
}
