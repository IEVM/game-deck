using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Servers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Combinations;

/// <summary>
/// Switches to quick combinations, one at a time, in the background, so a switch finishes
/// whatever happens to the page that asked: it begins stopping every other server, waits
/// until they have stopped, then starts the combination's servers, each admitted as any
/// start is. If a server does not stop, nothing is started. The activity log has an entry
/// for the switch, one for each stop and start, and one more if the switch could not finish.
/// </summary>
public sealed partial class CombinationSwitcher(
    ServerOperations operations,
    IServiceScopeFactory scopes,
    IActivityLog activity,
    TimeProvider time,
    ILogger<CombinationSwitcher> logger)
{
    private readonly Lock _lock = new();
    private volatile Combination? _current;

    /// <summary>Raised when a switch begins and when it has started what it could.</summary>
    public event EventHandler? Changed;

    /// <summary>The combination being switched to, if any.</summary>
    public Combination? Current => _current;

    /// <summary>
    /// Begins the switch: records it, and begins stopping <paramref name="toStop"/>. Refused
    /// while another switch runs.
    /// </summary>
    /// <param name="change">What the switch does.</param>
    /// <param name="toStop">The servers it stops.</param>
    /// <param name="toStart">The servers it starts once those have stopped.</param>
    /// <param name="requestedBy">Who asked.</param>
    /// <param name="beyondCapacity">Whether the owner switches although the servers do not fit.</param>
    internal async Task<Result> BeginAsync(
        CombinationSwitch change,
        IReadOnlyList<Server> toStop,
        IReadOnlyList<Server> toStart,
        User requestedBy,
        bool beyondCapacity)
    {
        lock (_lock)
        {
            if (_current is { } running)
            {
                return CombinationErrors.Switching(running.Name);
            }

            _current = change.Combination;
        }

        RaiseChanged();

        try
        {
            string?[] details =
            [
                toStop.Count > 0 ? $"stopping {Names(toStop)}" : null,
                toStart.Count > 0 ? $"starting {Names(toStart)}" : null,
                change.Fits ? null : $"beyond the planned RAM: they need {change.Needed}, {change.Available} is left for servers",
            ];
            await RecordAsync(ActivityAction.CombinationSwitched, requestedBy, change.Combination, string.Join("; ", details.OfType<string>()));

            // Begun here, so the stops show before the page that asked hears back.
            var stops = toStop.Select(server => (server, stop: operations.BeginFollowed(server, ServerOperation.Stop, Requester.Of(requestedBy)))).ToList();

            // Not awaited: it goes on after the request that began it has ended.
            _ = FinishAsync(change.Combination, stops, toStart, requestedBy, beyondCapacity);
            return Result.Success();
        }
        catch
        {
            End();
            throw;
        }
    }

    private async Task FinishAsync(
        Combination combination,
        IReadOnlyList<(Server Server, Result<Task<Result>> Stop)> stops,
        IReadOnlyList<Server> toStart,
        User requestedBy,
        bool beyondCapacity)
    {
        // Yields first, so the caller gets its answer before any waiting is done.
        await Task.Yield();

        try
        {
            // A stop that ran and failed has an entry of its own, saying why.
            var notStopped = new List<string>();
            foreach (var (server, stop) in stops)
            {
                if (stop.Error is { } refused)
                {
                    notStopped.Add($"{server.Name} was not stopped: {refused.Message}");
                }
                else if (!(await stop.Value).Succeeded)
                {
                    notStopped.Add($"{server.Name} did not stop.");
                }
            }

            if (notStopped.Count > 0)
            {
                await RecordAsync(
                    ActivityAction.CombinationSwitchFailed,
                    requestedBy,
                    combination,
                    $"{string.Join(" ", notStopped)} Nothing was started.");
                return;
            }

            await using var scope = scopes.CreateAsyncScope();
            var capacity = scope.ServiceProvider.GetRequiredService<ServerCapacity>();
            var refusals = new List<string>();
            foreach (var server in toStart)
            {
                var started = await operations.BeginAsync(
                    server,
                    ServerOperation.Start,
                    Requester.Of(requestedBy),
                    starting => capacity.AdmitAsync(server, beyondCapacity, starting, CancellationToken.None),
                    CancellationToken.None);
                if (started.Error is { } refused)
                {
                    refusals.Add($"{server.Name} was not started: {refused.Message}");
                }
            }

            if (refusals.Count > 0)
            {
                await RecordAsync(ActivityAction.CombinationSwitchFailed, requestedBy, combination, string.Join(" ", refusals));
            }
        }
        catch (Exception exception)
        {
            LogSwitchFailed(logger, exception, combination.Name);
        }
        finally
        {
            End();
        }
    }

    private void End()
    {
        _current = null;
        RaiseChanged();
    }

    private static string Names(IEnumerable<Server> servers) => string.Join(", ", servers.Select(server => server.Name));

    private Task RecordAsync(ActivityAction action, User requestedBy, Combination combination, string? details) =>
        activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), action, requestedBy.UserId, requestedBy.UserName, combination.Name, details),
            CancellationToken.None);

    private void RaiseChanged()
    {
        // One page failing to update must not stop the others from hearing about it.
        foreach (var handler in Changed?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler)handler)(this, EventArgs.Empty);
            }
            catch (Exception exception)
            {
                LogSubscriberFailed(logger, exception);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Switching to the combination {Combination} failed")]
    private static partial void LogSwitchFailed(ILogger logger, Exception exception, string combination);

    [LoggerMessage(Level = LogLevel.Error, Message = "Something listening for combination switches failed")]
    private static partial void LogSubscriberFailed(ILogger logger, Exception exception);
}
