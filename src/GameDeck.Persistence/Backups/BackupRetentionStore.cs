using GameDeck.Core.Backups;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Backups;

internal sealed class BackupRetentionStore(IDbContextFactory<GameDeckDbContext> contexts) : IBackupRetentionStore
{
    public async Task<BackupRetention?> FindAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.BackupRetention
            .Select(retention => new BackupRetention(retention.Last, retention.Daily, retention.Weekly, retention.Monthly))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task SetAsync(BackupRetention retention, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retention);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.BackupRetention.FindAsync([StoredBackupRetention.OnlyId], cancellationToken) is { } stored)
        {
            stored.Last = retention.Last;
            stored.Daily = retention.Daily;
            stored.Weekly = retention.Weekly;
            stored.Monthly = retention.Monthly;
        }
        else
        {
            context.BackupRetention.Add(new StoredBackupRetention(retention.Last, retention.Daily, retention.Weekly, retention.Monthly));
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
