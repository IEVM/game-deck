using GameDeck.Core.Backups;
using GameDeck.Core.GameData;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace GameDeck.Persistence.Backups;

/// <summary>What kind of place a destination's repository is in.</summary>
internal enum BackupDestinationKind
{
    Folder,
    B2,
}

/// <summary>
/// A backup destination. Its B2 application key is sealed with the panel's secret key; the
/// rest says where it is and holds no secret.
/// </summary>
internal sealed class StoredBackupDestination(BackupDestinationId id, string name, BackupDestinationKind kind, string path)
{
    public BackupDestinationId Id { get; private set; } = id;

    public string Name { get; set; } = name;

    public BackupDestinationKind Kind { get; set; } = kind;

    /// <summary>The folder in the backups folder, or in the bucket.</summary>
    public string Path { get; set; } = path;

    public string? Bucket { get; set; }

    public string? B2KeyId { get; set; }

    public byte[]? SealedB2Key { get; set; }

    public bool Paused { get; set; }
}

/// <summary>The one row that holds the backup password, sealed with the panel's secret key.</summary>
internal sealed class StoredBackupPassword(byte[] sealedPassword)
{
    public const int OnlyId = 1;

    public int Id { get; private set; } = OnlyId;

    public byte[] SealedPassword { get; private set; } = sealedPassword;
}

internal sealed class StoredBackupDestinationConfiguration : IEntityTypeConfiguration<StoredBackupDestination>
{
    public void Configure(EntityTypeBuilder<StoredBackupDestination> builder)
    {
        builder.ToTable("BackupDestinations", table =>
            table.HasCheckConstraint(
                "CK_BackupDestinations_Kind",
                "(Kind = 'Folder' AND Bucket IS NULL AND B2KeyId IS NULL AND SealedB2Key IS NULL)"
                + " OR (Kind = 'B2' AND Bucket IS NOT NULL AND B2KeyId IS NOT NULL AND SealedB2Key IS NOT NULL)"));

        // IDs are made by BackupDestinationId.New, not by the database.
        builder.Property(destination => destination.Id).ValueGeneratedNever();

        // NOCASE makes the unique index ignore case, and the list sort the way people read it.
        builder.Property(destination => destination.Name).HasMaxLength(BackupDestination.MaxNameLength).UseCollation("NOCASE");
        builder.HasIndex(destination => destination.Name).IsUnique();

        builder.Property(destination => destination.Kind).HasConversion<string>().HasMaxLength(8);
        builder.Property(destination => destination.Path).HasMaxLength(GameFolder.MaxPathLength);
        builder.Property(destination => destination.Bucket).HasMaxLength(63);
        builder.Property(destination => destination.B2KeyId).HasMaxLength(256);
    }
}

internal sealed class StoredBackupPasswordConfiguration : IEntityTypeConfiguration<StoredBackupPassword>
{
    public void Configure(EntityTypeBuilder<StoredBackupPassword> builder)
    {
        builder.ToTable("BackupPassword", table =>
            table.HasCheckConstraint("CK_BackupPassword_OneRow", $"Id = {StoredBackupPassword.OnlyId}"));

        // Always the one row, never numbered by the database.
        builder.Property(password => password.Id).ValueGeneratedNever();
    }
}

internal sealed class BackupDestinationIdConverter()
    : ValueConverter<BackupDestinationId, Guid>(id => id.Value, value => new BackupDestinationId(value));
