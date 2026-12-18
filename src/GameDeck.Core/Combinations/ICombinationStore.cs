namespace GameDeck.Core.Combinations;

/// <summary>Where the panel keeps the quick combinations. A server that is removed leaves every combination.</summary>
public interface ICombinationStore
{
    /// <summary>All combinations, by name.</summary>
    Task<IReadOnlyList<Combination>> ListAsync(CancellationToken cancellationToken = default);

    Task<Combination?> FindAsync(CombinationId id, CancellationToken cancellationToken = default);

    Task AddAsync(Combination combination, CancellationToken cancellationToken = default);

    /// <summary>Replaces the combination's name and servers.</summary>
    Task UpdateAsync(Combination combination, CancellationToken cancellationToken = default);

    Task RemoveAsync(CombinationId id, CancellationToken cancellationToken = default);
}
