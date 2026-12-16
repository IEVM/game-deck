using GameDeck.Core.Activity;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Updates;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Updates;

public sealed class UpdateMonitorTests : IAsyncLifetime
{
    private static readonly DateTimeOffset _reportedAt = new(2026, 12, 14, 11, 59, 0, TimeSpan.Zero);

    private readonly CancellationTokenSource _running = new();
    private TestServices _services = null!;
    private Task _monitoring = Task.CompletedTask;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedUpdater Updater => _services.Provider.GetRequiredService<SimulatedUpdater>();

    private UpdateMonitor Monitor => _services.Provider.GetRequiredService<UpdateMonitor>();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync();

    public async ValueTask DisposeAsync()
    {
        await _running.CancelAsync();
        await _monitoring;
        _running.Dispose();
        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Follows_the_updater_and_tells_whoever_listens()
    {
        var told = 0;
        Monitor.Changed += (_, _) => Interlocked.Increment(ref told);
        Start();

        var installing = Status(UpdateState.Installing, "Installing release 2026.12.17.1.");
        Updater.Status = installing;
        await PolledUntilAsync(() => Monitor.Status == installing);

        Volatile.Read(ref told).ShouldBe(1);
        (await ActivityAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Records_an_installed_release_once()
    {
        Updater.Status = Status(UpdateState.Done, "Updated from 2026.12.16.2 to 2026.12.17.1.");
        Start();
        await PolledUntilAsync(() => Monitor.Status is not null);

        // The same report read again, told apart by its message, is not recorded again.
        var again = Status(UpdateState.Done, "The same update.");
        Updater.Status = again;
        await PolledUntilAsync(() => Monitor.Status == again);

        var entry = (await ActivityAsync()).ShouldHaveSingleItem();
        entry.Action.ShouldBe(ActivityAction.UpdateInstalled);
        entry.OccurredAt.ShouldBe(_reportedAt);
        entry.ActorId.ShouldBeNull();
        entry.ActorName.ShouldBe(UpdateMonitor.ActorName);
        entry.SubjectName.ShouldBe("2026.12.17.1");
        entry.Details.ShouldBeNull();
    }

    [Fact]
    public async Task Tells_whoever_listens_once_the_outcome_is_recorded()
    {
        var told = new TaskCompletionSource<DateTimeOffset?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Monitor.Changed += (_, _) => told.TrySetResult(Updater.Recorded);
        Updater.Status = Status(UpdateState.Done, "Updated from 2026.12.16.2 to 2026.12.17.1.");

        Start();

        (await told.Task.WaitAsync(Eventually.Patience, Cancellation)).ShouldBe(_reportedAt);
    }

    [Theory]
    [InlineData(UpdateState.RolledBack, ActivityAction.UpdateRolledBack, null)]
    [InlineData(UpdateState.Refused, ActivityAction.UpdateRefused, "Release 2026.12.17.1 is not signed by GameDeck's release workflow; nothing was changed.")]
    [InlineData(UpdateState.Failed, ActivityAction.UpdateFailed, "Release 2026.12.17.1 could not be downloaded; nothing was changed.")]
    public async Task Records_how_an_update_ended_and_why(UpdateState state, ActivityAction action, string? details)
    {
        Updater.Status = Status(state, details ?? "Release 2026.12.17.1 did not start, so 2026.12.16.2 runs again.");
        Start();

        await PolledUntilAsync(() => Updater.Recorded == _reportedAt);

        var entry = (await ActivityAsync()).ShouldHaveSingleItem();
        entry.Action.ShouldBe(action);
        entry.Details.ShouldBe(details);
    }

    [Fact]
    public async Task Does_not_record_an_outcome_it_recorded_before_it_started()
    {
        // As after a rollback: the database is as before, but the updater still knows.
        Updater.Status = Status(UpdateState.RolledBack, "Release 2026.12.17.1 did not start.");
        await Updater.SetRecordedAsync(_reportedAt, Cancellation);
        var later = Status(UpdateState.Refused, "Release 2026.12.17.1 is not newer.", _reportedAt.AddMinutes(1));
        Start();

        await PolledUntilAsync(() => Monitor.Status is not null);
        (await ActivityAsync()).ShouldBeEmpty();

        Updater.Status = later;
        await PolledUntilAsync(() => Updater.Recorded == later.At);
        (await ActivityAsync()).ShouldHaveSingleItem().Action.ShouldBe(ActivityAction.UpdateRefused);
    }

    [Fact]
    public async Task Keeps_a_refused_request_short_enough_for_the_activity_log()
    {
        Updater.Status = new UpdaterStatus(UpdateState.Refused, new string('x', 1000), new string('y', 5000), _reportedAt);
        Start();

        await PolledUntilAsync(() => Updater.Recorded == _reportedAt);

        var entry = (await ActivityAsync()).ShouldHaveSingleItem();
        entry.SubjectName!.Length.ShouldBe(256);
        entry.Details!.Length.ShouldBe(2048);
    }

    [Fact]
    public async Task Does_nothing_without_an_updater()
    {
        Updater.IsAvailable = false;
        Updater.Status = Status(UpdateState.Done, "Updated.");

        await Monitor.RunAsync(Cancellation);

        Monitor.Status.ShouldBeNull();
        (await ActivityAsync()).ShouldBeEmpty();
    }

    private static UpdaterStatus Status(UpdateState state, string message, DateTimeOffset? at = null) =>
        new(state, "2026.12.17.1", message, at ?? _reportedAt);

    private void Start() => _monitoring = Monitor.RunAsync(_running.Token);

    // The monitor reads the updater once at the start and then every interval of the test's clock.
    private Task PolledUntilAsync(Func<bool> condition) =>
        Eventually.TrueAsync(() =>
        {
            _services.Time.Advance(UpdateMonitor.Interval);
            return condition();
        });

    private Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation);
}
