using GameDeck.Core.Updates;

namespace GameDeck.Simulation.Updates;

/// <summary>Releases in memory. Without a release, it fails as if GitHub could not be reached.</summary>
public sealed class SimulatedReleaseFeed : IReleaseFeed
{
    private volatile Release? _latest;
    private int _asked;

    /// <summary>The release it gives as the newest; null to fail.</summary>
    public Release? Latest
    {
        get => _latest;
        set => _latest = value;
    }

    /// <summary>How often it was asked for the newest release.</summary>
    public int Asked => Volatile.Read(ref _asked);

    public Task<Release> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _asked);
        return _latest is { } latest
            ? Task.FromResult(latest)
            : Task.FromException<Release>(new HttpRequestException("The simulated release feed has no release."));
    }
}
