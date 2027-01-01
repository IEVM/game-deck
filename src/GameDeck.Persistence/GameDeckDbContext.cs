using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Combinations;
using GameDeck.Core.Servers;
using GameDeck.Persistence.Accounts;
using GameDeck.Persistence.Activity;
using GameDeck.Persistence.Backups;
using GameDeck.Persistence.Capacity;
using GameDeck.Persistence.Catalog;
using GameDeck.Persistence.Combinations;
using GameDeck.Persistence.Schedules;
using GameDeck.Persistence.Servers;
using GameDeck.Persistence.Updates;
using GameDeck.Persistence.Usage;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GameDeck.Persistence;

/// <summary>
/// The panel's database: Identity's account tables, the servers, who may do what with
/// them, the RAM kept back from them and the quick combinations of them, the activity log, the history of what the host and
/// the servers used, the catalog's versions, the backup destinations, and the keys that protect sign-in cookies. Create one per
/// operation through <see cref="IDbContextFactory{TContext}"/>; never hold one for a
/// page's lifetime.
/// </summary>
public sealed class GameDeckDbContext(DbContextOptions<GameDeckDbContext> options)
    : IdentityUserContext<User, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Server> Servers => Set<Server>();

    internal DbSet<ServerPermissionGrant> ServerPermissions => Set<ServerPermissionGrant>();

    internal DbSet<StoredCapacityLimits> CapacityLimits => Set<StoredCapacityLimits>();

    internal DbSet<StoredUpdateSchedule> UpdateSchedule => Set<StoredUpdateSchedule>();

    public DbSet<ActivityEntry> Activity => Set<ActivityEntry>();

    internal DbSet<StoredUsageMinute> UsageMinutes => Set<StoredUsageMinute>();

    internal DbSet<StoredCombination> Combinations => Set<StoredCombination>();

    internal DbSet<StoredCatalogVersion> CatalogVersions => Set<StoredCatalogVersion>();

    internal DbSet<StoredCatalogManifest> CatalogManifests => Set<StoredCatalogManifest>();

    internal DbSet<StoredBackupDestination> BackupDestinations => Set<StoredBackupDestination>();

    internal DbSet<StoredBackupPassword> BackupPassword => Set<StoredBackupPassword>();

    internal DbSet<StoredBackupRetention> BackupRetention => Set<StoredBackupRetention>();

    internal DbSet<StoredBackupCheck> BackupChecks => Set<StoredBackupCheck>();

    internal DbSet<StoredServerSchedule> ServerSchedules => Set<StoredServerSchedule>();

    internal DbSet<StoredOldBackupFlag> OldBackupFlag => Set<StoredOldBackupFlag>();

    internal DbSet<StoredNewestBackup> NewestBackups => Set<StoredNewestBackup>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // SQLite has no date type, and EF Core cannot compare or sort DateTimeOffset
        // stored as text. A number keeps them comparable; all times are stored in UTC.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        configurationBuilder.Properties<UserId>().HaveConversion<UserIdConverter>();
        configurationBuilder.Properties<ServerId>().HaveConversion<ServerIdConverter>();
        configurationBuilder.Properties<CombinationId>().HaveConversion<CombinationIdConverter>();
        configurationBuilder.Properties<BackupDestinationId>().HaveConversion<BackupDestinationIdConverter>();
        configurationBuilder.Properties<MemorySize>().HaveConversion<MemorySizeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfiguration(new UserConfiguration());
        UserConfiguration.NameIdentityTables(builder);
        builder.ApplyConfiguration(new ServerConfiguration());
        builder.ApplyConfiguration(new ServerPermissionGrantConfiguration());
        builder.ApplyConfiguration(new StoredCapacityLimitsConfiguration());
        builder.ApplyConfiguration(new StoredUpdateScheduleConfiguration());
        builder.ApplyConfiguration(new ActivityEntryConfiguration());
        builder.ApplyConfiguration(new StoredUsageMinuteConfiguration());
        builder.ApplyConfiguration(new StoredCombinationConfiguration());
        builder.ApplyConfiguration(new StoredCombinationServerConfiguration());
        builder.ApplyConfiguration(new StoredCatalogVersionConfiguration());
        builder.ApplyConfiguration(new StoredCatalogManifestConfiguration());
        builder.ApplyConfiguration(new StoredBackupDestinationConfiguration());
        builder.ApplyConfiguration(new StoredBackupPasswordConfiguration());
        builder.ApplyConfiguration(new StoredBackupRetentionConfiguration());
        builder.ApplyConfiguration(new StoredBackupCheckConfiguration());
        builder.ApplyConfiguration(new StoredServerScheduleConfiguration());
        builder.ApplyConfiguration(new StoredOldBackupFlagConfiguration());
        builder.ApplyConfiguration(new StoredNewestBackupConfiguration());
    }
}
