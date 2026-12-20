using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Combinations;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using GameDeck.Core.Usage;
using GameDeck.Persistence.Accounts;
using GameDeck.Persistence.Activity;
using GameDeck.Persistence.Capacity;
using GameDeck.Persistence.Catalog;
using GameDeck.Persistence.Combinations;
using GameDeck.Persistence.Servers;
using GameDeck.Persistence.Updates;
using GameDeck.Persistence.Usage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Adds the services of GameDeck.Persistence: the SQLite database, Identity's account
    /// storage, the servers, the capacity limits, the activity log, the catalog versions, and the cookie keys,
    /// which are kept in the database so sign-ins survive restarts and updates.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">A SQLite connection string, such as <c>Data Source=/data/gamedeck.db</c>.</param>
    public static IServiceCollection AddPersistence(this IServiceCollection services, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContextFactory<GameDeckDbContext>(options => options.UseSqlite(connectionString));

        // Identity's stores take a context from the container. Each scope gets its own,
        // made by the same factory.
        services.AddScoped(provider =>
            provider.GetRequiredService<IDbContextFactory<GameDeckDbContext>>().CreateDbContext());

        new IdentityBuilder(typeof(User), services).AddEntityFrameworkStores<GameDeckDbContext>();

        services.AddDataProtection()
            .SetApplicationName("GameDeck")
            .PersistKeysToDbContext<GameDeckDbContext>();

        services.AddSingleton<IAccountDirectory, AccountDirectory>();
        services.AddSingleton<IServerStore, ServerStore>();
        services.AddSingleton<IServerPermissionStore, ServerPermissionStore>();
        services.AddSingleton<ICapacityLimitsStore, CapacityLimitsStore>();
        services.AddSingleton<IUpdateScheduleStore, UpdateScheduleStore>();
        services.AddSingleton<IActivityLog, ActivityLog>();
        services.AddSingleton<IUsageHistory, UsageHistory>();
        services.AddSingleton<ICombinationStore, CombinationStore>();
        services.AddSingleton<CatalogStore>();
        services.AddSingleton<ICatalogStore>(provider => provider.GetRequiredService<CatalogStore>());
        services.AddSingleton<ICatalogSource>(provider => provider.GetRequiredService<CatalogStore>());

        return services;
    }
}
