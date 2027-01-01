using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Backups;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Schedules;

/// <summary>
/// Enshrouded, with its world in enshrouded/data/savegame, whose update deletes Steam's app
/// manifest, on a host whose clock is an hour ahead of UTC. Tests that back it up add a
/// folder of the backups folder to back it up to.
/// </summary>
public sealed class ServerSchedulerTests : IAsyncLifetime
{
    private const string World = "enshrouded/data/savegame";

    private const string Enshrouded = """
        schema: 2
        id: enshrouded
        name: Enshrouded
        world:
          folder: savegame
          marker: "*.ksd"
        update:
          - stop
          - delete: steamapps/appmanifest_*.acf
          - start
        """;

    private static readonly TimeZoneInfo _hostZone =
        TimeZoneInfo.CreateCustomTimeZone("GameDeck/Test", TimeSpan.FromHours(1), "(UTC+01:00) Test Time", "Test Standard Time");

    // The same, with summer time as in central Europe: an hour more from 02:00 on the last
    // Sunday in March until 03:00 on the last Sunday in October.
    private static readonly TimeZoneInfo _hostZoneWithSummerTime = TimeZoneInfo.CreateCustomTimeZone(
        "GameDeck/Test summer time",
        TimeSpan.FromHours(1),
        "(UTC+01:00) Test Time with summer time",
        "Test Standard Time",
        "Test Summer Time",
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue.Date,
                DateTime.MaxValue.Date,
                TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 5, DayOfWeek.Sunday),
                TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 5, DayOfWeek.Sunday)),
        ]);

    // 04:00 on the host's clock, the next day.
    private static readonly DateTimeOffset _four = new(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);

    private static FolderBackupLocation Ssd { get; } = new("gamedeck");

    private readonly TestSecretKey _key = new();
    private TestServices _services = null!;
    private Actor _owner = null!;
    private ServerOperations _operations = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private ServerScheduler Scheduler => _services.Provider.GetRequiredService<ServerScheduler>();

    private SimulatedGameFiles Files => _services.Provider.GetRequiredService<SimulatedGameFiles>();

    private SimulatedBackupStore Backups => _services.Provider.GetRequiredService<SimulatedBackupStore>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(_key.AddTo);
        _services.Time.SetLocalTimeZone(_hostZone);
        _owner = await _services.CreateOwnerAsync();
        _operations = _services.Provider.GetRequiredService<ServerOperations>();
        await _services.UseCatalogAsync([new CatalogFile("enshrouded.yaml", Enshrouded)]);
        await _services.StartContainerMonitorAsync();
        Files.AddFile($"{World}/world.ksd", 1024);
        Files.AddFile("enshrouded/data/steamapps/appmanifest_2278520.acf", 10);
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Does_nothing_for_a_server_without_a_schedule()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddDestinationAsync();
        _services.Time.SetUtcNow(_four);

        await Scheduler.TickAsync(Cancellation);

        _operations.Find(server.Id).ShouldBeNull();
        (await ScheduledAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Backs_the_server_up_once_in_each_of_its_hours()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddDestinationAsync();
        await ScheduleAsync(server, new ServerSchedule(BackupHour: 16, BackupEvery: 12, RestartHour: null));

        // 13:00, then 16:00 and 04:00 on the host's clock.
        await TickAtAsync(_services.Time.GetUtcNow(), server);
        await TickAtAsync(_four.AddHours(-12), server);
        await TickAtAsync(_four.AddHours(-12).AddMinutes(30), server);
        await TickAtAsync(_four, server);

        var made = await SnapshotsAsync();
        made.Select(backup => (backup.At, backup.Reason)).ShouldBe(
            [(_four, BackupReason.Scheduled), (_four.AddHours(-12), BackupReason.Scheduled)]);
        (await ScheduledAsync()).Select(entry => (entry.Action, entry.ActorName, entry.SubjectName)).ShouldBe(
            [(ActivityAction.ServerBackedUp, "Schedule", "Enshrouded"), (ActivityAction.ServerBackedUp, "Schedule", "Enshrouded")]);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task Restarts_a_running_server_and_leaves_a_stopped_one_stopped()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await ScheduleAsync(server, new ServerSchedule(BackupHour: null, BackupEvery: 24, RestartHour: 4));

        await TickAtAsync(_four, server);
        await using (var scope = _services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ServerControl>().StopAsync(_owner, server.Id, Cancellation)).Succeeded.ShouldBeTrue();
        }

        await FinishedAsync(server);
        await TickAtAsync(_four.AddDays(1), server);

        (await ScheduledAsync()).Select(entry => entry.Action).ShouldBe([ActivityAction.ServerRestarted]);
        (await StateOfAsync()).ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task Updates_the_game_in_its_hour_in_place_of_that_hours_backup_and_restart()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddDestinationAsync();
        await ScheduleAsync(server, new ServerSchedule(BackupHour: 4, BackupEvery: 24, RestartHour: 4, UpdateHour: 4));

        await TickAtAsync(_four, server);
        await TickAtAsync(_four.AddMinutes(30), server);

        var logged = (await ScheduledAsync()).ShouldHaveSingleItem();
        (logged.Action, logged.SubjectName).ShouldBe((ActivityAction.GameUpdated, "Enshrouded"));
        Files.Files().ShouldNotContain("enshrouded/data/steamapps/appmanifest_2278520.acf");
        (await SnapshotsAsync()).ShouldHaveSingleItem().Reason.ShouldBe(BackupReason.BeforeUpdate);
        (await StateOfAsync()).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task A_backup_stands_in_for_the_restart_of_its_hour()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await AddDestinationAsync();
        await ScheduleAsync(server, new ServerSchedule(BackupHour: 4, BackupEvery: 24, RestartHour: 4, UpdateHour: 5));

        await TickAtAsync(_four, server);
        await TickAtAsync(_four.AddMinutes(30), server);

        (await ScheduledAsync()).Select(entry => entry.Action).ShouldBe([ActivityAction.ServerBackedUp]);
    }

    [Fact]
    public async Task Updates_only_with_a_backup_destination_and_runs_the_next_job_of_the_hour_in_its_place()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await ScheduleAsync(server, new ServerSchedule(BackupHour: 4, BackupEvery: 24, RestartHour: 4, UpdateHour: 4));

        await TickAtAsync(_four, server);

        (await ScheduledAsync()).Select(entry => (entry.Action, entry.Details)).ShouldBe(
            [
                (ActivityAction.ServerRestarted, null),
                (ActivityAction.ServerBackupFailed, ServerBackupErrors.NoDestinations.Message),
                (ActivityAction.GameUpdateFailed, GameUpdateErrors.NoBackupDestination("Enshrouded").Message),
            ]);
        Files.Files().ShouldContain("enshrouded/data/steamapps/appmanifest_2278520.acf");
    }

    [Fact]
    public async Task Runs_a_job_once_in_its_hour_also_when_the_panel_restarts_during_it()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await ScheduleAsync(server, new ServerSchedule(BackupHour: null, BackupEvery: 24, RestartHour: 4));
        await TickAtAsync(_four, server);

        var restarted = ActivatorUtilities.CreateInstance<ServerScheduler>(_services.Provider);
        _services.Time.Advance(TimeSpan.FromMinutes(10));
        await restarted.TickAsync(Cancellation);

        _operations.Find(server.Id).ShouldBeNull();
        (await ScheduledAsync()).ShouldHaveSingleItem().Action.ShouldBe(ActivityAction.ServerRestarted);
    }

    [Fact]
    public async Task Logs_a_job_it_is_refused_as_failed_once()
    {
        var server = await AdoptAsync(ContainerState.Running);
        await ScheduleAsync(server, new ServerSchedule(BackupHour: 4, BackupEvery: 24, RestartHour: null));

        await TickAtAsync(_four, server);
        await TickAtAsync(_four.AddMinutes(1), server);

        var logged = (await ScheduledAsync()).ShouldHaveSingleItem();
        (logged.Action, logged.ActorName, logged.SubjectName, logged.Details).ShouldBe(
            (ActivityAction.ServerBackupFailed, "Schedule", "Enshrouded", ServerBackupErrors.NoDestinations.Message));
    }

    [Fact]
    public async Task Tries_again_while_something_else_runs_on_the_server()
    {
        var server = await AdoptAsync(ContainerState.Running, stopDuration: TimeSpan.FromMinutes(30));
        await AddDestinationAsync();
        await ScheduleAsync(server, new ServerSchedule(BackupHour: 4, BackupEvery: 24, RestartHour: null));
        await StopAtFourAsync(server);

        await Scheduler.TickAsync(Cancellation);
        (await ScheduledAsync()).ShouldBeEmpty();

        // Stopped after half an hour, it is backed up then.
        await TickAtAsync(_four.AddMinutes(31), server);

        (await SnapshotsAsync()).ShouldHaveSingleItem().At.ShouldBe(_four.AddMinutes(31));
        (await ScheduledAsync()).ShouldHaveSingleItem().Action.ShouldBe(ActivityAction.ServerBackedUp);
    }

    [Fact]
    public async Task Logs_a_job_that_could_not_begin_in_its_hour_as_failed()
    {
        var server = await AdoptAsync(ContainerState.Running, stopDuration: TimeSpan.FromHours(2));
        await ScheduleAsync(server, new ServerSchedule(BackupHour: null, BackupEvery: 24, RestartHour: 4));
        await StopAtFourAsync(server);

        await Scheduler.TickAsync(Cancellation);
        _services.Time.SetUtcNow(_four.AddMinutes(59));
        await Scheduler.TickAsync(Cancellation);
        (await ScheduledAsync()).ShouldBeEmpty();

        _services.Time.SetUtcNow(_four.AddHours(1));
        await Scheduler.TickAsync(Cancellation);

        var logged = (await ScheduledAsync()).ShouldHaveSingleItem();
        (logged.Action, logged.SubjectName, logged.Details).ShouldBe(
            (ActivityAction.ServerRestartFailed, "Enshrouded", ServerErrors.Busy("Enshrouded", ServerOperation.Stop).Message));
    }

    [Fact]
    public async Task Runs_an_hour_the_clocks_skip_an_hour_later_and_one_they_repeat_once()
    {
        _services.Time.SetLocalTimeZone(_hostZoneWithSummerTime);
        var server = await AdoptAsync(ContainerState.Running);
        await ScheduleAsync(server, new ServerSchedule(BackupHour: null, BackupEvery: 24, RestartHour: 2));

        // 2027-03-28: 01:59, then 03:00 in summer time.
        var forward = new DateTimeOffset(2027, 3, 28, 0, 59, 0, TimeSpan.Zero);
        await TickAtAsync(forward, server);
        (await ScheduledAsync()).ShouldBeEmpty();
        await TickAtAsync(forward.AddMinutes(1), server);
        (await ScheduledAsync()).Count.ShouldBe(1);

        // 2027-10-31: 02:00 in summer time, then 02:00 again, in winter time.
        var back = new DateTimeOffset(2027, 10, 31, 0, 0, 0, TimeSpan.Zero);
        await TickAtAsync(back, server);
        await TickAtAsync(back.AddHours(1), server);

        (await ScheduledAsync()).Select(entry => entry.OccurredAt).ShouldBe([back, forward.AddMinutes(1)]);
    }

    /// <summary>Ticks then, once what ran on the server has finished, and waits for what the tick began.</summary>
    private async Task TickAtAsync(DateTimeOffset at, ServerSummary server)
    {
        _services.Time.SetUtcNow(at);
        await FinishedAsync(server);
        await Scheduler.TickAsync(Cancellation);
        await FinishedAsync(server);
    }

    private async Task StopAtFourAsync(ServerSummary server)
    {
        _services.Time.SetUtcNow(_four);
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerControl>().StopAsync(_owner, server.Id, Cancellation)).Succeeded.ShouldBeTrue();

        // The stop begins in the background; its time runs from when it does.
        await Eventually.TrueAsync(() => _services.Containers.IsStopping(server.ContainerName));
    }

    private async Task<ServerSummary> AdoptAsync(ContainerState state, TimeSpan stopDuration = default)
    {
        _services.Containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = state,
            StopDuration = stopDuration,
        });
        await Eventually.TrueAsync(() => _services.Provider.GetRequiredService<ContainerMonitor>().Containers.ContainsKey("enshrouded"));

        await using var scope = _services.CreateScope();
        var server = (await scope.ServiceProvider.GetRequiredService<ServerManagement>().AdoptAsync(_owner, "Enshrouded", "enshrouded", Cancellation)).Value;
        (await scope.ServiceProvider.GetRequiredService<ServerGames>().SetAsync(_owner, server.Id, "enshrouded", "enshrouded/data", Cancellation)).Succeeded.ShouldBeTrue();
        return server;
    }

    private async Task AddDestinationAsync()
    {
        await using var scope = _services.CreateScope();
        var added = await scope.ServiceProvider.GetRequiredService<BackupDestinations>().AddAsync(_owner, "Second SSD", Ssd, "a password", Cancellation);
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
    }

    private async Task ScheduleAsync(ServerSummary server, ServerSchedule schedule)
    {
        await using var scope = _services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ServerSchedules>().SetAsync(_owner, server.Id, schedule, Cancellation)).Succeeded.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<BackupSnapshot>> SnapshotsAsync() =>
        (await Backups.ListAsync(new BackupRepository(Ssd, "a password"), server: null, Cancellation)).Value;

    private Task FinishedAsync(ServerSummary server) =>
        Eventually.TrueAsync(() => _operations.Find(server.Id) is not { IsRunning: true });

    private async Task<ContainerState> StateOfAsync() =>
        (await _services.Containers.ListAsync(Cancellation)).Single(container => container.Name == "enshrouded").State;

    /// <summary>What the schedules did, newest first.</summary>
    private async Task<IReadOnlyList<ActivityEntry>> ScheduledAsync() =>
        [.. (await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation)).Where(entry => entry.ActorName == ServerScheduler.ActorName)];
}
