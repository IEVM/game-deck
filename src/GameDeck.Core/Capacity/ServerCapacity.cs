using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Capacity;

/// <summary>
/// Plans the host's RAM: the owner keeps some back for the host and as a reserve, and says
/// how much each server needs.
/// </summary>
public sealed class ServerCapacity(
    UserManager<User> users,
    IServerStore servers,
    ICapacityLimitsStore limits,
    IActivityLog activity,
    TimeProvider time)
{
    /// <summary>Sets what is kept back from servers. For the owner only.</summary>
    public async Task<Result> SetLimitsAsync(Actor actor, CapacityLimits changed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changed);

        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (!IsBetween(changed.Baseline, MemorySize.Zero, CapacityLimits.Most) || !IsBetween(changed.Reserve, MemorySize.Zero, CapacityLimits.Most))
        {
            return CapacityErrors.InvalidLimits;
        }

        if ((await limits.FindAsync(cancellationToken) ?? CapacityLimits.Default) == changed)
        {
            return Result.Success();
        }

        await limits.SetAsync(changed, cancellationToken);
        await RecordAsync(ActivityAction.CapacityLimitsChanged, owner, null, changed.ToString(), cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// Sets how much RAM a server is planned to use, or, with null, goes back to
    /// <see cref="Server.DefaultPlannedMemory"/>. For the owner only.
    /// </summary>
    public async Task<Result> PlanForAsync(Actor actor, ServerId id, MemorySize? memory, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (memory is { } planned && (planned <= MemorySize.Zero || planned > CapacityLimits.Most))
        {
            return CapacityErrors.InvalidPlan;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (server.PlannedMemory == memory)
        {
            return Result.Success();
        }

        server.PlanFor(memory);
        await servers.UpdateAsync(server, cancellationToken);

        var details = memory is null ? $"{server.MemoryToPlanFor}, the default" : server.MemoryToPlanFor.ToString();
        await RecordAsync(ActivityAction.ServerMemoryPlanned, owner, server.Name, details, cancellationToken);
        return Result.Success();
    }

    private static bool IsBetween(MemorySize memory, MemorySize least, MemorySize most) =>
        memory >= least && memory <= most;

    private Task RecordAsync(ActivityAction action, User owner, string? subject, string details, CancellationToken cancellationToken) =>
        activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), action, owner.UserId, owner.UserName, subject, details),
            cancellationToken);
}
