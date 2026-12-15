using GameDeck.Core.Accounts;
using GameDeck.Core.Containers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Servers;

/// <summary>
/// A server's console output: the recent lines, then new ones as the game writes them.
/// Reading it needs the Logs permission on the server.
/// </summary>
public sealed class ServerLogs(UserManager<User> users, IServerStore servers, ServerAccess access, IContainerRuntime runtime)
{
    /// <summary>How many of the latest lines come first: enough to see how the server started.</summary>
    public const int RecentLines = 500;

    /// <summary>
    /// Follows the server's log until its container stops or the token is cancelled.
    /// Reading throws if the connection to Docker is lost.
    /// </summary>
    public async Task<Result<ServerLog>> FollowAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { } user)
        {
            return ServerErrors.NotSignedIn;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (!await access.MayAsync(user, id, ServerPermissions.Logs, cancellationToken))
        {
            return ServerErrors.NotAllowed(server.Name, ServerPermissions.Logs);
        }

        var lines = await runtime.FollowLogsAsync(server.ContainerName, RecentLines, cancellationToken);
        return lines.Succeeded
            ? new ServerLog(new ServerSummary(server.Id, server.Name, server.ContainerName, server.AdoptedAt), lines.Value)
            : lines.Error;
    }
}

/// <summary>A server, and the lines of its log as they come.</summary>
public sealed record ServerLog(ServerSummary Server, IAsyncEnumerable<string> Lines);
