using GameDeck.Core.Servers;

namespace GameDeck.Core.Backups;

/// <summary>Why a backup was made.</summary>
public enum BackupReason
{
    /// <summary>Someone asked for it.</summary>
    ByHand,

    /// <summary>Before a game update, which may change the world.</summary>
    BeforeUpdate,

    /// <summary>The server's backup schedule.</summary>
    Scheduled,
}

/// <summary>What to back up, and what the backup is to say about itself.</summary>
/// <param name="Server">The server whose folder it is.</param>
/// <param name="Folder">The folder, in the game data folder, such as <c>minecraft/data/world</c>.</param>
/// <param name="Reason">Why.</param>
/// <param name="At">When, as the backup keeps it: to the second.</param>
public sealed record BackupRequest(ServerId Server, string Folder, BackupReason Reason, DateTimeOffset At);

/// <summary>One backup in a repository.</summary>
/// <param name="Id">The repository's name for it.</param>
/// <param name="Server">The server whose folder it holds.</param>
/// <param name="Folder">The folder it holds, in the game data folder.</param>
/// <param name="Reason">Why it was made.</param>
/// <param name="At">When it was made, to the second.</param>
/// <param name="Size">How many bytes the folder held.</param>
public sealed record BackupSnapshot(string Id, ServerId Server, string Folder, BackupReason Reason, DateTimeOffset At, long Size);
