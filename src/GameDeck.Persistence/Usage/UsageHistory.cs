using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Usage;

internal sealed class UsageHistory(IDbContextFactory<GameDeckDbContext> contexts) : IUsageHistory
{
    public async Task AddAsync(IReadOnlyCollection<UsageMinute> minutes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(minutes);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);

        // A server removed while its minute was under way has no history left to add to.
        var named = minutes.Select(minute => minute.Server).OfType<ServerId>().Distinct().ToList();
        var servers = await context.Servers.Where(server => named.Contains(server.Id)).Select(server => server.Id).ToListAsync(cancellationToken);

        context.UsageMinutes.AddRange(minutes
            .Where(minute => minute.Server is not { } server || servers.Contains(server))
            .Select(StoredUsageMinute.From));
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task<IReadOnlyList<UsageMinute>> ListAsync(DateTimeOffset from, CancellationToken cancellationToken = default) =>
        ListAsync(minutes => minutes.Where(minute => minute.Minute >= from), cancellationToken);

    public Task<IReadOnlyList<UsageMinute>> ListHostAsync(DateTimeOffset from, CancellationToken cancellationToken = default) =>
        ListAsync(minutes => minutes.Where(minute => minute.Minute >= from && minute.ServerId == null), cancellationToken);

    public async Task<IReadOnlyDictionary<ServerId, double>> ListPeaksAsync(DateTimeOffset from, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var peaks = await context.UsageMinutes.AsNoTracking()
            .Where(minute => minute.Minute >= from && minute.ServerId != null)
            .GroupBy(minute => minute.ServerId)
            .Select(server => new { Server = server.Key, Peak = server.Max(minute => minute.MemoryPeak) })
            .ToListAsync(cancellationToken);
        return peaks.ToDictionary(each => each.Server!.Value, each => each.Peak);
    }

    public async Task DeleteBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.UsageMinutes.Where(minute => minute.Minute < before).ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<UsageMinute>> ListAsync(
        Func<IQueryable<StoredUsageMinute>, IQueryable<StoredUsageMinute>> which,
        CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await which(context.UsageMinutes.AsNoTracking())
            .OrderBy(minute => minute.Minute)
            .ThenBy(minute => minute.Id)
            .ToListAsync(cancellationToken);
        return [.. stored.Select(minute => minute.ToMinute())];
    }
}
