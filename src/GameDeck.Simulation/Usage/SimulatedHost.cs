using GameDeck.Core;
using GameDeck.Core.Usage;
using GameDeck.Simulation.Containers;

namespace GameDeck.Simulation.Usage;

/// <summary>
/// The machine the <see cref="SimulatedContainerRuntime"/> runs on. Its RAM is the
/// runtime's <see cref="SimulatedContainerRuntime.HostMemory"/>; what it uses is the
/// system's share and what the running containers use. What did not fit is in swap, and
/// counts as time waited for memory; CPU beyond its cores as time waited for a core. A
/// container held to a CPU limit counts with what the limit lets it use.
/// </summary>
/// <remarks>
/// Its counters grow at the rate seen when it is read, for the whole time since the reading
/// before: a server started just before a reading counts as having run since the last one.
/// </remarks>
public sealed class SimulatedHost(SimulatedContainerRuntime runtime, TimeProvider time) : IHostUsageReader
{
    /// <summary>The RAM the system uses besides the containers.</summary>
    public static readonly MemorySize SystemMemory = MemorySize.FromGibibytes(1);

    public const int DefaultCores = 8;

    private readonly Lock _gate = new();
    private DateTimeOffset _countedUntil = time.GetUtcNow();
    private int _cores = DefaultCores;
    private TimeSpan _cpuTime;
    private TimeSpan _cpuBusy;
    private TimeSpan _cpuWait;
    private TimeSpan _memoryWait;

    /// <summary>The CPU cores of the simulated host.</summary>
    public int Cores
    {
        get
        {
            lock (_gate)
            {
                return _cores;
            }
        }

        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            lock (_gate)
            {
                _cores = value;
            }
        }
    }

    public Task<HostUsage> ReadAsync(CancellationToken cancellationToken = default)
    {
        var (containerMemory, cpu) = runtime.Load();
        var memory = runtime.HostMemory;

        lock (_gate)
        {
            var now = time.GetUtcNow();
            var elapsed = now - _countedUntil;
            _countedUntil = now;

            var wanted = SystemMemory + containerMemory;
            _cpuTime += elapsed * _cores;
            _cpuBusy += elapsed * Math.Min(cpu, _cores);
            if (cpu > _cores)
            {
                _cpuWait += elapsed;
            }

            if (wanted > memory)
            {
                _memoryWait += elapsed;
            }

            var used = wanted > memory ? memory : wanted;
            return Task.FromResult(new HostUsage(now, memory, used, wanted - used, _cores, _cpuTime, _cpuBusy, _cpuWait, _memoryWait, Load: cpu));
        }
    }
}
