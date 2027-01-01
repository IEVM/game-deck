using GameDeck.Core.Servers;

namespace GameDeck.Core.Backups;

/// <summary>When each server was last backed up to at least one destination.</summary>
public interface INewestBackupStore
{
    /// <summary>Notes a backup of the server made then, unless a newer one is noted already.</summary>
    Task RecordAsync(ServerId server, DateTimeOffset at, CancellationToken cancellationToken = default);

    /// <summary>Each server's newest backup; a server never backed up is not in it.</summary>
    Task<IReadOnlyDictionary<ServerId, DateTimeOffset>> ListAsync(CancellationToken cancellationToken = default);
}
