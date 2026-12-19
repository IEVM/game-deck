namespace GameDeck.Core.Updates;

/// <summary>
/// What the updater last reported about the latest update: where it stands, the release it
/// is about, as it was asked for, a message in words, and whether it ended without changing
/// anything. An updater from before that says so is taken to have changed something.
/// </summary>
public sealed record UpdaterStatus(UpdateState State, string Version, string Message, DateTimeOffset At, bool ChangedNothing = false)
{
    public bool IsFinished => State is UpdateState.Done or UpdateState.RolledBack or UpdateState.Refused or UpdateState.Failed;
}
