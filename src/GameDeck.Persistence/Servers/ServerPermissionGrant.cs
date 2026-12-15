using GameDeck.Core.Accounts;
using GameDeck.Core.Servers;

namespace GameDeck.Persistence.Servers;

/// <summary>One row of grants: what one friend may do with one server.</summary>
internal sealed class ServerPermissionGrant(UserId userId, ServerId serverId, ServerPermissions permissions)
{
    public UserId UserId { get; private set; } = userId;

    public ServerId ServerId { get; private set; } = serverId;

    public ServerPermissions Permissions { get; set; } = permissions;
}
