using GameDeck.Core.Backups;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Backups;

/// <summary>The last check of a backup destination, which goes when the destination does.</summary>
internal sealed class StoredBackupCheck(BackupDestinationId destinationId, DateTimeOffset at, string? problem)
{
    public BackupDestinationId DestinationId { get; private set; } = destinationId;

    public DateTimeOffset At { get; set; } = at;

    public string? Problem { get; set; } = problem;
}

internal sealed class StoredBackupCheckConfiguration : IEntityTypeConfiguration<StoredBackupCheck>
{
    public void Configure(EntityTypeBuilder<StoredBackupCheck> builder)
    {
        builder.ToTable("BackupChecks");
        builder.HasKey(check => check.DestinationId);
        builder.HasOne<StoredBackupDestination>().WithOne().HasForeignKey<StoredBackupCheck>(check => check.DestinationId).OnDelete(DeleteBehavior.Cascade);
        builder.Property(check => check.Problem).HasMaxLength(BackupCheck.MaxProblemLength);
    }
}
