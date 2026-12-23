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
/// Enshrouded, whose update deletes Steam's app manifest so its image downloads the game
/// again, with its world in enshrouded/data/savegame.
/// </summary>
public sealed class GameUpdatesTests : IAsyncLifetime
{
    private const string Ready = "[Session] Server is ready, waiting for players";
    private const string World = "enshrouded/data/savegame";

    private const string Enshrouded = """
        schema: 2
        id: enshrouded
        name: Enshrouded
        description: The dedicated server.
        world:
          folder: savegame
          marker: "*.ksd"
        update:
          - stop
          - delete: steamapps/appmanifest_*.acf
          - start
          - wait-for-log: Server is ready
        """;

    // A game whose manifest does not say how to update it.
    private const string Valheim = """
        schema: 1
        id: valheim
        name: Valheim
        description: The dedicated server.
        world:
          folder: worlds_local
          marker: "*.db"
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
        await _services.UseCatalogAsync([new CatalogFile("enshrouded.yaml", Enshrouded), new CatalogFile("valheim.yaml", Valheim)]);
        await _services.StartContainerMonitorAsync();
        Files.AddFile($"{World}/3ad85aea.ksd", 1000);
        Files.AddFile("enshrouded/data/steamapps/appmanifest_2278520.acf", 10);
        Files.AddFile("enshrouded/data/steamapps/libraryfolders.vdf", 10);
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task Updates_a_running_server_and_keeps_an_undo_point_of_its_world()
    {
        var server = await AdoptAsync(ContainerState.Running, startLog: ["[Session] Starting", Ready]);

        (await UpdateAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        Files.Files().ShouldBe(
            [
                "enshrouded/data/savegame.backup-20261214-120000/3ad85aea.ksd",
                "enshrouded/data/savegame/3ad85aea.ksd",
                "enshrouded/data/steamapps/libraryfolders.vdf",
            ],
            ignoreOrder: true);
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.GameUpdated);
        logged.ActorName.ShouldBe(TestAccounts.OwnerName);
        logged.SubjectName.ShouldBe("Enshrouded");
        logged.Details.ShouldBe("undo point enshrouded/data/savegame.backup-20261214-120000; deleted 1 file steamapps/appmanifest_*.acf");
    }

    [Fact]
    public async Task A_server_that_was_off_stays_off()
    {
        var server = await AdoptAsync(ContainerState.Exited);

        (await UpdateAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await StateOfAsync()).ShouldBe(ContainerState.Exited);
        Files.Files().ShouldNotContain("enshrouded/data/steamapps/appmanifest_2278520.acf");
        (await LatestActivityAsync()).Action.ShouldBe(ActivityAction.GameUpdated);
    }

    [Fact]
    public async Task Only_the_log_since_the_start_counts_and_waiting_ends_in_time()
    {
        // Said the last time it ran, a moment before the update; it says nothing once started again.
        var server = await AdoptAsync(ContainerState.Running);
        _services.Containers.WriteLog("enshrouded", Ready);
        _services.Time.Advance(TimeSpan.FromSeconds(1));

        (await UpdateAsync(_owner, server)).Succeeded.ShouldBeTrue();

        // Once it has made the undo point, the clock moves on until waiting gives up.
        await Eventually.TrueAsync(() => Files.Files().Any(file => file.StartsWith($"{World}.backup-", StringComparison.Ordinal)));
        await Eventually.TrueAsync(() =>
        {
            _services.Time.Advance(TimeSpan.FromMinutes(1));
            return _operations.Find(server.Id) is { IsRunning: false };
        });
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        var failure = _operations.Find(server.Id)!.Failure!;
        failure.Message.ShouldStartWith("Step 4, wait until the log says \u201cServer is ready\u201d, failed: The log did not say \u201cServer is ready\u201d within 15 minutes. It runs on.");
        failure.Message.ShouldEndWith("The undo point enshrouded/data/savegame.backup-20261214-120001 keeps the world as it was before.");
        var logged = await LatestActivityAsync();
        logged.Action.ShouldBe(ActivityAction.GameUpdateFailed);
        logged.Details.ShouldBe(failure.Message);
    }

    [Fact]
    public async Task A_failed_step_ends_the_update_and_starts_the_server_again()
    {
        var server = await AdoptAsync(ContainerState.Running, startLog: [Ready]);
        Files.RefuseChangesTo("enshrouded/data/steamapps");

        (await UpdateAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        var failure = _operations.Find(server.Id)!.Failure!;
        failure.Code.ShouldBe("game-updates.step-failed");
        failure.Message.ShouldStartWith("Step 2, delete steamapps/appmanifest_*.acf, failed: ");
        failure.Message.ShouldContain("It was started again. The undo point enshrouded/data/savegame.backup-20261214-120000");
        Files.Files().ShouldContain("enshrouded/data/steamapps/appmanifest_2278520.acf");
    }

    [Fact]
    public async Task Without_room_for_an_undo_point_nothing_changes_and_the_server_runs_again()
    {
        var server = await AdoptAsync(ContainerState.Running, startLog: [Ready]);
        Files.FreeSpace = UndoPoints.Reserve;

        (await UpdateAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await Eventually.TrueAsync(() => _operations.Find(server.Id) is { IsRunning: false });
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
        _operations.Find(server.Id)!.Failure!.Message.ShouldStartWith(
            $"Step 1, stop the server, failed: {GameDataErrors.NoRoom(World, 1000, UndoPoints.Reserve).Message} It was started again.");
        Files.Files().ShouldContain("enshrouded/data/steamapps/appmanifest_2278520.acf");
    }

    [Fact]
    public async Task A_game_without_a_world_yet_is_updated_without_an_undo_point()
    {
        var server = await AdoptAsync(ContainerState.Running, startLog: [Ready]);
        Files.Remove(World);

        (await UpdateAsync(_owner, server)).Succeeded.ShouldBeTrue();

        await FinishedAsync(server);
        (await LatestActivityAsync()).Details.ShouldBe($"no world in {World} to keep; deleted 1 file steamapps/appmanifest_*.acf");
    }

    [Fact]
    public async Task Needs_the_Stop_Restart_permission()
    {
        var server = await AdoptAsync(ContainerState.Running, startLog: [Ready]);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await UpdateAsync(friend, server)).Error.ShouldBe(GameUpdateErrors.NotAllowed("Enshrouded"));

        await GrantAsync(friend, server, ServerPermissions.StopRestart);
        (await UpdateAsync(friend, server)).Succeeded.ShouldBeTrue();
        await FinishedAsync(server);
        (await LatestActivityAsync()).ActorName.ShouldBe("anna");
    }

    [Fact]
    public async Task Refuses_what_it_cannot_update()
    {
        var server = await AdoptAsync(ContainerState.Running, game: null);
        (await UpdateAsync(_owner, server)).Error.ShouldBe(GameUpdateErrors.NoGame("Enshrouded"));

        await SetGameAsync(server, "valheim", "enshrouded/data");
        (await UpdateAsync(_owner, server)).Error.ShouldBe(GameUpdateErrors.NoSteps("Valheim"));

        await SetGameAsync(server, "enshrouded", null);
        (await UpdateAsync(_owner, server)).Error.ShouldBe(GameUpdateErrors.NoDataFolder("Enshrouded"));

        await SetGameAsync(server, "enshrouded", "enshrouded/data");
        _services.Containers.Remove("enshrouded");
        await Eventually.TrueAsync(() => !_services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("enshrouded"));
        (await UpdateAsync(_owner, server)).Error.ShouldBe(GameUpdateErrors.NotNow("Enshrouded"));
        (await ActivityAsync()).ShouldNotContain(entry => entry.Action == ActivityAction.GameUpdated || entry.Action == ActivityAction.GameUpdateFailed);
    }

    [Fact]
    public async Task Waits_for_nothing_else_running_on_the_server()
    {
        var server = await AdoptAsync(ContainerState.Running, startLog: [Ready], stopDuration: TimeSpan.FromSeconds(30));
        await using (var scope = _services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerControl>().StopAsync(_owner, server.Id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        (await UpdateAsync(_owner, server)).Error.ShouldBe(ServerErrors.Busy("Enshrouded", ServerOperation.Stop));
    }

    private async Task<ServerSummary> AdoptAsync(
        ContainerState state,
        IReadOnlyList<string>? startLog = null,
        string? game = "enshrouded",
        TimeSpan stopDuration = default)
    {
        _services.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = state,
            StartLog = startLog ?? [],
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

    private async Task<Result> UpdateAsync(Actor actor, ServerSummary server)
    {
        await using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameUpdates>().UpdateAsync(actor, server.Id, Cancellation);
    }

    private Task FinishedAsync(ServerSummary server) => Eventually.TrueAsync(() => _operations.Find(server.Id) is null);

    private async Task<ContainerState> StateOfAsync() =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == "enshrouded").State;

    private async Task<ActivityEntry> LatestActivityAsync() => (await ActivityAsync())[0];

    private Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation);
}
