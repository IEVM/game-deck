namespace GameDeck.Core.Backups;

/// <summary>
/// The backup destinations with their repositories, as backing up and restoring use them:
/// folders first, as they are quickest, then by name. Without the panel's secret key, or
/// before the first destination brought the backup password, there are none.
/// </summary>
public sealed class BackupTargets(IBackupSettingsStore settings)
{
    /// <summary>The destinations, paused ones only if <paramref name="withPaused"/>.</summary>
    public async Task<Result<IReadOnlyList<BackupTarget>>> LoadAsync(bool withPaused, CancellationToken cancellationToken)
    {
        if (!settings.KeepsSecrets)
        {
            return Result.Success<IReadOnlyList<BackupTarget>>([]);
        }

        var loaded = await settings.LoadAsync(cancellationToken);
        if (!loaded.Succeeded)
        {
            return loaded.Error;
        }

        if (loaded.Value is not { Password: { } password, Destinations: var destinations })
        {
            return Result.Success<IReadOnlyList<BackupTarget>>([]);
        }

        return Result.Success<IReadOnlyList<BackupTarget>>([.. destinations
            .Where(destination => withPaused || !destination.Paused)
            .OrderBy(destination => destination.Location is FolderBackupLocation ? 0 : 1)
            .ThenBy(destination => destination.Name, StringComparer.OrdinalIgnoreCase)
            .Select(destination => new BackupTarget(destination.Id, destination.Name, new BackupRepository(destination.Location, password)))]);
    }
}

/// <summary>A destination to back up to, or restore from.</summary>
/// <param name="Id">The destination's ID.</param>
/// <param name="Name">Its name, as the owner gave it.</param>
/// <param name="Repository">Its repository, with the password.</param>
public sealed record BackupTarget(BackupDestinationId Id, string Name, BackupRepository Repository);
