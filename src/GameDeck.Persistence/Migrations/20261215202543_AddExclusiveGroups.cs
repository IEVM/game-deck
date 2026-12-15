using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261215202543_AddExclusiveGroups : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ExclusiveGroup",
            table: "Servers",
            type: "TEXT",
            maxLength: 64,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ExclusiveGroup",
            table: "Servers");
    }
}
