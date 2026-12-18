using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Capacity;

internal sealed class StoredCapacityLimitsConfiguration : IEntityTypeConfiguration<StoredCapacityLimits>
{
    public void Configure(EntityTypeBuilder<StoredCapacityLimits> builder)
    {
        builder.ToTable("CapacityLimits", table =>
            table.HasCheckConstraint("CK_CapacityLimits_OneRow", $"Id = {StoredCapacityLimits.OnlyId}"));

        // Always the one row, never numbered by the database.
        builder.Property(limits => limits.Id).ValueGeneratedNever();
        builder.Property(limits => limits.Mode).HasConversion<string>().HasMaxLength(16);
    }
}
