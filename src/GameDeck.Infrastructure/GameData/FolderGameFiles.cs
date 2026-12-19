using GameDeck.Core.GameData;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.GameData;

/// <summary>
/// The game data folder on disk. A path that leads through a link counts as not there,
/// as a link could lead out of the folder; hidden folders, whose names start with a dot,
/// are not offered.
/// </summary>
public sealed class FolderGameFiles(IOptions<GameDataOptions> options) : IGameFiles
{
    /// <summary>The most folders offered, however many there are.</summary>
    public const int MostFolders = 500;

    private static readonly EnumerationOptions _exactly = new()
    {
        MatchType = MatchType.Simple,
        MatchCasing = MatchCasing.CaseSensitive,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
    };

    public bool IsAvailable => options.Value.Directory is not null;

    public Task<IReadOnlyList<string>> ListFoldersAsync(int depth, CancellationToken cancellationToken = default)
    {
        if (options.Value.Directory is not { } root)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        var folders = new List<string>();
        Add(new DirectoryInfo(root), "", depth);
        folders.Sort(StringComparer.Ordinal);
        return Task.FromResult<IReadOnlyList<string>>(folders);

        void Add(DirectoryInfo folder, string path, int levels)
        {
            if (levels == 0)
            {
                return;
            }

            foreach (var inner in folder.EnumerateDirectories("*", _exactly).OrderBy(inner => inner.Name, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (folders.Count >= MostFolders)
                {
                    return;
                }

                if (inner.LinkTarget is null && !inner.Name.StartsWith('.'))
                {
                    var innerPath = path.Length == 0 ? inner.Name : $"{path}/{inner.Name}";
                    folders.Add(innerPath);
                    Add(inner, innerPath, levels - 1);
                }
            }
        }
    }

    public Task<bool> FolderExistsAsync(string folder, CancellationToken cancellationToken = default) =>
        Task.FromResult(Find(folder) is not null);

    public Task<bool> HasFileAsync(string folder, string pattern, CancellationToken cancellationToken = default) =>
        Task.FromResult(Find(folder) is { } found && found.EnumerateFiles(pattern, _exactly).Any(file => file.LinkTarget is null));

    // The folder, if each folder on the way to it is there and none is a link.
    private DirectoryInfo? Find(string folder)
    {
        if (options.Value.Directory is not { } root || !GameFolder.IsInside(folder))
        {
            return null;
        }

        var current = new DirectoryInfo(root);
        foreach (var part in folder.Split('/'))
        {
            current = new DirectoryInfo(Path.Combine(current.FullName, part));
            if (!current.Exists || current.LinkTarget is not null)
            {
                return null;
            }
        }

        return current;
    }
}
