using System.Xml;
using System.Xml.Linq;
using GameDeck.Persistence.Secrets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameDeck.Persistence;

public static partial class DatabaseStartup
{
    /// <summary>
    /// Brings the database up to the current schema, and, once the panel has a secret key,
    /// takes away Data Protection's keys that were stored without it. Hosts call this once
    /// before they start serving requests.
    /// </summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        var contexts = services.GetRequiredService<IDbContextFactory<GameDeckDbContext>>();
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Database.MigrateAsync(cancellationToken);

        // Lets the panel read while it writes. Stored in the database file, so setting it
        // once is enough; in-memory databases ignore it.
        await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);

        if (services.GetRequiredService<PanelSecretKey>().Key is not null)
        {
            await RemoveOpenKeysAsync(context, services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseStartup)), cancellationToken);
        }
    }

    // A key stored without encryption holds its secret in the open, which anyone with the
    // database could sign in with. Data Protection makes a new one, encrypted, when it next
    // needs one; whoever was signed in signs in again.
    private static async Task RemoveOpenKeysAsync(GameDeckDbContext context, ILogger logger, CancellationToken cancellationToken)
    {
        var open = (await context.DataProtectionKeys.ToListAsync(cancellationToken))
            .Where(key => key.Xml is { } xml && HoldsSecretInTheOpen(xml))
            .ToList();
        if (open.Count == 0)
        {
            return;
        }

        context.DataProtectionKeys.RemoveRange(open);
        await context.SaveChangesAsync(cancellationToken);
        LogOpenKeysRemoved(logger, open.Count);
    }

    // Data Protection marks what it would encrypt, given a way to, with requiresEncryption.
    private static bool HoldsSecretInTheOpen(string xml)
    {
        try
        {
            return XElement.Parse(xml).DescendantsAndSelf()
                .Any(element => element.Attributes().Any(attribute => attribute.Name.LocalName == "requiresEncryption" && attribute.Value == "true"));
        }
        catch (XmlException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Took away {Count} sign-in keys that were stored without the secret key; everyone signs in again")]
    private static partial void LogOpenKeysRemoved(ILogger logger, int count);
}
