namespace GameDeck.Core.GameData;

/// <summary>
/// Sends commands to a game server over RCON, the Source protocol Minecraft speaks, so a
/// game can be told to hold its files still while it runs.
/// </summary>
public interface IRconClient
{
    /// <summary>
    /// Logs in and sends the commands in turn over one connection; each reply, in order, or
    /// why it could not, such as a wrong password or nothing listening.
    /// </summary>
    Task<Result<IReadOnlyList<string>>> SendAsync(RconAddress address, IReadOnlyList<string> commands, CancellationToken cancellationToken = default);
}

/// <summary>Where a server's RCON listens, and its password.</summary>
/// <param name="Host">The server's container, by name, on the network it shares with the panel.</param>
/// <param name="Port">The port in the container.</param>
/// <param name="Password">RCON's password.</param>
public sealed record RconAddress(string Host, int Port, string Password)
{
    /// <summary>Host and port, never the password.</summary>
    public override string ToString() => $"{Host}:{Port}";
}

/// <summary>Why RCON could not be used.</summary>
public static class RconErrors
{
    public static Error Unreachable(RconAddress address, string reason) => new(
        "rcon.unreachable",
        $"RCON at {address} could not be reached: {reason}");

    public static Error WrongPassword(RconAddress address) => new(
        "rcon.wrong-password",
        $"RCON at {address} refused the password.");

    public static Error Broke(RconAddress address, string reason) => new(
        "rcon.broke",
        $"RCON at {address} did not answer as it should: {reason}");
}
