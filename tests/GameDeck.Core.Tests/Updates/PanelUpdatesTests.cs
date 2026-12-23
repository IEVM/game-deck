using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Updates;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Updates;

/// <summary>On a panel that runs release 2026.12.16.2.</summary>
public sealed class PanelUpdatesTests : IAsyncLifetime
{
    private static readonly ReleaseVersion _installed = Version("2026.12.16.2");
    private static readonly Uri _page = new("https://github.com/IEVM/game-deck/releases/tag/2026.12.17.1");

    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedUpdater Updater => _services.Provider.GetRequiredService<SimulatedUpdater>();

    private SimulatedReleaseFeed Releases => _services.Provider.GetRequiredService<SimulatedReleaseFeed>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(services => services.AddSingleton(new InstalledRelease(_installed)));
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync() => await _services.DisposeAsync();

    [Fact]
    public async Task The_owner_sees_the_newest_release_next_to_the_one_that_runs()
    {
        var latest = new Release(Version("2026.12.17.1"), _page, new DateTimeOffset(2026, 12, 17, 9, 30, 0, TimeSpan.Zero));
        Releases.Latest = latest;

        var check = (await WithAsync(updates => updates.CheckAsync(_owner, Cancellation))).Value;

        check.Installed.ShouldBe(_installed);
        check.Latest.ShouldBe(latest);
        check.IsNewer.ShouldBeTrue();
    }

    [Fact]
    public async Task The_newest_release_is_not_newer_once_it_runs()
    {
        Releases.Latest = new Release(_installed, _page, DateTimeOffset.UnixEpoch);

        var check = (await WithAsync(updates => updates.CheckAsync(_owner, Cancellation))).Value;

        check.IsNewer.ShouldBeFalse();
    }

    [Fact]
    public void Any_release_is_newer_than_a_build_that_is_not_a_release() =>
        new ReleaseCheck(null, new Release(Version("2026.01.01.1"), _page, DateTimeOffset.UnixEpoch)).IsNewer.ShouldBeTrue();

    [Fact]
    public async Task Says_so_when_the_releases_cannot_be_asked()
    {
        Releases.Latest = null;

        var check = await WithAsync(updates => updates.CheckAsync(_owner, Cancellation));

        check.Error.ShouldBe(UpdateErrors.FeedUnreachable);
    }

    [Fact]
    public async Task The_owner_asks_for_a_newer_release_and_the_activity_log_says_so()
    {
        var asked = await WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.1", Cancellation));

        asked.Succeeded.ShouldBeTrue();
        Updater.Requests.ShouldBe([Version("2026.12.17.1")]);

        var entry = (await ActivityAsync())[0];
        entry.Action.ShouldBe(ActivityAction.UpdateRequested);
        entry.ActorId.ShouldBe(_owner.UserId);
        entry.SubjectName.ShouldBe("2026.12.17.1");
    }

    [Fact]
    public async Task Says_so_when_the_request_cannot_reach_the_updater_and_the_activity_log_too()
    {
        Updater.Refusal = UpdateErrors.MayNotAsk;

        var asked = await WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.1", Cancellation));

        asked.Error.ShouldBe(UpdateErrors.MayNotAsk);
        Updater.Requests.ShouldBeEmpty();
        var activity = await ActivityAsync();
        activity.Take(2).Select(entry => entry.Action).ShouldBe([ActivityAction.UpdateFailed, ActivityAction.UpdateRequested]);
        activity[0].ActorId.ShouldBe(_owner.UserId);
        activity[0].SubjectName.ShouldBe("2026.12.17.1");
        activity[0].Details.ShouldBe(UpdateErrors.MayNotAsk.Message);
    }

    [Fact]
    public async Task A_friend_can_neither_check_nor_ask()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");
        Releases.Latest = new Release(Version("2026.12.17.1"), _page, DateTimeOffset.UnixEpoch);

        (await WithAsync(updates => updates.CheckAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(updates => updates.RequestAsync(friend, "2026.12.17.1", Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        Updater.Requests.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("2099.01.01.1-evil")]
    [InlineData("../../2026.12.17.1")]
    public async Task Refuses_what_is_not_a_release(string version) =>
        await RefusedAsync(version, UpdateErrors.NotARelease);

    [Theory]
    [InlineData("2026.12.16.2")]
    [InlineData("2026.12.16.1")]
    [InlineData("2025.12.31.9")]
    public async Task Refuses_a_release_that_is_not_newer(string version) =>
        await RefusedAsync(version, UpdateErrors.NotNewer(Version(version), _installed));

    [Theory]
    [InlineData(UpdateState.Verifying)]
    [InlineData(UpdateState.BackingUp)]
    [InlineData(UpdateState.Installing)]
    [InlineData(UpdateState.RollingBack)]
    public async Task Refuses_while_an_update_runs(UpdateState state)
    {
        Updater.Status = new UpdaterStatus(state, "2026.12.17.1", "Installing release 2026.12.17.1.", DateTimeOffset.UnixEpoch);

        await RefusedAsync("2026.12.17.2", UpdateErrors.Busy);
    }

    [Theory]
    [InlineData(UpdateState.Done)]
    [InlineData(UpdateState.RolledBack)]
    [InlineData(UpdateState.Refused)]
    [InlineData(UpdateState.Failed)]
    public async Task Asks_again_once_the_last_update_has_finished(UpdateState state)
    {
        Updater.Status = new UpdaterStatus(state, "2026.12.17.1", "It ended.", DateTimeOffset.UnixEpoch);

        (await WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.2", Cancellation))).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task Refuses_while_a_request_waits_for_the_updater()
    {
        // As asked on the host.
        await Updater.RequestAsync(Version("2026.12.17.1"), Cancellation);

        var asked = await WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.2", Cancellation));

        asked.Error.ShouldBe(UpdateErrors.Busy);
        Updater.Requests.ShouldBe([Version("2026.12.17.1")]);
    }

    [Fact]
    public async Task Of_two_requests_at_once_one_is_asked_for_and_the_other_refused()
    {
        var asked = await Task.WhenAll(
            WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.1", Cancellation)),
            WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.2", Cancellation)));

        asked.Count(result => result.Succeeded).ShouldBe(1);
        asked.Count(result => result.Error == UpdateErrors.Busy).ShouldBe(1);
        Updater.Requests.Count.ShouldBe(1);
        (await ActivityAsync()).Count(entry => entry.Action == ActivityAction.UpdateRequested).ShouldBe(1);
    }

    [Fact]
    public async Task Waits_for_a_server_to_finish_stopping_before_asking()
    {
        var saving = TimeSpan.FromSeconds(30);
        await _services.BeginSlowStopAsync(_owner, "minecraft", saving);

        var asking = WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.1", Cancellation));

        // The clock stays put once the game has stopped, so the request cannot run out of
        // time while it notices.
        await Eventually.TrueAsync(async () =>
        {
            var minecraft = (await _services.Containers.ListAsync(Cancellation)).Single();
            if (minecraft.State == ContainerState.Running)
            {
                _services.Time.Advance(saving);
            }

            return asking.IsCompleted;
        });

        (await asking).Succeeded.ShouldBeTrue();
        Updater.Requests.ShouldBe([Version("2026.12.17.1")]);
        (await ActivityAsync()).Select(entry => entry.Action).Take(2).ShouldBe([ActivityAction.UpdateRequested, ActivityAction.ServerStopped]);
    }

    [Fact]
    public async Task Refuses_when_a_server_takes_too_long_to_stop()
    {
        await _services.BeginSlowStopAsync(_owner, "minecraft", TimeSpan.FromDays(1));

        var asking = WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.1", Cancellation));
        await Eventually.TrueAsync(() =>
        {
            _services.Time.Advance(TimeSpan.FromSeconds(30));
            return asking.IsCompleted;
        });

        (await asking).Error.ShouldBe(UpdateErrors.ServersBusy);
        _services.Time.GetUtcNow().ShouldBeGreaterThanOrEqualTo(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero) + UpdateAdmission.ServerWait);
        Updater.Requests.ShouldBeEmpty();
        (await ActivityAsync()).ShouldNotContain(entry => entry.Action == ActivityAction.UpdateRequested);
    }

    [Fact]
    public async Task Refuses_without_an_updater()
    {
        Updater.IsAvailable = false;

        await RefusedAsync("2026.12.17.1", UpdateErrors.NoUpdater);
    }

    [Fact]
    public async Task The_schedule_is_off_until_the_owner_turns_it_on()
    {
        (await WithAsync(updates => updates.ScheduleAsync(_owner, Cancellation))).Value.ShouldBe(UpdateSchedule.Off);

        var schedule = new UpdateSchedule(Checks: true, Installs: true, InstallHour: 3);
        (await WithAsync(updates => updates.SetScheduleAsync(_owner, schedule, Cancellation))).Succeeded.ShouldBeTrue();

        (await WithAsync(updates => updates.ScheduleAsync(_owner, Cancellation))).Value.ShouldBe(schedule);
        var entry = (await ActivityAsync())[0];
        entry.Action.ShouldBe(ActivityAction.UpdateScheduleChanged);
        entry.ActorId.ShouldBe(_owner.UserId);
        entry.Details.ShouldBe("checks every hour, installs at 03:00");
    }

    [Fact]
    public async Task Setting_the_same_schedule_again_records_nothing()
    {
        (await WithAsync(updates => updates.SetScheduleAsync(_owner, UpdateSchedule.Off, Cancellation))).Succeeded.ShouldBeTrue();

        (await ActivityAsync()).ShouldNotContain(entry => entry.Action == ActivityAction.UpdateScheduleChanged);
    }

    [Theory]
    [InlineData(false, true, 4)]
    [InlineData(true, false, 24)]
    [InlineData(true, true, -1)]
    public async Task Refuses_a_schedule_that_cannot_be(bool checks, bool installs, int hour)
    {
        var set = await WithAsync(updates => updates.SetScheduleAsync(_owner, new UpdateSchedule(checks, installs, hour), Cancellation));

        set.Error.ShouldBe(UpdateErrors.InvalidSchedule);
        (await WithAsync(updates => updates.ScheduleAsync(_owner, Cancellation))).Value.ShouldBe(UpdateSchedule.Off);
    }

    [Fact]
    public async Task Installing_on_schedule_needs_an_updater_and_checking_does_not()
    {
        Updater.IsAvailable = false;

        (await WithAsync(updates => updates.SetScheduleAsync(_owner, new UpdateSchedule(true, true, 4), Cancellation)))
            .Error.ShouldBe(UpdateErrors.NoUpdater);
        (await WithAsync(updates => updates.SetScheduleAsync(_owner, new UpdateSchedule(true, false, 4), Cancellation)))
            .Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_friend_can_neither_see_nor_change_the_schedule()
    {
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await WithAsync(updates => updates.ScheduleAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(updates => updates.SetScheduleAsync(friend, new UpdateSchedule(true, false, 4), Cancellation)))
            .Error.ShouldBe(ServerErrors.OwnerOnly);
    }

    [Theory]
    [InlineData(false, false, 4, "off")]
    [InlineData(true, false, 4, "checks every hour")]
    [InlineData(true, true, 0, "checks every hour, installs at 00:00")]
    [InlineData(true, true, 23, "checks every hour, installs at 23:00")]
    public void A_schedule_says_itself_in_words(bool checks, bool installs, int hour, string words) =>
        new UpdateSchedule(checks, installs, hour).ToString().ShouldBe(words);

    [Fact]
    public async Task The_owner_sees_the_latest_updates_and_nothing_else()
    {
        var log = _services.Provider.GetRequiredService<IActivityLog>();
        var now = _services.Time.GetUtcNow();
        await log.RecordAsync(new ActivityEntry(now, ActivityAction.UpdateRefused, null, UpdateMonitor.ActorName, "2026.12.16.1"), Cancellation);
        await WithAsync(updates => updates.RequestAsync(_owner, "2026.12.17.1", Cancellation));
        await log.RecordAsync(new ActivityEntry(now, ActivityAction.ServerStarted, null, "anna", "Valheim"), Cancellation);
        await log.RecordAsync(new ActivityEntry(now, ActivityAction.UpdateInstalled, null, UpdateMonitor.ActorName, "2026.12.17.1"), Cancellation);
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        var history = (await WithAsync(updates => updates.HistoryAsync(_owner, 2, Cancellation))).Value;

        history.Select(entry => entry.Action).ShouldBe([ActivityAction.UpdateInstalled, ActivityAction.UpdateRequested]);
        (await WithAsync(updates => updates.HistoryAsync(friend, 2, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
    }

    [Fact]
    public async Task Says_which_release_runs_and_whether_there_is_an_updater()
    {
        await using var scope = _services.CreateScope();
        var updates = scope.ServiceProvider.GetRequiredService<PanelUpdates>();

        updates.Installed.ShouldBe(_installed);
        updates.HasUpdater.ShouldBeTrue();
        Updater.IsAvailable = false;
        updates.HasUpdater.ShouldBeFalse();
    }

    private async Task RefusedAsync(string version, Error error)
    {
        var asked = await WithAsync(updates => updates.RequestAsync(_owner, version, Cancellation));

        asked.Error.ShouldBe(error);
        Updater.Requests.ShouldBeEmpty();
        (await ActivityAsync()).ShouldNotContain(entry => entry.Action == ActivityAction.UpdateRequested);
    }

    private static ReleaseVersion Version(string text) =>
        ReleaseVersion.TryParse(text, out var version) ? version : throw new FormatException(text);

    private async Task<T> WithAsync<T>(Func<PanelUpdates, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<PanelUpdates>());
    }

    private Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, Cancellation);
}
