namespace GameDeck.Core.Containers;

/// <summary>A container was created, changed state, or was removed.</summary>
/// <param name="Name">The container's name.</param>
/// <param name="Container">The container as it is now; null when it was removed.</param>
public sealed record ContainerChange(string Name, ContainerInfo? Container);
