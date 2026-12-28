namespace GameDeck.Core.GameData;

public static class GameDataErrors
{
    /// <summary>The code of <see cref="FolderTaken"/>.</summary>
    public const string FolderTakenCode = "game-data.folder-taken";

    /// <summary>The code of <see cref="TooLarge"/>.</summary>
    public const string TooLargeCode = "game-data.too-large";

    public static Error UnknownGame(string game) => new(
        "game-data.unknown-game",
        $"The catalog has no game {game}.");

    public static Error InvalidFolder { get; } = new(
        "game-data.invalid-folder",
        "Give the data folder as a path inside the game data folder, such as minecraft/data, with / between folders and none of them . or ..");

    public static Error NoGameData { get; } = new(
        "game-data.none",
        "The panel has no game data folder, so it cannot use a server's data folder. The deployment guide says how to give it one.");

    public static Error FolderMissing(string folder) => new(
        "game-data.folder-missing",
        $"There is no folder {folder} in the game data folder.");

    public static Error FileMissing(string file) => new(
        "game-data.file-missing",
        $"There is no file {file} in the game data folder.");

    public static Error TooLarge(string file, long most) => new(
        TooLargeCode,
        $"{file} would hold more than {new MemorySize(most)}, so it was not kept.");

    public static Error FolderTaken(string folder) => new(
        FolderTakenCode,
        $"There is something at {folder} in the game data folder already, so nothing was put there.");

    public static Error Unchangeable(string folder, string reason) => new(
        "game-data.unchangeable",
        $"{folder} in the game data folder could not be changed: {reason}");

    public static Error NoRoom(string world, long size, long free) => new(
        "game-data.no-room",
        $"There is no room for an undo point of {world}: it needs {new MemorySize(size)}, with {new MemorySize(UndoPoints.Reserve)} to spare, and the disk has {new MemorySize(free)} free. Make room, then try again.");

    public static Error NotAnUndoPoint(string folder) => new(
        "game-data.not-an-undo-point",
        $"{folder} is not an undo point of this world.");
}
