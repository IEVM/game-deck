using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Servers;

/// <summary>
/// Who may do what with which server. The owner grants permissions to friends per server,
/// and may do everything themselves. Every use case that acts on a server asks here.
/// </summary>
public sealed class ServerAccess(
    UserManager<User> users,
    IServerStore servers,
    IServerPermissionStore permissions,
    IActivityLog activity,
    TimeProvider time)
{
    /// <summary>What the signed-in user may do, for every server.</summary>
    public async Task<Result<IReadOnlyDictionary<ServerId, ServerPermissions>>> ListMineAsync(
        Actor actor,
        CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { } user)
        {
            return ServerErrors.NotSignedIn;
        }

        if (user.IsOwner)
        {
            var all = await servers.ListAsync(cancellationToken);
            return Result.Success<IReadOnlyDictionary<ServerId, ServerPermissions>>(
                all.ToDictionary(server => server.Id, _ => ServerPermissions.All));
        }

        return Result.Success(await permissions.ListAsync(user.UserId, cancellationToken));
    }

    /// <summary>What a friend may do, for each server something was granted on. For the owner only.</summary>
    public async Task<Result<IReadOnlyDictionary<ServerId, ServerPermissions>>> ListForFriendAsync(
        Actor actor,
        UserId friend,
        CancellationToken cancellationToken = default)
    {
        var checkedFriend = await FindFriendAsync(actor, friend);
        return checkedFriend.Succeeded
            ? Result.Success(await permissions.ListAsync(friend, cancellationToken))
            : checkedFriend.Error;
    }

    /// <summary>Replaces what a friend may do with one server. For the owner only.</summary>
    public async Task<Result> SetAsync(
        Actor actor,
        UserId friend,
        ServerId serverId,
        ServerPermissions granted,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(granted & ~ServerPermissions.All, ServerPermissions.None, nameof(granted));

        var checkedFriend = await FindFriendAsync(actor, friend);
        if (!checkedFriend.Succeeded)
        {
            return checkedFriend.Error;
        }

        if (await servers.FindAsync(serverId, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        var (owner, friendUser) = checkedFriend.Value;
        if (await permissions.FindAsync(friend, serverId, cancellationToken) == granted)
        {
            return Result.Success();
        }

        await permissions.SetAsync(friend, serverId, granted, cancellationToken);
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), ActivityAction.PermissionsChanged, owner.UserId, owner.UserName, friendUser.UserName, $"{server.Name}: {Describe(granted)}"),
            cancellationToken);
        return Result.Success();
    }

    /// <summary>Whether the user may do all of <paramref name="needed"/> with the server.</summary>
    internal async Task<bool> MayAsync(User user, ServerId server, ServerPermissions needed, CancellationToken cancellationToken) =>
        user.IsOwner || (await permissions.FindAsync(user.UserId, server, cancellationToken)).HasFlag(needed);

    /// <summary>The permissions in words, as the activity log shows them.</summary>
    public static string Describe(ServerPermissions granted)
    {
        var words = new List<string>();
        if (granted.HasFlag(ServerPermissions.Start))
        {
            words.Add("start");
        }

        if (granted.HasFlag(ServerPermissions.StopRestart))
        {
            words.Add("stop and restart");
        }

        if (granted.HasFlag(ServerPermissions.Logs))
        {
            words.Add("logs");
        }

        if (granted.HasFlag(ServerPermissions.Files))
        {
            words.Add("files");
        }

        if (granted.HasFlag(ServerPermissions.Configure))
        {
            words.Add("configure");
        }

        if (granted.HasFlag(ServerPermissions.Players))
        {
            words.Add("players");
        }

        return words.Count > 0 ? string.Join(", ", words) : "nothing";
    }

    private async Task<Result<(User Owner, User Friend)>> FindFriendAsync(Actor actor, UserId friend)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (await users.FindByIdAsync(friend.Value.ToString()) is not { } friendUser)
        {
            return AccountErrors.NotFound;
        }

        // The owner may do everything, without grants.
        return friendUser.IsOwner ? AccountErrors.NotForOwner : (owner, friendUser);
    }
}
