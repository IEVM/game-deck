using System.Threading.Channels;
using GameDeck.Core;
using GameDeck.Core.Containers;

namespace GameDeck.Simulation.Containers;

/// <summary>
/// Containers in memory that behave like Docker's: stopping takes as long as the container
/// needs, and every change is reported to watchers. It passes the same contract tests as
/// the Docker adapter. Time comes from the <see cref="TimeProvider"/>, so tests can move it.
/// </summary>
public sealed class SimulatedContainerRuntime(TimeProvider time) : IContainerRuntime
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _containers = new(StringComparer.Ordinal);
    private readonly List<ChannelWriter<ContainerChange>> _watchers = [];
    private bool _connected = true;
    private MemorySize _hostMemory = DefaultHostMemory;

    /// <summary>The RAM the simulated host has unless set otherwise.</summary>
    public static readonly MemorySize DefaultHostMemory = MemorySize.FromGibibytes(32);

    /// <summary>The RAM of the simulated host.</summary>
    public MemorySize HostMemory
    {
        get
        {
            lock (_gate)
            {
                return _hostMemory;
            }
        }

        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, MemorySize.Zero);
            lock (_gate)
            {
                _hostMemory = value;
            }
        }
    }

    /// <summary>Creates a container, as <c>docker create</c> would.</summary>
    public void Add(SimulatedContainer container)
    {
        ArgumentNullException.ThrowIfNull(container);

        lock (_gate)
        {
            if (_containers.ContainsKey(container.Name))
            {
                throw new InvalidOperationException($"There is a container named {container.Name} already.");
            }

            var entry = new Entry(
                new ContainerInfo(container.Name, container.Image, container.State, container.ComposeProject, container.ComposeConfigFiles, container.IsPartOfGameDeck),
                container.StopDuration,
                container.CpuLimit)
            {
                StartLog = container.StartLog,
                Memory = container.Memory,
                Cpu = container.Cpu,
                CountedUntil = time.GetUtcNow(),
            };
            _containers.Add(container.Name, entry);
            Report(container.Name, entry.Info);
        }
    }

    /// <summary>
    /// Loses the connection, as when the Docker daemon restarts: watching ends with an
    /// error, and every request fails until <see cref="RestoreConnection"/>. The containers
    /// themselves carry on.
    /// </summary>
    public void BreakConnection()
    {
        lock (_gate)
        {
            _connected = false;
            foreach (var watcher in _watchers)
            {
                watcher.TryComplete(LostConnection());
            }

            _watchers.Clear();
            foreach (var entry in _containers.Values)
            {
                entry.EndFollowers(LostConnection());
            }
        }
    }

    public void RestoreConnection()
    {
        lock (_gate)
        {
            _connected = true;
        }
    }

    /// <summary>Writes a line to a running container's output, as the game in it would.</summary>
    public void WriteLog(string name, string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        lock (_gate)
        {
            if (!_containers.TryGetValue(name, out var entry) || entry.Info.State != ContainerState.Running)
            {
                throw new InvalidOperationException($"There is no running container named {name} to write to.");
            }

            Write(entry, line);
        }
    }

    // As Docker keeps it: with the time it was written, so it can be followed from a time on.
    private void Write(Entry entry, string line)
    {
        entry.Log.Add((time.GetUtcNow(), line));
        foreach (var follower in entry.Followers)
        {
            follower.TryWrite(line);
        }
    }

    /// <summary>Changes what a container uses from now on, as the game in it would.</summary>
    /// <param name="name">The container.</param>
    /// <param name="memory">The RAM it uses while it runs.</param>
    /// <param name="cpu">The CPU it wants while it runs, in cores.</param>
    public void SetUsage(string name, MemorySize memory, double cpu)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(memory, MemorySize.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(cpu);

        lock (_gate)
        {
            if (!_containers.TryGetValue(name, out var entry))
            {
                throw new InvalidOperationException($"There is no container named {name}.");
            }

            // What it used so far is counted at the old rate.
            entry.Count(time.GetUtcNow());
            entry.Memory = memory;
            entry.Cpu = cpu;
        }
    }

    /// <summary>What the running containers use together: their RAM, and the cores they keep busy.</summary>
    internal (MemorySize Memory, double Cpu) Load()
    {
        lock (_gate)
        {
            var running = _containers.Values.Where(entry => entry.Info.State == ContainerState.Running).ToList();
            return (running.Aggregate(MemorySize.Zero, (sum, entry) => sum + entry.Memory), running.Sum(entry => entry.CpuUsed));
        }
    }

    /// <summary>
    /// Whether the container is stopping, its stop waiting out its <see cref="SimulatedContainer.StopDuration"/>
    /// from when it began, so a test moves the clock past it only once it has.
    /// </summary>
    public bool IsStopping(string name)
    {
        lock (_gate)
        {
            return _containers.TryGetValue(name, out var entry) && entry.Stopping is not null;
        }
    }

    /// <summary>Removes a container, as <c>docker rm --force</c> would.</summary>
    public void Remove(string name)
    {
        lock (_gate)
        {
            if (_containers.Remove(name, out var entry))
            {
                // Whoever waits for it to stop can stop waiting: it is gone.
                entry.Stopping?.TrySetResult();
                entry.Stopping = null;
                entry.EndFollowers();
                Report(name, null);
            }
        }
    }

    public Task<IReadOnlyList<ContainerInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            EnsureConnected();
            IReadOnlyList<ContainerInfo> containers = [.. _containers.Values.Select(entry => entry.Info).OrderBy(info => info.Name, StringComparer.Ordinal)];
            return Task.FromResult(containers);
        }
    }

    public Task<Result> StartAsync(string name, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            EnsureConnected();
            if (!_containers.TryGetValue(name, out var entry))
            {
                return Task.FromResult<Result>(ContainerErrors.NotFound(name));
            }

            if (entry.Info.IsPartOfGameDeck)
            {
                return Task.FromResult<Result>(ContainerErrors.PartOfGameDeck(name));
            }

            if (entry.Info.State != ContainerState.Running)
            {
                SetState(entry, ContainerState.Running);
                foreach (var line in entry.StartLog)
                {
                    Write(entry, line);
                }
            }

            return Task.FromResult(Result.Success());
        }
    }

    public async Task<Result> StopAsync(string name, CancellationToken cancellationToken = default)
    {
        Task stopped;
        (Entry Entry, Task Saved)? startedStopping = null;
        lock (_gate)
        {
            EnsureConnected();
            if (!_containers.TryGetValue(name, out var entry))
            {
                return ContainerErrors.NotFound(name);
            }

            if (entry.Info.IsPartOfGameDeck)
            {
                return ContainerErrors.PartOfGameDeck(name);
            }

            if (entry.Info.State != ContainerState.Running)
            {
                return Result.Success();
            }

            // A second stop waits for the first, as with Docker.
            if (entry.Stopping is null)
            {
                // Its time runs from now, as IsStopping says, whenever the rest follows.
                entry.Stopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                startedStopping = (entry, Task.Delay(entry.StopDuration, time, CancellationToken.None));
            }

            stopped = entry.Stopping.Task;
        }

        if (startedStopping is var (stoppingEntry, saved))
        {
            // Not tied to the caller's token: like Docker, the container stops even if
            // nobody waits for it any more.
            _ = FinishStoppingAsync(stoppingEntry, saved);
        }

        await stopped.WaitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> RestartAsync(string name, CancellationToken cancellationToken = default)
    {
        var stopped = await StopAsync(name, cancellationToken);
        return stopped.Succeeded ? await StartAsync(name, cancellationToken) : stopped;
    }

    public Task<Result<IAsyncEnumerable<string>>> FollowLogsAsync(string name, int tail, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tail);
        return FollowAsync(name, log => log.TakeLast(tail), cancellationToken);
    }

    public Task<Result<IAsyncEnumerable<string>>> FollowLogsSinceAsync(string name, DateTimeOffset since, CancellationToken cancellationToken = default) =>
        FollowAsync(name, log => log.Where(entry => entry.At >= since), cancellationToken);

    public Task<Result<IReadOnlyList<LogLine>>> ReadLogsAsync(string name, int tail, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tail);

        lock (_gate)
        {
            EnsureConnected();
            if (!_containers.TryGetValue(name, out var entry))
            {
                return Task.FromResult<Result<IReadOnlyList<LogLine>>>(ContainerErrors.NotFound(name));
            }

            if (entry.Info.IsPartOfGameDeck)
            {
                return Task.FromResult<Result<IReadOnlyList<LogLine>>>(ContainerErrors.PartOfGameDeck(name));
            }

            return Task.FromResult(Result.Success<IReadOnlyList<LogLine>>([.. entry.Log.TakeLast(tail).Select(entry => new LogLine(entry.At, entry.Line))]));
        }
    }

    private Task<Result<IAsyncEnumerable<string>>> FollowAsync(
        string name,
        Func<IEnumerable<(DateTimeOffset At, string Line)>, IEnumerable<(DateTimeOffset At, string Line)>> first,
        CancellationToken cancellationToken)
    {
        var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        lock (_gate)
        {
            EnsureConnected();
            if (!_containers.TryGetValue(name, out var entry))
            {
                return Task.FromResult<Result<IAsyncEnumerable<string>>>(ContainerErrors.NotFound(name));
            }

            if (entry.Info.IsPartOfGameDeck)
            {
                return Task.FromResult<Result<IAsyncEnumerable<string>>>(ContainerErrors.PartOfGameDeck(name));
            }

            foreach (var (_, line) in first(entry.Log))
            {
                channel.Writer.TryWrite(line);
            }

            if (entry.Info.State == ContainerState.Running)
            {
                entry.Followers.Add(channel.Writer);
                cancellationToken.Register(() =>
                {
                    lock (_gate)
                    {
                        entry.Followers.Remove(channel.Writer);
                    }

                    channel.Writer.TryComplete();
                });
            }
            else
            {
                channel.Writer.TryComplete();
            }
        }

        return Task.FromResult(Result.Success(channel.Reader.ReadAllAsync(cancellationToken)));
    }

    public Task<IReadOnlyDictionary<string, ContainerUsage>> ReadUsageAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);

        lock (_gate)
        {
            EnsureConnected();
            var now = time.GetUtcNow();
            var usage = new Dictionary<string, ContainerUsage>(StringComparer.Ordinal);
            foreach (var name in names)
            {
                if (_containers.TryGetValue(name, out var entry)
                    && entry.Info is { State: ContainerState.Running, IsPartOfGameDeck: false })
                {
                    entry.Count(now);
                    usage[name] = new ContainerUsage(now, entry.Memory, entry.CpuTime, entry.CpuPeriods, entry.ThrottledPeriods);
                }
            }

            return Task.FromResult<IReadOnlyDictionary<string, ContainerUsage>>(usage);
        }
    }

    public Task<MemorySize> GetHostMemoryAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            EnsureConnected();
            return Task.FromResult(_hostMemory);
        }
    }

    public IAsyncEnumerable<ContainerChange> Watch(CancellationToken cancellationToken)
    {
        var channel = Channel.CreateUnbounded<ContainerChange>(new UnboundedChannelOptions { SingleReader = true });
        lock (_gate)
        {
            if (_connected)
            {
                _watchers.Add(channel.Writer);
            }
            else
            {
                channel.Writer.TryComplete(LostConnection());
            }
        }

        cancellationToken.Register(() =>
        {
            lock (_gate)
            {
                _watchers.Remove(channel.Writer);
            }

            channel.Writer.TryComplete();
        });

        return channel.Reader.ReadAllAsync(cancellationToken);
    }

    private async Task FinishStoppingAsync(Entry entry, Task saved)
    {
        await saved;

        lock (_gate)
        {
            // Removed in the meantime: Remove has already let the waiters go.
            if (entry.Stopping is not { } stopping)
            {
                return;
            }

            entry.Stopping = null;
            SetState(entry, ContainerState.Exited);
            stopping.TrySetResult();
        }
    }

    private static IOException LostConnection() => new("The simulated connection to Docker is lost.");

    // Callers hold the gate.
    private void EnsureConnected()
    {
        if (!_connected)
        {
            throw LostConnection();
        }
    }

    // Callers hold the gate, so watchers see changes in the order they happened.
    private void SetState(Entry entry, ContainerState state)
    {
        var now = time.GetUtcNow();
        entry.Count(now);
        if (state == ContainerState.Running && entry.Info.State != ContainerState.Running)
        {
            // Like Docker's, the counters start again with each start.
            entry.StartCounting(now);
        }

        entry.Info = entry.Info with { State = state };
        if (state != ContainerState.Running)
        {
            entry.EndFollowers();
        }

        Report(entry.Info.Name, entry.Info);
    }

    private void Report(string name, ContainerInfo? container)
    {
        var change = new ContainerChange(name, container);
        foreach (var watcher in _watchers)
        {
            watcher.TryWrite(change);
        }
    }

    private sealed class Entry(ContainerInfo info, TimeSpan stopDuration, double? cpuLimit)
    {
        // The length of a CPU scheduler period, as with Docker's default CFS period.
        private static readonly TimeSpan _period = TimeSpan.FromMilliseconds(100);

        // Time spent running under the CPU limit, and the part of it held back by the limit.
        private TimeSpan _limited;
        private TimeSpan _throttled;

        public ContainerInfo Info { get; set; } = info;

        public TimeSpan StopDuration { get; } = stopDuration;

        public MemorySize Memory { get; set; }

        public double Cpu { get; set; }

        /// <summary>The cores it keeps busy: what it wants, up to its limit.</summary>
        public double CpuUsed => Math.Min(Cpu, cpuLimit ?? Cpu);

        /// <summary>Until when <see cref="CpuTime"/> and the periods are counted.</summary>
        public DateTimeOffset CountedUntil { get; set; }

        public TimeSpan CpuTime { get; private set; }

        public long CpuPeriods => _limited.Ticks / _period.Ticks;

        public long ThrottledPeriods => _throttled.Ticks / _period.Ticks;

        /// <summary>Counts what it used until now, if it is running.</summary>
        public void Count(DateTimeOffset now)
        {
            var elapsed = now - CountedUntil;
            CountedUntil = now;
            if (Info.State != ContainerState.Running || elapsed <= TimeSpan.Zero)
            {
                return;
            }

            CpuTime += elapsed * CpuUsed;
            if (cpuLimit is { } limit)
            {
                _limited += elapsed;
                if (Cpu > limit)
                {
                    _throttled += elapsed;
                }
            }
        }

        public void StartCounting(DateTimeOffset now)
        {
            CountedUntil = now;
            CpuTime = TimeSpan.Zero;
            _limited = TimeSpan.Zero;
            _throttled = TimeSpan.Zero;
        }

        /// <summary>Set while the container is stopping; completes when it has stopped.</summary>
        public TaskCompletionSource? Stopping { get; set; }

        /// <summary>Everything the container has written, kept like Docker's log.</summary>
        public IReadOnlyList<string> StartLog { get; init; } = [];

        public List<(DateTimeOffset At, string Line)> Log { get; } = [];

        /// <summary>Those following the log, until the container stops.</summary>
        public List<ChannelWriter<string>> Followers { get; } = [];

        public void EndFollowers(Exception? error = null)
        {
            foreach (var follower in Followers)
            {
                follower.TryComplete(error);
            }

            Followers.Clear();
        }
    }
}
