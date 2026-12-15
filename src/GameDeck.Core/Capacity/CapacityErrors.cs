using GameDeck.Core.Servers;

namespace GameDeck.Core.Capacity;

/// <summary>The expected refusals of the capacity rules: RAM and exclusive groups.</summary>
public static class CapacityErrors
{
    /// <summary>The code of <see cref="Exceeded"/>, whatever server it is about.</summary>
    public const string ExceededCode = "capacity.exceeded";

    /// <summary>The code of <see cref="GroupTaken"/>, whatever server it is about.</summary>
    public const string GroupTakenCode = "capacity.group-taken";

    public static Error InvalidPlan { get; } = new(
        "capacity.invalid-plan",
        $"Plan for more than nothing and at most {CapacityLimits.Most}.");

    public static Error InvalidLimits { get; } = new(
        "capacity.invalid-limits",
        $"The baseline and the reserve must each be between nothing and {CapacityLimits.Most}.");

    public static Error InvalidGroup { get; } = new(
        "capacity.invalid-group",
        $"Give the exclusive group a name of up to {Server.MaxExclusiveGroupLength} characters, or none.");

    public static Error HostUnreachable { get; } = new(
        "capacity.host-unreachable",
        "The panel cannot reach Docker to check the host's RAM. Try again in a moment.");

    /// <summary>The server does not fit. The owner may start it anyway.</summary>
    public static Error Exceeded(string serverName, MemorySize needed, MemorySize free) => new(
        ExceededCode,
        free > MemorySize.Zero
            ? $"{serverName} is planned to use {needed} of RAM, but only {free} is free. Stop another server first."
            : $"{serverName} is planned to use {needed} of RAM, but none is free. Stop another server first.");

    /// <summary>Another server of its exclusive group runs. The owner may start it anyway.</summary>
    public static Error GroupTaken(string serverName, string group, string runningName) => new(
        GroupTakenCode,
        $"{serverName} is in the exclusive group {group} with {runningName}, which is running. Only one of them runs at a time, so stop {runningName} first.");
}
