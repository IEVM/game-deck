namespace GameDeck.Core.GameData;

/// <summary>Why a world cannot be shown or put back, or how putting it back went wrong.</summary>
public static class WorldRestoreErrors
{
    public static Error NotAllowed(string server) => new(
        "world-restores.not-allowed",
        $"You may not change the world of {server}. The owner can allow it with the Files permission.");

    public static Error NoGame(string server) => new(
        "world-restores.no-game",
        $"{server} runs no game from the catalog, so the panel does not know where its world is. The owner can set its game.");

    public static Error NoDataFolder(string server) => new(
        "world-restores.no-data-folder",
        $"{server} has no data folder set, so the panel does not know where its world is. The owner can set it.");

    public static Error NotNow(string server) => new(
        "world-restores.not-now",
        $"The panel puts back the world of {server} only while it runs or is stopped, not while its container is missing, paused or restarting.");

    /// <summary>The server did not stop, so its world was left as it is.</summary>
    public static Error NotStopped(Error reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new("world-restores.not-stopped", $"The server did not stop, so its world is as it was: {reason.Message}");
    }

    /// <summary>The undo point could not be put back; the world is as it was.</summary>
    /// <param name="point">The undo point.</param>
    /// <param name="reason">Why it could not.</param>
    /// <param name="after">What became of the server then, said as a sentence.</param>
    public static Error NotPutBack(string point, Error reason, string after)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new("world-restores.not-put-back", $"Could not put back {point}, so the world is as it was: {reason.Message} {after}");
    }

    /// <summary>The undo point is the world again, but the server did not start.</summary>
    /// <param name="point">The undo point put back.</param>
    /// <param name="reason">Why the server did not start.</param>
    /// <param name="before">The undo point the world from before became, if there was one.</param>
    public static Error NotStarted(string point, Error reason, string? before)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var kept = before is null ? "" : $" The undo point {before} keeps the world from before.";
        return new("world-restores.not-started", $"Put back {point}, but the server did not start again: {reason.Message}{kept}");
    }
}
