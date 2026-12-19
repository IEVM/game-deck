using GameDeck.Core.GameData;

namespace GameDeck.Ui.GameData;

/// <summary>How a server's card says what the panel found of its world.</summary>
public static class WorldText
{
    /// <summary>The line on the card, and whether it calls for attention.</summary>
    public static (string Text, bool Warns) Of(WorldCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        var game = check.Game?.Name ?? check.GameId;
        return check.State switch
        {
            WorldState.Found => ($"{game} · world in {check.WorldFolder}", false),
            WorldState.Missing => ($"{game} · no {check.Game!.World.Marker} in {check.WorldFolder}, so no world there", true),
            WorldState.NoDataFolder => ($"{game} · no data folder set", false),
            WorldState.NoGame => ($"Data in {check.DataFolder}, no game set", false),
            WorldState.DataFolderMissing => (Led(game, $"no folder {check.DataFolder} in the game data folder"), true),
            WorldState.UnknownGame => ($"{check.GameId} · not in the catalog", true),
            WorldState.NoGameData => (Led(game, "the panel has no game data folder"), true),
            _ => throw new ArgumentOutOfRangeException(nameof(check), check.State, "A state the card does not know."),
        };
    }

    // After the game's name, if there is one; as a sentence of its own if not.
    private static string Led(string? game, string text) =>
        game is null ? $"{char.ToUpperInvariant(text[0])}{text[1..]}" : $"{game} · {text}";
}
