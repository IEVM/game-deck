using GameDeck.Core.Containers;
using GameDeck.Core.Updates;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Simulation;

public static class SimulationServiceCollectionExtensions
{
    /// <summary>
    /// Adds the services of GameDeck.Simulation: simulated adapters that stand in for Docker,
    /// the host, the updater and GitHub. The simulated runtime starts empty; the host puts
    /// containers into it.
    /// </summary>
    public static IServiceCollection AddSimulation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<SimulatedContainerRuntime>();
        services.AddSingleton<IContainerRuntime>(provider => provider.GetRequiredService<SimulatedContainerRuntime>());
        services.AddSingleton<SimulatedUpdater>();
        services.AddSingleton<IUpdater>(provider => provider.GetRequiredService<SimulatedUpdater>());
        services.AddSingleton<SimulatedReleaseFeed>();
        services.AddSingleton<IReleaseFeed>(provider => provider.GetRequiredService<SimulatedReleaseFeed>());

        return services;
    }
}
