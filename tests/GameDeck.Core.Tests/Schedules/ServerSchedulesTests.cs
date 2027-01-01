using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Schedules;

/// <summary>Enshrouded, whose world the panel knows, and Jellyfin, which runs no game.</summary>
public sealed class ServerSchedulesTests : IAsyncLifetime
{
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
    private ServerSummary _enshrouded = null!;
    private ServerSummary _jellyfin = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _owner = await _services.CreateOwnerAsync();
        await _services.UseCatalogAsync([new CatalogFile("enshrouded.yaml", Enshrouded)]);
        await _services.StartContainerMonitorAsync();
        _enshrouded = await AdoptAsync("Enshrouded", "enshrouded", game: "enshrouded");
        _jellyfin = await AdoptAsync("Jellyfin", "jellyfin", game: null);
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task One_with_the_configure_permission_sets_the_schedule_and_the_log_says_so()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await GrantAsync(friend, _enshrouded, ServerPermissions.Configure);
        var schedule = new ServerSchedule(BackupHour: 4, BackupEvery: 12, RestartHour: 5);

        (await WithAsync(schedules => schedules.SetAsync(friend, _enshrouded.Id, schedule, Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(schedules => schedules.SetAsync(friend, _enshrouded.Id, schedule, Cancellation))).Succeeded.ShouldBeTrue();

        (await WithAsync(schedules => schedules.FindAsync(friend, _enshrouded.Id, Cancellation))).Value.ShouldBe(schedule);
        var logged = await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(10, [ActivityAction.ServerScheduleChanged], Cancellation);
        logged.Select(entry => (entry.ActorName, entry.SubjectName, entry.Details)).ShouldBe(
            [("anna", "Enshrouded", "backs up every 12 hours from 04:00, restarts every day at 05:00")]);
    }

    [Fact]
    public async Task Is_refused_without_the_configure_permission()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        await GrantAsync(friend, _enshrouded, ServerPermissions.All & ~ServerPermissions.Configure);
        var refused = ServerErrors.NotAllowed("Enshrouded", ServerPermissions.Configure);

        (await WithAsync(schedules => schedules.FindAsync(friend, _enshrouded.Id, Cancellation))).Error.ShouldBe(refused);
        (await WithAsync(schedules => schedules.SetAsync(friend, _enshrouded.Id, new ServerSchedule(null, 24, 5), Cancellation))).Error.ShouldBe(refused);
        refused.Message.ShouldBe("You may not set the schedule of Enshrouded. The owner can allow it with the Configure permission.");
    }

    [Fact]
    public async Task Backs_up_only_a_server_whose_world_the_panel_knows()
    {
        (await WithAsync(schedules => schedules.SetAsync(_owner, _jellyfin.Id, new ServerSchedule(4, 24, null), Cancellation))).Error
            .ShouldBe(WorldRestoreErrors.NoGame("Jellyfin"));
        (await WithAsync(schedules => schedules.SetAsync(_owner, _jellyfin.Id, new ServerSchedule(null, 24, 5), Cancellation))).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task Updates_only_a_game_the_catalog_says_how_to_update()
    {
        (await WithAsync(schedules => schedules.SetAsync(_owner, _jellyfin.Id, new ServerSchedule(null, 24, null, UpdateHour: 3), Cancellation))).Error
            .ShouldBe(GameUpdateErrors.NoGame("Jellyfin"));
        (await WithAsync(schedules => schedules.SetAsync(_owner, _enshrouded.Id, new ServerSchedule(null, 24, null, UpdateHour: 3), Cancellation))).Error
            .ShouldBe(GameUpdateErrors.NoSteps("Enshrouded"));
    }

    [Fact]
    public async Task Refuses_a_schedule_that_is_not_one()
    {
        (await WithAsync(schedules => schedules.SetAsync(_owner, _enshrouded.Id, new ServerSchedule(4, 8, null), Cancellation))).Error
            .ShouldBe(ServerSchedules.Invalid);
        (await WithAsync(schedules => schedules.FindAsync(_owner, _enshrouded.Id, Cancellation))).Value.ShouldBe(ServerSchedule.Off);
    }

    private async Task<ServerSummary> AdoptAsync(string name, string container, string? game)
    {
        _services.Containers.Add(new SimulatedContainer(container, $"{container}:latest") { State = ContainerState.Running });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey(container));
        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, name, container, Cancellation)).Value;
        if (game is not null)
        {
            _services.Provider.GetRequiredService<SimulatedGameFiles>().AddFolder($"{container}/data");
            (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, game, $"{container}/data", Cancellation)).Succeeded.ShouldBeTrue();
        }

        return server;
    }

    private async Task GrantAsync(Actor friend, ServerSummary server, ServerPermissions permissions)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerAccess>().SetAsync(_owner, friend.UserId!.Value, server.Id, permissions, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<T> WithAsync<T>(Func<ServerSchedules, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ServerSchedules>());
    }
}
