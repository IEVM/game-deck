using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Updates;

/// <summary>
/// Updates the panel: the owner checks for the newest release and asks the updater for
/// one. The updater checks the release again, installs it and goes back if it fails;
/// <see cref="UpdateMonitor"/> follows it.
/// </summary>
public sealed partial class PanelUpdates(
    UserManager<User> users,
    IUpdater updater,
    UpdateAdmission admission,
    IReleaseFeed releases,
    IUpdateScheduleStore schedules,
    InstalledRelease installed,
    IActivityLog activity,
    TimeProvider time,
    ILogger<PanelUpdates> logger)
{
    /// <summary>What the activity log records about updates.</summary>
    public static IReadOnlyList<ActivityAction> Actions { get; } =
    [
        ActivityAction.UpdateRequested,
        ActivityAction.UpdateInstalled,
        ActivityAction.UpdateRolledBack,
        ActivityAction.UpdateRefused,
        ActivityAction.UpdateFailed,
    ];

    /// <summary>Whether the panel runs next to an updater, without which it cannot update itself.</summary>
    public bool HasUpdater => updater.IsAvailable;

    /// <summary>The release that runs; null for a build that is not a release.</summary>
    public ReleaseVersion? Installed => installed.Version;

    /// <summary>The newest release, next to the one that runs. For the owner only.</summary>
    public async Task<Result<ReleaseCheck>> CheckAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return ServerErrors.OwnerOnly;
        }

        try
        {
            return new ReleaseCheck(installed.Version, await releases.GetLatestAsync(cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogFeedUnreachable(logger, exception);
            return UpdateErrors.FeedUnreachable;
        }
    }

    /// <summary>Asks the updater for a release newer than the one that runs. For the owner only.</summary>
    public async Task<Result> RequestAsync(Actor actor, string version, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (!ReleaseVersion.TryParse(version, out var requested))
        {
            return UpdateErrors.NotARelease;
        }

        return await RequestAsync(requested, owner.UserId, owner.UserName, cancellationToken);
    }

    /// <summary>Asks the updater for a release newer than the one that runs, as the owner's schedule.</summary>
    internal Task<Result> RequestOnScheduleAsync(ReleaseVersion version, CancellationToken cancellationToken) =>
        RequestAsync(version, null, UpdateScheduler.ActorName, cancellationToken);

    /// <summary>When the panel checks for and installs new releases on its own. For the owner only.</summary>
    public async Task<Result<UpdateSchedule>> ScheduleAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return ServerErrors.OwnerOnly;
        }

        return await schedules.FindAsync(cancellationToken) ?? UpdateSchedule.Off;
    }

    /// <summary>
    /// Changes when the panel checks for and installs new releases on its own. Installing
    /// needs an updater. For the owner only.
    /// </summary>
    public async Task<Result> SetScheduleAsync(Actor actor, UpdateSchedule schedule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (!schedule.IsValid)
        {
            return UpdateErrors.InvalidSchedule;
        }

        if (schedule.Installs && !updater.IsAvailable)
        {
            return UpdateErrors.NoUpdater;
        }

        if ((await schedules.FindAsync(cancellationToken) ?? UpdateSchedule.Off) == schedule)
        {
            return Result.Success();
        }

        await schedules.SetAsync(schedule, cancellationToken);
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), ActivityAction.UpdateScheduleChanged, owner.UserId, owner.UserName, null, schedule.ToString()),
            cancellationToken);
        return Result.Success();
    }

    /// <summary>The newest entries about updates in the activity log. For the owner only.</summary>
    public async Task<Result<IReadOnlyList<ActivityEntry>>> HistoryAsync(Actor actor, int count, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true })
        {
            return ServerErrors.OwnerOnly;
        }

        return Result.Success(await activity.ListRecentAsync(count, Actions, cancellationToken));
    }

    private async Task<Result> RequestAsync(ReleaseVersion requested, UserId? actorId, string? actorName, CancellationToken cancellationToken)
    {
        if (!updater.IsAvailable)
        {
            return UpdateErrors.NoUpdater;
        }

        if (installed.Version is { } current && requested <= current)
        {
            return UpdateErrors.NotNewer(requested, current);
        }

        return await admission.AdmitAsync(
            async admitted =>
            {
                // Recorded first, so the backup the updater makes has it, and it stays after a rollback.
                await activity.RecordAsync(
                    new ActivityEntry(time.GetUtcNow(), ActivityAction.UpdateRequested, actorId, actorName, requested.ToString()),
                    admitted);
                var asked = await updater.RequestAsync(requested, admitted);
                if (asked.Error is { } refused)
                {
                    // The request is in the log already; this says it never reached the updater.
                    await activity.RecordAsync(
                        new ActivityEntry(time.GetUtcNow(), ActivityAction.UpdateFailed, actorId, actorName, requested.ToString(), refused.Message),
                        CancellationToken.None);
                }

                return asked;
            },
            cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not ask for the newest release")]
    private static partial void LogFeedUnreachable(ILogger logger, Exception exception);
}
