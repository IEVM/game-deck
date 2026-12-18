using Microsoft.Extensions.Hosting;

namespace GameDeck.Core.Usage;

/// <summary>Runs the <see cref="UsageRecorder"/> for as long as the panel runs.</summary>
internal sealed class UsageRecorderService(UsageRecorder recorder) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => recorder.RunAsync(stoppingToken);
}
