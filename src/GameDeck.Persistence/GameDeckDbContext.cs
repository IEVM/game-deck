using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Servers;
using GameDeck.Persistence.Accounts;
using GameDeck.Persistence.Activity;
using GameDeck.Persistence.Servers;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GameDeck.Persistence;

/// <summary>
/// The panel's database: Identity's account tables, the servers and who may do what with
/// them, the activity log, and the keys that protect sign-in cookies. Create one per
/// operation through <see cref="IDbContextFactory{TContext}"/>; never hold one for a
/// page's lifetime.
/// </summary>
public sealed class GameDeckDbContext(DbContextOptions<GameDeckDbContext> options)
    : IdentityUserContext<User, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<Server> Servers => Set<Server>();

    internal DbSet<ServerPermissionGrant> ServerPermissions => Set<ServerPermissionGrant>();

    public DbSet<ActivityEntry> Activity => Set<ActivityEntry>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        // SQLite has no date type, and EF Core cannot compare or sort DateTimeOffset
        // stored as text. A number keeps them comparable; all times are stored in UTC.
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
        configurationBuilder.Properties<UserId>().HaveConversion<UserIdConverter>();
        configurationBuilder.Properties<ServerId>().HaveConversion<ServerIdConverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfiguration(new UserConfiguration());
        UserConfiguration.NameIdentityTables(builder);
        builder.ApplyConfiguration(new ServerConfiguration());
        builder.ApplyConfiguration(new ServerPermissionGrantConfiguration());
        builder.ApplyConfiguration(new ActivityEntryConfiguration());
    }
}
