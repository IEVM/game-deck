using GameDeck.Core;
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

    /// <summary>The RAM it uses while it runs.</summary>
    public MemorySize Memory { get; init; } = MemorySize.FromMebibytes(512);

    /// <summary>The CPU it wants while it runs, in cores: 1.5 keeps one core and half of another busy.</summary>
    public double Cpu { get; init; } = 0.25;

    /// <summary>The cores it may use at most, as <c>cpus:</c> in Compose sets; null for no limit.</summary>
    public double? CpuLimit { get; init; }

    /// <summary>What the game in it writes each time it starts, such as that it is ready for players.</summary>
    public IReadOnlyList<string> StartLog { get; init; } = [];
}
