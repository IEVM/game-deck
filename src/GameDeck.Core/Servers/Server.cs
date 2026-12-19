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

    public const int MaxExclusiveGroupLength = 64;

    public const int MaxDataFolderLength = 200;

    /// <summary>What a server counts as in the RAM forecast until the owner plans for it.</summary>
    public static readonly MemorySize DefaultPlannedMemory = MemorySize.FromGibibytes(4);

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

    /// <summary>The RAM the owner expects the server to use; null until they say.</summary>
    public MemorySize? PlannedMemory { get; private set; }

    /// <summary>What the server counts as in the RAM forecast.</summary>
    public MemorySize MemoryToPlanFor => PlannedMemory ?? DefaultPlannedMemory;

    /// <summary>
    /// A group, such as "Survival", of which only one server runs at a time. Servers share
    /// it when their groups are the same, ignoring case. Null for none.
    /// </summary>
    public string? ExclusiveGroup { get; private set; }

    /// <summary>The id of the game in the catalog the server runs, such as minecraft; null until the owner says.</summary>
    public string? Game { get; private set; }

    /// <summary>
    /// The folder in the game data folder that the server's container keeps its data in,
    /// such as minecraft/data; null until the owner says.
    /// </summary>
    public string? DataFolder { get; private set; }

    public void Rename(string name) => Name = name;

    public void PlanFor(MemorySize? memory) => PlannedMemory = memory;

    public void JoinExclusiveGroup(string? group) => ExclusiveGroup = group;

    public void Runs(string? game, string? dataFolder)
    {
        Game = game;
        DataFolder = dataFolder;
    }
}
