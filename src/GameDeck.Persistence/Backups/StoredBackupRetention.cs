using GameDeck.Core.Backups;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Backups;

/// <summary>The one row that holds which backups the destinations keep.</summary>
internal sealed class StoredBackupRetention(int last, int daily, int weekly, int monthly)
{
    public const int OnlyId = 1;

    public int Id { get; private set; } = OnlyId;

    public int Last { get; set; } = last;

    public int Daily { get; set; } = daily;

    public int Weekly { get; set; } = weekly;

    public int Monthly { get; set; } = monthly;
}

internal sealed class StoredBackupRetentionConfiguration : IEntityTypeConfiguration<StoredBackupRetention>
{
    public void Configure(EntityTypeBuilder<StoredBackupRetention> builder)
    {
        builder.ToTable("BackupRetention", table =>
        {
            table.HasCheckConstraint("CK_BackupRetention_OneRow", $"Id = {StoredBackupRetention.OnlyId}");
            table.HasCheckConstraint(
                "CK_BackupRetention_Counts",
                $"Last BETWEEN 0 AND {BackupRetention.Most} AND Daily BETWEEN 0 AND {BackupRetention.Most}"
                + $" AND Weekly BETWEEN 0 AND {BackupRetention.Most} AND Monthly BETWEEN 0 AND {BackupRetention.Most}"
                + " AND Last + Daily + Weekly + Monthly > 0");
        });

        // Always the one row, never numbered by the database.
        builder.Property(retention => retention.Id).ValueGeneratedNever();
    }
}
