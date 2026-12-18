using GameDeck.Core.Combinations;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Combinations;

internal sealed class CombinationStore(IDbContextFactory<GameDeckDbContext> contexts) : ICombinationStore
{
    public async Task<IReadOnlyList<Combination>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await context.Combinations.AsNoTracking()
            .Include(combination => combination.Servers)
            .OrderBy(combination => combination.Name)
            .ToListAsync(cancellationToken);
        return [.. stored.Select(combination => combination.ToCombination())];
    }

    public async Task<Combination?> FindAsync(CombinationId id, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await context.Combinations.AsNoTracking()
            .Include(combination => combination.Servers)
            .SingleOrDefaultAsync(combination => combination.Id == id, cancellationToken);
        return stored?.ToCombination();
    }

    public async Task AddAsync(Combination combination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(combination);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.Combinations.Add(StoredCombination.From(combination));
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Combination combination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(combination);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await context.Combinations
            .Include(each => each.Servers)
            .SingleAsync(each => each.Id == combination.Id, cancellationToken);
        stored.Name = combination.Name;
        stored.Servers.RemoveAll(server => !combination.Servers.Contains(server.ServerId));
        stored.Servers.AddRange(combination.Servers
            .Where(server => stored.Servers.All(kept => kept.ServerId != server))
            .Select(server => new StoredCombinationServer(combination.Id, server)));
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(CombinationId id, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Combinations.Where(combination => combination.Id == id).ExecuteDeleteAsync(cancellationToken);
    }
}
