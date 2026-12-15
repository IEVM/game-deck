namespace GameDeck.Core.Containers;

/// <summary>The expected refusals of container operations.</summary>
public static class ContainerErrors
{
    public static Error NotFound(string name) => new(
        "containers.not-found",
        $"There is no container named {name}. It may have been removed or renamed.");
}
