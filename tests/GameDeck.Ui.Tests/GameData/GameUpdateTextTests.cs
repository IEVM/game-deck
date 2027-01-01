using GameDeck.Core.Catalog;
using GameDeck.Ui.GameData;

namespace GameDeck.Ui.Tests.GameData;

public sealed class GameUpdateTextTests
{
    private static readonly GameStep[] _enshrouded =
    [
        new(GameStepKind.Stop),
        new(GameStepKind.Delete, "steamapps/appmanifest_*.acf"),
        new(GameStepKind.Start),
        new(GameStepKind.WaitForLog, "Server is ready"),
    ];

    [Fact]
    public void A_running_server_is_stopped_backed_up_and_started_again() =>
        GameUpdateText.Of(_enshrouded, "enshrouded/data/savegame", running: true, backsUp: true).ShouldBe(
            "Everyone playing on it is disconnected until it is back. The panel will stop it, keep an undo point of enshrouded/data/savegame, "
            + "back it up to every backup destination, delete steamapps/appmanifest_*.acf, start it again and wait until the log says \u201cServer is ready\u201d.");

    [Fact]
    public void A_server_that_is_off_stays_off() =>
        GameUpdateText.Of(_enshrouded, "enshrouded/data/savegame", running: false, backsUp: true).ShouldBe(
            "It stays off. The panel will keep an undo point of enshrouded/data/savegame, back it up to every backup destination and delete steamapps/appmanifest_*.acf.");

    [Fact]
    public void Without_a_backup_destination_it_says_it_is_not_backed_up() =>
        GameUpdateText.Of(_enshrouded, "enshrouded/data/savegame", running: false, backsUp: false).ShouldBe(
            "It stays off. The panel will keep an undo point of enshrouded/data/savegame and delete steamapps/appmanifest_*.acf. "
            + "There is no backup destination, so it is not backed up first.");

    [Fact]
    public void Only_the_first_stop_keeps_an_undo_point_and_a_backup()
    {
        GameStep[] steps = [new(GameStepKind.Stop), new(GameStepKind.Start), new(GameStepKind.Stop)];

        GameUpdateText.Of(steps, "world", running: true, backsUp: true).ShouldBe(
            "Everyone playing on it is disconnected until it is back. The panel will stop it, keep an undo point of world, back it up to every backup destination, start it again and stop it again.");
        GameUpdateText.Of(steps, "world", running: false, backsUp: true).ShouldBe(
            "It stays off. The panel will keep an undo point of world and back it up to every backup destination.");
    }
}
