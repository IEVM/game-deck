using System.Globalization;
using System.IO.Compression;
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
    private readonly HashSet<string> _locked = new(StringComparer.Ordinal);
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

    /// <summary>
    /// Has another program hold the location's lock for good, as a restic that was killed
    /// can: backing up still works, but forgetting and pruning, which need it to themselves,
    /// fail.
    /// </summary>
    public void HoldLock(BackupLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        lock (_lock)
        {
            _locked.Add(location.Name);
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

        var found = Find(repository, backup);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        if (await files.FolderExistsAsync(folder, cancellationToken))
        {
            return BackupErrors.FolderThere(folder);
        }

        files.AddFolder(folder);
        var held = found.Value.Snapshot.Folder.Length + 1;
        foreach (var (file, size) in found.Value.Files)
        {
            files.AddFile($"{folder}/{file[held..]}", size);
        }

        return Result.Success();
    }

    public async Task<Result> WriteZipAsync(BackupRepository repository, BackupSnapshot backup, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(backup);
        ArgumentNullException.ThrowIfNull(output);

        var found = Find(repository, backup);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        // The simulated files have sizes, not contents, so each is that many zeros.
        var zeros = new byte[64 * 1024];
        var held = found.Value.Snapshot.Folder.Length + 1;
        var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken);
        await using (zip)
        {
            foreach (var (file, size) in found.Value.Files.OrderBy(file => file.Key, StringComparer.Ordinal))
            {
                var entry = zip.CreateEntry(file[held..], CompressionLevel.Fastest);
                var content = await entry.OpenAsync(cancellationToken);
                await using (content)
                {
                    for (var left = size; left > 0; left -= zeros.Length)
                    {
                        await content.WriteAsync(zeros.AsMemory(0, (int)Math.Min(left, zeros.Length)), cancellationToken);
                    }
                }
            }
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

    public Task<Result<int>> ForgetAsync(BackupRepository repository, ServerId server, BackupRetention keep, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(keep);
        if (!keep.IsValid)
        {
            throw new ArgumentException("Not a policy that keeps some backup.", nameof(keep));
        }

        lock (_lock)
        {
            var opened = Open(repository);
            if (!opened.Succeeded)
            {
                return Task.FromResult<Result<int>>(opened.Error);
            }

            if (_locked.Contains(repository.Location.Name))
            {
                return Task.FromResult<Result<int>>(BackupErrors.NotForgotten(repository.Location, Locked));
            }

            var newestFirst = opened.Value.Backups.Where(backup => backup.Snapshot.Server == server).Reverse().OrderByDescending(backup => backup.Snapshot.At).ToList();
            var kept = Kept([.. newestFirst.Select(backup => backup.Snapshot.At)], keep);
            var forgotten = newestFirst.Where((_, index) => !kept.Contains(index)).ToList();
            opened.Value.Backups.RemoveAll(forgotten.Contains);
            return Task.FromResult(Result.Success(forgotten.Count));
        }
    }

    public Task<Result> PruneAsync(BackupRepository repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        lock (_lock)
        {
            var opened = Open(repository);
            if (!opened.Succeeded)
            {
                return Task.FromResult<Result>(opened.Error);
            }

            return Task.FromResult(_locked.Contains(repository.Location.Name) ? BackupErrors.NotPruned(repository.Location, Locked) : Result.Success());
        }
    }

    public Task<Result> CheckAsync(BackupRepository repository, int part, int parts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentOutOfRangeException.ThrowIfLessThan(parts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(part, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(part, parts);
        lock (_lock)
        {
            var opened = Open(repository);
            if (!opened.Succeeded)
            {
                return Task.FromResult<Result>(opened.Error);
            }

            return Task.FromResult(_damaged.Contains(repository.Location.Name)
                ? BackupErrors.NotChecked(repository.Location, "repository contains errors.")
                : Result.Success());
        }
    }

    public Task<Result<IReadOnlyList<string>>> ReadAsync(BackupRepository repository, BackupSnapshot backup, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(backup);

        var found = Find(repository, backup);
        if (!found.Succeeded)
        {
            return Task.FromResult<Result<IReadOnlyList<string>>>(found.Error);
        }

        var held = found.Value.Snapshot.Folder.Length + 1;
        IReadOnlyList<string> files = [.. found.Value.Files.Keys.Select(file => file[held..]).Order(StringComparer.Ordinal)];
        return Task.FromResult(Result.Success(files));
    }

    /// <summary>
    /// Which of the times, newest first, the policy keeps, by their places in the list, as
    /// restic decides it: each count takes a backup whose day, week or month differs from
    /// the one it took before, and the oldest while it has some left.
    /// </summary>
    private static HashSet<int> Kept(IReadOnlyList<DateTimeOffset> newestFirst, BackupRetention keep)
    {
        Func<DateTimeOffset, int, long>[] periods =
        [
            (_, index) => index,
            (at, _) => (at.UtcDateTime.Year * 10_000) + (at.UtcDateTime.Month * 100) + at.UtcDateTime.Day,
            (at, _) => (ISOWeek.GetYear(at.UtcDateTime) * 100) + ISOWeek.GetWeekOfYear(at.UtcDateTime),
            (at, _) => (at.UtcDateTime.Year * 100) + at.UtcDateTime.Month,
        ];
        int[] left = [keep.Last, keep.Daily, keep.Weekly, keep.Monthly];
        var last = new long?[periods.Length];
        HashSet<int> kept = [];
        for (var index = 0; index < newestFirst.Count; index++)
        {
            for (var kind = 0; kind < periods.Length; kind++)
            {
                var period = periods[kind](newestFirst[index], index);
                if (left[kind] > 0 && (period != last[kind] || index == newestFirst.Count - 1))
                {
                    kept.Add(index);
                    last[kind] = period;
                    left[kind]--;
                }
            }
        }

        return kept;
    }

    // The backup, as restoring it needs it: there, and not damaged.
    private Result<Backup> Find(BackupRepository repository, BackupSnapshot backup)
    {
        lock (_lock)
        {
            var opened = Open(repository);
            if (!opened.Succeeded)
            {
                return opened.Error;
            }

            if (opened.Value.Backups.FirstOrDefault(kept => kept.Snapshot.Id == backup.Id) is not { } found)
            {
                return BackupErrors.NoBackup(repository.Location, backup.Id);
            }

            return _damaged.Contains(repository.Location.Name)
                ? BackupErrors.NotRestored(repository.Location, "its data is damaged.")
                : found;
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

    private const string Locked = "another restic is using the repository.";

    private static Error Unreachable(BackupLocation location) => BackupErrors.Unreachable(location, "it does not answer.");

    private sealed record Repository(string Password)
    {
        public List<Backup> Backups { get; } = [];
    }

    private sealed record Backup(BackupSnapshot Snapshot, IReadOnlyDictionary<string, long> Files);
}
