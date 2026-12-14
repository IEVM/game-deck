using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Simulation;

public static class SimulationServiceCollectionExtensions
{
    /// <summary>Adds the services of GameDeck.Simulation: simulated adapters that stand in for Docker and the host.</summary>
    public static IServiceCollection AddSimulation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
