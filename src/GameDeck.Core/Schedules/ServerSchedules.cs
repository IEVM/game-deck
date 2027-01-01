using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Schedules;

/// <summary>
/// Reads and sets a server's schedule, for whoever has the Configure permission on it. A
/// schedule that backs the server up needs its game and data folder, so the panel knows
/// where its world is; one that updates its game needs a game the catalog says how to
/// update. The schedule carries them out.
/// </summary>
public sealed class ServerSchedules(
    UserManager<User> users,
    IServerStore servers,
    ContainerMonitor containers,
    ServerAccess access,
    WorldAccess worlds,
    GameUpdates updates,
    IServerScheduleStore store,
    IActivityLog activity,
    TimeProvider time)
{
    public static Error Invalid { get; } = new(
        "schedules.invalid",
        "Pick hours from 00:00 to 23:00, and backups every 24, 12 or 6 hours.");

    public async Task<Result<ServerSchedule>> FindAsync(Actor actor, ServerId id, CancellationToken cancellationToken = default)
    {
        var found = await FindServerAsync(actor, id, cancellationToken);
        return found.Succeeded ? await store.FindAsync(id, cancellationToken) : found.Error;
    }

    public async Task<Result> SetAsync(Actor actor, ServerId id, ServerSchedule schedule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        var found = await FindServerAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        if (!schedule.IsValid)
        {
            return Invalid;
        }

        if (schedule.BackupHour is not null
            && await worlds.FindAsync(actor, id, ServerPermissions.Configure, name => ServerErrors.NotAllowed(name, ServerPermissions.Configure), cancellationToken) is { Succeeded: false } noWorld)
        {
            return noWorld.Error;
        }

        var (user, server) = found.Value;
        if (schedule.UpdateHour is not null && await updates.CanUpdateAsync(server, cancellationToken) is { Succeeded: false } notUpdatable)
        {
            return notUpdatable.Error;
        }

        if (await store.FindAsync(id, cancellationToken) == schedule)
        {
            return Result.Success();
        }

        await store.SetAsync(id, schedule, cancellationToken);
        await activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), ActivityAction.ServerScheduleChanged, user.UserId, user.UserName, server.Name, schedule.ToString()),
            cancellationToken);
        return Result.Success();
    }

    private async Task<Result<(User User, Server Server)>> FindServerAsync(Actor actor, ServerId id, CancellationToken cancellationToken)
    {
        if (await users.FindActiveAsync(actor) is not { } user)
        {
            return ServerErrors.NotSignedIn;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (containers.IsPartOfGameDeck(server.ContainerName))
        {
            return ServerErrors.PartOfGameDeck(server.ContainerName);
        }

        return await access.MayAsync(user, id, ServerPermissions.Configure, cancellationToken)
            ? (user, server)
            : ServerErrors.NotAllowed(server.Name, ServerPermissions.Configure);
    }
}
