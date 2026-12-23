using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.GameData;

/// <summary>
/// Enshrouded, with its world in enshrouded/data/savegame and two undo points of it: one
/// from the day before, and an older one.
/// </summary>
public sealed class WorldRestoresTests : IAsyncLifetime
{
    private const string World = "enshrouded/data/savegame";
    private const string Yesterday = World + ".backup-20261213-090000";
    private const string Older = World + ".backup-20261210-180000";

    // The clock stands at 2026-12-14 12:00 UTC, so the world from before becomes this one.
    private const string Now = World + ".backup-20261214-120000";

    private const string Enshrouded = """
        schema: 1
        id: enshrouded
        name: Enshrouded
        world:
          folder: savegame
          marker: "*.ksd"
        """;

    private TestServices _services = null!;
    private Actor _owner = null!;
    private ServerOperations _operations = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedGameFiles Files => _services.Provider.GetRequiredService<SimulatedGameFiles>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
        _operations = _services.Provider.GetRequiredService<ServerOperations>();
        await _services.UseCatalogAsync([new CatalogFile("enshrouded.yaml", Enshrouded)]);
        await _services.StartContainerMonitorAsync();
        Files.AddFile($"{World}/today.ksd", 3000);
        Files.AddFile($"{Yesterday}/yesterday.ksd", 2000);
        Files.AddFile($"{Older}/older.ksd", 1000);
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Lists_the_world_and_its_undo_points_newest_first()
    {
        var server = await AdoptAsync(ContainerState.Running);

        var listed = (await ListAsync(_owner, server)).Value;

        listed.World.ShouldBe(World);
        listed.Size.ShouldBe(3000);
        listed.Points.ShouldBe([
            new UndoPoint(Yesterday, new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero), 2000),
            new UndoPoint(Older, new DateTimeOffset(2026, 12, 10, 18, 0, 0, TimeSpan.Zero), 1000),
        ]);
    }

    [Fact]
    public async Task A_game_without_a_world_yet_has_no_size()
    {
        var server = await AdoptAsync(ContainerState.Running);
        Files.Remove(World);

        (await ListAsync(_owner, server)).Value.Size.ShouldBeNull();
    }

    [Fact]
    public async Task Puts_an_undo_point_back_while_the_server_is_stopped_and_starts_it_again()
    {
        var server = await AdoptAsync(ContainerState.Running);

        (await RestoreAsync(_owner, server, Yesterday)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        Files.Files().ShouldBe(
            [$"{World}/yesterday.ksd", $"{Now}/today.ksd", $"{Older}/older.ksd"],
            ignoreOrder: true);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.WorldRestored);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Enshrouded");
        logged.Details.ShouldBe($"put back {Yesterday}; the world before is undo point {Now}");
    }

    [Fact]
    public async Task A_server_that_was_off_stays_off()
    {
        var server = await AdoptAsync(ContainerState.Exited);

        (await RestoreAsync(_owner, server, Older)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Exited);
        Files.Files().ShouldContain($"{World}/older.ksd");
    }

    [Fact]
    public async Task With_no_world_there_is_nothing_to_keep()
    {
        var server = await AdoptAsync(ContainerState.Exited);
        Files.Remove(World);

        (await RestoreAsync(_owner, server, Yesterday)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        Files.Files().ShouldBe([$"{World}/yesterday.ksd", $"{Older}/older.ksd"], ignoreOrder: true);
        (await LatestActivityAsync()).Details.ShouldBe($"put back {Yesterday}; there was no world before");
    }

    [Fact]
    public async Task If_the_undo_point_cannot_be_put_back_the_world_is_as_it_was_and_the_server_runs_again()
    {
        var server = await AdoptAsync(ContainerState.Running);
        Files.RefuseChangesTo(Yesterday);

        (await RestoreAsync(_owner, server, Yesterday)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        var failure = _operations.Find(server.Id)!.Failure!;
        failure.Code.ShouldBe("world-restores.not-put-back");
        failure.Message.ShouldStartWith($"Could not put back {Yesterday}, so the world is as it was: ");
        failure.Message.ShouldEndWith(" It was started again.");
        Files.Files().ShouldBe(
            [$"{World}/today.ksd", $"{Yesterday}/yesterday.ksd", $"{Older}/older.ksd"],
            ignoreOrder: true);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.WorldRestoreFailed);
        logged.Details.ShouldBe(failure.Message);
    }

    [Fact]
    public async Task Puts_back_only_an_undo_point_of_the_world()
    {
        var server = await AdoptAsync(ContainerState.Running);
        Files.AddFile("enshrouded/data/steamapps/appmanifest_2278520.acf");

        foreach (var folder in (string[])["enshrouded/data/steamapps", World, "enshrouded/data/savegame.backup-x", $"{Yesterday}/../../steamapps"])
        {
            (await RestoreAsync(_owner, server, folder)).Error.ShouldBe(GameDataErrors.NotAnUndoPoint(folder));
        }

        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        (await ActivityAsync()).ShouldNotContain(entry => entry.Action == ActivityAction.WorldRestored || entry.Action == ActivityAction.WorldRestoreFailed);
    }

    [Fact]
    public async Task Needs_the_Files_permission()
    {
        var server = await AdoptAsync(ContainerState.Running);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await GrantAsync(friend, server, ServerPermissions.All & ~ServerPermissions.Files);

        (await ListAsync(friend, server)).Error.ShouldBe(WorldRestoreErrors.NotAllowed("Enshrouded"));
        (await RestoreAsync(friend, server, Yesterday)).Error.ShouldBe(WorldRestoreErrors.NotAllowed("Enshrouded"));

        await GrantAsync(friend, server, ServerPermissions.Files);
        (await ListAsync(friend, server)).Succeeded.ShouldBeTrue();
        (await RestoreAsync(friend, server, Yesterday)).Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
        (await LatestActivityAsync()).ActorName.ShouldBe("anna");
    }

    [Fact]
    public async Task Refuses_a_server_whose_world_it_cannot_find()
    {
        var server = await AdoptAsync(ContainerState.Running, game: null);
        (await ListAsync(_owner, server)).Error.ShouldBe(WorldRestoreErrors.NoGame("Enshrouded"));

        await SetGameAsync(server, "enshrouded", null);
        (await ListAsync(_owner, server)).Error.ShouldBe(WorldRestoreErrors.NoDataFolder("Enshrouded"));

        await SetGameAsync(server, "enshrouded", "enshrouded/data");
        Files.IsAvailable = false;
        (await ListAsync(_owner, server)).Error.ShouldBe(GameDataErrors.NoGameData);
        (await RestoreAsync(_owner, server, Yesterday)).Error.ShouldBe(GameDataErrors.NoGameData);
    }

    [Fact]
    public async Task Puts_back_a_world_only_while_the_server_runs_or_is_stopped()
    {
        var server = await AdoptAsync(ContainerState.Running);
        _services.Containers.Remove("enshrouded");
        await Eventually.TrueAsync(() => !_services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("enshrouded"));

        (await RestoreAsync(_owner, server, Yesterday)).Error.ShouldBe(WorldRestoreErrors.NotNow("Enshrouded"));
        Files.Files().ShouldContain($"{World}/today.ksd");
    }

    [Fact]
    public async Task Waits_for_nothing_else_running_on_the_server()
    {
        var server = await AdoptAsync(ContainerState.Running, stopDuration: TimeSpan.FromSeconds(30));
        await using (var scope = _services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerControl>().StopAsync(_owner, server.Id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        (await RestoreAsync(_owner, server, Yesterday)).Error.ShouldBe(ServerErrors.Busy("Enshrouded", ServerOperation.Stop));
    }

    private async Task<ServerSummary> AdoptAsync(ContainerState state, string? game = "enshrouded", TimeSpan stopDuration = default)
    {
        _services.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = state,
            StopDuration = stopDuration,
        });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("enshrouded"));

        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Enshrouded", "enshrouded", Cancellation)).Value;
        if (game is not null)
        {
            await SetGameAsync(server, game, "enshrouded/data");
        }

        return server;
    }

    private async Task SetGameAsync(ServerSummary server, string game, string? folder)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, game, folder, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task GrantAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId!.Value, server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<Result<WorldUndoPoints>> ListAsync(Actor actor, ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<WorldRestores>().ListAsync(actor, server.Id, Cancellation);
    }

    private async Task<Result> RestoreAsync(Actor actor, ServerSummary server, string point)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<WorldRestores>().RestoreAsync(actor, server.Id, point, Cancellation);
    }

    private Task FinishedAsync(ServerSummary server) => Eventually.TrueAsync(() => _operations.Find(server.Id) is null);

    private async Task<ContainerState> StateOfAsync() =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == "enshrouded").State;

    private async Task<ActivityEntry> LatestActivityAsync() => (await ActivityAsync())[0];

    private Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation);
}
