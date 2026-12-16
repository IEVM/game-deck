using GameDeck.Core.Updates;

namespace GameDeck.Simulation.Updates;

/// <summary>Releases in memory. Without a release, it fails as if GitHub could not be reached.</summary>
public sealed class SimulatedReleaseFeed : IReleaseFeed
{
    private volatile Release? _latest;

    /// <summary>The release it gives as the newest; null to fail.</summary>
    public Release? Latest
    {
        get => _latest;
        set => _latest = value;
    }

    public Task<Release> GetLatestAsync(CancellationToken cancellationToken = default) =>
        _latest is { } latest
            ? Task.FromResult(latest)
            : Task.FromException<Release>(new HttpRequestException("The simulated release feed has no release."));
}
