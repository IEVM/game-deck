using System.Globalization;
using GameDeck.Core;
using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using GameDeck.Simulation.GameData;

namespace GameDeck.Simulation.Backups;

/// <summary>
/// Backup repositories in memory, of the simulated game data folder. Each backup keeps the
/// files the folder held, as their paths and sizes. Repositories are told apart by where
/// they are, not by the secrets that reach them, as real ones are.
/// </summary>
public sealed class SimulatedBackupStore(SimulatedGameFiles files) : IBackupStore
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Repository> _repositories = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unreachable = new(StringComparer.Ordinal);
    private readonly HashSet<string> _damaged = new(StringComparer.Ordinal);
    private int _made;

    /// <summary>Whether there is a backups folder, as there is unless a test takes it away.</summary>
    public bool HasBackupsFolder { get; set; } = true;

    /// <summary>Makes the location unreachable, as a disk that is gone or a network that is down.</summary>
    public void Disconnect(BackupLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        lock (_lock)
        {
            _unreachable.Add(location.Name);
        }
    }

    /// <summary>
    /// Damages the location's backups, as a failing disk would: they are still listed, but
    /// none can be restored.
    /// </summary>
    public void Damage(BackupLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        lock (_lock)
        {
            _damaged.Add(location.Name);
        }
    }

    /// <summary>The files a backup holds, in the game data folder, with their sizes.</summary>
    public IReadOnlyDictionary<string, long> FilesOf(string id)
    {
        lock (_lock)
        {
            return _repositories.Values.SelectMany(repository => repository.Backups).Single(backup => backup.Snapshot.Id == id).Files;
        }
    }

    public Task<Result> OpenAsync(BackupRepository repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        lock (_lock)
        {
            var opened = Open(repository);
            return Task.FromResult(opened.Succeeded ? Result.Success() : opened.Error);
        }
    }

    public Task<Result> CreateAsync(BackupRepository repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        lock (_lock)
        {
            var location = repository.Location;
            if (_unreachable.Contains(location.Name))
            {
                return Task.FromResult<Result>(Unreachable(location));
            }

            if (_repositories.ContainsKey(location.Name))
            {
                return Task.FromResult<Result>(BackupErrors.AlreadyThere(location));
            }

            _repositories[location.Name] = new Repository(repository.Password);
            return Task.FromResult(Result.Success());
        }
    }

    public async Task<Result<BackupSnapshot>> BackUpAsync(BackupRepository repository, BackupRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(request);

        lock (_lock)
        {
            var opened = Open(repository);
            if (!opened.Succeeded)
            {
                return opened.Error;
            }
        }

        if (!await files.FolderExistsAsync(request.Folder, cancellationToken))
        {
            return BackupErrors.NoFolder(request.Folder);
        }

        var prefix = request.Folder + "/";
        var held = files.Sizes().Where(file => file.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(StringComparer.Ordinal);
        lock (_lock)
        {
            var opened = Open(repository);
            if (!opened.Succeeded)
            {
                return opened.Error;
            }

            var id = (++_made).ToString("x8", CultureInfo.InvariantCulture);
            var at = new DateTimeOffset(request.At.Ticks - (request.At.Ticks % TimeSpan.TicksPerSecond), request.At.Offset);
            var snapshot = new BackupSnapshot(id, request.Server, request.Folder, request.Reason, at, held.Values.Sum());
            opened.Value.Backups.Add(new Backup(snapshot, held));
            return snapshot;
        }
    }

    public async Task<Result> RestoreAsync(BackupRepository repository, BackupSnapshot backup, string folder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(backup);
        ArgumentException.ThrowIfNullOrEmpty(folder);

        Backup? found;
        lock (_lock)
        {
            var opened = Open(repository);
            if (!opened.Succeeded)
            {
                return opened.Error;
            }

            found = opened.Value.Backups.FirstOrDefault(kept => kept.Snapshot.Id == backup.Id);
            if (found is not null && _damaged.Contains(repository.Location.Name))
            {
                return BackupErrors.NotRestored(repository.Location, "its data is damaged.");
            }
        }

        if (found is null)
        {
            return BackupErrors.NoBackup(repository.Location, backup.Id);
        }

        if (await files.FolderExistsAsync(folder, cancellationToken))
        {
            return BackupErrors.FolderThere(folder);
        }

        files.AddFolder(folder);
        var held = found.Snapshot.Folder.Length + 1;
        foreach (var (file, size) in found.Files)
        {
            files.AddFile($"{folder}/{file[held..]}", size);
        }

        return Result.Success();
    }

    public Task<Result<IReadOnlyList<BackupSnapshot>>> ListAsync(BackupRepository repository, ServerId? server, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        lock (_lock)
        {
            var opened = Open(repository);
            if (!opened.Succeeded)
            {
                return Task.FromResult<Result<IReadOnlyList<BackupSnapshot>>>(opened.Error);
            }

            IReadOnlyList<BackupSnapshot> snapshots = [.. opened.Value.Backups
                .Select(backup => backup.Snapshot)
                .Where(snapshot => server is null || snapshot.Server == server)
                .Reverse()
                .OrderByDescending(snapshot => snapshot.At)];
            return Task.FromResult(Result.Success(snapshots));
        }
    }

    private Result<Repository> Open(BackupRepository repository)
    {
        var location = repository.Location;
        if (_unreachable.Contains(location.Name))
        {
            return Unreachable(location);
        }

        if (!_repositories.TryGetValue(location.Name, out var found))
        {
            return BackupErrors.Missing(location);
        }

        return found.Password == repository.Password ? found : BackupErrors.WrongPassword(location);
    }

    private static Error Unreachable(BackupLocation location) => BackupErrors.Unreachable(location, "it does not answer.");

    private sealed record Repository(string Password)
    {
        public List<Backup> Backups { get; } = [];
    }

    private sealed record Backup(BackupSnapshot Snapshot, IReadOnlyDictionary<string, long> Files);
}
