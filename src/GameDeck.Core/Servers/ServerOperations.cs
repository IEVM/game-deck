using System.Collections.Immutable;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Servers;

/// <summary>
/// Runs starts, stops and restarts in the background, at most one at a time per server,
/// so they finish whatever happens to the page that asked. Pages read what is running,
/// and what failed last, and hear about changes through <see cref="Changed"/>.
/// </summary>
public sealed partial class ServerOperations(
    IContainerRuntime runtime,
    IActivityLog activity,
    TimeProvider time,
    ILogger<ServerOperations> logger)
{
    private readonly Lock _lock = new();

    // Replaced whole, never changed, so readers always see one consistent state.
    private volatile ImmutableDictionary<ServerId, ServerOperationStatus> _statuses =
        ImmutableDictionary<ServerId, ServerOperationStatus>.Empty;

    /// <summary>Raised when an operation begins and when it ends.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The server's running operation, or the last one if it failed; null when there is
    /// neither. A failure stays until the next operation on the server begins.
    /// </summary>
    public ServerOperationStatus? Find(ServerId id) => _statuses.GetValueOrDefault(id);

    /// <summary>Begins the operation unless one is running on the server already.</summary>
    internal Result Begin(Server server, ServerOperation operation, User requestedBy)
    {
        var status = new ServerOperationStatus(operation, requestedBy.UserName ?? string.Empty, time.GetUtcNow());
        lock (_lock)
        {
            if (Find(server.Id) is { IsRunning: true } running)
            {
                return ServerErrors.Busy(server.Name, running.Operation);
            }

            _statuses = _statuses.SetItem(server.Id, status);
        }

        RaiseChanged();

        // Not awaited: it goes on after the request that began it has ended. RunAsync
        // handles every failure itself.
        _ = RunAsync(server, status, requestedBy);
        return Result.Success();
    }

    private async Task RunAsync(Server server, ServerOperationStatus status, User requestedBy)
    {
        // Yields first, so the caller gets its answer before any work is done.
        await Task.Yield();

        Result result;
        try
        {
            // Not cancelled by anyone: a server is never left half stopped.
            result = status.Operation switch
            {
                ServerOperation.Start => await runtime.StartAsync(server.ContainerName, CancellationToken.None),
                ServerOperation.Stop => await runtime.StopAsync(server.ContainerName, CancellationToken.None),
                ServerOperation.Restart => await runtime.RestartAsync(server.ContainerName, CancellationToken.None),
                _ => throw new ArgumentOutOfRangeException(nameof(status), status.Operation, "An operation the panel does not know."),
            };
        }
        catch (Exception exception)
        {
            LogOperationFailed(logger, exception, status.Operation, server.Name);
            result = ServerErrors.OperationFailed(status.Operation);
        }

        // Recorded first, so whoever sees the operation end finds it in the activity log.
        await RecordAsync(server, status.Operation, requestedBy, result.Error);

        lock (_lock)
        {
            _statuses = result.Succeeded
                ? _statuses.Remove(server.Id)
                : _statuses.SetItem(server.Id, status with { Failure = result.Error });
        }

        RaiseChanged();
    }

    private async Task RecordAsync(Server server, ServerOperation operation, User requestedBy, Error? failure)
    {
        var action = (operation, failure) switch
        {
            (ServerOperation.Start, null) => ActivityAction.ServerStarted,
            (ServerOperation.Stop, null) => ActivityAction.ServerStopped,
            (ServerOperation.Restart, null) => ActivityAction.ServerRestarted,
            (ServerOperation.Start, _) => ActivityAction.ServerStartFailed,
            (ServerOperation.Stop, _) => ActivityAction.ServerStopFailed,
            _ => ActivityAction.ServerRestartFailed,
        };

        try
        {
            await activity.RecordAsync(
                new ActivityEntry(time.GetUtcNow(), action, requestedBy.UserId, requestedBy.UserName, server.Name, failure?.Message),
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            // The operation itself is done; a lost log line must not hide its result.
            LogRecordingFailed(logger, exception, server.Name);
        }
    }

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

    [LoggerMessage(Level = LogLevel.Error, Message = "{Operation} of the server {Server} failed")]
    private static partial void LogOperationFailed(ILogger logger, Exception exception, ServerOperation operation, string server);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not record an operation on the server {Server} in the activity log")]
    private static partial void LogRecordingFailed(ILogger logger, Exception exception, string server);

    [LoggerMessage(Level = LogLevel.Error, Message = "Something listening for server operations failed")]
    private static partial void LogSubscriberFailed(ILogger logger, Exception exception);
}
