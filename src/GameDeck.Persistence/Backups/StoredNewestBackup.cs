using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Backups;

/// <summary>When a server was last backed up to at least one destination, which goes when the server does.</summary>
internal sealed class StoredNewestBackup(ServerId serverId, DateTimeOffset at)
{
    public ServerId ServerId { get; private set; } = serverId;

    public DateTimeOffset At { get; set; } = at;
}

internal sealed class StoredNewestBackupConfiguration : IEntityTypeConfiguration<StoredNewestBackup>
{
    public void Configure(EntityTypeBuilder<StoredNewestBackup> builder)
    {
        builder.ToTable("NewestBackups");
        builder.HasKey(newest => newest.ServerId);
        builder.HasOne<Server>().WithOne().HasForeignKey<StoredNewestBackup>(newest => newest.ServerId).OnDelete(DeleteBehavior.Cascade);
    }
}
