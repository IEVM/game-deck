using GameDeck.Core.Catalog;
using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Servers;

internal sealed class ServerConfiguration : IEntityTypeConfiguration<Server>
{
    public void Configure(EntityTypeBuilder<Server> builder)
    {
        builder.ToTable("Servers");

        // IDs are made by ServerId.New, not by the database.
        builder.Property(server => server.Id).ValueGeneratedNever();

        // NOCASE makes the unique index ignore case, and the list sort the way people read it.
        builder.Property(server => server.Name).HasMaxLength(Server.MaxNameLength).UseCollation("NOCASE");
        builder.HasIndex(server => server.Name).IsUnique();

        // Docker's names are case-sensitive, so these are compared exactly.
        builder.Property(server => server.ContainerName).HasMaxLength(Server.MaxContainerNameLength);
        builder.HasIndex(server => server.ContainerName).IsUnique();

        builder.Property(server => server.ExclusiveGroup).HasMaxLength(Server.MaxExclusiveGroupLength);
        builder.Property(server => server.Game).HasMaxLength(GameManifest.MaxIdLength);
        builder.Property(server => server.DataFolder).HasMaxLength(Server.MaxDataFolderLength);
    }
}
