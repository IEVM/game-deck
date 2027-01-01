namespace GameDeck.Core.Backups;

/// <summary>Why a server's world could not be backed up, or how backing it up went wrong.</summary>
public static class ServerBackupErrors
{
    public const string FailedCode = "server-backups.failed";

    public const string NotNowCode = "server-backups.not-now";

    public static Error NotAllowed(string server) => new(
        "server-backups.not-allowed",
        $"You may not back up {server}, which stops and starts it. The owner can allow it with the Stop/Restart permission.");

    public static Error NoDestinations { get; } = new(
        "server-backups.no-destinations",
        "There is no backup destination to back up to. The owner can add one, or resume a paused one, on the Backups page.");

    public static Error NotNow(string server) => new(
        NotNowCode,
        $"The panel backs up {server} only while it runs or is stopped, not while its container is missing, paused or restarting.");

    /// <summary>The server did not stop, so nothing was backed up.</summary>
    public static Error NotStopped(Error reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new("server-backups.not-stopped", $"The server did not stop, so nothing was backed up: {reason.Message}");
    }

    /// <summary>
    /// Backing up to some destinations failed; the others have their backup. Friends learn
    /// only how many failed; the owner which, and why.
    /// </summary>
    /// <param name="failures">Each destination that failed, by name, with why.</param>
    /// <param name="madeTo">The destinations that have their backup, by name; maybe none.</param>
    /// <param name="after">What became of the server then, said as a sentence; empty if it was off.</param>
    public static Error Failed(IReadOnlyList<(string Destination, Error Reason)> failures, IReadOnlyList<string> madeTo, string after)
    {
        ArgumentNullException.ThrowIfNull(failures);
        ArgumentNullException.ThrowIfNull(madeTo);
        ArgumentNullException.ThrowIfNull(after);

        var then = after.Length == 0 ? "" : " " + after;
        var failed = madeTo.Count == 0
            ? "Backing up failed, so no backup was made."
            : $"Backing up to {failures.Count} of {failures.Count + madeTo.Count} destinations failed; the others have their backup.";
        var why = string.Join(" ", failures.Select(failure => $"Backing up to {failure.Destination} failed: {failure.Reason.Message}"));
        var made = madeTo.Count == 0 ? " No backup was made." : $" It was backed up to {List(madeTo)}.";
        return new(FailedCode, $"{failed}{then} The owner can see why in the activity log.")
        {
            Details = $"{why}{made}{then}",
        };
    }

    /// <summary>The world was backed up to every destination, but the server did not start again.</summary>
    /// <param name="madeTo">The destinations, by name, which only the owner is told.</param>
    /// <param name="reason">Why the server did not start.</param>
    public static Error NotStarted(IReadOnlyList<string> madeTo, Error reason)
    {
        ArgumentNullException.ThrowIfNull(madeTo);
        ArgumentNullException.ThrowIfNull(reason);
        return new("server-backups.not-started", $"The world was backed up, but the server did not start again: {reason.Message}")
        {
            Details = $"Backed up to {List(madeTo)}, but the server did not start again: {reason.Message}",
        };
    }

    /// <summary>The names as a sentence says them: "A", "A and B", "A, B and C".</summary>
    internal static string List(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
    };
}
