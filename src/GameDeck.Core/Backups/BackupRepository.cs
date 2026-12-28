namespace GameDeck.Core.Backups;

/// <summary>
/// A backup repository: where it is, and the password its backups are encrypted with.
/// Without the password, no backup in it can be read.
/// </summary>
/// <param name="Location">Where it is.</param>
/// <param name="Password">What its backups are encrypted with.</param>
public sealed record BackupRepository(BackupLocation Location, string Password)
{
    /// <summary>Where it is, never the password, so a log or an error message cannot show it.</summary>
    public override string ToString() => Location.ToString();
}

/// <summary>Where a backup repository is, and what reaching it takes.</summary>
public abstract record BackupLocation
{
    private protected BackupLocation()
    {
    }

    /// <summary>Where it is, as people read it, such as "the folder gamedeck of the backups folder".</summary>
    public abstract string Name { get; }

    /// <summary>Its <see cref="Name"/>, never a secret it needs.</summary>
    public sealed override string ToString() => Name;
}

/// <summary>
/// A folder in the backups folder, which is mounted into the panel from a disk other than
/// the game data's, so a backup there outlives the game data's disk.
/// </summary>
/// <param name="Folder">The folder, in the backups folder, such as <c>gamedeck</c>.</param>
public sealed record FolderBackupLocation(string Folder) : BackupLocation
{
    public override string Name => $"the folder {Folder} of the backups folder";
}

/// <summary>
/// A bucket at Backblaze B2, reached with one of its application keys. A key without the
/// deleteFiles capability makes backups the panel cannot take away: restic hides what it
/// would delete, and the bucket's lifecycle rules decide when hidden files go.
/// </summary>
/// <param name="Bucket">The bucket's name.</param>
/// <param name="Path">The folder in the bucket the repository is in, such as <c>gamedeck</c>.</param>
/// <param name="KeyId">The application key's ID.</param>
/// <param name="Key">The application key itself, a secret.</param>
public sealed record B2BackupLocation(string Bucket, string Path, string KeyId, string Key) : BackupLocation
{
    public override string Name => $"the folder {Path} of the B2 bucket {Bucket}";
}
