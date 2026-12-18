using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218155831_MeasureBaseline : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Limits set before the baseline was measured become measured too, their baseline
        // counting until there is a measurement, as it does for new limits.
        migrationBuilder.AddColumn<string>(
            name: "Mode",
            table: "CapacityLimits",
            type: "TEXT",
            maxLength: 16,
            nullable: false,
            defaultValue: "Measured");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Mode",
            table: "CapacityLimits");
    }
}
