using Microsoft.Extensions.Hosting;

namespace GameDeck.Core.Backups;

/// <summary>Runs the <see cref="BackupMaintenance"/> for as long as the panel runs.</summary>
internal sealed class BackupMaintenanceService(BackupMaintenance maintenance) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => maintenance.RunAsync(stoppingToken);
}
