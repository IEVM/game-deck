using System.Collections.Immutable;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Servers;

/// <summary>
/// Runs starts, stops, restarts, game updates and the other operations on servers in the background, at most one at a time per server,
/// so they finish whatever happens to the page that asked. Pages read what is running,
/// and what failed last, and hear about changes through <see cref="Changed"/>.
/// </summary>
/// <remarks>
/// What runs is known only in memory. When the panel stops, it lets running operations
/// finish for up to <see cref="DrainTime"/> (see <see cref="DrainAsync"/>). If it is killed
/// outright instead, Docker still finishes what it was asked, and the panel shows the
/// containers' real states when it starts again, but the activity log never says how
/// those operations ended.
/// </remarks>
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
    private bool _draining;

    /// <summary>How long the panel, when it stops, lets running operations finish.</summary>
    public static TimeSpan DrainTime { get; } = TimeSpan.FromSeconds(90);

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

    /// <summary>
    /// Refuses new operations from now on, as the panel is stopping, and waits until the
    /// running ones have finished, or until <paramref name="cancellationToken"/> gives up
    /// on them.
    /// </summary>
    internal async Task DrainAsync(CancellationToken cancellationToken)
    {
        Task idle;
        lock (_lock)
        {
            _draining = true;
            idle = _idle.Task;
        }

        if (idle.IsCompleted)
        {
            return;
        }

        var running = Running();
        LogDraining(logger, running);
        try
        {
            await idle.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            running = Running();
            LogNotDrained(logger, running);
        }
    }

    /// <summary>Begins the operation unless one is running on the server already.</summary>
    internal Result Begin(Server server, ServerOperation operation, User requestedBy, string? note = null) =>
        BeginFollowed(server, operation, requestedBy, note) is { Succeeded: false } refused ? refused.Error : Result.Success();

    /// <summary>
    /// Begins the operation like <see cref="Begin"/>; once begun, returns a task that ends
    /// when the operation has, with how it went.
    /// </summary>
    internal Result<Task<Result>> BeginFollowed(Server server, ServerOperation operation, User requestedBy, string? note = null) =>
        BeginWork(server, operation, requestedBy, async () =>
        {
            // Not cancelled by anyone: a server is never left half stopped.
            var done = operation switch
            {
                ServerOperation.Start => await runtime.StartAsync(server.ContainerName, CancellationToken.None),
                ServerOperation.Stop => await runtime.StopAsync(server.ContainerName, CancellationToken.None),
                ServerOperation.Restart => await runtime.RestartAsync(server.ContainerName, CancellationToken.None),
                _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Not an operation of a server's container."),
            };
            return done.Succeeded ? note : done.Error;
        });

    /// <summary>
    /// Begins an operation that <paramref name="work"/> does, unless one is running on the
    /// server already. The work answers the note for the activity log, or why it failed;
    /// it is never cancelled. Once begun, returns a task that ends when the operation has.
    /// </summary>
    internal Result<Task<Result>> BeginWork(Server server, ServerOperation operation, User requestedBy, Func<Task<Result<string?>>> work)
    {
        var status = new ServerOperationStatus(operation, requestedBy.UserName ?? string.Empty, time.GetUtcNow());
        lock (_lock)
        {
            if (_draining)
            {
                return ServerErrors.PanelStopping;
            }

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

        // It goes on after the request that began it has ended. RunAsync handles every
        // failure itself.
        return RunAsync(server, status, requestedBy, work);
    }

    public void Dispose() => _admitting.Dispose();

    private async Task<Result> RunAsync(Server server, ServerOperationStatus status, User requestedBy, Func<Task<Result<string?>>> work)
    {
        // Yields first, so the caller gets its answer before any work is done.
        await Task.Yield();

        Result<string?> done;
        try
        {
            done = await work();
        }
        catch (Exception exception)
        {
            LogOperationFailed(logger, exception, status.Operation, server.Name);
            done = ServerErrors.OperationFailed(status.Operation);
        }

        var result = done.Succeeded ? Result.Success() : Result.Failure(done.Error);

        // Recorded first, so whoever sees the operation end finds it in the activity log.
        await RecordAsync(server, status.Operation, requestedBy, result.Error, done.Succeeded ? done.Value : null);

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
        return result;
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
            (ServerOperation.Update, null) => ActivityAction.GameUpdated,
            (ServerOperation.Restore, null) => ActivityAction.WorldRestored,
            (ServerOperation.Upload, null) => ActivityAction.WorldUploaded,
            (ServerOperation.BackUp, null) => ActivityAction.ServerBackedUp,
            (ServerOperation.Start, _) => ActivityAction.ServerStartFailed,
            (ServerOperation.Stop, _) => ActivityAction.ServerStopFailed,
            (ServerOperation.Restart, _) => ActivityAction.ServerRestartFailed,
            (ServerOperation.Update, _) => ActivityAction.GameUpdateFailed,
            (ServerOperation.Restore, _) => ActivityAction.WorldRestoreFailed,
            (ServerOperation.Upload, _) => ActivityAction.WorldUploadFailed,
            _ => ActivityAction.ServerBackupFailed,
        };

        try
        {
            await activity.RecordAsync(
                new ActivityEntry(time.GetUtcNow(), action, requestedBy.UserId, requestedBy.UserName, server.Name, failure is null ? note : failure.Details ?? failure.Message),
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

    [LoggerMessage(Level = LogLevel.Information, Message = "The panel is stopping; letting {Count} server operations finish first")]
    private static partial void LogDraining(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The panel stopped with {Count} server operations still running; Docker finishes them, but the activity log will not say how they ended")]
    private static partial void LogNotDrained(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Something listening for server operations failed")]
    private static partial void LogSubscriberFailed(ILogger logger, Exception exception);
}
