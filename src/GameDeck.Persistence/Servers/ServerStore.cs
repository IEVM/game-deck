using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Servers;

internal sealed class ServerStore(IDbContextFactory<GameDeckDbContext> contexts) : IServerStore
{
    public async Task<IReadOnlyList<ServerSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.Servers
            .OrderBy(server => server.Name)
            .Select(server => new ServerSummary(server.Id, server.Name, server.ContainerName, server.AdoptedAt, server.PlannedMemory, server.ExclusiveGroup, server.Game, server.DataFolder))
            .ToListAsync(cancellationToken);
    }

    public async Task<Server?> FindAsync(ServerId id, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.Servers.AsNoTracking().SingleOrDefaultAsync(server => server.Id == id, cancellationToken);
    }

    public async Task AddAsync(Server server, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.Servers.Add(server);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(Server server, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.Servers.Update(server);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(ServerId id, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.Servers.Where(server => server.Id == id).ExecuteDeleteAsync(cancellationToken);
    }
}
