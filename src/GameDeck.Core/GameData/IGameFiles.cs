namespace GameDeck.Core.GameData;

/// <summary>
/// The game data folder: the host's folder that holds every server's data, mounted into
/// the panel. Paths in it are relative, with / between folders, and checked with
/// <see cref="GameFolder.IsInside"/> before they reach here; links are not followed, so
/// nothing leads out of it.
/// </summary>
public interface IGameFiles
{
    /// <summary>Whether the panel has a game data folder.</summary>
    bool IsAvailable { get; }

    /// <summary>The folders in it, down to the depth given, in order; none without a game data folder.</summary>
    Task<IReadOnlyList<string>> ListFoldersAsync(int depth, CancellationToken cancellationToken = default);

    Task<bool> FolderExistsAsync(string folder, CancellationToken cancellationToken = default);

    /// <summary>Whether the folder holds a file whose name matches the pattern, in which * stands for any characters and ? for one.</summary>
    Task<bool> HasFileAsync(string folder, string pattern, CancellationToken cancellationToken = default);
}
