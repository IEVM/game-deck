using GameDeck.Core.Backups;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Backups;

internal sealed class BackupCheckStore(IDbContextFactory<GameDeckDbContext> contexts) : IBackupCheckStore
{
    public async Task<IReadOnlyList<BackupCheck>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.BackupChecks
            .Select(check => new BackupCheck(check.DestinationId, check.At, check.Problem))
            .ToListAsync(cancellationToken);
    }

    public async Task SetAsync(BackupCheck check, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(check);

        var problem = check.Problem is { Length: > BackupCheck.MaxProblemLength } whole ? whole[..(BackupCheck.MaxProblemLength - 1)] + "…" : check.Problem;
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (!await context.BackupDestinations.AnyAsync(destination => destination.Id == check.Destination, cancellationToken))
        {
            return;
        }

        if (await context.BackupChecks.FindAsync([check.Destination], cancellationToken) is { } stored)
        {
            stored.At = check.At;
            stored.Problem = problem;
        }
        else
        {
            context.BackupChecks.Add(new StoredBackupCheck(check.Destination, check.At, problem));
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
