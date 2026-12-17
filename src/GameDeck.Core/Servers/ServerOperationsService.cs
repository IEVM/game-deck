using Microsoft.Extensions.Hosting;

namespace GameDeck.Core.Servers;

/// <summary>
/// Lets running server operations finish when the panel stops, for as long as the host
/// allows (see <see cref="ServerOperations.DrainTime"/>).
/// </summary>
internal sealed class ServerOperationsService(ServerOperations operations) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => operations.DrainAsync(cancellationToken);
}
