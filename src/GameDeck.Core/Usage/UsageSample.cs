using GameDeck.Core.Servers;

namespace GameDeck.Core.Usage;

/// <summary>
/// What the host and the servers used at one moment: amounts as they were then, and rates
/// over the time since the sample before. A rate is null when there is nothing to compare
/// with: on the first sample, after a server starts, or when the reading failed.
/// </summary>
/// <param name="At">When it was taken.</param>
/// <param name="Host">The whole host; null if it could not be read.</param>
/// <param name="ServersRead">
/// Whether Docker could be asked about the servers. If not, <paramref name="Servers"/> is
/// empty, though servers may be running.
/// </param>
/// <param name="Servers">The servers that were running, by ID.</param>
public sealed record UsageSample(
    DateTimeOffset At,
    HostSample? Host,
    bool ServersRead,
    IReadOnlyDictionary<ServerId, ServerSample> Servers);

/// <summary>What the whole host used. Percentages are from 0 to 100.</summary>
/// <param name="Memory">The RAM the host has.</param>
/// <param name="MemoryUsed">The RAM in use, without what the kernel can drop at once.</param>
/// <param name="SwapUsed">The swap in use.</param>
/// <param name="Cores">The CPU cores the host has.</param>
/// <param name="CpuPercent">How busy its cores were: 100 when all of them were.</param>
/// <param name="CpuWaitPercent">Of the time, how much at least one task waited for a core; null where the kernel does not count it.</param>
/// <param name="MemoryWaitPercent">Of the time, how much at least one task waited for memory; null where the kernel does not count it.</param>
/// <param name="Load">The tasks running or waiting to run, averaged over the last minute.</param>
public sealed record HostSample(
    MemorySize Memory,
    MemorySize MemoryUsed,
    MemorySize SwapUsed,
    int Cores,
    double? CpuPercent,
    double? CpuWaitPercent,
    double? MemoryWaitPercent,
    double Load);

/// <summary>What one server used. Percentages are from 0 to 100.</summary>
/// <param name="Memory">The RAM it used.</param>
/// <param name="CpuPercent">Its share of the host's CPU: 25 when it kept 2 of 8 cores busy.</param>
/// <param name="ThrottledPercent">
/// How often its CPU limit held it back, of the times it ran; null without a limit, or
/// with one it has not run under yet.
/// </param>
public sealed record ServerSample(
    MemorySize Memory,
    double? CpuPercent,
    double? ThrottledPercent);
