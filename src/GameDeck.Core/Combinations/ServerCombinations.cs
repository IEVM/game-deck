using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Capacity;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Combinations;

/// <summary>
/// Quick combinations: servers the owner groups to run together. Everyone signed in sees
/// them, and switches to one if they may stop every other server that runs and start each
/// of its own that does not. The owner may switch to one whose servers do not fit in the
/// RAM. <see cref="CombinationSwitcher"/> runs the switch.
/// </summary>
public sealed class ServerCombinations(
    UserManager<User> users,
    ICombinationStore combinations,
    IServerStore servers,
    ContainerMonitor containers,
    ServerOperations operations,
    ServerAccess access,
    ServerCapacity capacity,
    CombinationSwitcher switcher,
    IActivityLog activity,
    TimeProvider time)
{
    public async Task<Result<IReadOnlyList<Combination>>> ListAsync(Actor actor, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is null)
        {
            return ServerErrors.NotSignedIn;
        }

        return Result.Success(await combinations.ListAsync(cancellationToken));
    }

    /// <summary>Adds a combination of the servers. For the owner only.</summary>
    public async Task<Result<Combination>> AddAsync(
        Actor actor,
        string name,
        IReadOnlyCollection<ServerId> members,
        CancellationToken cancellationToken = default)
    {
        if (await FindOwnerAsync(actor) is not { } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        var checkedCombination = await CheckAsync(CombinationId.New(), name, members, cancellationToken);
        if (!checkedCombination.Succeeded)
        {
            return checkedCombination.Error;
        }

        var (added, details) = checkedCombination.Value;
        await combinations.AddAsync(added, cancellationToken);
        await RecordAsync(ActivityAction.CombinationAdded, owner, added.Name, details, cancellationToken);
        return added;
    }

    /// <summary>Renames the combination and replaces its servers. For the owner only.</summary>
    public async Task<Result> ChangeAsync(
        Actor actor,
        CombinationId id,
        string name,
        IReadOnlyCollection<ServerId> members,
        CancellationToken cancellationToken = default)
    {
        if (await FindOwnerAsync(actor) is not { } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (await combinations.FindAsync(id, cancellationToken) is not { } existing)
        {
            return CombinationErrors.NotFound;
        }

        var checkedCombination = await CheckAsync(id, name, members, cancellationToken);
        if (!checkedCombination.Succeeded)
        {
            return checkedCombination.Error;
        }

        var (changed, details) = checkedCombination.Value;
        if (changed.Name == existing.Name && changed.Servers.SetEquals(existing.Servers))
        {
            return Result.Success();
        }

        await combinations.UpdateAsync(changed, cancellationToken);
        var renamed = changed.Name == existing.Name ? "" : $"was {existing.Name}; ";
        await RecordAsync(ActivityAction.CombinationChanged, owner, changed.Name, renamed + details, cancellationToken);
        return Result.Success();
    }

    /// <summary>Removes the combination; its servers stay as they are. For the owner only.</summary>
    public async Task<Result> RemoveAsync(Actor actor, CombinationId id, CancellationToken cancellationToken = default)
    {
        if (await FindOwnerAsync(actor) is not { } owner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (await combinations.FindAsync(id, cancellationToken) is not { } removed)
        {
            return CombinationErrors.NotFound;
        }

        await combinations.RemoveAsync(id, cancellationToken);
        await RecordAsync(ActivityAction.CombinationRemoved, owner, removed.Name, null, cancellationToken);
        return Result.Success();
    }

    /// <summary>
    /// What switching to the combination would do now, for the person to confirm: refused
    /// for the same reasons as the switch itself, except that its servers may not fit.
    /// </summary>
    public async Task<Result<CombinationSwitch>> PreviewAsync(Actor actor, CombinationId id, CancellationToken cancellationToken = default)
    {
        if (await users.FindActiveAsync(actor) is not { } user)
        {
            return ServerErrors.NotSignedIn;
        }

        if (await combinations.FindAsync(id, cancellationToken) is not { } combination)
        {
            return CombinationErrors.NotFound;
        }

        return await PlanAsync(actor, user, combination, cancellationToken);
    }

    /// <summary>
    /// Switches to the combination: stops every other server that runs, then starts its
    /// servers. Returns once the switch has begun.
    /// </summary>
    public Task<Result> SwitchAsync(Actor actor, CombinationId id, CancellationToken cancellationToken = default) =>
        SwitchAsync(actor, id, beyondCapacity: false, cancellationToken);

    /// <summary>
    /// Switches to the combination although its servers do not fit in the RAM. For the
    /// owner only, once they have confirmed it; the activity log notes it.
    /// </summary>
    public Task<Result> SwitchBeyondCapacityAsync(Actor actor, CombinationId id, CancellationToken cancellationToken = default) =>
        SwitchAsync(actor, id, beyondCapacity: true, cancellationToken);

    private async Task<Result> SwitchAsync(Actor actor, CombinationId id, bool beyondCapacity, CancellationToken cancellationToken)
    {
        if (await users.FindActiveAsync(actor) is not { } user)
        {
            return ServerErrors.NotSignedIn;
        }

        if (beyondCapacity && !user.IsOwner)
        {
            return ServerErrors.OwnerOnly;
        }

        if (await combinations.FindAsync(id, cancellationToken) is not { } combination)
        {
            return CombinationErrors.NotFound;
        }

        var planned = await PlanAsync(actor, user, combination, cancellationToken);
        if (!planned.Succeeded)
        {
            return planned.Error;
        }

        var change = planned.Value;
        if (!change.Fits && !beyondCapacity)
        {
            return CombinationErrors.Exceeded(combination.Name, change.Needed, change.Available);
        }

        if (!change.ChangesAnything)
        {
            return Result.Success();
        }

        var toStop = await LoadAsync(change.ToStop, cancellationToken);
        var toStart = await LoadAsync(change.ToStart, cancellationToken);
        if (toStop is null || toStart is null)
        {
            return ServerErrors.NotFound;
        }

        return await switcher.BeginAsync(change, toStop, toStart, user, beyondCapacity: !change.Fits);
    }

    private async Task<Result<CombinationSwitch>> PlanAsync(Actor actor, User user, Combination combination, CancellationToken cancellationToken)
    {
        if (switcher.Current is { } switching)
        {
            return CombinationErrors.Switching(switching.Name);
        }

        if (!containers.IsAvailable)
        {
            return CombinationErrors.DockerUnreachable;
        }

        var all = await servers.ListAsync(cancellationToken);
        var members = all.Where(server => combination.Servers.Contains(server.Id)).ToList();
        if (FirstClash(members) is { } clash)
        {
            return clash;
        }

        // What runs is about to change, so the switch waits until it has.
        foreach (var server in all)
        {
            if (operations.Find(server.Id) is { IsRunning: true } running)
            {
                return ServerErrors.Busy(server.Name, running.Operation);
            }
        }

        // GameDeck's own containers are never controlled, so they are left running.
        var toStop = all
            .Where(server => !combination.Servers.Contains(server.Id) && !containers.IsPartOfGameDeck(server.ContainerName))
            .Where(server => containers.StateOf(server) is ServerState.Running or ServerState.Restarting or ServerState.Paused)
            .ToList();
        var toStart = new List<ServerSummary>();
        foreach (var server in members.Where(server => containers.StateOf(server) is ServerState.Stopped or ServerState.Missing))
        {
            if (containers.IsPartOfGameDeck(server.ContainerName))
            {
                return ServerErrors.PartOfGameDeck(server.ContainerName);
            }

            if (containers.StateOf(server) == ServerState.Missing)
            {
                return CombinationErrors.Missing(server.Name);
            }

            toStart.Add(server);
        }

        foreach (var (server, needed) in toStop.Select(server => (server, ServerPermissions.StopRestart))
                     .Concat(toStart.Select(server => (server, ServerPermissions.Start))))
        {
            if (!await access.MayAsync(user, server.Id, needed, cancellationToken))
            {
                return ServerErrors.NotAllowed(server.Name, needed);
            }
        }

        var forecast = await capacity.ForecastAsync(actor, cancellationToken);
        if (!forecast.Succeeded)
        {
            return forecast.Error;
        }

        var memory = members.Aggregate(MemorySize.Zero, (sum, server) => sum + server.MemoryToPlanFor);
        return new CombinationSwitch(combination, toStop, toStart, memory, forecast.Value.ForServers);
    }

    /// <summary>The combination as given, once its name and servers are known to be fine, with them in words for the activity log.</summary>
    private async Task<Result<(Combination Combination, string Details)>> CheckAsync(
        CombinationId id,
        string name,
        IReadOnlyCollection<ServerId> members,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(members);

        var trimmed = name.Trim();
        if (trimmed.Length is 0 or > Combination.MaxNameLength || trimmed.Any(char.IsControl))
        {
            return CombinationErrors.InvalidName;
        }

        var existing = await combinations.ListAsync(cancellationToken);
        if (existing.Any(other => other.Id != id && string.Equals(other.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return CombinationErrors.NameTaken;
        }

        var all = (await servers.ListAsync(cancellationToken)).ToDictionary(server => server.Id);
        if (members.Any(member => !all.ContainsKey(member)))
        {
            return CombinationErrors.UnknownServer;
        }

        var chosen = members.Distinct().Select(member => all[member]).OrderBy(server => server.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (FirstClash(chosen) is { } clash)
        {
            return clash;
        }

        var details = chosen.Count == 0 ? "no servers" : string.Join(", ", chosen.Select(server => server.Name));
        return (new Combination(id, trimmed, chosen.Select(server => server.Id).ToHashSet()), details);
    }

    private static Error? FirstClash(IReadOnlyList<ServerSummary> members) =>
        members
            .SelectMany((first, index) => members.Skip(index + 1).Where(first.SharesGroupWith).Select(second => (first, second)))
            .Select(pair => CombinationErrors.GroupClash(pair.first.Name, pair.second.Name, pair.first.ExclusiveGroup!))
            .FirstOrDefault();

    /// <summary>The servers to stop or start, as the operations need them; null if one has been removed meanwhile.</summary>
    private async Task<IReadOnlyList<Server>?> LoadAsync(IReadOnlyList<ServerSummary> summaries, CancellationToken cancellationToken)
    {
        var loaded = new List<Server>();
        foreach (var summary in summaries)
        {
            if (await servers.FindAsync(summary.Id, cancellationToken) is not { } server)
            {
                return null;
            }

            loaded.Add(server);
        }

        return loaded;
    }

    private async Task<User?> FindOwnerAsync(Actor actor) =>
        await users.FindActiveAsync(actor) is { IsOwner: true } owner ? owner : null;

    private Task RecordAsync(ActivityAction action, User owner, string name, string? details, CancellationToken cancellationToken) =>
        activity.RecordAsync(new ActivityEntry(time.GetUtcNow(), action, owner.UserId, owner.UserName, name, details), cancellationToken);
}
