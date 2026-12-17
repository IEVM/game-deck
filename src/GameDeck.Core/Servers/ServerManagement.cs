using System.Text.RegularExpressions;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Servers;

/// <summary>
/// Which containers the panel manages, and under which names. Everyone signed in sees the
/// list; only the owner changes it. GameDeck's own containers cannot be added.
/// </summary>
public sealed partial class ServerManagement(
    UserManager<User> users,
    IServerStore servers,
    ContainerMonitor containers,
    IActivityLog activity,
    TimeProvider time)
{
    public async Task<Result<IReadOnlyList<ServerSummary>>> ListAsync(
        Actor actor,
        CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is null)
        {
            return ServerErrors.NotSignedIn;
        }

        return Result.Success(await servers.ListAsync(cancellationToken));
    }

    /// <summary>
    /// Puts a container under the panel's management. The container does not have to exist
    /// yet: until it does, the panel shows the server as missing.
    /// </summary>
    public async Task<Result<ServerSummary>> AdoptAsync(
        Actor actor,
        string name,
        string containerName,
        CancellationToken cancellationToken = default)
    {
        if (await FindOwnerAsync(actor) is not { } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        var checkedName = CheckName(name);
        if (!checkedName.Succeeded)
        {
            return checkedName.Error;
        }

        var checkedContainerName = CheckContainerName(containerName);
        if (!checkedContainerName.Succeeded)
        {
            return checkedContainerName.Error;
        }

        if (containers.IsPartOfGameDeck(checkedContainerName.Value))
        {
            return ServerErrors.PartOfGameDeck(checkedContainerName.Value);
        }

        // Unique indexes in the database back these checks; here they give a clear answer.
        var existing = await servers.ListAsync(cancellationToken);
        if (existing.FirstOrDefault(server => server.ContainerName == checkedContainerName.Value) is { } holder)
        {
            return ServerErrors.ContainerTaken(holder.Name);
        }

        if (existing.Any(server => SameName(server.Name, checkedName.Value)))
        {
            return ServerErrors.NameTaken;
        }

        var adopted = new Server(ServerId.New(), checkedName.Value, checkedContainerName.Value, time.GetUtcNow());
        await servers.AddAsync(adopted, cancellationToken);

        await RecordAsync(ActivityAction.ServerAdopted, owner, adopted.Name, $"container {adopted.ContainerName}", cancellationToken);
        return ServerSummary.Of(adopted);
    }

    public async Task<Result> RenameAsync(
        Actor actor,
        ServerId id,
        string name,
        CancellationToken cancellationToken = default)
    {
        if (await FindOwnerAsync(actor) is not { } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        var checkedName = CheckName(name);
        if (!checkedName.Succeeded)
        {
            return checkedName.Error;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        var oldName = server.Name;
        if (oldName == checkedName.Value)
        {
            return Result.Success();
        }

        var existing = await servers.ListAsync(cancellationToken);
        if (existing.Any(other => other.Id != id && SameName(other.Name, checkedName.Value)))
        {
            return ServerErrors.NameTaken;
        }

        server.Rename(checkedName.Value);
        await servers.UpdateAsync(server, cancellationToken);

        await RecordAsync(ActivityAction.ServerRenamed, owner, server.Name, $"was {oldName}", cancellationToken);
        return Result.Success();
    }

    /// <summary>Stops managing a server. Its container is left exactly as it is.</summary>
    public async Task<Result> RemoveAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default)
    {
        if (await FindOwnerAsync(actor) is not { } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        await servers.RemoveAsync(id, cancellationToken);

        await RecordAsync(ActivityAction.ServerRemoved, owner, server.Name, $"container {server.ContainerName}", cancellationToken);
        return Result.Success();
    }

    private static Result<string> CheckName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var trimmed = name.Trim();
        return trimmed.Length is > 0 and <= Server.MaxNameLength && !trimmed.Any(char.IsControl)
            ? trimmed
            : ServerErrors.InvalidName;
    }

    private static Result<string> CheckContainerName(string containerName)
    {
        ArgumentNullException.ThrowIfNull(containerName);

        // Docker shows names with a leading slash in some places, such as docker inspect.
        var trimmed = containerName.Trim();
        var bare = trimmed.StartsWith('/') ? trimmed[1..] : trimmed;
        return bare.Length <= Server.MaxContainerNameLength && ContainerNamePattern().IsMatch(bare)
            ? bare
            : ServerErrors.InvalidContainerName;
    }

    /// <summary>Docker's own rule for container names.</summary>
    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9_.-]+$")]
    private static partial Regex ContainerNamePattern();

    private static bool SameName(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private async Task<User?> FindOwnerAsync(Actor actor) =>
        await users.FindActiveAsync(actor) is { IsOwner: true } owner ? owner : null;

    private Task RecordAsync(
        ActivityAction action,
        User owner,
        string serverName,
        string details,
        CancellationToken cancellationToken) =>
        activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), action, owner.UserId, owner.UserName, serverName, details),
            cancellationToken);
}
