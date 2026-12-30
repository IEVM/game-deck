using GameDeck.Core.Servers;

namespace GameDeck.Core.Backups;

/// <summary>
/// Keeps backups of folders of the game data folder in backup repositories, encrypted, each
/// backup storing only what the ones before did not. Infrastructure does it with restic; the
/// simulation in memory.
/// </summary>
public interface IBackupStore
{
    /// <summary>
    /// Whether it can keep repositories in folders of the backups folder: whether the
    /// installation has one, on another disk than the game data.
    /// </summary>
    bool HasBackupsFolder { get; }

    /// <summary>
    /// Whether the repository is there and opens with its password; fails with
    /// <see cref="BackupErrors.Missing"/>, <see cref="BackupErrors.WrongPassword"/> or
    /// <see cref="BackupErrors.Unreachable"/> if not.
    /// </summary>
    Task<Result> OpenAsync(BackupRepository repository, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes a new, empty repository with its password; fails with
    /// <see cref="BackupErrors.AlreadyThere"/> rather than touch one that is there.
    /// </summary>
    Task<Result> CreateAsync(BackupRepository repository, CancellationToken cancellationToken = default);

    /// <summary>Backs up a folder of the game data folder into the repository.</summary>
    Task<Result<BackupSnapshot>> BackUpAsync(BackupRepository repository, BackupRequest request, CancellationToken cancellationToken = default);

    /// <summary>The backups in the repository, of one server or of all, newest first.</summary>
    Task<Result<IReadOnlyList<BackupSnapshot>>> ListAsync(BackupRepository repository, ServerId? server, CancellationToken cancellationToken = default);
}
