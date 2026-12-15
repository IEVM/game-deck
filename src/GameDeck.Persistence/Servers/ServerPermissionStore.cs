using GameDeck.Core.Accounts;
using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Servers;

internal sealed class ServerPermissionStore(IDbContextFactory<GameDeckDbContext> contexts) : IServerPermissionStore
{
    public async Task<ServerPermissions> FindAsync(UserId user, ServerId server, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.ServerPermissions
            .Where(grant => grant.UserId == user && grant.ServerId == server)
            .Select(grant => grant.Permissions)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<ServerId, ServerPermissions>> ListAsync(UserId user, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.ServerPermissions
            .Where(grant => grant.UserId == user)
            .ToDictionaryAsync(grant => grant.ServerId, grant => grant.Permissions, cancellationToken);
    }

    public async Task SetAsync(UserId user, ServerId server, ServerPermissions permissions, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var grant = await context.ServerPermissions.FindAsync([user, server], cancellationToken);
        if (permissions == ServerPermissions.None)
        {
            // No row means nothing granted, so none is kept for it.
            if (grant is not null)
            {
                context.ServerPermissions.Remove(grant);
            }
        }
        else if (grant is null)
        {
            context.ServerPermissions.Add(new ServerPermissionGrant(user, server, permissions));
        }
        else
        {
            grant.Permissions = permissions;
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task GrantOnEveryServerAsync(UserId user, ServerPermissions permissions, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var granted = await context.ServerPermissions.Where(grant => grant.UserId == user).ToDictionaryAsync(grant => grant.ServerId, cancellationToken);
        foreach (var server in await context.Servers.Select(server => server.Id).ToListAsync(cancellationToken))
        {
            if (granted.TryGetValue(server, out var grant))
            {
                grant.Permissions |= permissions;
            }
            else
            {
                context.ServerPermissions.Add(new ServerPermissionGrant(user, server, permissions));
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
