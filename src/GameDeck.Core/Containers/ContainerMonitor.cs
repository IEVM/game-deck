using System.Collections.Immutable;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Containers;

/// <summary>
/// The current state of every container on the host, kept up to date from the runtime's
/// changes. Pages read it instead of asking Docker each time, and hear about changes
/// through <see cref="Changed"/>. When the connection to the runtime is lost, it says so
/// and keeps reconnecting.
/// </summary>
public sealed partial class ContainerMonitor(IContainerRuntime runtime, TimeProvider time, ILogger<ContainerMonitor> logger)
{
    /// <summary>How long to wait before reconnecting after the connection was lost.</summary>
    public static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);

    private static readonly Snapshot _unavailable = new(false, ImmutableDictionary<string, ContainerInfo>.Empty);

    // Replaced whole, never changed, so readers always see one consistent state.
    private volatile Snapshot _snapshot = _unavailable;
    private bool _failing;

    /// <summary>Raised after every change, including losing and regaining the connection.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Whether the runtime can be reached. While it cannot, nothing is known about the
    /// containers, and <see cref="Containers"/> is empty.
    /// </summary>
    public bool IsAvailable => _snapshot.IsAvailable;

    /// <summary>The containers on the host, by name.</summary>
    public IReadOnlyDictionary<string, ContainerInfo> Containers => _snapshot.Containers;

    /// <summary>Follows the runtime until cancelled, reconnecting whenever the connection is lost.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await FollowAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Logged once per outage, not on every attempt to reconnect.
                if (!_failing)
                {
                    LogConnectionLost(logger, exception, ReconnectDelay.TotalSeconds);
                    _failing = true;
                }

                Publish(_unavailable);
            }

            try
            {
                await Task.Delay(ReconnectDelay, time, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task FollowAsync(CancellationToken cancellationToken)
    {
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            // Watch first, list second: the runtime reports every change from the moment
            // Watch is called, so nothing between the two is missed.
            var changes = runtime.Watch(attempt.Token);
            var containers = await runtime.ListAsync(attempt.Token);
            Publish(new Snapshot(true, containers.ToImmutableDictionary(container => container.Name, StringComparer.Ordinal)));

            if (_failing)
            {
                LogConnectionRestored(logger);
                _failing = false;
            }

            await foreach (var change in changes)
            {
                var current = _snapshot.Containers;
                Publish(new Snapshot(true, change.Container is { } container
                    ? current.SetItem(change.Name, container)
                    : current.Remove(change.Name)));
            }

            cancellationToken.ThrowIfCancellationRequested();
            throw new IOException("The container runtime stopped reporting changes.");
        }
        finally
        {
            // Ends this attempt's watch, so a failed attempt leaves nothing behind.
            await attempt.CancelAsync();
        }
    }

    private void Publish(Snapshot snapshot)
    {
        _snapshot = snapshot;

        // One page failing to update must not stop the monitoring, or the other pages'.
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Lost the connection to the container runtime; reconnecting every {Seconds} seconds")]
    private static partial void LogConnectionLost(ILogger logger, Exception exception, double seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reconnected to the container runtime")]
    private static partial void LogConnectionRestored(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Something listening for container changes failed")]
    private static partial void LogSubscriberFailed(ILogger logger, Exception exception);

    private sealed record Snapshot(bool IsAvailable, ImmutableDictionary<string, ContainerInfo> Containers);
}
