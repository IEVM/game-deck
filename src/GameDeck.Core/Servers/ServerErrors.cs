namespace GameDeck.Core.Servers;

/// <summary>The expected refusals of operations on the server list.</summary>
public static class ServerErrors
{
    public static Error NotSignedIn { get; } = new(
        "servers.not-signed-in",
        "Sign in again to see the servers.");

    public static Error OwnerOnly { get; } = new(
        "servers.owner-only",
        "Only the owner can do this.");

    public static Error NotFound { get; } = new(
        "servers.not-found",
        "This server is no longer in the panel. Reload the page.");

    public static Error InvalidName { get; } = new(
        "servers.invalid-name",
        $"Give the server a name of up to {Server.MaxNameLength} characters.");

    public static Error NameTaken { get; } = new(
        "servers.name-taken",
        "Another server already has this name.");

    public static Error InvalidContainerName { get; } = new(
        "servers.invalid-container-name",
        "That is not a container name. Docker's names start with a letter or digit, followed by letters, digits, '_', '.' or '-'.");

    public static Error ContainerTaken(string serverName) => new(
        "servers.container-taken",
        $"This container is already in the panel as {serverName}.");

    public static Error PartOfGameDeck(string containerName) => new(
        "servers.part-of-gamedeck",
        $"{containerName} is one of GameDeck's own containers. The panel does not add, start, stop or read them.");

    public static Error NotAllowed(string serverName, ServerPermissions needed) => new(
        "servers.not-allowed",
        needed switch
        {
            ServerPermissions.Start => $"You may not start {serverName}. The owner can allow it.",
            ServerPermissions.StopRestart => $"You may not stop or restart {serverName}. The owner can allow it.",
            ServerPermissions.Configure => $"You may not set the schedule of {serverName}. The owner can allow it with the Configure permission.",
            _ => $"You may not read the logs of {serverName}. The owner can allow it.",
        });

    public const string BusyCode = "servers.busy";

    public static Error Busy(string serverName, ServerOperation running) => new(
        BusyCode,
        $"{serverName} is still {Doing(running)}. Try again once it has finished.");

    public static Error PanelStopping { get; } = new(
        "servers.panel-stopping",
        "The panel is stopping, for an update or a restart. Try again once it is back.");

    public static Error OperationFailed(ServerOperation operation) => new(
        "servers.operation-failed",
        $"The panel did not finish {Finishing(operation)}. The panel's log has the details.");

    private static string Doing(ServerOperation operation) => operation switch
    {
        ServerOperation.Start => "starting",
        ServerOperation.Stop => "stopping",
        ServerOperation.Restart => "restarting",
        ServerOperation.Update => "updating",
        ServerOperation.Restore => "restoring",
        ServerOperation.Upload => "replacing its world",
        _ => "backing up its world",
    };

    private static string Finishing(ServerOperation operation) => operation switch
    {
        ServerOperation.Upload => "replacing the server's world",
        ServerOperation.BackUp => "backing up the server's world",
        _ => $"{Doing(operation)} the server",
    };
}
