using Microsoft.Extensions.Hosting;

namespace GameDeck.Core.Usage;

/// <summary>Runs the <see cref="UsageSampler"/> for as long as the panel runs.</summary>
internal sealed class UsageSamplerService(UsageSampler sampler) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => sampler.RunAsync(stoppingToken);
}
