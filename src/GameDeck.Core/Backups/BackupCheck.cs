namespace GameDeck.Core.Backups;

/// <summary>The last check of a backup destination: when it ran, and what it found wrong, if anything.</summary>
/// <param name="Destination">The destination.</param>
/// <param name="At">When the check ended.</param>
/// <param name="Problem">What it found wrong, for the owner; null if it passed.</param>
public sealed record BackupCheck(BackupDestinationId Destination, DateTimeOffset At, string? Problem)
{
    /// <summary>The longest a problem is kept.</summary>
    public const int MaxProblemLength = 2000;

    public bool Passed => Problem is null;
}
