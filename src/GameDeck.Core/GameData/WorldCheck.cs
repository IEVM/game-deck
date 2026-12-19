using GameDeck.Core.Catalog;

namespace GameDeck.Core.GameData;

/// <summary>What the panel found of a server's world, for a server with a game or a data folder.</summary>
/// <param name="GameId">The game the server runs, as the owner set it.</param>
/// <param name="Game">That game's manifest; null without a game, or if the catalog no longer has it.</param>
/// <param name="DataFolder">The server's data folder, as the owner set it.</param>
/// <param name="State">What was found.</param>
public sealed record WorldCheck(string? GameId, GameManifest? Game, string? DataFolder, WorldState State)
{
    /// <summary>The folder the world should be in; null without a known game and a data folder.</summary>
    public string? WorldFolder => Game is { } game && DataFolder is { } folder ? GameFolder.World(folder, game.World) : null;
}

public enum WorldState
{
    /// <summary>The game's marker file is in the world's folder.</summary>
    Found,

    /// <summary>The data folder is there, but the game's marker file is not in the world's folder.</summary>
    Missing,

    /// <summary>A game, but no data folder yet.</summary>
    NoDataFolder,

    /// <summary>A data folder, but no game, so nothing to look for in it.</summary>
    NoGame,

    /// <summary>The data folder is not in the game data folder, or is a link.</summary>
    DataFolderMissing,

    /// <summary>The catalog does not have the server's game.</summary>
    UnknownGame,

    /// <summary>The panel has no game data folder.</summary>
    NoGameData,
}
