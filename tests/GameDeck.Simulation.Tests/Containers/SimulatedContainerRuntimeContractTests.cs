using GameDeck.Core.Containers;
using GameDeck.Simulation.Containers;
using GameDeck.Testing;

namespace GameDeck.Simulation.Tests.Containers;

/// <summary>The simulated runtime keeps the same contract as Docker.</summary>
public sealed class SimulatedContainerRuntimeContractTests : ContainerRuntimeContract
{
    private readonly SimulatedContainerRuntime _runtime = new(TimeProvider.System);

    protected override IContainerRuntime Runtime => _runtime;

    protected override string Image => "gamedeck/simulated-game:1";

    protected override Task<string> CreateContainerAsync(bool running, string? composeProject = null, TimeSpan stopDuration = default, bool partOfGameDeck = false)
    {
        var name = $"gamedeck-test-{Guid.NewGuid():N}";
        _runtime.Add(new SimulatedContainer(name, Image)
        {
            State = running ? ContainerState.Running : ContainerState.Exited,
            ComposeProject = composeProject,
            StopDuration = stopDuration,
            IsPartOfGameDeck = partOfGameDeck,
        });
        return Task.FromResult(name);
    }

    protected override Task WriteLogAsync(string name, string line)
    {
        _runtime.WriteLog(name, line);
        return Task.CompletedTask;
    }

    protected override Task RemoveContainerAsync(string name)
    {
        _runtime.Remove(name);
        return Task.CompletedTask;
    }
}
