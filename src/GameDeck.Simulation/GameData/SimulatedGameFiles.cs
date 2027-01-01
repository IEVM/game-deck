using System.IO.Enumeration;
using GameDeck.Core;
using GameDeck.Core.GameData;

namespace GameDeck.Simulation.GameData;

/// <summary>
/// A game data folder in memory, empty until files and folders are put into it. Paths are
/// compared exactly, as on Linux, and hidden folders are not offered, as on disk. A file
/// put there by a test has a size but reads as empty, unless the test gives its text; one
/// written holds what was written.
/// There are no links.
/// </summary>
public sealed class SimulatedGameFiles : IGameFiles
{
    private readonly Lock _lock = new();
    private readonly HashSet<string> _folders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Entry> _files = new(StringComparer.Ordinal);
    private readonly HashSet<string> _refused = new(StringComparer.Ordinal);

    public bool IsAvailable { get; set; } = true;

    /// <summary>How many bytes the disk has free; 100 GiB unless set.</summary>
    public long FreeSpace { get; set; } = 100L * 1024 * 1024 * 1024;

    /// <summary>Puts the folder there, and the folders it is in.</summary>
    public void AddFolder(string folder)
    {
        lock (_lock)
        {
            for (var path = folder; path.Length > 0; path = Parent(path))
            {
                _folders.Add(path);
            }
        }
    }

    /// <summary>Puts the file there, holding that many bytes, and the folders it is in.</summary>
    public void AddFile(string file, long size = 0)
    {
        AddFolder(Parent(file));
        lock (_lock)
        {
            _files[file] = new Entry(size, []);
        }
    }

    /// <summary>Puts the file there, holding the text, and the folders it is in.</summary>
    public void AddFile(string file, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var content = System.Text.Encoding.UTF8.GetBytes(text);
        AddFolder(Parent(file));
        lock (_lock)
        {
            _files[file] = new Entry(content.Length, content);
        }
    }

    /// <summary>The text the file holds, or null if there is no such file.</summary>
    public string? ReadText(string file)
    {
        lock (_lock)
        {
            return _files.TryGetValue(file, out var entry) ? System.Text.Encoding.UTF8.GetString(entry.Content) : null;
        }
    }

    /// <summary>Takes the folder away, with everything in it.</summary>
    public void Remove(string folder)
    {
        lock (_lock)
        {
            _folders.RemoveWhere(path => IsWithin(path, folder));
            foreach (var file in _files.Keys.Where(file => IsWithin(file, folder)).ToList())
            {
                _files.Remove(file);
            }
        }
    }

    /// <summary>The files there are, in order, for tests to see what a change did.</summary>
    public IReadOnlyList<string> Files()
    {
        lock (_lock)
        {
            return [.. _files.Keys.Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>The files there are, with how many bytes each holds.</summary>
    public IReadOnlyDictionary<string, long> Sizes()
    {
        lock (_lock)
        {
            return _files.ToDictionary(file => file.Key, file => file.Value.Size, StringComparer.Ordinal);
        }
    }

    /// <summary>From now on, copying, moving or deleting anything to or at this path fails, as a full or broken disk would.</summary>
    public void RefuseChangesTo(string path)
    {
        lock (_lock)
        {
            _refused.Add(path);
        }
    }

    public Task<IReadOnlyList<string>> ListFoldersAsync(int depth, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            IReadOnlyList<string> folders = IsAvailable
                ? [.. _folders.Where(folder => folder.Count(c => c == '/') < depth && !folder.Split('/').Any(part => part.StartsWith('.'))).Order(StringComparer.Ordinal)]
                : [];
            return Task.FromResult(folders);
        }
    }

    public Task<bool> FolderExistsAsync(string folder, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(Exists(folder));
        }
    }

    public Task<bool> HasFileAsync(string folder, string pattern, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(Exists(folder) && _files.Keys.Any(file => Parent(file) == folder && Matches(pattern, file)));
        }
    }

    public Task<IReadOnlyList<string>> ListFoldersInAsync(string folder, string pattern, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            IReadOnlyList<string> names = IsAvailable && (folder.Length == 0 || Exists(folder))
                ? [.. _folders.Where(inner => Parent(inner) == folder && Matches(pattern, inner)).Select(Name).Order(StringComparer.Ordinal)]
                : [];
            return Task.FromResult(names);
        }
    }

    public Task<long> MeasureAsync(string folder, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(Exists(folder) ? _files.Where(file => IsWithin(file.Key, folder)).Sum(file => file.Value.Size) : 0);
        }
    }

    public Task<long> FreeSpaceAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(IsAvailable ? FreeSpace : 0);

    public Task<Result> CopyFolderAsync(string from, string to, CancellationToken cancellationToken = default) =>
        Task.FromResult(Change(from, to, (folders, files) =>
        {
            _folders.UnionWith(folders.Select(folder => Moved(folder, from, to)));
            foreach (var (file, entry) in files)
            {
                _files[Moved(file, from, to)] = entry;
            }
        }));

    public Task<Result> MoveFolderAsync(string from, string to, CancellationToken cancellationToken = default) =>
        Task.FromResult(Change(from, to, (folders, files) =>
        {
            _folders.ExceptWith(folders);
            _folders.UnionWith(folders.Select(folder => Moved(folder, from, to)));
            foreach (var (file, entry) in files)
            {
                _files.Remove(file);
                _files[Moved(file, from, to)] = entry;
            }
        }));

    public Task<Result> DeleteFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (Refusal(folder) is { } refused)
            {
                return Task.FromResult<Result>(refused);
            }

            if (!Exists(folder))
            {
                return Task.FromResult<Result>(GameDataErrors.FolderMissing(folder));
            }

            Remove(folder);
            return Task.FromResult(Result.Success());
        }
    }

    public Task<Result> CreateFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (Free(folder) is { } refused)
            {
                return Task.FromResult<Result>(refused);
            }

            _folders.Add(folder);
            return Task.FromResult(Result.Success());
        }
    }

    public async Task<Result<long>> WriteFileAsync(string file, Stream content, long most, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        lock (_lock)
        {
            if (Free(file) is { } refused)
            {
                return refused;
            }
        }

        // Read before it is put there, as a disk would have it only once written.
        using var written = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (written.Length + read > most)
            {
                return GameDataErrors.TooLarge(file, most);
            }

            written.Write(buffer, 0, read);
        }

        lock (_lock)
        {
            if (Free(file) is { } refused)
            {
                return refused;
            }

            _files[file] = new Entry(written.Length, written.ToArray());
            return written.Length;
        }
    }

    public Task<Result<Stream>> OpenFileAsync(string file, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(
                !IsAvailable ? Result.Failure<Stream>(GameDataErrors.NoGameData)
                : !GameFolder.IsInside(file) ? Result.Failure<Stream>(GameDataErrors.InvalidFolder)
                : _files.TryGetValue(file, out var entry) ? Result.Success<Stream>(new MemoryStream(entry.Content, writable: false))
                : Result.Failure<Stream>(GameDataErrors.FileMissing(file)));
        }
    }

    public Task<Result<int>> DeleteFilesAsync(string folder, string pattern, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (Refusal(folder) is { } refused)
            {
                return Task.FromResult(Result.Failure<int>(refused));
            }

            if (!Exists(folder))
            {
                return Task.FromResult(Result.Failure<int>(GameDataErrors.FolderMissing(folder)));
            }

            var deleted = _files.Keys.Where(file => Parent(file) == folder && Matches(pattern, file)).ToList();
            foreach (var file in deleted)
            {
                _files.Remove(file);
            }

            return Task.FromResult(Result.Success(deleted.Count));
        }
    }

    // Copies or moves a folder there is to one there is not yet, in a folder there is.
    private Result Change(string from, string to, Action<IReadOnlyList<string>, IReadOnlyList<KeyValuePair<string, Entry>>> change)
    {
        lock (_lock)
        {
            if ((Refusal(from) ?? Refusal(to)) is { } refused)
            {
                return refused;
            }

            if (IsWithin(to, from))
            {
                return GameDataErrors.InvalidFolder;
            }

            if (!Exists(from))
            {
                return GameDataErrors.FolderMissing(from);
            }

            if (Parent(to) is { Length: > 0 } parent && !Exists(parent))
            {
                return GameDataErrors.FolderMissing(parent);
            }

            if (_folders.Contains(to) || _files.ContainsKey(to))
            {
                return GameDataErrors.FolderTaken(to);
            }

            change([.. _folders.Where(folder => IsWithin(folder, from))], [.. _files.Where(file => IsWithin(file.Key, from))]);
            return Result.Success();
        }
    }

    // Whether a new file or folder can be put at the path: in a folder there is, where nothing is yet.
    private Error? Free(string path)
    {
        if (Refusal(path) is { } refused)
        {
            return refused;
        }

        if (Parent(path) is { Length: > 0 } parent && !Exists(parent))
        {
            return GameDataErrors.FolderMissing(parent);
        }

        return _folders.Contains(path) || _files.ContainsKey(path) ? GameDataErrors.FolderTaken(path) : null;
    }

    private Error? Refusal(string path) =>
        !IsAvailable ? GameDataErrors.NoGameData
        : !GameFolder.IsInside(path) ? GameDataErrors.InvalidFolder
        : _refused.Contains(path) ? GameDataErrors.Unchangeable(path, "The simulated disk refuses it.")
        : null;

    private bool Exists(string folder) => IsAvailable && GameFolder.IsInside(folder) && _folders.Contains(folder);

    private static bool Matches(string pattern, string path) =>
        FileSystemName.MatchesSimpleExpression(pattern, Name(path), ignoreCase: false);

    private static bool IsWithin(string path, string folder) =>
        path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal);

    private static string Moved(string path, string from, string to) => to + path[from.Length..];

    // A file: how many bytes it holds, and those it was written with, if it was.
    private readonly record struct Entry(long Size, byte[] Content);

    private static string Parent(string path) => path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : "";

    private static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];
}
