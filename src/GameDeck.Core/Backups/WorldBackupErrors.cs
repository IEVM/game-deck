namespace GameDeck.Core.Backups;

/// <summary>Why a backup cannot be put back as a world, or how putting it back went wrong.</summary>
public static class WorldBackupErrors
{
    public static Error NoBackup { get; } = new(
        "world-backups.no-backup",
        "That backup is not in any backup destination the panel can reach any more.");

    public static Error NoRoom(long size, long free) => new(
        "world-backups.no-room",
        $"There is no room for the backup: it needs {new MemorySize(size)}, with {new MemorySize(GameData.UndoPoints.Reserve)} to spare, and the disk has {new MemorySize(free)} free. Make room, then try again.");

    /// <summary>
    /// No destination that has the backup gave it; nothing was changed. Friends learn only
    /// that; the owner which destinations failed, and why.
    /// </summary>
    public static Error NotFetched(IReadOnlyList<(string Destination, Error Reason)> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        var why = string.Join(" ", failures.Select(failure => $"From {failure.Destination}: {failure.Reason.Message}"));
        return new("world-backups.not-fetched", "Could not get the backup from any destination that has it, so the world is as it was. The owner can see why in the activity log.")
        {
            Details = $"Could not get the backup, so the world is as it was. {why}",
        };
    }

    /// <summary>
    /// No destination that has the backup gave its zip. Friends learn only that; the owner,
    /// who is shown the details, which destinations failed, and why.
    /// </summary>
    public static Error NotDownloaded(IReadOnlyList<(string Destination, Error Reason)> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        var why = string.Join(" ", failures.Select(failure => $"From {failure.Destination}: {failure.Reason.Message}"));
        return new("world-backups.not-downloaded", "Could not get the backup from any destination that has it. Try again later, or ask the owner to look at the backup destinations.")
        {
            Details = $"Could not get the backup. {why}",
        };
    }

    public static Error NoWorld(string marker) => new(
        "world-backups.no-world",
        $"The backup holds no {marker}, so it holds no world of this game. The world is as it was.");

    /// <summary>The backup could not take the world's place; the world is as it was.</summary>
    /// <param name="reason">Why it could not.</param>
    /// <param name="after">What became of the server then, said as a sentence.</param>
    public static Error NotPutInPlace(Error reason, string after)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new("world-backups.not-put-in-place", $"Could not put the backup in place, so the world is as it was: {reason.Message} {after}");
    }

    /// <summary>The backup is the world now, but the server did not start.</summary>
    /// <param name="reason">Why the server did not start.</param>
    /// <param name="before">The undo point the world from before became, if there was one.</param>
    public static Error NotStarted(Error reason, string? before)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var kept = before is null ? "" : $" The undo point {before} keeps the world from before.";
        return new("world-backups.not-started", $"Put the backup back, but the server did not start again: {reason.Message}{kept}");
    }
}
