using GameDeck.Core.Activity;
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
    public async Task Refuses_without_an_updater()
    {
        Updater.IsAvailable = false;

        await RefusedAsync("2026.12.17.1", UpdateErrors.NoUpdater);
    }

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
