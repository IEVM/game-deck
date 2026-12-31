namespace GameDeck.Core.Backups;

/// <summary>Where the last check of each backup destination is kept, which goes with the destination.</summary>
public interface IBackupCheckStore
{
    /// <summary>The last check of each destination that has been checked.</summary>
    Task<IReadOnlyList<BackupCheck>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Keeps the check in place of the destination's last; nothing if the destination is gone.</summary>
    Task SetAsync(BackupCheck check, CancellationToken cancellationToken = default);
}
