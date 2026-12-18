using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Servers;
using GameDeck.Persistence.Accounts;
using GameDeck.Persistence.Activity;
using GameDeck.Persistence.Capacity;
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
/// them and the RAM kept back from them, the activity log, the history of what the host and
/// the servers used, and the keys that protect sign-in cookies. Create one per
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

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // SQLite has no date type, and EF Core cannot compare or sort DateTimeOffset
        // stored as text. A number keeps them comparable; all times are stored in UTC.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        configurationBuilder.Properties<UserId>().HaveConversion<UserIdConverter>();
        configurationBuilder.Properties<ServerId>().HaveConversion<ServerIdConverter>();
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
    }
}
