using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261216125725_AddUpdateSchedule : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UpdateSchedule",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Checks = table.Column<bool>(type: "INTEGER", nullable: false),
                Installs = table.Column<bool>(type: "INTEGER", nullable: false),
                InstallHour = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UpdateSchedule", x => x.Id);
                table.CheckConstraint("CK_UpdateSchedule_InstallHour", "InstallHour BETWEEN 0 AND 23");
                table.CheckConstraint("CK_UpdateSchedule_OneRow", "Id = 1");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UpdateSchedule");
    }
}
