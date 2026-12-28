namespace GameDeck.Infrastructure.Backups;

/// <summary>How the panel runs restic, and where folder backups go; the <c>Backups</c> section of the settings.</summary>
public sealed class BackupOptions
{
    public const string Section = "Backups";

    /// <summary>restic's program: a name on the path, as in development, or a full path, as in the image.</summary>
    public string Restic { get; set; } = "restic";

    /// <summary>
    /// The backups folder, on a disk other than the game data's, as mounted into the panel,
    /// as a full path. Unset, there are no folder backups.
    /// </summary>
    public string? Directory { get; set; }

    /// <summary>
    /// Where restic keeps what it knows of each repository, so it need not read it again
    /// from a slow one each time. Unset, it keeps nothing.
    /// </summary>
    public string? CacheDirectory { get; set; }
}
