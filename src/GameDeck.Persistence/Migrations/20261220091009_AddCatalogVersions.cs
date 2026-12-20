using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261220091009_AddCatalogVersions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CatalogVersions",
            columns: table => new
            {
                Version = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                State = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                Page = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                PublishedAt = table.Column<long>(type: "INTEGER", nullable: false),
                Notes = table.Column<string>(type: "TEXT", maxLength: 16384, nullable: false),
                DownloadedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CatalogVersions", x => x.Version);
            });

        migrationBuilder.CreateTable(
            name: "CatalogManifests",
            columns: table => new
            {
                Version = table.Column<string>(type: "TEXT", nullable: false),
                File = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Text = table.Column<string>(type: "TEXT", maxLength: 65536, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CatalogManifests", x => new { x.Version, x.File });
                table.ForeignKey(
                    name: "FK_CatalogManifests_CatalogVersions_Version",
                    column: x => x.Version,
                    principalTable: "CatalogVersions",
                    principalColumn: "Version",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CatalogVersions_State",
            table: "CatalogVersions",
            column: "State",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CatalogManifests");

        migrationBuilder.DropTable(
            name: "CatalogVersions");
    }
}
