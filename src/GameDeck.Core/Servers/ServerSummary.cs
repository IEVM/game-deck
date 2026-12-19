namespace GameDeck.Core.Servers;

/// <summary>A server as the server list shows it.</summary>
public sealed record ServerSummary(
    ServerId Id,
    string Name,
    string ContainerName,
    DateTimeOffset AdoptedAt,
    MemorySize? PlannedMemory = null,
    string? ExclusiveGroup = null,
    string? Game = null,
    string? DataFolder = null)
{
    /// <summary>What the server counts as in the RAM forecast.</summary>
    public MemorySize MemoryToPlanFor => PlannedMemory ?? Server.DefaultPlannedMemory;

    /// <summary>Whether the other server is in the same exclusive group, so only one of them may run.</summary>
    public bool SharesGroupWith(ServerSummary other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return other.Id != Id
            && ExclusiveGroup is { } group
            && string.Equals(group, other.ExclusiveGroup, StringComparison.OrdinalIgnoreCase);
    }

    public static ServerSummary Of(Server server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return new ServerSummary(server.Id, server.Name, server.ContainerName, server.AdoptedAt, server.PlannedMemory, server.ExclusiveGroup, server.Game, server.DataFolder);
    }
}
