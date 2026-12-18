using GameDeck.Core.Combinations;
using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Combinations;

internal sealed class StoredCombinationConfiguration : IEntityTypeConfiguration<StoredCombination>
{
    public void Configure(EntityTypeBuilder<StoredCombination> builder)
    {
        builder.ToTable("Combinations");

        // IDs are made by CombinationId.New, not by the database.
        builder.Property(combination => combination.Id).ValueGeneratedNever();

        // NOCASE makes the unique index ignore case, and the list sort the way people read it.
        builder.Property(combination => combination.Name).HasMaxLength(Combination.MaxNameLength).UseCollation("NOCASE");
        builder.HasIndex(combination => combination.Name).IsUnique();

        builder.HasMany(combination => combination.Servers)
            .WithOne()
            .HasForeignKey(server => server.CombinationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class StoredCombinationServerConfiguration : IEntityTypeConfiguration<StoredCombinationServer>
{
    public void Configure(EntityTypeBuilder<StoredCombinationServer> builder)
    {
        builder.ToTable("CombinationServers");
        builder.HasKey(server => new { server.CombinationId, server.ServerId });

        // A server that is removed leaves every combination.
        builder.HasOne<Server>().WithMany().HasForeignKey(server => server.ServerId).OnDelete(DeleteBehavior.Cascade);
    }
}
