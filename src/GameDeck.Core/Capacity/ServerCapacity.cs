using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Capacity;

/// <summary>
/// Plans the host's RAM: the owner keeps some back for the host and as a reserve, and says
/// how much each server needs. A start that would need more than is free is refused, unless
/// the owner starts it anyway. Everyone signed in sees the forecast.
/// </summary>
public sealed partial class ServerCapacity(
    UserManager<User> users,
    IServerStore servers,
    ICapacityLimitsStore limits,
    IContainerRuntime runtime,
    ServerOperations operations,
    IActivityLog activity,
    TimeProvider time,
    ILogger<ServerCapacity> logger)
{
    /// <summary>The forecast as it stands now.</summary>
    public async Task<Result<CapacityForecast>> ForecastAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is null)
        {
            return ServerErrors.NotSignedIn;
        }

        return await ForecastAsync(operations.Starting(), cancellationToken);
    }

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

    /// <summary>
    /// Whether the server may start. <see cref="ServerOperations"/> asks one start at a
    /// time, with the servers <paramref name="starting"/> meanwhile. Returns a note for the
    /// start's entry in the activity log when the owner starts it beyond the forecast.
    /// </summary>
    internal async Task<Result<string?>> AdmitAsync(
        Server server,
        bool beyondCapacity,
        IReadOnlySet<ServerId> starting,
        CancellationToken cancellationToken)
    {
        var forecast = await ForecastAsync(starting, cancellationToken);
        if (!forecast.Succeeded)
        {
            return forecast.Error;
        }

        // Already counted, so starting it takes nothing more, such as restarting it.
        var current = forecast.Value;
        var needed = server.MemoryToPlanFor;
        if (current.Counts(server.Id) || current.Fits(needed))
        {
            return Result.Success<string?>(null);
        }

        return beyondCapacity
            ? $"beyond the planned RAM: it needs {needed}, {current.Free} was free"
            : CapacityErrors.Exceeded(server.Name, needed, current.Free);
    }

    private async Task<Result<CapacityForecast>> ForecastAsync(IReadOnlySet<ServerId> starting, CancellationToken cancellationToken)
    {
        // Docker is asked after the starting servers were taken: a start that has ended
        // since then is running in Docker by now, so every start is counted.
        IReadOnlyList<ContainerInfo> containers;
        MemorySize hostMemory;
        try
        {
            containers = await runtime.ListAsync(cancellationToken);
            hostMemory = await runtime.GetHostMemoryAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogHostUnreachable(logger, exception);
            return CapacityErrors.HostUnreachable;
        }

        var current = await limits.FindAsync(cancellationToken) ?? CapacityLimits.Default;
        return CapacityForecast.Of(hostMemory, current, await servers.ListAsync(cancellationToken), containers, starting);
    }

    private static bool IsBetween(MemorySize memory, MemorySize least, MemorySize most) =>
        memory >= least && memory <= most;

    private Task RecordAsync(ActivityAction action, User owner, string? subject, string details, CancellationToken cancellationToken) =>
        activity.RecordAsync(
            new ActivityEntry(time.GetUtcNow(), action, owner.UserId, owner.UserName, subject, details),
            cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not reach the container runtime to forecast the host's RAM")]
    private static partial void LogHostUnreachable(ILogger logger, Exception exception);
}
