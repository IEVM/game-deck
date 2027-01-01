using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GameDeck.Persistence.Schedules;

/// <summary>A server's schedule, which goes when the server does.</summary>
internal sealed class StoredServerSchedule(ServerId serverId, int? backupHour, int backupEvery, int? restartHour, int? updateHour)
{
    public ServerId ServerId { get; private set; } = serverId;

    public int? BackupHour { get; set; } = backupHour;

    public int BackupEvery { get; set; } = backupEvery;

    public int? RestartHour { get; set; } = restartHour;

    public int? UpdateHour { get; set; } = updateHour;

    /// <summary>The hour on the host's clock in which the schedule last ran a backup.</summary>
    public DateTime? LastBackup { get; private set; }

    /// <summary>The same for restarts.</summary>
    public DateTime? LastRestart { get; private set; }

    /// <summary>The same for game updates.</summary>
    public DateTime? LastUpdate { get; private set; }
}

internal sealed class StoredServerScheduleConfiguration : IEntityTypeConfiguration<StoredServerSchedule>
{
    public void Configure(EntityTypeBuilder<StoredServerSchedule> builder)
    {
        builder.ToTable("ServerSchedules", table =>
        {
            table.HasCheckConstraint("CK_ServerSchedules_BackupHour", "BackupHour IS NULL OR BackupHour BETWEEN 0 AND 23");
            table.HasCheckConstraint(
                "CK_ServerSchedules_BackupEvery",
                $"BackupEvery IN ({string.Join(", ", ServerSchedule.BackupIntervals)})");
            table.HasCheckConstraint("CK_ServerSchedules_RestartHour", "RestartHour IS NULL OR RestartHour BETWEEN 0 AND 23");
            table.HasCheckConstraint("CK_ServerSchedules_UpdateHour", "UpdateHour IS NULL OR UpdateHour BETWEEN 0 AND 23");
        });
        builder.HasKey(schedule => schedule.ServerId);
        builder.HasOne<Server>().WithOne().HasForeignKey<StoredServerSchedule>(schedule => schedule.ServerId).OnDelete(DeleteBehavior.Cascade);
    }
}
