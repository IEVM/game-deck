using GameDeck.Core.Catalog;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Updates;

/// <summary>
/// Carries out the owner's update schedule while the panel runs. While checking is on, it
/// asks for the newest release every hour; pages read it from <see cref="Latest"/> and hear
/// about it through <see cref="Changed"/>. In the same hour it asks for the newest catalog
/// version, which then waits for the owner (<see cref="CatalogDownloads"/>). While installing is on too, it asks the updater
/// once a day, in the owner's hour on the host's clock (the hour after, on the night the
/// clocks go forward over it), for that release if it is newer than the one that runs. It
/// does not ask again for a release whose last update was rolled back, refused, or failed
/// after changing something: the owner can, by hand. One whose update failed without
/// changing anything, as when it could not be downloaded, it asks for again the next day.
/// </summary>
public sealed partial class UpdateScheduler(
    IServiceScopeFactory scopes,
    IUpdateScheduleStore schedules,
    IReleaseFeed releases,
    CatalogDownloads catalog,
    IUpdater updater,
    InstalledRelease installed,
    TimeProvider time,
    ILogger<UpdateScheduler> logger)
{
    /// <summary>How often the schedule is looked at.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    /// <summary>How often the newest release is asked for while checking is on.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    /// <summary>The name the activity log gives the schedule.</summary>
    public const string ActorName = "Schedule";

    private volatile LastCheck? _last;
    private DateTimeOffset? _checkedAt;
    private DateOnly? _askedOn;
    private bool _failing;

    /// <summary>Raised after each check that worked, and when checking is turned off.</summary>
    public event EventHandler? Changed;

    /// <summary>The newest release when it was last checked; null while checking is off or before the first check.</summary>
    public ReleaseCheck? Latest => _last?.Release;

    /// <summary>When it last checked for the newest release and could; null with <see cref="Latest"/>.</summary>
    public DateTimeOffset? CheckedAt => _last?.At;

    /// <summary>Looks at the schedule every <see cref="Tick"/> until cancelled, starting at once.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // Without the host's clock in the container, it is UTC; the log makes that plain. The
        // display name, as the id of a zone found by its rules may be an alias, such as UCT.
        LogClock(logger, time.LocalTimeZone.DisplayName);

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

    /// <summary>What <see cref="RunAsync"/> does every <see cref="Tick"/>: checks if it is time, then installs if it is time.</summary>
    public async Task TickAsync(CancellationToken cancellationToken = default)
    {
        var schedule = await schedules.FindAsync(cancellationToken) ?? UpdateSchedule.Off;
        if (!schedule.Checks)
        {
            // Turned on again, it checks at once.
            _checkedAt = null;
            Publish(null);
            return;
        }

        var now = time.GetUtcNow();
        if (_checkedAt is not { } checkedAt || now - checkedAt >= CheckInterval)
        {
            // An hour until the next try, also when this one fails.
            _checkedAt = now;
            await CheckAsync(now, cancellationToken);

            // It says itself why it could not, and the version in use stays.
            await catalog.RefreshAsync(cancellationToken);
        }

        if (schedule.Installs && Latest is { IsNewer: true } check)
        {
            await InstallAsync(schedule, check.Latest.Version, cancellationToken);
        }
    }

    private async Task CheckAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            Publish(new LastCheck(new ReleaseCheck(installed.Version, await releases.GetLatestAsync(cancellationToken)), now));
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The newest release it knew stays.
            LogFeedUnreachable(logger, exception);
        }
    }

    private async Task InstallAsync(UpdateSchedule schedule, ReleaseVersion version, CancellationToken cancellationToken)
    {
        var local = time.GetLocalNow();
        var today = DateOnly.FromDateTime(local.DateTime);
        if (local.Hour != InstallHourOn(today, schedule.InstallHour) || _askedOn == today)
        {
            return;
        }

        if (await updater.ReadStatusAsync(cancellationToken) is { } last && last.Version == version.ToString())
        {
            if (last is { State: UpdateState.RolledBack or UpdateState.Refused } or { State: UpdateState.Failed, ChangedNothing: false })
            {
                _askedOn = today;
                LogNotAgain(logger, version, last.State);
                return;
            }

            if (last.State == UpdateState.Failed)
            {
                LogAgain(logger, version);
            }
        }

        await using var scope = scopes.CreateAsyncScope();
        var asked = await scope.ServiceProvider.GetRequiredService<PanelUpdates>().RequestOnScheduleAsync(version, cancellationToken);

        // While another update runs, or a server starts or stops, it asks again at the next
        // tick, if still in the hour.
        if (asked.Error == UpdateErrors.Busy || asked.Error == UpdateErrors.ServersBusy)
        {
            return;
        }

        _askedOn = today;
        if (asked.Error is { } error)
        {
            LogNotAsked(logger, version, error.Message);
        }
    }

    /// <summary>
    /// The owner's hour on that day, or the hour after on the night the clocks go forward
    /// over all of it, as that hour never comes then.
    /// </summary>
    private int InstallHourOn(DateOnly day, int hour) =>
        // Its last minute: a clock that skips only part of the hour still shows the rest.
        time.LocalTimeZone.IsInvalidTime(day.ToDateTime(new TimeOnly(hour, 59))) ? hour + 1 : hour;

    private void Publish(LastCheck? last)
    {
        if (last != _last)
        {
            _last = last;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The update schedule follows the host's clock: {TimeZone}")]
    private static partial void LogClock(ILogger logger, string timeZone);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The update schedule could not do its work; it tries again in a minute")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The schedule could not ask GitHub for the newest release; it asks again in an hour")]
    private static partial void LogFeedUnreachable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "The schedule does not ask for release {Version} again, as its last update ended {State}")]
    private static partial void LogNotAgain(ILogger logger, ReleaseVersion version, UpdateState state);

    [LoggerMessage(Level = LogLevel.Information, Message = "The schedule asks for release {Version} again, as its last update failed without changing anything")]
    private static partial void LogAgain(ILogger logger, ReleaseVersion version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The schedule could not ask for release {Version}: {Reason}")]
    private static partial void LogNotAsked(ILogger logger, ReleaseVersion version, string reason);

    private sealed record LastCheck(ReleaseCheck Release, DateTimeOffset At);
}
