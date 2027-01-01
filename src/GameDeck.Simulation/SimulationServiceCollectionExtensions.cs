using GameDeck.Core.Backups;
using GameDeck.Core.Catalog;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Updates;
using GameDeck.Core.Usage;
using GameDeck.Simulation.Backups;
using GameDeck.Simulation.Catalog;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using GameDeck.Simulation.Updates;
using GameDeck.Simulation.Usage;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Simulation;

public static class SimulationServiceCollectionExtensions
{
    /// <summary>
    /// Adds the services of GameDeck.Simulation: simulated adapters that stand in for Docker,
    /// the host, the updater, GitHub, the catalog, the game data folder and the game servers' RCON. The simulated runtime starts empty; the host puts
    /// containers into it.
    /// </summary>
    public static IServiceCollection AddSimulation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<SimulatedContainerRuntime>();
        services.AddSingleton<IContainerRuntime>(provider => provider.GetRequiredService<SimulatedContainerRuntime>());
        services.AddSingleton<SimulatedHost>();
        services.AddSingleton<IHostUsageReader>(provider => provider.GetRequiredService<SimulatedHost>());
        services.AddSingleton<SimulatedUpdater>();
        services.AddSingleton<IUpdater>(provider => provider.GetRequiredService<SimulatedUpdater>());
        services.AddSingleton<SimulatedReleaseFeed>();
        services.AddSingleton<IReleaseFeed>(provider => provider.GetRequiredService<SimulatedReleaseFeed>());
        services.AddSingleton<SimulatedCatalogFeed>();
        services.AddSingleton<ICatalogFeed>(provider => provider.GetRequiredService<SimulatedCatalogFeed>());
        services.AddSingleton<SimulatedGameFiles>();
        services.AddSingleton<IGameFiles>(provider => provider.GetRequiredService<SimulatedGameFiles>());
        services.AddSingleton<SimulatedRcon>();
        services.AddSingleton<IRconClient>(provider => provider.GetRequiredService<SimulatedRcon>());
        services.AddSingleton<SimulatedBackupStore>();
        services.AddSingleton<IBackupStore>(provider => provider.GetRequiredService<SimulatedBackupStore>());

        return services;
    }
}
