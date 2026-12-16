using GameDeck.Core.Updates;
using Microsoft.EntityFrameworkCore;

namespace GameDeck.Persistence.Updates;

internal sealed class UpdateScheduleStore(IDbContextFactory<GameDeckDbContext> contexts) : IUpdateScheduleStore
{
    public async Task<UpdateSchedule?> FindAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        return await context.UpdateSchedule
            .Select(schedule => new UpdateSchedule(schedule.Checks, schedule.Installs, schedule.InstallHour))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task SetAsync(UpdateSchedule schedule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schedule);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        if (await context.UpdateSchedule.FindAsync([StoredUpdateSchedule.OnlyId], cancellationToken) is { } stored)
        {
            stored.Checks = schedule.Checks;
            stored.Installs = schedule.Installs;
            stored.InstallHour = schedule.InstallHour;
        }
        else
        {
            context.UpdateSchedule.Add(new StoredUpdateSchedule(schedule.Checks, schedule.Installs, schedule.InstallHour));
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
