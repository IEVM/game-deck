using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>Adds the services of GameDeck.Infrastructure: adapters to the real world: database, Docker and the host.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
