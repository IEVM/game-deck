namespace GameDeck.Core.Usage;

/// <summary>Reads what the whole host uses: its RAM, swap and CPU, all servers and everything else together.</summary>
public interface IHostUsageReader
{
    Task<HostUsage> ReadAsync(CancellationToken cancellationToken = default);
}
