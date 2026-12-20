using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Catalog;
using GameDeck.Simulation.Updates;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

namespace GameDeck.Core.Tests.Updates;

/// <summary>
/// On a panel that runs release 2026.12.16.2, on a host whose clock is an hour ahead of UTC,
/// from 2026-12-14 13:00 on that clock.
/// </summary>
public sealed class UpdateSchedulerTests : IAsyncLifetime
{
    private static readonly ReleaseVersion _installed = Version("2026.12.16.2");
    private static readonly Release _newer = Released("2026.12.17.1");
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
    private static readonly DateTimeOffset _installHour = new(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);

    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private UpdateScheduler Scheduler => _services.Provider.GetRequiredService<UpdateScheduler>();

    private SimulatedReleaseFeed Releases => _services.Provider.GetRequiredService<SimulatedReleaseFeed>();

    private SimulatedUpdater Updater => _services.Provider.GetRequiredService<SimulatedUpdater>();

    public async ValueTask InitializeAsync()
    {
        _services = await StartAsync();
        _services.Time.SetLocalTimeZone(_hostZone);
        Releases.Latest = _newer;
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    private FakeLogCollector Logs => _services.Provider.GetFakeLogCollector();

    [Fact]
    public async Task Does_nothing_until_the_owner_sets_a_schedule()
    {
        _services.Time.SetUtcNow(_installHour);

        await Scheduler.TickAsync(Cancellation);

        Releases.Asked.ShouldBe(0);
        Scheduler.Latest.ShouldBeNull();
        Updater.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Checks_for_the_newest_release_every_hour()
    {
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4));

        var first = _services.Time.GetUtcNow();
        await Scheduler.TickAsync(Cancellation);
        Scheduler.Latest.ShouldBe(new ReleaseCheck(_installed, _newer));
        Scheduler.CheckedAt.ShouldBe(first);

        _services.Time.Advance(UpdateScheduler.CheckInterval - TimeSpan.FromSeconds(1));
        await Scheduler.TickAsync(Cancellation);
        Releases.Asked.ShouldBe(1);

        _services.Time.Advance(TimeSpan.FromSeconds(1));
        await Scheduler.TickAsync(Cancellation);
        Releases.Asked.ShouldBe(2);
        Scheduler.CheckedAt.ShouldBe(first + UpdateScheduler.CheckInterval);
    }

    [Fact]
    public async Task Checks_for_the_newest_catalog_in_the_same_hour_which_then_waits_for_the_owner()
    {
        var catalog = _services.Provider.GetRequiredService<SimulatedCatalogFeed>();
        var store = _services.Provider.GetRequiredService<ICatalogStore>();
        catalog.Publish("2026.12.19.1", SampleCatalog.Manifests());

        await Scheduler.TickAsync(Cancellation);
        (await store.FindAsync(CatalogVersionState.Waiting, Cancellation)).ShouldBeNull();

        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4));
        await Scheduler.TickAsync(Cancellation);
        (await store.FindAsync(CatalogVersionState.Waiting, Cancellation)).ShouldNotBeNull().Release.ShouldBe(catalog.Latest);

        var newer = catalog.Publish("2026.12.19.2", SampleCatalog.Manifests());
        _services.Time.Advance(UpdateScheduler.CheckInterval - TimeSpan.FromSeconds(1));
        await Scheduler.TickAsync(Cancellation);
        (await store.FindAsync(CatalogVersionState.Waiting, Cancellation))!.Release.Version.ShouldNotBe(newer.Version);

        _services.Time.Advance(TimeSpan.FromSeconds(1));
        await Scheduler.TickAsync(Cancellation);
        (await store.FindAsync(CatalogVersionState.Waiting, Cancellation))!.Release.ShouldBe(newer);
        (await store.FindAsync(CatalogVersionState.InUse, Cancellation)).ShouldBeNull();
    }

    [Fact]
    public async Task Tells_whoever_listens_after_each_check_that_worked()
    {
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4));
        var told = 0;
        Scheduler.Changed += (_, _) => told++;

        await Scheduler.TickAsync(Cancellation);
        await Scheduler.TickAsync(Cancellation);
        told.ShouldBe(1);

        var newest = Released("2026.12.18.1");
        Releases.Latest = newest;
        await CheckedAgainAsync();
        told.ShouldBe(2);
        Scheduler.Latest.ShouldBe(new ReleaseCheck(_installed, newest));

        Releases.Latest = null;
        await CheckedAgainAsync();
        told.ShouldBe(2);
    }

    [Fact]
    public async Task Keeps_the_newest_release_it_knew_while_GitHub_cannot_be_asked_and_asks_again_an_hour_later()
    {
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4));
        await Scheduler.TickAsync(Cancellation);

        var checkedAt = Scheduler.CheckedAt;
        Releases.Latest = null;
        await CheckedAgainAsync();
        Scheduler.Latest.ShouldBe(new ReleaseCheck(_installed, _newer));
        Scheduler.CheckedAt.ShouldBe(checkedAt);

        await Scheduler.TickAsync(Cancellation);
        Releases.Asked.ShouldBe(2);
        Logs.GetSnapshot().ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);

        await CheckedAgainAsync();
        Releases.Asked.ShouldBe(3);
    }

    [Fact]
    public async Task Forgets_the_newest_release_when_checks_are_turned_off_and_checks_at_once_when_turned_on()
    {
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4));
        await Scheduler.TickAsync(Cancellation);
        var told = 0;
        Scheduler.Changed += (_, _) => told++;

        await ScheduleAsync(UpdateSchedule.Off);
        await Scheduler.TickAsync(Cancellation);
        Scheduler.Latest.ShouldBeNull();
        Scheduler.CheckedAt.ShouldBeNull();
        told.ShouldBe(1);

        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4));
        await Scheduler.TickAsync(Cancellation);
        Releases.Asked.ShouldBe(2);
        Scheduler.Latest.ShouldNotBeNull();
    }

    [Fact]
    public async Task Installs_a_newer_release_in_the_owners_hour_on_the_hosts_clock()
    {
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));

        // 13:00 and 03:59 on the host's clock; 04:00 is 03:00 UTC.
        await Scheduler.TickAsync(Cancellation);
        _services.Time.SetUtcNow(_installHour - TimeSpan.FromMinutes(1));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBeEmpty();

        _services.Time.SetUtcNow(_installHour);
        await Scheduler.TickAsync(Cancellation);

        Updater.Requests.ShouldBe([_newer.Version]);
        var entry = (await ActivityAsync()).ShouldHaveSingleItem();
        entry.Action.ShouldBe(ActivityAction.UpdateRequested);
        entry.OccurredAt.ShouldBe(_installHour);
        entry.ActorId.ShouldBeNull();
        entry.ActorName.ShouldBe(UpdateScheduler.ActorName);
        entry.SubjectName.ShouldBe("2026.12.17.1");
    }

    [Fact]
    public async Task Asks_once_a_day()
    {
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour);
        await Scheduler.TickAsync(Cancellation);

        // The updater has taken the request, but this panel goes on running the release
        // before. The hour is not over, but today is done.
        Updater.Status = new UpdaterStatus(UpdateState.Done, _newer.Version.ToString(), "Updated.", DateTimeOffset.UnixEpoch);
        _services.Time.Advance(TimeSpan.FromMinutes(59));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.Count.ShouldBe(1);

        _services.Time.SetUtcNow(_installHour.AddDays(1));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Installs_in_the_hour_after_when_the_clocks_go_forward_over_the_owners_hour()
    {
        _services.Time.SetLocalTimeZone(_hostZoneWithSummerTime);
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 2));

        // On 28 March 2027, 01:59 on the host's clock is followed by 03:00.
        _services.Time.SetUtcNow(new DateTimeOffset(2027, 3, 28, 0, 59, 0, TimeSpan.Zero));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBeEmpty();

        _services.Time.SetUtcNow(new DateTimeOffset(2027, 3, 28, 1, 0, 0, TimeSpan.Zero));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBe([_newer.Version]);

        // The next day, 03:00 is not the owner's hour; 02:00 is again.
        Updater.Status = new UpdaterStatus(UpdateState.Done, _newer.Version.ToString(), "Updated.", DateTimeOffset.UnixEpoch);
        _services.Time.SetUtcNow(new DateTimeOffset(2027, 3, 29, 1, 0, 0, TimeSpan.Zero));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.Count.ShouldBe(1);

        _services.Time.SetUtcNow(new DateTimeOffset(2027, 3, 30, 0, 0, 0, TimeSpan.Zero));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Asks_once_when_the_clocks_go_back_through_the_owners_hour()
    {
        _services.Time.SetLocalTimeZone(_hostZoneWithSummerTime);
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 2));

        // On 31 October 2027, 02:00 to 02:59 on the host's clock come twice.
        _services.Time.SetUtcNow(new DateTimeOffset(2027, 10, 31, 0, 0, 0, TimeSpan.Zero));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBe([_newer.Version]);

        Updater.Status = new UpdaterStatus(UpdateState.Done, _newer.Version.ToString(), "Updated.", DateTimeOffset.UnixEpoch);
        _services.Time.SetUtcNow(new DateTimeOffset(2027, 10, 31, 1, 0, 0, TimeSpan.Zero));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Does_not_install_a_release_that_is_not_newer()
    {
        Releases.Latest = Released("2026.12.16.2");
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour);

        await Scheduler.TickAsync(Cancellation);

        Scheduler.Latest.ShouldNotBeNull();
        Updater.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Installs_a_release_that_comes_out_during_the_hour()
    {
        Releases.Latest = Released("2026.12.16.2");
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour - TimeSpan.FromMinutes(30));
        await Scheduler.TickAsync(Cancellation);
        _services.Time.SetUtcNow(_installHour);
        await Scheduler.TickAsync(Cancellation);

        Releases.Latest = _newer;
        _services.Time.SetUtcNow(_installHour + TimeSpan.FromMinutes(30));
        await Scheduler.TickAsync(Cancellation);

        Updater.Requests.ShouldBe([_newer.Version]);
    }

    [Fact]
    public async Task Only_checks_when_installing_is_off()
    {
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour);

        await Scheduler.TickAsync(Cancellation);

        Scheduler.Latest.ShouldNotBeNull();
        Updater.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(UpdateState.RolledBack, false)]
    [InlineData(UpdateState.Refused, false)]
    [InlineData(UpdateState.Refused, true)]
    [InlineData(UpdateState.Failed, false)]
    public async Task Does_not_ask_again_for_a_release_whose_last_update_did_not_install_it(UpdateState state, bool changedNothing)
    {
        Updater.Status = new UpdaterStatus(state, "2026.12.17.1", "It did not work.", DateTimeOffset.UnixEpoch, changedNothing);
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour);

        await Scheduler.TickAsync(Cancellation);
        _services.Time.Advance(UpdateScheduler.Tick);
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBeEmpty();
        Logs.GetSnapshot().ShouldHaveSingleItem().Message.ShouldBe(
            $"The schedule does not ask for release 2026.12.17.1 again, as its last update ended {state}");

        // A newer release than the one that did not work is asked for the next day.
        Releases.Latest = Released("2026.12.18.1");
        _services.Time.SetUtcNow(_installHour.AddDays(1));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBe([Version("2026.12.18.1")]);
    }

    [Fact]
    public async Task Asks_again_the_next_day_for_a_release_whose_update_failed_without_changing_anything()
    {
        // As when it could not be downloaded.
        Updater.Status = new UpdaterStatus(
            UpdateState.Failed, "2026.12.17.1", "Release 2026.12.17.1 could not be downloaded; nothing was changed.", DateTimeOffset.UnixEpoch, ChangedNothing: true);
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour);

        await Scheduler.TickAsync(Cancellation);
        _services.Time.Advance(UpdateScheduler.Tick);
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBe([_newer.Version]);
        Logs.GetSnapshot().ShouldHaveSingleItem().Message.ShouldBe(
            "The schedule asks for release 2026.12.17.1 again, as its last update failed without changing anything");

        // It failed the same way again.
        Updater.Status = Updater.Status with { At = DateTimeOffset.UnixEpoch.AddHours(1) };
        _services.Time.SetUtcNow(_installHour.AddDays(1));
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBe([_newer.Version, _newer.Version]);
    }

    [Fact]
    public async Task Asks_again_for_a_release_that_installed_before()
    {
        // As when the owner went back to the older release by hand.
        Updater.Status = new UpdaterStatus(UpdateState.Done, "2026.12.17.1", "Updated.", DateTimeOffset.UnixEpoch);
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour);

        await Scheduler.TickAsync(Cancellation);

        Updater.Requests.ShouldBe([_newer.Version]);
    }

    [Fact]
    public async Task Asks_again_while_in_the_hour_when_another_update_was_running()
    {
        Updater.Status = new UpdaterStatus(UpdateState.Installing, "2026.12.17.1", "Installing.", DateTimeOffset.UnixEpoch);
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour);
        await Scheduler.TickAsync(Cancellation);
        Updater.Requests.ShouldBeEmpty();

        Updater.Status = Updater.Status with { State = UpdateState.Done, Version = "2026.12.16.9" };
        _services.Time.Advance(UpdateScheduler.Tick);
        await Scheduler.TickAsync(Cancellation);

        Updater.Requests.ShouldBe([_newer.Version]);
    }

    [Fact]
    public async Task Asks_again_while_in_the_hour_when_a_server_was_stopping()
    {
        var owner = await _services.CreateOwnerAsync();
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: true, InstallHour: 4));
        _services.Time.SetUtcNow(_installHour);
        var saving = TimeSpan.FromMinutes(30);
        await _services.BeginSlowStopAsync(owner, "minecraft", saving);

        var ticking = Scheduler.TickAsync(Cancellation);
        await Eventually.TrueAsync(() =>
        {
            _services.Time.Advance(TimeSpan.FromSeconds(30));
            return ticking.IsCompleted;
        });
        await ticking;
        Updater.Requests.ShouldBeEmpty();

        _services.Time.Advance(saving);
        await Scheduler.TickAsync(Cancellation);

        Updater.Requests.ShouldBe([_newer.Version]);
    }

    [Fact]
    public async Task Runs_every_tick_until_stopped()
    {
        await ScheduleAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4));
        using var running = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var run = Scheduler.RunAsync(running.Token);
        await Eventually.TrueAsync(() => Scheduler.Latest is not null);
        Logs.GetSnapshot()[0].Message.ShouldBe("The update schedule follows the host's clock: (UTC+01:00) Test Time");

        // Turned off, the next tick forgets the release, well before the next check.
        var turnedOff = _services.Time.GetUtcNow();
        await ScheduleAsync(UpdateSchedule.Off);
        await Eventually.TrueAsync(() =>
        {
            _services.Time.Advance(UpdateScheduler.Tick);
            return Scheduler.Latest is null;
        });
        (_services.Time.GetUtcNow() - turnedOff).ShouldBeLessThan(UpdateScheduler.CheckInterval);

        await running.CancelAsync();
        await run;
    }

    [Fact]
    public async Task Keeps_running_when_a_tick_fails_and_says_so_once_each_time()
    {
        var store = new BreakableScheduleStore { IsBroken = true };
        await using var services = await StartAsync(collection => collection.AddSingleton<IUpdateScheduleStore>(store));
        services.Provider.GetRequiredService<SimulatedReleaseFeed>().Latest = _newer;
        var scheduler = services.Provider.GetRequiredService<UpdateScheduler>();
        var logs = services.Provider.GetFakeLogCollector();
        using var running = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var run = scheduler.RunAsync(running.Token);

        await Eventually.TrueAsync(() =>
        {
            services.Time.Advance(UpdateScheduler.Tick);
            return store.Read >= 3;
        });
        Warnings(logs).ShouldHaveSingleItem().Exception.ShouldBeOfType<InvalidOperationException>();

        store.IsBroken = false;
        await store.SetAsync(new UpdateSchedule(Checks: true, Installs: false, InstallHour: 4), Cancellation);
        await Eventually.TrueAsync(() =>
        {
            services.Time.Advance(UpdateScheduler.Tick);
            return scheduler.Latest is not null;
        });

        store.IsBroken = true;
        var read = store.Read;
        await Eventually.TrueAsync(() =>
        {
            services.Time.Advance(UpdateScheduler.Tick);
            return store.Read >= read + 3;
        });

        await running.CancelAsync();
        await run;
        Warnings(logs).Count.ShouldBe(2);
    }

    private static Task<TestServices> StartAsync(Action<IServiceCollection>? configure = null) =>
        TestServices.StartAsync(services =>
        {
            services.AddSingleton(new InstalledRelease(_installed));
            services.AddFakeLogging(logs => logs.FilteredCategories.Add(typeof(UpdateScheduler).FullName!));
            configure?.Invoke(services);
        });

    private static IReadOnlyList<FakeLogRecord> Warnings(FakeLogCollector logs) =>
        [.. logs.GetSnapshot().Where(record => record.Level == LogLevel.Warning)];

    private Task ScheduleAsync(UpdateSchedule schedule) =>
        _services.Provider.GetRequiredService<IUpdateScheduleStore>().SetAsync(schedule, Cancellation);

    private async Task CheckedAgainAsync()
    {
        _services.Time.Advance(UpdateScheduler.CheckInterval);
        await Scheduler.TickAsync(Cancellation);
    }

    private Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation);

    private static Release Released(string version) =>
        new(Version(version), new Uri($"https://github.com/IEVM/game-deck/releases/tag/{version}"), DateTimeOffset.UnixEpoch);

    private static ReleaseVersion Version(string text) =>
        ReleaseVersion.TryParse(text, out var version) ? version : throw new FormatException(text);

    /// <summary>A schedule in memory that fails to be read while broken, as a database might.</summary>
    private sealed class BreakableScheduleStore : IUpdateScheduleStore
    {
        private volatile UpdateSchedule? _schedule;
        private volatile bool _broken;
        private int _read;

        public bool IsBroken
        {
            get => _broken;
            set => _broken = value;
        }

        /// <summary>How often it was read, broken or not.</summary>
        public int Read => Volatile.Read(ref _read);

        public Task<UpdateSchedule?> FindAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _read);
            return _broken
                ? Task.FromException<UpdateSchedule?>(new InvalidOperationException("The database is gone."))
                : Task.FromResult(_schedule);
        }

        public Task SetAsync(UpdateSchedule schedule, CancellationToken cancellationToken = default)
        {
            _schedule = schedule;
            return Task.CompletedTask;
        }
    }
}
