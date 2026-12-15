namespace GameDeck.Core.Containers;

/// <summary>A container as the panel sees it.</summary>
/// <param name="Name">Docker's name for the container, without a leading slash.</param>
/// <param name="Image">The image it was created from, as it was named, such as <c>itzg/minecraft-server:java21</c>.</param>
/// <param name="State">Whether it is running.</param>
/// <param name="ComposeProject">The Compose project it belongs to, when Compose created it.</param>
/// <param name="ComposeConfigFiles">The Compose files that define it, comma-separated, as Compose labels the container.</param>
public sealed record ContainerInfo(
    string Name,
    string Image,
    ContainerState State,
    string? ComposeProject = null,
    string? ComposeConfigFiles = null);
