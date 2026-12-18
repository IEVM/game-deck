using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261218155812_KeepUsageRest : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<double>(
            name: "RestAverage",
            table: "UsageMinutes",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "RestPeak",
            table: "UsageMinutes",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<double>(
            name: "RestSeconds",
            table: "UsageMinutes",
            type: "REAL",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RestAverage",
            table: "UsageMinutes");

        migrationBuilder.DropColumn(
            name: "RestPeak",
            table: "UsageMinutes");

        migrationBuilder.DropColumn(
            name: "RestSeconds",
            table: "UsageMinutes");
    }
}
