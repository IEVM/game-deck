using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GameDeck.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261230111552_AddBackupSettings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BackupDestinations",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false, collation: "NOCASE"),
                Kind = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                Path = table.Column<string>(type: "TEXT", maxLength: 4096, nullable: false),
                Bucket = table.Column<string>(type: "TEXT", maxLength: 63, nullable: true),
                B2KeyId = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                SealedB2Key = table.Column<byte[]>(type: "BLOB", nullable: true),
                Paused = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BackupDestinations", x => x.Id);
                table.CheckConstraint("CK_BackupDestinations_Kind", "(Kind = 'Folder' AND Bucket IS NULL AND B2KeyId IS NULL AND SealedB2Key IS NULL) OR (Kind = 'B2' AND Bucket IS NOT NULL AND B2KeyId IS NOT NULL AND SealedB2Key IS NOT NULL)");
            });

        migrationBuilder.CreateTable(
            name: "BackupPassword",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                SealedPassword = table.Column<byte[]>(type: "BLOB", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BackupPassword", x => x.Id);
                table.CheckConstraint("CK_BackupPassword_OneRow", "Id = 1");
            });

        migrationBuilder.CreateIndex(
            name: "IX_BackupDestinations_Name",
            table: "BackupDestinations",
            column: "Name",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BackupDestinations");

        migrationBuilder.DropTable(
            name: "BackupPassword");
    }
}
