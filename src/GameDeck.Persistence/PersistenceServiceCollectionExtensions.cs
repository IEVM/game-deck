using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Capacity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Combinations;
using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using GameDeck.Core.Usage;
using GameDeck.Persistence.Accounts;
using GameDeck.Persistence.Activity;
using GameDeck.Persistence.Backups;
using GameDeck.Persistence.Capacity;
using GameDeck.Persistence.Catalog;
using GameDeck.Persistence.Combinations;
using GameDeck.Persistence.Schedules;
using GameDeck.Persistence.Secrets;
using GameDeck.Persistence.Servers;
using GameDeck.Persistence.Updates;
using GameDeck.Persistence.Usage;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Adds the services of GameDeck.Persistence: the SQLite database, Identity's account
    /// storage, the servers, the capacity limits, the activity log, the catalog versions, the backup settings, and the cookie keys,
    /// which are kept in the database so sign-ins survive restarts and updates, encrypted with
    /// the panel's secret key when it has one.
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

        // With a secret key, Data Protection's keys are stored encrypted with it; see
        // docs/security.md. The host says where the key file is. A key file that is set must
        // hold a key, or the panel does not start.
        services.AddOptions<SecretKeyOptions>()
            .Validate(
                options => options.KeyFile is null || SecretKey.TryRead(options.KeyFile, out _),
                "Secrets:KeyFile must be a file the panel can read, holding 32 bytes in base64, as install.sh makes it.")
            .ValidateOnStart();
        services.AddSingleton<PanelSecretKey>();
        services.AddOptions<KeyManagementOptions>().Configure<PanelSecretKey>((options, secret) =>
        {
            if (secret.Key is { } key)
            {
                options.XmlEncryptor = new SecretKeyXmlEncryptor(key);
            }
        });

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
        services.AddSingleton<IBackupSettingsStore, BackupSettingsStore>();
        services.AddSingleton<IBackupRetentionStore, BackupRetentionStore>();
        services.AddSingleton<IBackupCheckStore, BackupCheckStore>();
        services.AddSingleton<IServerScheduleStore, ServerScheduleStore>();
        services.AddSingleton<IOldBackupFlagStore, OldBackupFlagStore>();
        services.AddSingleton<INewestBackupStore, NewestBackupStore>();

        return services;
    }
}
