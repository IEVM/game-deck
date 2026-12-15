using GameDeck.Core.Accounts;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Servers;

/// <summary>
/// Starts, stops and restarts servers. Each call returns once the operation has begun;
/// <see cref="ServerOperations"/> runs it and tells how it went. Only the owner may, until
/// per-server permissions arrive.
/// </summary>
public sealed class ServerControl(UserManager<User> users, IServerStore servers, ServerOperations operations)
{
    public Task<Result> StartAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default) =>
        BeginAsync(actor, id, ServerOperation.Start, cancellationToken);

    /// <summary>Stops the server, letting the game save and shut down as long as its container allows.</summary>
    public Task<Result> StopAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default) =>
        BeginAsync(actor, id, ServerOperation.Stop, cancellationToken);

    public Task<Result> RestartAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default) =>
        BeginAsync(actor, id, ServerOperation.Restart, cancellationToken);

    private async Task<Result> BeginAsync(Actor actor, ServerId id, ServerOperation operation, CancellationToken cancellationToken)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        return operations.Begin(server, operation, owner);
    }
}
