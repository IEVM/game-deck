using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Updates;

internal sealed class StoredUpdateScheduleConfiguration : IEntityTypeConfiguration<StoredUpdateSchedule>
{
    public void Configure(EntityTypeBuilder<StoredUpdateSchedule> builder)
    {
        builder.ToTable("UpdateSchedule", table =>
        {
            table.HasCheckConstraint("CK_UpdateSchedule_OneRow", $"Id = {StoredUpdateSchedule.OnlyId}");
            table.HasCheckConstraint("CK_UpdateSchedule_InstallHour", "InstallHour BETWEEN 0 AND 23");
        });

        // Always the one row, never numbered by the database.
        builder.Property(schedule => schedule.Id).ValueGeneratedNever();
    }
}
