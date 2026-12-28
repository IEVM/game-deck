using GameDeck.Core.Activity;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Catalog;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.GameData;

/// <summary>With the sample catalog, Minecraft and Enshrouded, and a game data folder that starts empty.</summary>
public sealed class ServerGamesTests : IAsyncLifetime
{
    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedGameFiles Files => _services.Provider.GetRequiredService<SimulatedGameFiles>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        await _services.UseSampleCatalogAsync();
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task The_owner_sets_a_servers_game_and_data_folder_and_it_is_logged()
    {
        var minecraft = await AdoptAsync("Minecraft");
        Files.AddFolder("minecraft/data");

        (await SetAsync(_owner, minecraft, " minecraft ", "minecraft/data/")).Succeeded.ShouldBeTrue();
        (await SetAsync(_owner, minecraft, "minecraft", "minecraft/data")).Succeeded.ShouldBeTrue();
        (await ServerAsync(minecraft)).ShouldBe(minecraft with { Game = "minecraft", DataFolder = "minecraft/data" });

        (await SetAsync(_owner, minecraft, "", " ")).Succeeded.ShouldBeTrue();
        (await ServerAsync(minecraft)).ShouldBe(minecraft);

        var changes = (await ActivityAsync()).Where(entry => entry.Action == ActivityAction.ServerGameChanged).ToList();
        changes.Select(entry => entry.Details).ShouldBe(["no game, no data folder", "Minecraft, data in minecraft/data"]);
        changes.ShouldAllBe(entry => entry.SubjectName == "Minecraft");
    }

    [Fact]
    public async Task Only_the_owner_sets_a_game_the_catalog_has_and_a_folder_that_is_there()
    {
        var minecraft = await AdoptAsync("Minecraft");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        Files.AddFolder("minecraft/data");

        (await SetAsync(friend, minecraft, "minecraft", null)).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await SetAsync(_owner, minecraft, "valheim", null)).Error.ShouldBe(GameDataErrors.UnknownGame("valheim"));
        (await SetAsync(_owner, minecraft, null, "minecraft/world")).Error.ShouldBe(GameDataErrors.FolderMissing("minecraft/world"));
        GameDataErrors.FolderMissing("minecraft/world").Message.ShouldBe("There is no folder minecraft/world in the game data folder.");
        (await WithAsync(games => games.SetAsync(_owner, ServerId.New(), "minecraft", null, Cancellation))).Error.ShouldBe(ServerErrors.NotFound);

        Files.IsAvailable = false;
        (await SetAsync(_owner, minecraft, null, "minecraft/data")).Error.ShouldBe(GameDataErrors.NoGameData);
        (await SetAsync(_owner, minecraft, "minecraft", null)).Succeeded.ShouldBeTrue();
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../srv")]
    [InlineData("/srv/minecraft")]
    [InlineData("minecraft/../valheim")]
    [InlineData("minecraft\\data")]
    [InlineData("minecraft/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task Refuses_a_data_folder_outside_the_game_data_folder(string folder)
    {
        var minecraft = await AdoptAsync("Minecraft");

        (await SetAsync(_owner, minecraft, null, folder)).Error.ShouldBe(GameDataErrors.InvalidFolder);
    }

    [Fact]
    public async Task Keeps_a_game_the_catalog_has_dropped_and_a_folder_that_has_gone()
    {
        var minecraft = await AdoptAsync("Minecraft");
        Files.AddFolder("minecraft/data");
        (await SetAsync(_owner, minecraft, "minecraft", "minecraft/data")).Succeeded.ShouldBeTrue();
        Files.Remove("minecraft");
        await DropAsync("minecraft.yaml");

        // As when the plan is changed in the same dialog.
        (await SetAsync(_owner, minecraft, "minecraft", "minecraft/data")).Succeeded.ShouldBeTrue();
        (await SetAsync(_owner, minecraft, "enshrouded", "minecraft/data")).Succeeded.ShouldBeTrue();
        (await SetAsync(_owner, minecraft, "minecraft", "minecraft/data")).Error.ShouldBe(GameDataErrors.UnknownGame("minecraft"));
    }

    [Fact]
    public async Task The_owner_chooses_from_the_catalogs_games_and_the_folders_two_deep()
    {
        Files.AddFile("minecraft/data/world/level.dat");
        Files.AddFolder("enshrouded");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var choices = (await WithAsync(games => games.ListChoicesAsync(_owner, Cancellation))).Value;

        choices.Games.Select(game => game.Id).ShouldBe(["enshrouded", "minecraft"]);
        choices.Folders.ShouldBe(["enshrouded", "minecraft", "minecraft/data"]);
        choices.HasGameData.ShouldBeTrue();
        (await WithAsync(games => games.ListChoicesAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);

        Files.IsAvailable = false;
        (await WithAsync(games => games.ListChoicesAsync(_owner, Cancellation))).Value.ShouldSatisfyAllConditions(
            unavailable => unavailable.Folders.ShouldBeEmpty(),
            unavailable => unavailable.HasGameData.ShouldBeFalse());
    }

    [Fact]
    public async Task Everyone_signed_in_sees_what_was_found_of_each_servers_world()
    {
        Files.AddFile("minecraft/data/world/level.dat");
        Files.AddFolder("enshrouded/data/savegame");
        Files.AddFolder("valheim/data");
        Files.AddFolder("palworld/data");
        var minecraft = await AdoptAsync("Minecraft", "minecraft", "minecraft/data");
        var enshrouded = await AdoptAsync("Enshrouded", "enshrouded", "enshrouded/data");
        var valheim = await AdoptAsync("Valheim", null, "valheim/data");
        var terraria = await AdoptAsync("Terraria", "minecraft", null);
        var palworld = await AdoptAsync("Palworld", "enshrouded", "palworld/data");
        await AdoptAsync("Jellyfin");
        Files.Remove("palworld");
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var checks = (await WithAsync(games => games.CheckAsync(friend, Cancellation))).Value;

        checks.Count.ShouldBe(5);
        checks[minecraft.Id].ShouldSatisfyAllConditions(
            check => check.State.ShouldBe(WorldState.Found),
            check => check.Game!.Name.ShouldBe("Minecraft"),
            check => check.WorldFolder.ShouldBe("minecraft/data/world"));
        checks[enshrouded.Id].State.ShouldBe(WorldState.Missing);
        checks[enshrouded.Id].WorldFolder.ShouldBe("enshrouded/data/savegame");
        checks[valheim.Id].State.ShouldBe(WorldState.NoGame);
        checks[terraria.Id].State.ShouldBe(WorldState.NoDataFolder);
        checks[palworld.Id].State.ShouldBe(WorldState.DataFolderMissing);

        await DropAsync("enshrouded.yaml");
        Files.IsAvailable = false;
        checks = (await WithAsync(games => games.CheckAsync(friend, Cancellation))).Value;
        checks[minecraft.Id].State.ShouldBe(WorldState.NoGameData);
        checks[enshrouded.Id].ShouldBe(new WorldCheck("enshrouded", null, "enshrouded/data", WorldState.UnknownGame));
        (await WithAsync(games => games.CheckAsync(Actor.Anonymous, Cancellation))).Error.ShouldBe(ServerErrors.NotSignedIn);
    }

    // As a newer catalog without that game.
    private async Task DropAsync(string file) =>
        await _services.UseCatalogAsync(SampleCatalog.Manifests().Where(manifest => manifest.Name != file));

    private async Task<ServerSummary> AdoptAsync(string name, string? game = null, string? folder = null)
    {
        await using var scope = _services.CreateScope();
        var adopted = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, name, name.ToLowerInvariant(), Cancellation)).Value;
        if (game is not null || folder is not null)
        {
            (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, adopted.Id, game, folder, Cancellation)).Succeeded.ShouldBeTrue();
        }

        return adopted;
    }

    private Task<Result> SetAsync(Actor actor, ServerSummary server, string? game, string? folder) =>
        WithAsync(games => games.SetAsync(actor, server.Id, game, folder, Cancellation));

    private async Task<T> WithAsync<T>(Func<ServerGames, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerGames>());
    }

    private async Task<ServerSummary> ServerAsync(ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        var all = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().ListAsync(_owner, Cancellation)).Value;
        return all.Single(found => found.Id == server.Id);
    }

    private async Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation);
}
