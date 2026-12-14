namespace GameDeck.Core.Servers;

/// <summary>
/// A game server the panel manages: a container, found by its name, under a name people
/// recognise. The container is found by name rather than by Docker's ID, because
/// <c>docker compose up</c> replaces a container with a new ID but keeps its name.
/// </summary>
public sealed class Server
{
    public const int MaxNameLength = 64;

    public const int MaxContainerNameLength = 255;

    public Server(ServerId id, string name, string containerName, DateTimeOffset adoptedAt)
    {
        Id = id;
        Name = name;
        ContainerName = containerName;
        AdoptedAt = adoptedAt;
    }

    public ServerId Id { get; private set; }

    /// <summary>What the panel calls the server, such as "Minecraft". Unique, ignoring case.</summary>
    public string Name { get; private set; }

    /// <summary>Docker's name for the container, without the leading slash Docker sometimes shows.</summary>
    public string ContainerName { get; private set; }

    public DateTimeOffset AdoptedAt { get; private set; }

    public void Rename(string name) => Name = name;
}
