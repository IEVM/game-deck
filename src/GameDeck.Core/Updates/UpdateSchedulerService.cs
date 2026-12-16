using Microsoft.Extensions.Hosting;

namespace GameDeck.Core.Updates;

/// <summary>Runs the <see cref="UpdateScheduler"/> for as long as the panel runs.</summary>
internal sealed class UpdateSchedulerService(UpdateScheduler scheduler) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => scheduler.RunAsync(stoppingToken);
}
