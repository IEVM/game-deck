namespace GameDeck.Core.GameData;

/// <summary>
/// The game data folder: the host's folder that holds every server's data, mounted into
/// the panel. Paths in it are relative, with / between folders, and checked with
/// <see cref="GameFolder.IsInside"/> here; links are not followed, so nothing leads out of
/// it. A change that cannot be made answers <see cref="GameDataErrors"/>, never throws.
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

    /// <summary>
    /// The names of the folders in the folder, "" for the game data folder itself, whose
    /// names match the pattern, in order; none if it is not there.
    /// </summary>
    Task<IReadOnlyList<string>> ListFoldersInAsync(string folder, string pattern, CancellationToken cancellationToken = default);

    /// <summary>How many bytes the files in the folder and in every folder in it hold; links are neither counted nor followed. 0 if it is not there.</summary>
    Task<long> MeasureAsync(string folder, CancellationToken cancellationToken = default);

    /// <summary>How many bytes the disk of the game data folder has free for the panel; 0 without a game data folder.</summary>
    Task<long> FreeSpaceAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies the folder, with every file and folder in it but links, to a folder that is
    /// not there yet, in a folder that is. A copy cut short is taken away again.
    /// </summary>
    Task<Result> CopyFolderAsync(string from, string to, CancellationToken cancellationToken = default);

    /// <summary>Moves the folder to a folder that is not there yet, in a folder that is.</summary>
    Task<Result> MoveFolderAsync(string from, string to, CancellationToken cancellationToken = default);

    /// <summary>Deletes the folder with everything in it. A link in it is taken away, never followed.</summary>
    Task<Result> DeleteFolderAsync(string folder, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the files in the folder itself whose names match the pattern, as in
    /// <see cref="HasFileAsync"/>, but neither folders nor links: how many it deleted.
    /// </summary>
    Task<Result<int>> DeleteFilesAsync(string folder, string pattern, CancellationToken cancellationToken = default);

    /// <summary>Makes a folder that is not there yet, in a folder that is.</summary>
    Task<Result> CreateFolderAsync(string folder, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes a file that is not there yet, in a folder that is, with what the stream holds:
    /// how many bytes. It fails once the stream holds more than <paramref name="most"/>
    /// bytes, and a file cut short is taken away again.
    /// </summary>
    Task<Result<long>> WriteFileAsync(string file, Stream content, long most, CancellationToken cancellationToken = default);

    /// <summary>Opens a file there is, and that is no link, to read; the caller disposes of the stream.</summary>
    Task<Result<Stream>> OpenFileAsync(string file, CancellationToken cancellationToken = default);
}
