namespace GameDeck.Core.Backups;

/// <summary>Identifies a backup destination.</summary>
public readonly record struct BackupDestinationId(Guid Value)
{
    /// <summary>A new ID. Version 7, so IDs sort in the order destinations were added.</summary>
    public static BackupDestinationId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString();
}

/// <summary>
/// Where the panel keeps backups: a backup repository the owner added, under a name of
/// their own, such as "Second SSD". Every destination's repository is encrypted with the
/// panel's one backup password.
/// </summary>
/// <param name="Id">Its ID.</param>
/// <param name="Name">What the owner calls it. Unique, ignoring case.</param>
/// <param name="Location">Where its repository is, with what reaching it takes.</param>
/// <param name="Paused">Whether backups leave it out for now.</param>
public sealed record BackupDestination(BackupDestinationId Id, string Name, BackupLocation Location, bool Paused)
{
    public const int MaxNameLength = 64;
}

/// <summary>A backup destination as the owner sees it, without any secret.</summary>
/// <param name="Id">Its ID.</param>
/// <param name="Name">What the owner calls it.</param>
/// <param name="Where">Where its repository is, such as "the folder gamedeck of the B2 bucket homelab".</param>
/// <param name="B2KeyId">The ID of the B2 application key it reaches its bucket with; null for a folder.</param>
/// <param name="Paused">Whether backups leave it out for now.</param>
public sealed record BackupDestinationSummary(BackupDestinationId Id, string Name, string Where, string? B2KeyId, bool Paused)
{
    public static BackupDestinationSummary Of(BackupDestination destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        return new(
            destination.Id,
            destination.Name,
            destination.Location.Name,
            (destination.Location as B2BackupLocation)?.KeyId,
            destination.Paused);
    }
}

/// <summary>The backup destinations, whether the panel has its backup password yet, and whether it may keep backups in folders.</summary>
/// <param name="HasPassword">
/// Whether the panel has its backup password. Until it does, the first destination added
/// brings it: a new one, or the one of repositories made before.
/// </param>
/// <param name="HasBackupsFolder">Whether the installation has a backups folder, without which destinations are B2 buckets only.</param>
/// <param name="Destinations">The destinations, by name.</param>
public sealed record BackupDestinationList(bool HasPassword, bool HasBackupsFolder, IReadOnlyList<BackupDestinationSummary> Destinations);

/// <summary>A destination just added, and whether its repository was made for it or was there.</summary>
public sealed record AddedBackupDestination(BackupDestinationSummary Destination, bool NewRepository);

/// <summary>
/// Everything the panel keeps about backups that holds a secret: its backup password,
/// once the first destination brought it, and the destinations.
/// </summary>
/// <param name="Password">The backup password; null until the first destination is added.</param>
/// <param name="Destinations">The destinations, by name.</param>
public sealed record BackupSettings(string? Password, IReadOnlyList<BackupDestination> Destinations)
{
    /// <summary>No password and no destinations, as a new panel has.</summary>
    public static BackupSettings None { get; } = new(null, []);

    /// <summary>The destinations' names, never the password, so a log cannot show it.</summary>
    public override string ToString() =>
        $"BackupSettings {{ HasPassword = {Password is not null}, Destinations = [{string.Join(", ", Destinations.Select(destination => destination.Name))}] }}";
}
