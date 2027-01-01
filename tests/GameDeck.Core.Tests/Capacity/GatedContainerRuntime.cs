using GameDeck.Core.Containers;
using GameDeck.Simulation.Containers;

namespace GameDeck.Core.Tests.Capacity;

/// <summary>
/// The simulated runtime, with gates a test closes to hold listing, starting or stopping
/// containers part way, as a slow Docker would, until it opens them again; and stops a
/// test makes fail.
/// </summary>
internal sealed class GatedContainerRuntime(SimulatedContainerRuntime inner) : IContainerRuntime
{
    public Gate Listing { get; } = new();

    public Gate Starting { get; } = new();

    public Gate Stopping { get; } = new();

    /// <summary>What each stop fails with, once it has passed <see cref="Stopping"/>; null for none.</summary>
    public Error? StopFailure { get; set; }

    public async Task<IReadOnlyList<ContainerInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        await Listing.PassAsync(cancellationToken);
        return await inner.ListAsync(cancellationToken);
    }

    public async Task<Result> StartAsync(string name, CancellationToken cancellationToken = default)
    {
        await Starting.PassAsync(cancellationToken);
        return await inner.StartAsync(name, cancellationToken);
    }

    public async Task<Result> StopAsync(string name, CancellationToken cancellationToken = default)
    {
        await Stopping.PassAsync(cancellationToken);
        return StopFailure is { } failure ? failure : await inner.StopAsync(name, cancellationToken);
    }

    public Task<Result> RestartAsync(string name, CancellationToken cancellationToken = default) =>
        inner.RestartAsync(name, cancellationToken);

    public Task<Result<IAsyncEnumerable<string>>> FollowLogsAsync(string name, int tail, CancellationToken cancellationToken = default) =>
        inner.FollowLogsAsync(name, tail, cancellationToken);

    public Task<Result<IAsyncEnumerable<string>>> FollowLogsSinceAsync(string name, DateTimeOffset since, CancellationToken cancellationToken = default) =>
        inner.FollowLogsSinceAsync(name, since, cancellationToken);

    public Task<Result<IReadOnlyList<LogLine>>> ReadLogsAsync(string name, int tail, CancellationToken cancellationToken = default) =>
        inner.ReadLogsAsync(name, tail, cancellationToken);

    public Task<IReadOnlyDictionary<string, ContainerUsage>> ReadUsageAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default) =>
        inner.ReadUsageAsync(names, cancellationToken);

    public Task<MemorySize> GetHostMemoryAsync(CancellationToken cancellationToken = default) =>
        inner.GetHostMemoryAsync(cancellationToken);

    public IAsyncEnumerable<ContainerChange> Watch(CancellationToken cancellationToken) =>
        inner.Watch(cancellationToken);

    /// <summary>Open until closed. Counts who is waiting at it.</summary>
    internal sealed class Gate
    {
        private readonly Lock _lock = new();
        private TaskCompletionSource _open = NewOpen();
        private int _waiting;

        public int Waiting => Volatile.Read(ref _waiting);

        public void Close()
        {
            lock (_lock)
            {
                if (_open.Task.IsCompleted)
                {
                    _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
        }

        public void Open()
        {
            lock (_lock)
            {
                _open.TrySetResult();
            }
        }

        public async Task PassAsync(CancellationToken cancellationToken)
        {
            Task open;
            lock (_lock)
            {
                open = _open.Task;
            }

            Interlocked.Increment(ref _waiting);
            try
            {
                await open.WaitAsync(cancellationToken);
            }
            finally
            {
                Interlocked.Decrement(ref _waiting);
            }
        }

        private static TaskCompletionSource NewOpen()
        {
            var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            open.SetResult();
            return open;
        }
    }
}
