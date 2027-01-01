namespace GameDeck.Core.Servers;

/// <summary>
/// What a friend may do with one server. The owner may do everything with every server,
/// without grants. Stored as a number, so permissions added later need no migration.
/// </summary>
[Flags]
public enum ServerPermissions
{
    None = 0,

    /// <summary>Start it, within the capacity rules.</summary>
    Start = 1,

    /// <summary>Stop and restart it, which disconnects its players, and update its game, which does both.</summary>
    StopRestart = 2,

    /// <summary>Read its console output.</summary>
    Logs = 4,

    /// <summary>Change its world: put back an undo point, which stops and starts it if it runs.</summary>
    Files = 8,

    /// <summary>Set its schedule: when it is backed up, its game updated and it restarted.</summary>
    Configure = 16,

    /// <summary>Let in the players its whitelist turned away, for a game whose whitelist GameDeck knows.</summary>
    Players = 32,

    All = Start | StopRestart | Logs | Files | Configure | Players,
}
