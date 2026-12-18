using GameDeck.Core.Containers;
using GameDeck.Core.Servers;

namespace GameDeck.Core.Capacity;

/// <summary>
/// What the host's RAM is planned for: the baseline, measured or the owner's, the owner's
/// reserve, and each server that is running or about to be, at its "plan for" value. It
/// also tells which exclusive groups have a server running.
/// </summary>
/// <param name="HostMemory">The host's RAM.</param>
/// <param name="Limits">What the owner keeps back from servers.</param>
/// <param name="MeasuredBaseline">The baseline as <see cref="BaselineMeasurement"/> measured it, if it has.</param>
/// <param name="Servers">The servers that count: running, paused or restarting in Docker, or starting.</param>
public sealed record CapacityForecast(
    MemorySize HostMemory,
    CapacityLimits Limits,
    MemorySize? MeasuredBaseline,
    IReadOnlyList<ServerSummary> Servers)
{
    /// <summary>Whether the plan counts the measured baseline rather than the owner's.</summary>
    public bool IsBaselineMeasured => Limits.Mode == BaselineMode.Measured && MeasuredBaseline is not null;

    /// <summary>What the plan keeps back for the host and everything that is not a server.</summary>
    public MemorySize Baseline => IsBaselineMeasured ? MeasuredBaseline!.Value : Limits.Baseline;

    /// <summary>The RAM left for servers once the baseline and the reserve are kept back.</summary>
    public MemorySize ForServers => HostMemory - Baseline - Limits.Reserve;

    /// <summary>What the servers that count are planned to use.</summary>
    public MemorySize Planned => Servers.Aggregate(MemorySize.Zero, (sum, server) => sum + server.MemoryToPlanFor);

    /// <summary>What is left; below zero once the owner has started servers beyond it.</summary>
    public MemorySize Free => ForServers - Planned;

    public bool Counts(ServerId server) => Servers.Any(counted => counted.Id == server);

    public bool Fits(MemorySize memory) => memory <= Free;

    /// <summary>A server that counts and shares an exclusive group with this one, if any.</summary>
    public ServerSummary? RivalOf(ServerSummary server) => Servers.FirstOrDefault(server.SharesGroupWith);

    /// <summary>The forecast from what Docker reports and which servers are starting.</summary>
    internal static CapacityForecast Of(
        MemorySize hostMemory,
        CapacityLimits limits,
        MemorySize? measuredBaseline,
        IEnumerable<ServerSummary> servers,
        IEnumerable<ContainerInfo> containers,
        IReadOnlySet<ServerId> starting)
    {
        // A paused game keeps its memory, and a restarting one is about to use it again.
        var active = containers
            .Where(container => container.State is ContainerState.Running or ContainerState.Paused or ContainerState.Restarting)
            .Select(container => container.Name)
            .ToHashSet(StringComparer.Ordinal);

        return new CapacityForecast(
            hostMemory,
            limits,
            measuredBaseline,
            [.. servers.Where(server => starting.Contains(server.Id) || active.Contains(server.ContainerName))]);
    }
}
