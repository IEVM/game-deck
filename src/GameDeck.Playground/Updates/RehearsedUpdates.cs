using System.Globalization;
using System.Threading.Channels;
using GameDeck.Core;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Updates;

namespace GameDeck.Playground.Updates;

/// <summary>
/// Plays the updater in the playground, which installs nothing. Today's first release is
/// the newest. Each request goes through the steps of an update, a few seconds each, and
/// ends in the next outcome in turn: installed, rolled back, refused, failed. So every
/// state of the updates page can be tried.
/// </summary>
public sealed class RehearsedUpdates(SimulatedUpdater updater, SimulatedReleaseFeed releases, TimeProvider time) : BackgroundService
{
    /// <summary>How long each step of an update takes.</summary>
    public static readonly TimeSpan Step = TimeSpan.FromSeconds(3);

    private readonly Channel<ReleaseVersion> _requests = Channel.CreateUnbounded<ReleaseVersion>();
    private int _updates;

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        var today = new DateTimeOffset(time.GetUtcNow().UtcDateTime.Date, TimeSpan.Zero);
        if (ReleaseVersion.TryParse(today.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture) + ".1", out var latest))
        {
            releases.Latest = new Release(latest, new Uri("https://github.com/IEVM/game-deck/releases"), today);
        }

        updater.Requested += OnRequested;
        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        updater.Requested -= OnRequested;
        _requests.Writer.TryComplete();
        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var version in _requests.Reader.ReadAllAsync(stoppingToken))
        {
            await PlayAsync(version, stoppingToken);
        }
    }

    private void OnRequested(object? sender, ReleaseVersion version) => _requests.Writer.TryWrite(version);

    // The messages are the real updater's, from updater.sh.
    private async Task PlayAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        var installed = PanelVersion.Current;
        await ReportAsync(UpdateState.Verifying, $"Checking release {version}.");
        switch (_updates++ % 4)
        {
            case 0:
                await ReportAsync(UpdateState.BackingUp, $"Backing up the panel's data before updating from {installed} to {version}.");
                await ReportAsync(UpdateState.Installing, $"Installing release {version}.");
                Report(UpdateState.Done, $"Updated from {installed} to {version}.");
                break;
            case 1:
                await ReportAsync(UpdateState.BackingUp, $"Backing up the panel's data before updating from {installed} to {version}.");
                await ReportAsync(UpdateState.Installing, $"Installing release {version}.");
                await ReportAsync(UpdateState.RollingBack, $"Release {version} did not start or did not work; going back to {installed}.");
                Report(UpdateState.RolledBack, $"Release {version} did not start or did not work, so {installed} runs again, with its data from the backup.");
                break;
            case 2:
                Report(UpdateState.Refused, $"Release {version} is not signed by GameDeck's release workflow; nothing was changed.");
                break;
            default:
                Report(UpdateState.Failed, $"Release {version} could not be downloaded; nothing was changed.");
                break;
        }

        async Task ReportAsync(UpdateState state, string message)
        {
            Report(state, message);
            await Task.Delay(Step, time, cancellationToken);
        }

        void Report(UpdateState state, string message) =>
            updater.Status = new UpdaterStatus(state, version.ToString(), message, time.GetUtcNow());
    }
}
