namespace GameDeck.Core.Servers;

/// <summary>Where the panel keeps its list of servers.</summary>
public interface IServerStore
{
    /// <summary>All servers, by name.</summary>
    Task<IReadOnlyList<ServerSummary>> ListAsync(CancellationToken cancellationToken = default);

    Task<Server?> FindAsync(ServerId id, CancellationToken cancellationToken = default);

    Task AddAsync(Server server, CancellationToken cancellationToken = default);

    Task UpdateAsync(Server server, CancellationToken cancellationToken = default);

    Task RemoveAsync(ServerId id, CancellationToken cancellationToken = default);
}
