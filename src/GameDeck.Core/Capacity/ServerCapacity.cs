using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Core.Usage;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Capacity;

/// <summary>
/// Plans the host's RAM: some is kept back for the host, measured or as the owner says, and
/// as a reserve, and the owner says how much each server needs. A start that would need more than is free is refused, unless
/// the owner starts it anyway. Everyone signed in sees the forecast, and the most RAM each
/// server used, to plan by.
/// </summary>
public sealed partial class ServerCapacity(
    UserManager<User> users,
    IServerStore servers,
    ICapacityLimitsStore limits,
    BaselineMeasurement baseline,
    IUsageHistory history,
    IContainerRuntime runtime,
    ServerOperations operations,
    IActivityLog activity,
    TimeProvider time,
    ILogger<ServerCapacity> logger)
{
    /// <summary>How far back <see cref="ListPeaksAsync"/> looks: as far as the history goes.</summary>
    public static readonly TimeSpan PeakWindow = UsageRecorder.Kept;

    /// <summary>The forecast as it stands now.</summary>
    public async Task<Result<CapacityForecast>> ForecastAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is null)
        {
            return ServerErrors.NotSignedIn;
        }

        return await ForecastAsync(operations.Starting(), cancellationToken);
    }

    /// <summary>
    /// The most RAM each server used in the last <see cref="PeakWindow"/>; a server that has
    /// not run since is left out.
    /// </summary>
    public async Task<Result<IReadOnlyDictionary<ServerId, MemorySize>>> ListPeaksAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is null)
        {
            return ServerErrors.NotSignedIn;
        }

        var peaks = await history.ListPeaksAsync(time.GetUtcNow() - PeakWindow, cancellationToken);
        return Result.Success<IReadOnlyDictionary<ServerId, MemorySize>>(
            peaks.ToDictionary(each => each.Key, each => new MemorySize((long)each.Value)));
    }

    /// <summary>Sets what is kept back from servers. For the owner only.</summary>
    public async Task<Result> SetLimitsAsync(Actor actor, CapacityLimits changed, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changed);

        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (!Enum.IsDefined(changed.Mode) || !IsBetween(changed.Baseline, MemorySize.Zero, CapacityLimits.Most) || !IsBetween(changed.Reserve, MemorySize.Zero, CapacityLimits.Most))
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
    /// Puts the server in an exclusive group, such as "Survival", or, with null or blank,
    /// in none. For the owner only.
    /// </summary>
    public async Task<Result> SetExclusiveGroupAsync(Actor actor, ServerId id, string? group, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { IsOwner: true } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        var trimmed = string.IsNullOrWhiteSpace(group) ? null : group.Trim();
        if (trimmed is { Length: > Server.MaxExclusiveGroupLength } || (trimmed?.Any(char.IsControl) ?? false))
        {
            return CapacityErrors.InvalidGroup;
        }

        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ServerErrors.NotFound;
        }

        if (server.ExclusiveGroup == trimmed)
        {
            return Result.Success();
        }

        server.JoinExclusiveGroup(trimmed);
        await servers.UpdateAsync(server, cancellationToken);
        await RecordAsync(ActivityAction.ServerGroupChanged, owner, server.Name, trimmed ?? "none", cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// Whether the server may start. <see cref="ServerOperations"/> asks one start at a
    /// time, with the servers <paramref name="starting"/> meanwhile. It may not while another
    /// server of its exclusive group runs, nor if it does not fit in the RAM. Returns a note
    /// for the start's entry in the activity log when the owner starts it anyway.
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
        if (current.Counts(server.Id))
        {
            return Result.Success<string?>(null);
        }

        var rival = current.RivalOf(ServerSummary.Of(server));
        var needed = server.MemoryToPlanFor;
        var fits = current.Fits(needed);
        if (rival is null && fits)
        {
            return Result.Success<string?>(null);
        }

        // The group first: stopping its other server may also free the RAM.
        if (!beyondCapacity)
        {
            return rival is not null
                ? CapacityErrors.GroupTaken(server.Name, server.ExclusiveGroup!, rival.Name)
                : CapacityErrors.Exceeded(server.Name, needed, current.Free);
        }

        string?[] notes =
        [
            rival is null ? null : $"alongside {rival.Name} of the exclusive group {server.ExclusiveGroup}",
            fits ? null : $"beyond the planned RAM: it needs {needed}, {current.Free} was free",
        ];
        return string.Join("; ", notes.OfType<string>());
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
        return CapacityForecast.Of(
            hostMemory,
            current,
            await baseline.ReadAsync(cancellationToken),
            await servers.ListAsync(cancellationToken),
            containers,
            starting);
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
