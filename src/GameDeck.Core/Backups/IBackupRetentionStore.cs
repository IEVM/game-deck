namespace GameDeck.Core.Backups;

/// <summary>Where the owner's <see cref="BackupRetention"/> is kept.</summary>
public interface IBackupRetentionStore
{
    /// <summary>The policy, or null if the owner has never set one.</summary>
    Task<BackupRetention?> FindAsync(CancellationToken cancellationToken = default);

    Task SetAsync(BackupRetention retention, CancellationToken cancellationToken = default);
}
