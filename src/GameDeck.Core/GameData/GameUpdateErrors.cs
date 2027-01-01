using GameDeck.Core.Catalog;

namespace GameDeck.Core.GameData;

/// <summary>Why a game update could not begin, or where it stopped.</summary>
public static class GameUpdateErrors
{
    public static Error NotAllowed(string server) => new(
        "game-updates.not-allowed",
        $"You may not update {server}, which stops and starts it. The owner can allow it with the Stop/Restart permission.");

    public static Error NoGame(string server) => new(
        "game-updates.no-game",
        $"{server} runs no game from the catalog, so the panel does not know how to update it. The owner can set its game.");

    public static Error NoSteps(string game) => new(
        "game-updates.no-steps",
        $"The catalog does not say how to update {game}.");

    public static Error NoDataFolder(string server) => new(
        "game-updates.no-data-folder",
        $"{server} has no data folder set, so the panel cannot keep an undo point of its world. The owner can set it.");

    public const string NotNowCode = "game-updates.not-now";

    public static Error NotNow(string server) => new(
        NotNowCode,
        $"The panel updates {server} only while it runs or is stopped, not while its container is missing, paused or restarting.");

    public static Error NoBackupDestination(string server) => new(
        "game-updates.no-backup-destination",
        $"The schedule updates {server} only with a backup destination to back its world up to first. The owner can add one, or resume a paused one, on the Backups page.");

    /// <summary>No destination got the backup after the first stop, so the update went no further.</summary>
    /// <param name="failed">How backing up failed, with which destination failed in its details.</param>
    /// <param name="after">What became of the server then, said as a sentence.</param>
    public static Error NotBackedUp(Error failed, string after)
    {
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(after);
        return new("game-updates.not-backed-up", $"The world could not be backed up, so nothing was updated. {after} The owner can see why in the activity log.")
        {
            Details = $"{failed.Details ?? failed.Message} Nothing was updated. {after}",
        };
    }

    /// <summary>The log did not say what the step waits for in time.</summary>
    public static Error NotSeen(string text, TimeSpan waited) => new(
        "game-updates.not-seen",
        $"The log did not say \u201c{text}\u201d within {waited.TotalMinutes:0} minutes.");

    /// <summary>The server stopped before its log said what the step waits for.</summary>
    public static Error StoppedFirst(string text) => new(
        "game-updates.stopped-first",
        $"The server stopped before its log said \u201c{text}\u201d.");

    /// <summary>A step failed; what the panel did then, and where the world from before is.</summary>
    /// <param name="number">The step's place in the update, from 1.</param>
    /// <param name="step">The step.</param>
    /// <param name="reason">Why it failed.</param>
    /// <param name="after">What became of the server then, said as a sentence.</param>
    /// <param name="undoPoint">The undo point made before, if any.</param>
    public static Error StepFailed(int number, GameStep step, Error reason, string after, string? undoPoint)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(reason);

        var kept = undoPoint is null ? "" : $" The undo point {undoPoint} keeps the world as it was before.";
        return new(
            "game-updates.step-failed",
            $"Step {number}, {step.Describe()}, failed: {reason.Message} {after}{kept}");
    }
}
