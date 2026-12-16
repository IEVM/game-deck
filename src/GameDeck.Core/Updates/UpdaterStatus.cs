namespace GameDeck.Core.Updates;

/// <summary>
/// What the updater last reported about the latest update: where it stands, the release it
/// is about, as it was asked for, and a message in words.
/// </summary>
public sealed record UpdaterStatus(UpdateState State, string Version, string Message, DateTimeOffset At)
{
    public bool IsFinished => State is UpdateState.Done or UpdateState.RolledBack or UpdateState.Refused or UpdateState.Failed;
}
