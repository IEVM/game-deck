using GameDeck.Core.Accounts;

namespace GameDeck.Core.Servers;

/// <summary>Where the panel keeps what each friend may do with each server.</summary>
public interface IServerPermissionStore
{
    /// <summary>What the user may do with the server; <see cref="ServerPermissions.None"/> when nothing was granted.</summary>
    Task<ServerPermissions> FindAsync(UserId user, ServerId server, CancellationToken cancellationToken = default);

    /// <summary>What the user may do, for each server something was granted on.</summary>
    Task<IReadOnlyDictionary<ServerId, ServerPermissions>> ListAsync(UserId user, CancellationToken cancellationToken = default);

    /// <summary>Replaces what the user may do with the server.</summary>
    Task SetAsync(UserId user, ServerId server, ServerPermissions permissions, CancellationToken cancellationToken = default);

    /// <summary>Grants these permissions on every server there is now.</summary>
    Task GrantOnEveryServerAsync(UserId user, ServerPermissions permissions, CancellationToken cancellationToken = default);
}
