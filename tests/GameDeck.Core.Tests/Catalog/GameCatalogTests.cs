using GameDeck.Core.Catalog;
using GameDeck.Simulation.Catalog;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Catalog;

public sealed class GameCatalogTests : IAsyncLifetime
{
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private GameCatalog Catalog => _services.Provider.GetRequiredService<GameCatalog>();

    private SimulatedCatalogSource Source => _services.Provider.GetRequiredService<SimulatedCatalogSource>();

    public async ValueTask InitializeAsync() =>
        _services = await TestServices.StartAsync(services =>
            services.AddFakeLogging(logs => logs.FilteredCategories.Add(typeof(GameCatalog).FullName!)));

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Knows_the_games_of_its_manifests_by_name()
    {
        var contents = await Catalog.ReadAsync(Cancellation);

        contents.Games.Select(game => game.Name).ShouldBe(["Enshrouded", "Minecraft"]);
        contents.Problems.ShouldBeEmpty();
        (await Catalog.FindAsync("minecraft", Cancellation)).ShouldNotBeNull().Name.ShouldBe("Minecraft");
        (await Catalog.FindAsync("valheim", Cancellation)).ShouldBeNull();
    }

    [Fact]
    public async Task Leaves_out_what_it_cannot_read_and_says_why_once_in_the_log()
    {
        Source.Put(new CatalogFile("broken.yaml", "schema: 1\nid: broken\n"));
        Source.Put(new CatalogFile("future.yaml", "schema: 2\nid: future\n"));

        await Catalog.ReadAsync(Cancellation);
        var contents = await Catalog.ReadAsync(Cancellation);

        contents.Games.Select(game => game.Id).ShouldBe(["enshrouded", "minecraft"]);
        contents.Problems.Select(problem => (problem.File, problem.Error.Code)).ShouldBe(
        [
            ("broken.yaml", CatalogErrors.InvalidCode),
            ("future.yaml", "catalog.newer-schema"),
        ]);
        _services.Provider.GetFakeLogCollector().GetSnapshot().Select(log => log.Message).ShouldBe(
        [
            "The catalog leaves out broken.yaml: name is missing. world is missing.",
            "The catalog leaves out future.yaml: It is written for version 2 of the manifest schema, and this GameDeck reads up to version 1. A newer GameDeck reads it.",
        ]);
    }

    [Fact]
    public async Task Keeps_the_first_manifest_by_file_name_for_a_game_named_twice()
    {
        var minecraft = SimulatedCatalogSource.Samples().Single(file => file.Name == "minecraft.yaml");
        Source.Put(new CatalogFile("a-minecraft.yaml", minecraft.Text.Replace("name: Minecraft", "name: Minecraft (copy)", StringComparison.Ordinal)));

        var contents = await Catalog.ReadAsync(Cancellation);

        contents.Games.Select(game => game.Name).ShouldBe(["Enshrouded", "Minecraft (copy)"]);
        contents.Problems.ShouldHaveSingleItem().ShouldBe(new CatalogProblem(
            "minecraft.yaml",
            CatalogErrors.Twice("minecraft", "Minecraft (copy)")));
        CatalogErrors.Twice("minecraft", "Minecraft (copy)").Message.ShouldBe("It is for minecraft, which the manifest of Minecraft (copy) is for already.");
    }
}
