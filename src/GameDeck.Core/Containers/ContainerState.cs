namespace GameDeck.Core.Containers;

/// <summary>Docker's container states.</summary>
public enum ContainerState
{
    /// <summary>Created but never started.</summary>
    Created,
    Running,
    Paused,
    Restarting,
    Removing,

    /// <summary>Stopped, by someone or because the game ended or crashed.</summary>
    Exited,

    /// <summary>Docker failed to stop or remove it cleanly.</summary>
    Dead,
}
