namespace GameDeck.Core.Servers;

/// <summary>What the panel can do to a server.</summary>
public enum ServerOperation
{
    Start,
    Stop,
    Restart,

    /// <summary>Updating its game, by the steps its manifest gives (see <see cref="GameData.GameUpdates"/>).</summary>
    Update,

    /// <summary>Putting an undo point back as its world (see <see cref="GameData.WorldRestores"/>).</summary>
    Restore,

    /// <summary>Putting an uploaded world in place of its world (see <see cref="GameData.WorldUploads"/>).</summary>
    Upload,

    /// <summary>Backing up its world to the backup destinations (see <see cref="Backups.ServerBackups"/>).</summary>
    BackUp,
}
