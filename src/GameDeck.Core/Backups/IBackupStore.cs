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

    /// <summary>
    /// Puts the folder a backup holds, as it was then, into <paramref name="folder"/> of the
    /// game data folder, which must not be there yet; fails with
    /// <see cref="BackupErrors.FolderThere"/> rather than change one that is. If it fails,
    /// nothing of the folder is left.
    /// </summary>
    /// <param name="repository">The repository the backup is in.</param>
    /// <param name="backup">The backup, as <see cref="ListAsync"/> gives it for this repository.</param>
    /// <param name="folder">Where to put it, in the game data folder, such as a hidden folder next to the world.</param>
    /// <param name="cancellationToken">Ends it.</param>
    Task<Result> RestoreAsync(BackupRepository repository, BackupSnapshot backup, string folder, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a zip of the folder a backup holds, as it was then, with its files at the top,
    /// to <paramref name="output"/> as it is read, so no copy is kept. It fails before
    /// writing anything if the backup is not there; if it fails after, what was written is
    /// not a whole zip.
    /// </summary>
    /// <param name="repository">The repository the backup is in.</param>
    /// <param name="backup">The backup, as <see cref="ListAsync"/> gives it for this repository.</param>
    /// <param name="output">Where the zip goes, such as a response to a browser.</param>
    /// <param name="cancellationToken">Ends it, such as when the browser goes away.</param>
    Task<Result> WriteZipAsync(BackupRepository repository, BackupSnapshot backup, Stream output, CancellationToken cancellationToken = default);

    /// <summary>The backups in the repository, of one server or of all, newest first.</summary>
    Task<Result<IReadOnlyList<BackupSnapshot>>> ListAsync(BackupRepository repository, ServerId? server, CancellationToken cancellationToken = default);

    /// <summary>
    /// Forgets the server's backups in the repository that <paramref name="keep"/> does not
    /// keep; how many it forgot. Their data stays until <see cref="PruneAsync"/>.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="server">The server whose backups to look at; those of others stay as they are.</param>
    /// <param name="keep">Which to keep; it must be valid.</param>
    /// <param name="cancellationToken">Ends it.</param>
    Task<Result<int>> ForgetAsync(BackupRepository repository, ServerId server, BackupRetention keep, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the data that only forgotten backups used, where it can do so without
    /// reading any back: data that some backup still uses in part stays.
    /// </summary>
    Task<Result> PruneAsync(BackupRepository repository, CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks that the repository is whole: its structure, and the data of one part of
    /// <paramref name="parts"/>, so that checking each part in turn reads it all. Fails with
    /// <see cref="BackupErrors.NotChecked"/> if it finds damage, or cannot look.
    /// </summary>
    /// <param name="repository">The repository.</param>
    /// <param name="part">Which part of the data to read, from 1 to <paramref name="parts"/>.</param>
    /// <param name="parts">How many parts the data is read in.</param>
    /// <param name="cancellationToken">Ends it.</param>
    Task<Result> CheckAsync(BackupRepository repository, int part, int parts, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads all a backup holds, as restoring it would, but keeps none of it; the paths of
    /// its files, inside the folder it holds. Fails as <see cref="RestoreAsync"/> does if it
    /// cannot read some of it.
    /// </summary>
    Task<Result<IReadOnlyList<string>>> ReadAsync(BackupRepository repository, BackupSnapshot backup, CancellationToken cancellationToken = default);
}
