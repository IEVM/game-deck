namespace GameDeck.Core.Updates;

/// <summary>
/// The updater next to the panel (see ADR 0007), which installs releases. The panel can
/// only ask it for a release and read how the update went.
/// </summary>
public interface IUpdater
{
    /// <summary>Whether the panel runs next to an updater. Without one, the panel cannot update itself.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Asks for an update to the release. A request made before the updater took it is
    /// replaced. Refused with <see cref="UpdateErrors.MayNotAsk"/> or
    /// <see cref="UpdateErrors.CannotAsk"/> if the request cannot be left for the updater.
    /// </summary>
    Task<Result> RequestAsync(ReleaseVersion version, CancellationToken cancellationToken = default);

    /// <summary>Whether a request waits that the updater has not taken over yet.</summary>
    Task<bool> HasRequestAsync(CancellationToken cancellationToken = default);

    /// <summary>The latest update's status; null before the first update.</summary>
    Task<UpdaterStatus?> ReadStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// When the newest outcome that the panel has recorded in the activity log was reported;
    /// null before the first. It is kept with the updater, not in the database, as going back
    /// to an earlier release puts the database back as it was.
    /// </summary>
    Task<DateTimeOffset?> ReadRecordedAsync(CancellationToken cancellationToken = default);

    Task SetRecordedAsync(DateTimeOffset reportedAt, CancellationToken cancellationToken = default);
}
