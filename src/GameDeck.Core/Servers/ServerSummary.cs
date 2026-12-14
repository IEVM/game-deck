namespace GameDeck.Core.Servers;

/// <summary>A server as the server list shows it.</summary>
public sealed record ServerSummary(ServerId Id, string Name, string ContainerName, DateTimeOffset AdoptedAt);
