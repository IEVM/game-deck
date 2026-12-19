namespace GameDeck.Core.GameData;

public static class GameDataErrors
{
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
}
