namespace GameDeck.Core.Updates;

/// <summary>Where an update stands, in the order the updater goes through them.</summary>
public enum UpdateState
{
    Verifying,
    BackingUp,
    Installing,
    RollingBack,

    /// <summary>The new release runs.</summary>
    Done,

    /// <summary>The new release did not start or did not work, so the one before runs again, with its data.</summary>
    RolledBack,

    /// <summary>Not a newer release that GameDeck's release workflow signed; nothing was changed.</summary>
    Refused,

    /// <summary>Something went wrong that the message explains.</summary>
    Failed,
}
