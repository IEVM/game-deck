namespace GameDeck.Core.Usage;

/// <summary>
/// One reading of what the whole host uses. The times are counters that grow from when the
/// host started: what happened between two readings is the difference between them.
/// </summary>
/// <param name="ReadAt">When it was read.</param>
/// <param name="Memory">The RAM the host has.</param>
/// <param name="MemoryUsed">The RAM in use, without what the kernel can drop at once, such as file cache.</param>
/// <param name="SwapUsed">The swap in use.</param>
/// <param name="Cores">The CPU cores the host has.</param>
/// <param name="CpuTime">The time of all cores together: each second, one second for every core.</param>
/// <param name="CpuBusy">The part of <paramref name="CpuTime"/> the cores were busy, neither idle nor waiting for the disk.</param>
/// <param name="CpuWait">How long at least one task waited for a core; null where the kernel does not count it.</param>
/// <param name="MemoryWait">How long at least one task waited for memory to be freed; null where the kernel does not count it.</param>
/// <param name="Load">The tasks running or waiting to run, averaged over the last minute.</param>
public sealed record HostUsage(
    DateTimeOffset ReadAt,
    MemorySize Memory,
    MemorySize MemoryUsed,
    MemorySize SwapUsed,
    int Cores,
    TimeSpan CpuTime,
    TimeSpan CpuBusy,
    TimeSpan? CpuWait,
    TimeSpan? MemoryWait,
    double Load);
