using GameDeck.Core.Activity;
using GameDeck.Core.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Backups;

/// <summary>
/// Looks after the backup destinations once a week while the panel runs: on Sunday from
/// <see cref="Hour"/> on the host's clock, or as soon as it runs after that on the Sunday,
/// it prunes each destination that is not paused, deleting the data of the backups
/// forgotten since, and then checks it (<see cref="BackupCheckRun"/>). The activity log
/// says how each went. Backups made meanwhile wait for the prune of their destination to
/// finish.
/// </summary>
public sealed partial class BackupMaintenance(
    IServiceScopeFactory scopes,
    IBackupStore backups,
    BackupCheckRun checks,
    IActivityLog activity,
    TimeProvider time,
    ILogger<BackupMaintenance> logger)
{
    /// <summary>How often the clock is looked at.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    /// <summary>The day of the week it runs.</summary>
    public const DayOfWeek Day = DayOfWeek.Sunday;

    /// <summary>The hour on the host's clock from which it runs.</summary>
    public const int Hour = 4;

    /// <summary>The name the activity log gives it, as it gives the update schedule.</summary>
    public const string ActorName = UpdateScheduler.ActorName;

    private DateOnly? _ranOn;
    private bool _failing;

    /// <summary>Looks at the clock every <see cref="Tick"/> until cancelled, starting at once.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await TickAsync(cancellationToken);
                _failing = false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Logged once until a tick works again, not every minute.
                if (!_failing)
                {
                    LogTickFailed(logger, exception);
                    _failing = true;
                }
            }

            try
            {
                await Task.Delay(Tick, time, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>What <see cref="RunAsync"/> does every <see cref="Tick"/>: looks after the destinations, if it is time.</summary>
    public async Task TickAsync(CancellationToken cancellationToken = default)
    {
        var local = time.GetLocalNow();
        var today = DateOnly.FromDateTime(local.DateTime);
        if (local.DayOfWeek != Day || local.Hour < Hour || _ranOn == today)
        {
            return;
        }

        // Once on the day, also when it fails: the next try is next week's.
        _ranOn = today;
        IReadOnlyList<BackupTarget> destinations;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var loaded = await scope.ServiceProvider.GetRequiredService<BackupTargets>().LoadAsync(withPaused: false, cancellationToken);
            if (!loaded.Succeeded)
            {
                LogNoDestinations(logger, loaded.Error.Message);
                return;
            }

            destinations = loaded.Value;
        }

        foreach (var destination in destinations)
        {
            await PruneAsync(destination, cancellationToken);
            await checks.RunAsync(destination, new CheckedBy(null, ActorName), cancellationToken);
        }
    }

    private async Task PruneAsync(BackupTarget destination, CancellationToken cancellationToken)
    {
        Result pruned;
        try
        {
            pruned = await backups.PruneAsync(destination.Repository, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogPruneFailed(logger, exception, destination.Repository);
            pruned = BackupErrors.NotPruned(destination.Repository.Location, "something went wrong that the panel's log has the details of.");
        }

        var (action, details) = pruned.Succeeded
            ? (ActivityAction.BackupsPruned, (string?)null)
            : (ActivityAction.BackupPruneFailed, pruned.Error.Message);
        await activity.RecordAsync(new ActivityEntry(time.GetUtcNow(), action, null, ActorName, destination.Name, details), cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The backup maintenance could not do its work; it tries again in a minute")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The backup maintenance could not load the destinations: {Reason}")]
    private static partial void LogNoDestinations(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not prune {Repository}")]
    private static partial void LogPruneFailed(ILogger logger, Exception exception, BackupRepository repository);
}
