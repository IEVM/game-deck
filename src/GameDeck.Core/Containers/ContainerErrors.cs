namespace GameDeck.Core.Containers;

/// <summary>The expected refusals of container operations.</summary>
public static class ContainerErrors
{
    public static Error NotFound(string name) => new(
        "containers.not-found",
        $"There is no container named {name}. It may have been removed or renamed.");

    public static Error PartOfGameDeck(string name) => new(
        "containers.part-of-gamedeck",
        $"{name} is one of GameDeck's own containers, which the panel does not start, stop or read.");
}
