using GameDeck.Core.Catalog;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Catalog;

namespace GameDeck.Core.Tests.Catalog;

public sealed class CatalogChangesTests
{
    private static readonly CatalogFile _minecraft = SampleCatalog.Manifests().Single(file => file.Name == "minecraft.yaml");
    private static readonly CatalogFile _enshrouded = SampleCatalog.Manifests().Single(file => file.Name == "enshrouded.yaml");
    private static readonly CatalogFile _valheim = new("valheim.yaml", """
        schema: 1
        id: valheim
        name: Valheim
        world:
          folder: worlds_local
          marker: "*.db"
        """);

    [Fact]
    public void Lists_the_games_added_removed_and_changed_by_name_with_the_servers_that_run_them()
    {
        var changedMinecraft = _minecraft with { Text = _minecraft.Text.Replace("marker: level.dat", "marker: level.dat_old", StringComparison.Ordinal) };
        ServerSummary[] servers =
        [
            Server("Survival", "minecraft"),
            Server("Creative", "minecraft"),
            Server("Embervale", "enshrouded"),
            Server("Jellyfin", null),
        ];

        var changes = CatalogChanges.Between([_minecraft, _enshrouded], [changedMinecraft, _valheim], servers);

        changes.Select(change => (change.Id, change.Name, change.Kind, string.Join(", ", change.Servers))).ShouldBe(
        [
            ("enshrouded", "Enshrouded", GameChangeKind.Removed, "Embervale"),
            ("minecraft", "Minecraft", GameChangeKind.Changed, "Creative, Survival"),
            ("valheim", "Valheim", GameChangeKind.Added, ""),
        ]);
        changes[0].Diff.ShouldAllBe(line => line.Kind == DiffKind.Removed);
        changes[1].Diff.Where(line => line.Kind != DiffKind.Kept).Select(line => (line.Kind, line.Text)).ShouldBe(
        [
            (DiffKind.Removed, "  marker: level.dat"),
            (DiffKind.Added, "  marker: level.dat_old"),
        ]);
        changes[2].Diff.ShouldAllBe(line => line.Kind == DiffKind.Added);
    }

    [Fact]
    public void Leaves_out_the_games_that_stay_as_they_were()
    {
        CatalogChanges.Between([_minecraft, _enshrouded], [_enshrouded, _minecraft], []).ShouldBeEmpty();
    }

    [Fact]
    public void Lists_every_game_as_added_when_no_version_is_in_use()
    {
        CatalogChanges.Between([], [_minecraft, _enshrouded], []).Select(change => (change.Name, change.Kind)).ShouldBe(
        [
            ("Enshrouded", GameChangeKind.Added),
            ("Minecraft", GameChangeKind.Added),
        ]);
    }

    [Fact]
    public void Names_a_game_by_its_id_when_its_manifest_cannot_be_read_any_more()
    {
        var older = new CatalogFile("palworld.yaml", "schema: 0\nid: palworld\n");

        CatalogChanges.Between([older], [], []).ShouldHaveSingleItem().Name.ShouldBe("palworld");
    }

    private static ServerSummary Server(string name, string? game) =>
        new(ServerId.New(), name, name.ToLowerInvariant(), DateTimeOffset.UnixEpoch, Game: game);
}
