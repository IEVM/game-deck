namespace GameDeck.Core.Updates;

/// <summary>Where GameDeck's releases are published.</summary>
public interface IReleaseFeed
{
    /// <summary>The newest release. Throws when the feed cannot be reached or gives no release.</summary>
    Task<Release> GetLatestAsync(CancellationToken cancellationToken = default);
}
