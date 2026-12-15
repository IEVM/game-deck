using Microsoft.Extensions.Hosting;

namespace GameDeck.Core.Containers;

/// <summary>Runs the <see cref="ContainerMonitor"/> for as long as the panel runs.</summary>
internal sealed class ContainerMonitorService(ContainerMonitor monitor) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => monitor.RunAsync(stoppingToken);
}
