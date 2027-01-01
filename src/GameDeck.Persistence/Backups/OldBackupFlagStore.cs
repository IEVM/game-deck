using GameDeck.Core.Backups;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Backups;

internal sealed class OldBackupFlagStore(IDbContextFactory<GameDeckDbContext> contexts) : IOldBackupFlagStore
{
    public async Task<OldBackupFlag?> FindAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.OldBackupFlag
            .Select(flag => new OldBackupFlag(flag.Days))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task SetAsync(OldBackupFlag flag, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(flag);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.OldBackupFlag.FindAsync([StoredOldBackupFlag.OnlyId], cancellationToken) is { } stored)
        {
            stored.Days = flag.Days;
        }
        else
        {
            context.OldBackupFlag.Add(new StoredOldBackupFlag(flag.Days));
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
