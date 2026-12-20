using GameDeck.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Catalog;

internal sealed class StoredCatalogVersionConfiguration : IEntityTypeConfiguration<StoredCatalogVersion>
{
    public void Configure(EntityTypeBuilder<StoredCatalogVersion> builder)
    {
        builder.ToTable("CatalogVersions");
        builder.HasKey(version => version.Version);
        builder.Property(version => version.Version).HasMaxLength(32);
        builder.Property(version => version.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(version => version.Page).HasMaxLength(2048);
        builder.Property(version => version.Notes).HasMaxLength(CatalogRelease.MaxNotesLength);

        // One version in use and one waiting, at most.
        builder.HasIndex(version => version.State).IsUnique();

        builder.HasMany(version => version.Manifests).WithOne()
            .HasForeignKey(manifest => manifest.Version)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StoredCatalogManifestConfiguration : IEntityTypeConfiguration<StoredCatalogManifest>
{
    public void Configure(EntityTypeBuilder<StoredCatalogManifest> builder)
    {
        builder.ToTable("CatalogManifests");
        builder.HasKey(manifest => new { manifest.Version, manifest.File });
        builder.Property(manifest => manifest.File).HasMaxLength(64);
        builder.Property(manifest => manifest.Text).HasMaxLength(GameManifestReader.MaxLength);
    }
}
