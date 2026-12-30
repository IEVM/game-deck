namespace GameDeck.Core.Backups;

/// <summary>
/// Where the panel keeps its <see cref="BackupSettings"/>, with their secrets, the backup
/// password and B2 application keys, encrypted with the panel's secret key.
/// </summary>
public interface IBackupSettingsStore
{
    /// <summary>Whether the panel has a secret key, without which it keeps no backup settings.</summary>
    bool KeepsSecrets { get; }

    /// <summary>
    /// The settings, <see cref="BackupSettings.None"/> if there are none; fails with
    /// <see cref="BackupDestinationErrors.Locked"/> if they were stored with a secret key
    /// other than the panel's.
    /// </summary>
    Task<Result<BackupSettings>> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Adds the destination, with the backup password if the settings have none yet.</summary>
    Task AddAsync(BackupDestination destination, string? password, CancellationToken cancellationToken = default);

    /// <summary>Replaces the destination's name, location and whether it is paused.</summary>
    Task UpdateAsync(BackupDestination destination, CancellationToken cancellationToken = default);

    Task RemoveAsync(BackupDestinationId id, CancellationToken cancellationToken = default);

    /// <summary>Forgets every destination and the backup password. The backups stay where they are.</summary>
    Task ForgetAsync(CancellationToken cancellationToken = default);
}
