using GameDeck.Core.Updates;
using GameDeck.Playground.Updates;
using GameDeck.Simulation.Updates;
using GameDeck.Testing;
using Microsoft.Extensions.Time.Testing;

namespace GameDeck.Playground.Tests.Updates;

public sealed class RehearsedUpdatesTests : IAsyncLifetime
{
    private readonly SimulatedUpdater _updater = new();
    private readonly SimulatedReleaseFeed _releases = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 18, 30, 0, TimeSpan.Zero));
    private readonly RehearsedUpdates _rehearsal;

    public RehearsedUpdatesTests() => _rehearsal = new RehearsedUpdates(_updater, _releases, _time);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _rehearsal.StartAsync(Cancellation);

    public async ValueTask DisposeAsync()
    {
        await _rehearsal.StopAsync(CancellationToken.None);
        _rehearsal.Dispose();
    }

    [Fact]
    public void Todays_first_release_is_the_newest()
    {
        var latest = _releases.Latest.ShouldNotBeNull();

        latest.Version.ToString().ShouldBe("2026.12.17.1");
        latest.PublishedAt.ShouldBe(new DateTimeOffset(2026, 12, 17, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public async Task Each_update_takes_a_few_steps_and_ends_in_the_next_outcome()
    {
        UpdateState[] outcomes = [UpdateState.Done, UpdateState.RolledBack, UpdateState.Refused, UpdateState.Failed, UpdateState.Done];

        foreach (var outcome in outcomes)
        {
            await _updater.RequestAsync(_releases.Latest!.Version, Cancellation);

            // Checking first, and nothing more until time passes.
            await Eventually.TrueAsync(() => _updater.Status is { State: UpdateState.Verifying });
            await Eventually.TrueAsync(() =>
            {
                _time.Advance(RehearsedUpdates.Step);
                return _updater.Status!.IsFinished;
            });

            _updater.Status!.State.ShouldBe(outcome);
            _updater.Status.Version.ShouldBe("2026.12.17.1");
        }
    }
}
