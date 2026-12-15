namespace GameDeck.Core.Servers;

/// <summary>A server as the server list shows it.</summary>
public sealed record ServerSummary(
    ServerId Id,
    string Name,
    string ContainerName,
    DateTimeOffset AdoptedAt,
    MemorySize? PlannedMemory = null)
{
    /// <summary>What the server counts as in the RAM forecast.</summary>
    public MemorySize MemoryToPlanFor => PlannedMemory ?? Server.DefaultPlannedMemory;

    public static ServerSummary Of(Server server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return new ServerSummary(server.Id, server.Name, server.ContainerName, server.AdoptedAt, server.PlannedMemory);
    }
}
