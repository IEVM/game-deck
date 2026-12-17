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
    ILogger<ServerOperations> logger) : IDisposable
{
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _admitting = new(1, 1);

    // Completed whenever no operation runs; replaced when one begins.
    private TaskCompletionSource _idle = Completed();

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

    /// <summary>
    /// Begins a start or restart once <paramref name="admit"/> lets it. Admissions are made
    /// one at a time, each told which servers are <see cref="Starting"/>, so two starts
    /// cannot both take the last free RAM. The note <paramref name="admit"/> returns goes
    /// into the activity log with the operation.
    /// </summary>
    internal async Task<Result> BeginAsync(
        Server server,
        ServerOperation operation,
        User requestedBy,
        Func<IReadOnlySet<ServerId>, Task<Result<string?>>> admit,
        CancellationToken cancellationToken)
    {
        await _admitting.WaitAsync(cancellationToken);
        try
        {
            var admitted = await admit(Starting());
            return admitted.Succeeded ? Begin(server, operation, requestedBy, admitted.Value) : admitted.Error;
        }
        finally
        {
            _admitting.Release();
        }
    }

    /// <summary>The servers with a start or restart running.</summary>
    internal IReadOnlySet<ServerId> Starting() =>
        _statuses
            .Where(status => status.Value is { IsRunning: true, Operation: not ServerOperation.Stop })
            .Select(status => status.Key)
            .ToHashSet();

    /// <summary>
    /// Waits until no operation runs, for at most <paramref name="timeout"/>; false if one
    /// still runs then.
    /// </summary>
    internal async Task<bool> WaitUntilIdleAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        Task idle;
        lock (_lock)
        {
            idle = _idle.Task;
        }

        try
        {
            await idle.WaitAsync(timeout, time, cancellationToken);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>Begins the operation unless one is running on the server already.</summary>
    internal Result Begin(Server server, ServerOperation operation, User requestedBy, string? note = null)
    {
        var status = new ServerOperationStatus(operation, requestedBy.UserName ?? string.Empty, time.GetUtcNow());
        lock (_lock)
        {
            if (Find(server.Id) is { IsRunning: true } running)
            {
                return ServerErrors.Busy(server.Name, running.Operation);
            }

            _statuses = _statuses.SetItem(server.Id, status);
            if (_idle.Task.IsCompleted)
            {
                _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        RaiseChanged();

        // Not awaited: it goes on after the request that began it has ended. RunAsync
        // handles every failure itself.
        _ = RunAsync(server, status, requestedBy, note);
        return Result.Success();
    }

    public void Dispose() => _admitting.Dispose();

    private async Task RunAsync(Server server, ServerOperationStatus status, User requestedBy, string? note)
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
        await RecordAsync(server, status.Operation, requestedBy, result.Error, note);

        lock (_lock)
        {
            _statuses = result.Succeeded
                ? _statuses.Remove(server.Id)
                : _statuses.SetItem(server.Id, status with { Failure = result.Error });
            if (Running() == 0)
            {
                _idle.TrySetResult();
            }
        }

        RaiseChanged();
    }

    private int Running() => _statuses.Values.Count(status => status.IsRunning);

    private static TaskCompletionSource Completed()
    {
        var completed = new TaskCompletionSource();
        completed.SetResult();
        return completed;
    }

    private async Task RecordAsync(Server server, ServerOperation operation, User requestedBy, Error? failure, string? note)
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
                new ActivityEntry(time.GetUtcNow(), action, requestedBy.UserId, requestedBy.UserName, server.Name, failure?.Message ?? note),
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
