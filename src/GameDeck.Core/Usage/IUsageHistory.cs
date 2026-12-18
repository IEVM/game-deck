using GameDeck.Core.Servers;

namespace GameDeck.Core.Usage;

/// <summary>Where the minutes of usage are kept. A server's minutes go when it is removed.</summary>
public interface IUsageHistory
{
    /// <summary>Adds minutes; those of a server that has been removed meanwhile are left out.</summary>
    Task AddAsync(IReadOnlyCollection<UsageMinute> minutes, CancellationToken cancellationToken = default);

    /// <summary>The minutes from <paramref name="from"/> on, oldest first.</summary>
    Task<IReadOnlyList<UsageMinute>> ListAsync(DateTimeOffset from, CancellationToken cancellationToken = default);

    /// <summary>The whole host's minutes from <paramref name="from"/> on, oldest first.</summary>
    Task<IReadOnlyList<UsageMinute>> ListHostAsync(DateTimeOffset from, CancellationToken cancellationToken = default);

    /// <summary>
    /// The highest RAM reading of each server in the minutes from <paramref name="from"/>
    /// on, in bytes; servers without such minutes are left out.
    /// </summary>
    Task<IReadOnlyDictionary<ServerId, double>> ListPeaksAsync(DateTimeOffset from, CancellationToken cancellationToken = default);

    /// <summary>Deletes the minutes that began before <paramref name="before"/>.</summary>
    Task DeleteBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken = default);
}
