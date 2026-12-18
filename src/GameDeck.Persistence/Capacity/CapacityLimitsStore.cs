using GameDeck.Core.Capacity;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Capacity;

internal sealed class CapacityLimitsStore(IDbContextFactory<GameDeckDbContext> contexts) : ICapacityLimitsStore
{
    public async Task<CapacityLimits?> FindAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.CapacityLimits
            .Select(limits => new CapacityLimits(limits.Mode, limits.Baseline, limits.Reserve))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task SetAsync(CapacityLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.CapacityLimits.FindAsync([StoredCapacityLimits.OnlyId], cancellationToken) is { } stored)
        {
            stored.Mode = limits.Mode;
            stored.Baseline = limits.Baseline;
            stored.Reserve = limits.Reserve;
        }
        else
        {
            context.CapacityLimits.Add(new StoredCapacityLimits(limits.Mode, limits.Baseline, limits.Reserve));
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
