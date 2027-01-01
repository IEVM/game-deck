using GameDeck.Core.Backups;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Backups;

/// <summary>The one row that holds when a server's newest backup is old; null days for never.</summary>
internal sealed class StoredOldBackupFlag(int? days)
{
    public const int OnlyId = 1;

    public int Id { get; private set; } = OnlyId;

    public int? Days { get; set; } = days;
}

internal sealed class StoredOldBackupFlagConfiguration : IEntityTypeConfiguration<StoredOldBackupFlag>
{
    public void Configure(EntityTypeBuilder<StoredOldBackupFlag> builder)
    {
        builder.ToTable("OldBackupFlag", table =>
        {
            table.HasCheckConstraint("CK_OldBackupFlag_OneRow", $"Id = {StoredOldBackupFlag.OnlyId}");
            table.HasCheckConstraint("CK_OldBackupFlag_Days", $"Days IS NULL OR Days BETWEEN 1 AND {OldBackupFlag.Most}");
        });

        // Always the one row, never numbered by the database.
        builder.Property(flag => flag.Id).ValueGeneratedNever();
    }
}
