namespace GameDeck.Core.Backups;

/// <summary>Where the owner's <see cref="OldBackupFlag"/> is kept.</summary>
public interface IOldBackupFlagStore
{
    /// <summary>The setting, or null if the owner has never set it.</summary>
    Task<OldBackupFlag?> FindAsync(CancellationToken cancellationToken = default);

    Task SetAsync(OldBackupFlag flag, CancellationToken cancellationToken = default);
}
