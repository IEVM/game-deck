using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Usage;

internal sealed class StoredUsageMinuteConfiguration : IEntityTypeConfiguration<StoredUsageMinute>
{
    public void Configure(EntityTypeBuilder<StoredUsageMinute> builder)
    {
        builder.ToTable("UsageMinutes");

        // Read and deleted by time.
        builder.HasIndex(minute => minute.Minute);

        // A server's history goes with it.
        builder.HasOne<Server>().WithMany().HasForeignKey(minute => minute.ServerId).OnDelete(DeleteBehavior.Cascade);
    }
}
