using System.IO.Enumeration;
using GameDeck.Core.GameData;

namespace GameDeck.Simulation.GameData;

/// <summary>
/// A game data folder in memory, empty until files and folders are put into it. Paths are
/// compared exactly, as on Linux, and hidden folders are not offered, as on disk.
/// </summary>
public sealed class SimulatedGameFiles : IGameFiles
{
    private readonly Lock _lock = new();
    private readonly HashSet<string> _folders = new(StringComparer.Ordinal);
    private readonly HashSet<string> _files = new(StringComparer.Ordinal);

    public bool IsAvailable { get; set; } = true;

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

    /// <summary>Puts the file there, and the folders it is in.</summary>
    public void AddFile(string file)
    {
        AddFolder(Parent(file));
        lock (_lock)
        {
            _files.Add(file);
        }
    }

    /// <summary>Takes the folder away, with everything in it.</summary>
    public void Remove(string folder)
    {
        lock (_lock)
        {
            _folders.RemoveWhere(path => path == folder || path.StartsWith(folder + "/", StringComparison.Ordinal));
            _files.RemoveWhere(path => path.StartsWith(folder + "/", StringComparison.Ordinal));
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
            return Task.FromResult(IsAvailable && GameFolder.IsInside(folder) && _folders.Contains(folder));
        }
    }

    public Task<bool> HasFileAsync(string folder, string pattern, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(IsAvailable && GameFolder.IsInside(folder) && _files.Any(file =>
                Parent(file) == folder && FileSystemName.MatchesSimpleExpression(pattern, file.AsSpan(folder.Length + 1), ignoreCase: false)));
        }
    }

    private static string Parent(string path) => path.LastIndexOf('/') is var slash and >= 0 ? path[..slash] : "";
}
