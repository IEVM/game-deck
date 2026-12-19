using GameDeck.Core.Catalog;
using GameDeck.Core.GameData;
using GameDeck.Ui.GameData;

namespace GameDeck.Ui.Tests.GameData;

public sealed class WorldTextTests
{
    private static readonly GameManifest _enshrouded = new(1, "enshrouded", "Enshrouded", new WorldManifest("savegame", "*.ksd"));

    [Theory]
    [InlineData(WorldState.Found, "enshrouded", "enshrouded/data", "Enshrouded · world in enshrouded/data/savegame", false)]
    [InlineData(WorldState.Missing, "enshrouded", "enshrouded/data", "Enshrouded · no *.ksd in enshrouded/data/savegame, so no world there", true)]
    [InlineData(WorldState.NoDataFolder, "enshrouded", null, "Enshrouded · no data folder set", false)]
    [InlineData(WorldState.NoGame, null, "valheim/data", "Data in valheim/data, no game set", false)]
    [InlineData(WorldState.DataFolderMissing, "enshrouded", "enshrouded/data", "Enshrouded · no folder enshrouded/data in the game data folder", true)]
    [InlineData(WorldState.DataFolderMissing, null, "valheim/data", "No folder valheim/data in the game data folder", true)]
    [InlineData(WorldState.UnknownGame, "palworld", "palworld/data", "palworld · not in the catalog", true)]
    [InlineData(WorldState.NoGameData, "enshrouded", "enshrouded/data", "Enshrouded · the panel has no game data folder", true)]
    public void Says_what_was_found(WorldState state, string? game, string? folder, string text, bool warns)
    {
        var manifest = game == "enshrouded" ? _enshrouded : null;

        WorldText.Of(new WorldCheck(game, manifest, folder, state)).ShouldBe((text, warns));
    }
}
