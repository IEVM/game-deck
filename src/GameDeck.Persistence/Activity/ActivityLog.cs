using GameDeck.Core.Activity;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Activity;

internal sealed class ActivityLog(IDbContextFactory<GameDeckDbContext> contexts) : IActivityLog
{
    public async Task RecordAsync(ActivityEntry entry, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.Activity.Add(entry);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ActivityEntry>> ListRecentAsync(int count, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.Activity
            .AsNoTracking()
            // The order of recording, which stays right even if the clock is corrected backwards.
            .OrderByDescending(entry => entry.Id)
            .Take(count)
            .ToListAsync(cancellationToken);
    }
}
