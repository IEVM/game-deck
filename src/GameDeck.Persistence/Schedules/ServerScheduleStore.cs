using GameDeck.Core.Schedules;
using GameDeck.Core.Servers;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Schedules;

internal sealed class ServerScheduleStore(IDbContextFactory<GameDeckDbContext> contexts) : IServerScheduleStore
{
    public async Task<ServerSchedule> FindAsync(ServerId server, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.ServerSchedules
            .Where(schedule => schedule.ServerId == server)
            .Select(schedule => new ServerSchedule(schedule.BackupHour, schedule.BackupEvery, schedule.RestartHour, schedule.UpdateHour))
            .SingleOrDefaultAsync(cancellationToken) ?? ServerSchedule.Off;
    }

    public async Task<IReadOnlyList<ScheduledServer>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.ServerSchedules
            .Select(schedule => new ScheduledServer(
                schedule.ServerId,
                new ServerSchedule(schedule.BackupHour, schedule.BackupEvery, schedule.RestartHour, schedule.UpdateHour),
                schedule.LastBackup,
                schedule.LastRestart,
                schedule.LastUpdate))
            .ToListAsync(cancellationToken);
    }

    public async Task SetAsync(ServerId server, ServerSchedule schedule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await context.ServerSchedules.FindAsync([server], cancellationToken);
        if (schedule.IsOff)
        {
            if (stored is not null)
            {
                context.ServerSchedules.Remove(stored);
            }
        }
        else if (stored is not null)
        {
            stored.BackupHour = schedule.BackupHour;
            stored.BackupEvery = schedule.BackupEvery;
            stored.RestartHour = schedule.RestartHour;
            stored.UpdateHour = schedule.UpdateHour;
        }
        else
        {
            context.ServerSchedules.Add(new StoredServerSchedule(server, schedule.BackupHour, schedule.BackupEvery, schedule.RestartHour, schedule.UpdateHour));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SetRanAsync(ServerId server, ScheduledJob job, DateTime hour, CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = context.ServerSchedules.Where(schedule => schedule.ServerId == server);
        switch (job)
        {
            case ScheduledJob.BackUp:
                await stored.ExecuteUpdateAsync(set => set.SetProperty(schedule => schedule.LastBackup, hour), cancellationToken);
                break;
            case ScheduledJob.Restart:
                await stored.ExecuteUpdateAsync(set => set.SetProperty(schedule => schedule.LastRestart, hour), cancellationToken);
                break;
            default:
                await stored.ExecuteUpdateAsync(set => set.SetProperty(schedule => schedule.LastUpdate, hour), cancellationToken);
                break;
        }
    }
}
