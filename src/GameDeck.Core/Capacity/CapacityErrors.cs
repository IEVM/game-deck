namespace GameDeck.Core.Capacity;

/// <summary>The expected refusals of planning the host's RAM.</summary>
public static class CapacityErrors
{
    public static Error InvalidPlan { get; } = new(
        "capacity.invalid-plan",
        $"Plan for more than nothing and at most {CapacityLimits.Most}.");

    public static Error InvalidLimits { get; } = new(
        "capacity.invalid-limits",
        $"The baseline and the reserve must each be between nothing and {CapacityLimits.Most}.");
}
