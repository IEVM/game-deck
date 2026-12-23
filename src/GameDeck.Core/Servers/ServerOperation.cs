namespace GameDeck.Core.Servers;

/// <summary>What the panel can do to a server.</summary>
public enum ServerOperation
{
    Start,
    Stop,
    Restart,

    /// <summary>Updating its game, by the steps its manifest gives (see <see cref="GameData.GameUpdates"/>).</summary>
    Update,
}
