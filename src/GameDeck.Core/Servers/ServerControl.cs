using GameDeck.Core.Accounts;
using GameDeck.Core.Capacity;
using GameDeck.Core.Containers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Servers;

/// <summary>
/// Starts, stops and restarts servers. Each call returns once the operation has begun;
/// <see cref="ServerOperations"/> runs it and tells how it went. Starting needs the Start
/// permission on the server, stopping and restarting the Stop/Restart permission. Starting
/// and restarting also need the RAM the server is planned for, as <see cref="ServerCapacity"/>
/// forecasts it. A server whose container is one of GameDeck's own is never controlled.
/// </summary>
public sealed class ServerControl(
    UserManager<User> users,
    IServerStore servers,
    ContainerMonitor containers,
    ServerAccess access,
    ServerCapacity capacity,
    ServerOperations operations)
{
    public Task<Result> StartAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default) =>
        BeginAsync(actor, id, ServerOperation.Start, beyondCapacity: false, cancellationToken);

    /// <summary>
    /// Starts the server even though the RAM it is planned for is not free. For the owner
    /// only, once they have confirmed it; the activity log notes it.
    /// </summary>
    public Task<Result> StartBeyondCapacityAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default) =>
        BeginAsync(actor, id, ServerOperation.Start, beyondCapacity: true, cancellationToken);

    /// <summary>Stops the server, letting the game save and shut down as long as its container allows.</summary>
    public Task<Result> StopAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default) =>
        BeginAsync(actor, id, ServerOperation.Stop, beyondCapacity: false, cancellationToken);

    public Task<Result> RestartAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default) =>
        BeginAsync(actor, id, ServerOperation.Restart, beyondCapacity: false, cancellationToken);

    /// <summary>
    /// Begins the restart the server's schedule asks for, admitted as a user's is. A server
    /// that is not running is left as it is.
    /// </summary>
    internal async Task<Result> RestartOnScheduleAsync(ServerId id, Requester schedule, CancellationToken cancellationToken)
    {
        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (containers.IsPartOfGameDeck(server.ContainerName))
        {
            return ServerErrors.PartOfGameDeck(server.ContainerName);
        }

        if (containers.StateOf(ServerSummary.Of(server)) != ServerState.Running)
        {
            return Result.Success();
        }

        return await operations.BeginAsync(
            server,
            ServerOperation.Restart,
            schedule,
            starting => capacity.AdmitAsync(server, beyondCapacity: false, starting, cancellationToken),
            cancellationToken);
    }

    private async Task<Result> BeginAsync(
        Actor actor,
        ServerId id,
        ServerOperation operation,
        bool beyondCapacity,
        CancellationToken cancellationToken)
    {
        if (await users.FindActiveAsync(actor) is not { } user)
        {
            return ServerErrors.NotSignedIn;
        }

        if (beyondCapacity && !user.IsOwner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        // Added before GameDeck marked its own, or named before the container existed.
        if (containers.IsPartOfGameDeck(server.ContainerName))
        {
            return ServerErrors.PartOfGameDeck(server.ContainerName);
        }

        var needed = operation == ServerOperation.Start ? ServerPermissions.Start : ServerPermissions.StopRestart;
        if (!await access.MayAsync(user, id, needed, cancellationToken))
        {
            return ServerErrors.NotAllowed(server.Name, needed);
        }

        // Stopping frees RAM, so only starts and restarts are admitted.
        return operation == ServerOperation.Stop
            ? operations.Begin(server, operation, Requester.Of(user))
            : await operations.BeginAsync(
                server,
                operation,
                Requester.Of(user),
                starting => capacity.AdmitAsync(server, beyondCapacity, starting, cancellationToken),
                cancellationToken);
    }
}
