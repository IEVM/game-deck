using System.Text;
using GameDeck.Core;
using GameDeck.Core.Backups;
using GameDeck.Persistence.Secrets;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Backups;

/// <summary>
/// Keeps the backup settings with their secrets sealed with the panel's secret key, each
/// for a purpose of its own, so a sealed secret only opens where it was stored: a B2 key
/// copied to another destination's row does not.
/// </summary>
internal sealed class BackupSettingsStore(IDbContextFactory<GameDeckDbContext> contexts, PanelSecretKey secretKey) : IBackupSettingsStore
{
    private const string PasswordPurpose = "Backup password";

    public bool KeepsSecrets => secretKey.Key is not null;

    public async Task<Result<BackupSettings>> LoadAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var password = await context.BackupPassword.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var stored = await context.BackupDestinations.AsNoTracking()
            .OrderBy(destination => destination.Name)
            .ToListAsync(cancellationToken);
        if (password is null && stored.Count == 0)
        {
            return BackupSettings.None;
        }

        string? opened = null;
        if (password is not null)
        {
            opened = Open(password.SealedPassword, PasswordPurpose);
            if (opened is null)
            {
                return BackupDestinationErrors.Locked;
            }
        }

        var destinations = new List<BackupDestination>(stored.Count);
        foreach (var destination in stored)
        {
            if (ToDestination(destination) is not { } readableDestination)
            {
                return BackupDestinationErrors.Locked;
            }

            destinations.Add(readableDestination);
        }

        return new BackupSettings(opened, destinations);
    }

    public async Task AddAsync(BackupDestination destination, string? password, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (password is not null)
        {
            context.BackupPassword.Add(new StoredBackupPassword(Seal(password, PasswordPurpose)));
        }

        var stored = new StoredBackupDestination(destination.Id, destination.Name, BackupDestinationKind.Folder, "");
        Fill(stored, destination);
        context.BackupDestinations.Add(stored);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(BackupDestination destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await context.BackupDestinations.SingleAsync(each => each.Id == destination.Id, cancellationToken);
        Fill(stored, destination);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(BackupDestinationId id, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await context.BackupDestinations.Where(destination => destination.Id == id).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task ForgetAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.BackupDestinations.ExecuteDeleteAsync(cancellationToken);
        await context.BackupPassword.ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private void Fill(StoredBackupDestination stored, BackupDestination destination)
    {
        stored.Name = destination.Name;
        stored.Paused = destination.Paused;
        switch (destination.Location)
        {
            case FolderBackupLocation folder:
                stored.Kind = BackupDestinationKind.Folder;
                stored.Path = folder.Folder;
                stored.Bucket = null;
                stored.B2KeyId = null;
                stored.SealedB2Key = null;
                break;

            case B2BackupLocation b2:
                stored.Kind = BackupDestinationKind.B2;
                stored.Path = b2.Path;
                stored.Bucket = b2.Bucket;
                stored.B2KeyId = b2.KeyId;
                stored.SealedB2Key = Seal(b2.Key, B2KeyPurpose(destination.Id));
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(destination), destination.Location, "A kind of backup location the panel does not store.");
        }
    }

    // Null if its B2 key does not open with the panel's secret key.
    private BackupDestination? ToDestination(StoredBackupDestination stored)
    {
        BackupLocation location;
        switch (stored.Kind)
        {
            case BackupDestinationKind.Folder:
                location = new FolderBackupLocation(stored.Path);
                break;

            case BackupDestinationKind.B2:
                if (Open(stored.SealedB2Key!, B2KeyPurpose(stored.Id)) is not { } key)
                {
                    return null;
                }

                location = new B2BackupLocation(stored.Bucket!, stored.Path, stored.B2KeyId!, key);
                break;

            default:
                throw new InvalidOperationException($"The backup destination {stored.Id} is of a kind the panel does not know: {stored.Kind}.");
        }

        return new BackupDestination(stored.Id, stored.Name, location, stored.Paused);
    }

    private static string B2KeyPurpose(BackupDestinationId id) => $"B2 key of the backup destination {id}";

    private byte[] Seal(string secret, string purpose) =>
        (secretKey.Key ?? throw new InvalidOperationException("The panel keeps no backup secrets without its secret key."))
        .Encrypt(Encoding.UTF8.GetBytes(secret), purpose);

    private string? Open(byte[] sealedSecret, string purpose) =>
        secretKey.Key?.Decrypt(sealedSecret, purpose) is { } secret ? Encoding.UTF8.GetString(secret) : null;
}
