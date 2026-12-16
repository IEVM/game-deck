using Microsoft.Extensions.Hosting;

namespace GameDeck.Core.Updates;

/// <summary>Runs the <see cref="UpdateMonitor"/> for as long as the panel runs.</summary>
internal sealed class UpdateMonitorService(UpdateMonitor monitor) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => monitor.RunAsync(stoppingToken);
}
