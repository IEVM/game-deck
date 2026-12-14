using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core;

public static class CoreServiceCollectionExtensions
{
    /// <summary>Adds the services of GameDeck.Core: use cases and domain services.</summary>
    public static IServiceCollection AddCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
