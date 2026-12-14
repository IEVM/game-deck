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
}
