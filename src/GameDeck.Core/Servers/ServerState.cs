namespace GameDeck.Core.Servers;

/// <summary>What a server is doing, as its players would put it.</summary>
public enum ServerState
{
    /// <summary>The panel cannot reach Docker, so it does not know.</summary>
    Unknown,

    /// <summary>Its container does not exist, or is being removed.</summary>
    Missing,

    /// <summary>Not running: never started, stopped, crashed or failed to stop cleanly.</summary>
    Stopped,

    Running,

    /// <summary>Docker is starting it again after it stopped, as its restart policy says.</summary>
    Restarting,

    Paused,
}
