using GameDeck.Core.Activity;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Updates;

/// <summary>
/// The updater's status, kept up to date for pages, which hear about changes through
/// <see cref="Changed"/>. Records how each update ended in the activity log, once, also
/// for an update asked for on the host. Does nothing without an updater.
/// </summary>
public sealed partial class UpdateMonitor(IUpdater updater, IActivityLog activity, TimeProvider time, ILogger<UpdateMonitor> logger)
{
    /// <summary>How often the updater's status is read.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>The name the activity log gives the updater.</summary>
    public const string ActorName = "Updater";

    // As much as the activity log keeps; a refused request repeats what it was given.
    private const int MaxSubjectLength = 256;
    private const int MaxDetailsLength = 2048;

    private volatile UpdaterStatus? _status;
    private bool _failing;

    /// <summary>Raised after the status changed; for an update that has ended, once the activity log has it.</summary>
    public event EventHandler? Changed;

    /// <summary>The latest update's status; null before the first update, or without an updater.</summary>
    public UpdaterStatus? Status => _status;

    /// <summary>Reads the status every <see cref="Interval"/> until cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!updater.IsAvailable)
        {
            return;
        }

        while (true)
        {
            try
            {
                await ReadAsync(cancellationToken);
                _failing = false;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Logged once until reading works again, not every interval.
                if (!_failing)
                {
                    LogReadFailed(logger, exception);
                    _failing = true;
                }
            }

            try
            {
                await Task.Delay(Interval, time, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        var status = await updater.ReadStatusAsync(cancellationToken);
        if (status is { IsFinished: true })
        {
            await RecordAsync(status, cancellationToken);
        }

        if (status != _status)
        {
            _status = status;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task RecordAsync(UpdaterStatus status, CancellationToken cancellationToken)
    {
        if (await updater.ReadRecordedAsync(cancellationToken) is { } recorded && recorded >= status.At)
        {
            return;
        }

        var (action, details) = status.State switch
        {
            UpdateState.Done => (ActivityAction.UpdateInstalled, null),
            UpdateState.RolledBack => (ActivityAction.UpdateRolledBack, null),
            UpdateState.Refused => (ActivityAction.UpdateRefused, status.Message),
            _ => (ActivityAction.UpdateFailed, status.Message),
        };
        await activity.RecordAsync(
            new ActivityEntry(status.At, action, null, ActorName, Shorten(status.Version, MaxSubjectLength), Shorten(details, MaxDetailsLength)),
            cancellationToken);
        await updater.SetRecordedAsync(status.At, cancellationToken);
    }

    private static string? Shorten(string? text, int length) => text is { Length: var actual } && actual > length ? text[..length] : text;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the updater's status")]
    private static partial void LogReadFailed(ILogger logger, Exception exception);
}
