namespace GameDeck.Core.Containers;

/// <summary>
/// What a running container uses, read at one moment. The CPU figures count up from when
/// the container started, so a rate takes two readings.
/// </summary>
/// <param name="ReadAt">When the runtime read it.</param>
/// <param name="Memory">
/// The RAM it uses, as <c>docker stats</c> counts it: without file cache the kernel can
/// drop when it needs the room.
/// </param>
/// <param name="CpuTime">The CPU time its processes have used, on all cores together.</param>
/// <param name="CpuPeriods">The scheduler periods it ran in under a CPU limit; none without a limit.</param>
/// <param name="ThrottledPeriods">Of those periods, the ones in which the limit held it back.</param>
public sealed record ContainerUsage(
    DateTimeOffset ReadAt,
    MemorySize Memory,
    TimeSpan CpuTime,
    long CpuPeriods = 0,
    long ThrottledPeriods = 0);
