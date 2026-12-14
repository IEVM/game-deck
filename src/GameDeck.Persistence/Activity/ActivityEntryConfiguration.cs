using GameDeck.Core.Activity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Activity;

internal sealed class ActivityEntryConfiguration : IEntityTypeConfiguration<ActivityEntry>
{
    public void Configure(EntityTypeBuilder<ActivityEntry> builder)
    {
        builder.ToTable("Activity");
        builder.Property(entry => entry.Action).HasConversion<string>().HasMaxLength(64);
        builder.Property(entry => entry.ActorName).HasMaxLength(256);
        builder.Property(entry => entry.SubjectName).HasMaxLength(256);
        builder.Property(entry => entry.Details).HasMaxLength(2048);
        builder.HasIndex(entry => entry.OccurredAt);
    }
}
