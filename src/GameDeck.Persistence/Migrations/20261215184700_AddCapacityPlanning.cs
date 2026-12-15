using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261215184700_AddCapacityPlanning : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "PlannedMemory",
            table: "Servers",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "CapacityLimits",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Baseline = table.Column<long>(type: "INTEGER", nullable: false),
                Reserve = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CapacityLimits", x => x.Id);
                table.CheckConstraint("CK_CapacityLimits_OneRow", "Id = 1");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CapacityLimits");

        migrationBuilder.DropColumn(
            name: "PlannedMemory",
            table: "Servers");
    }
}
