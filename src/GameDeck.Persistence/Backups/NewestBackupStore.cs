using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Backups;

internal sealed class NewestBackupStore(IDbContextFactory<GameDeckDbContext> contexts) : INewestBackupStore
{
    public async Task RecordAsync(ServerId server, DateTimeOffset at, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.NewestBackups.FindAsync([server], cancellationToken) is { } stored)
        {
            if (at > stored.At)
            {
                stored.At = at;
            }
        }
        // A server removed meanwhile has nothing to note.
        else if (await context.Servers.AnyAsync(known => known.Id == server, cancellationToken))
        {
            context.NewestBackups.Add(new StoredNewestBackup(server, at));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<ServerId, DateTimeOffset>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.NewestBackups.ToDictionaryAsync(newest => newest.ServerId, newest => newest.At, cancellationToken);
    }
}
