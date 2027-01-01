using Microsoft.Extensions.Hosting;

namespace GameDeck.Core.Schedules;

/// <summary>Runs the <see cref="ServerScheduler"/> for as long as the panel runs.</summary>
internal sealed class ServerSchedulerService(ServerScheduler scheduler) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => scheduler.RunAsync(stoppingToken);
}
