using System.Collections.Immutable;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Usage;

/// <summary>
/// Samples what the host and each server use: every <see cref="WatchedInterval"/> while
/// someone watches, and every <see cref="Interval"/> otherwise, so a panel nobody looks at
/// costs the host next to nothing. Keeps the samples of the last <see cref="Kept"/> for live
/// charts; pages hear of each new one through <see cref="Sampled"/>.
/// </summary>
public sealed partial class UsageSampler(
    IHostUsageReader host,
    IContainerRuntime runtime,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<UsageSampler> logger)
{
    /// <summary>How often it samples while someone watches.</summary>
    public static readonly TimeSpan WatchedInterval = TimeSpan.FromSeconds(2);

    /// <summary>How often it samples while nobody watches.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>How far back <see cref="Recent"/> goes.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);

    private readonly Lock _gate = new();
    private int _watchers;

    // Completed when watching starts, to cut a long wait short; replaced each time.
    private TaskCompletionSource _watchingStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Replaced whole, never changed, so readers always see one consistent list.
    private volatile ImmutableList<UsageSample> _recent = [];

    // The readings the next rates start from. Only the sampling loop uses them.
    private HostUsage? _lastHost;
    private Dictionary<ServerId, ContainerUsage> _lastServers = [];
    private bool _hostFailing;
    private bool _serversFailing;

    /// <summary>Raised after each new sample, which is then the last of <see cref="Recent"/>.</summary>
    public event EventHandler? Sampled;

    /// <summary>The samples of the last <see cref="Kept"/>, oldest first.</summary>
    public IReadOnlyList<UsageSample> Recent => _recent;

    /// <summary>
    /// Samples every <see cref="WatchedInterval"/> until the returned watch is disposed. The
    /// first to watch does not wait out the rest of a longer interval, and once the last
    /// stops, the next sample comes <see cref="Interval"/> after the one before.
    /// </summary>
    public IDisposable Watch()
    {
        lock (_gate)
        {
            if (_watchers++ == 0)
            {
                var started = _watchingStarted;
                _watchingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                started.SetResult();
            }
        }

        return new Watching(this);
    }

    /// <summary>Samples until cancelled, at once and then at the interval.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var sampledAt = time.GetUtcNow();
                await SampleAsync(cancellationToken);
                await WaitForNextAsync(sampledAt, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task WaitForNextAsync(DateTimeOffset sampledAt, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task watchingStarted;
            TimeSpan interval;
            lock (_gate)
            {
                watchingStarted = _watchingStarted.Task;
                interval = _watchers > 0 ? WatchedInterval : Interval;
            }

            var due = sampledAt + interval;
            var remaining = due - time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return;
            }

            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var waited = Task.Delay(remaining, time, waiting.Token);

            // The clock may have moved on after the time left was worked out, and the wait
            // would then end too late; once it has started, moving the clock ends it.
            if (time.GetUtcNow() < due)
            {
                await Task.WhenAny(waited, watchingStarted);
            }

            await waiting.CancelAsync();
            cancellationToken.ThrowIfCancellationRequested();

            // The time left is worked out again: the time may be up, or watching started or
            // stopped in the meantime, which changes the interval.
        }
    }

    private async Task SampleAsync(CancellationToken cancellationToken)
    {
        var at = time.GetUtcNow();

        var hostNow = await ReadHostAsync(cancellationToken);
        var hostSample = hostNow is null ? null : UsageRates.Host(_lastHost, hostNow);
        _lastHost = hostNow ?? _lastHost;

        var servers = await ReadServersAsync(_lastHost?.Cores, cancellationToken);

        Publish(new UsageSample(at, hostSample, servers is not null, servers ?? ImmutableDictionary<ServerId, ServerSample>.Empty));
    }

    private async Task<HostUsage?> ReadHostAsync(CancellationToken cancellationToken)
    {
        try
        {
            var usage = await host.ReadAsync(cancellationToken);
            _hostFailing = false;
            return usage;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Logged once until reading works again, not every interval.
            if (!_hostFailing)
            {
                LogHostFailed(logger, exception);
                _hostFailing = true;
            }

            return null;
        }
    }

    /// <summary>What each running server uses, or null if the servers could not be read.</summary>
    private async Task<IReadOnlyDictionary<ServerId, ServerSample>?> ReadServersAsync(int? hostCores, CancellationToken cancellationToken)
    {
        IReadOnlyList<ServerSummary> servers;
        IReadOnlyDictionary<string, ContainerUsage> usage;
        try
        {
            await using (var scope = scopes.CreateAsyncScope())
            {
                servers = await scope.ServiceProvider.GetRequiredService<IServerStore>().ListAsync(cancellationToken);
            }

            usage = await runtime.ReadUsageAsync([.. servers.Select(server => server.ContainerName)], cancellationToken);
            _serversFailing = false;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            if (!_serversFailing)
            {
                LogServersFailed(logger, exception);
                _serversFailing = true;
            }

            return null;
        }

        var samples = new Dictionary<ServerId, ServerSample>();
        var readings = new Dictionary<ServerId, ContainerUsage>();
        foreach (var server in servers)
        {
            if (usage.TryGetValue(server.ContainerName, out var reading))
            {
                samples[server.Id] = UsageRates.Server(_lastServers.GetValueOrDefault(server.Id), reading, hostCores);
                readings[server.Id] = reading;
            }
        }

        // A server that is not running now starts its rates afresh when it runs again.
        _lastServers = readings;
        return samples;
    }

    private void Publish(UsageSample sample)
    {
        var oldest = sample.At - Kept;
        _recent = _recent.Add(sample).RemoveAll(kept => kept.At < oldest);

        // One page failing to update must not stop the sampling, or the other pages'.
        foreach (var handler in Sampled?.GetInvocationList() ?? [])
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

    private void StopWatching()
    {
        lock (_gate)
        {
            _watchers--;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read what the host uses")]
    private static partial void LogHostFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read what the servers use")]
    private static partial void LogServersFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Something listening for usage samples failed")]
    private static partial void LogSubscriberFailed(ILogger logger, Exception exception);

    private sealed class Watching(UsageSampler sampler) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                sampler.StopWatching();
            }
        }
    }
}
