using GameDeck.Core.Containers;

namespace GameDeck.Simulation.Containers;

/// <summary>A container to put into the <see cref="SimulatedContainerRuntime"/>.</summary>
/// <param name="Name">Its name, as Docker would know it.</param>
/// <param name="Image">The image it pretends to run.</param>
public sealed record SimulatedContainer(string Name, string Image)
{
    public ContainerState State { get; init; } = ContainerState.Exited;

    public string? ComposeProject { get; init; }

    public string? ComposeConfigFiles { get; init; }

    /// <summary>Whether it is one of GameDeck's own containers, which the runtime does not start, stop or read.</summary>
    public bool IsPartOfGameDeck { get; init; }

    /// <summary>How long it takes to stop, like a game saving its world before it exits.</summary>
    public TimeSpan StopDuration { get; init; }
}
