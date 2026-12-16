using GameDeck.Core.Updates;

namespace GameDeck.Simulation.Updates;

/// <summary>
/// An updater in memory. It keeps what it is asked for and reports whatever status it is
/// given; it installs nothing.
/// </summary>
public sealed class SimulatedUpdater : IUpdater
{
    private readonly Lock _lock = new();
    private readonly List<ReleaseVersion> _requests = [];
    private UpdaterStatus? _status;
    private DateTimeOffset? _recorded;

    /// <summary>Raised after each request, for whatever plays the updater, such as the playground.</summary>
    public event EventHandler<ReleaseVersion>? Requested;

    public bool IsAvailable { get; set; } = true;

    /// <summary>What the updater reports, as the real one writes it.</summary>
    public UpdaterStatus? Status
    {
        get { lock (_lock) { return _status; } }
        set { lock (_lock) { _status = value; } }
    }

    /// <summary>Every release asked for, oldest first.</summary>
    public IReadOnlyList<ReleaseVersion> Requests
    {
        get { lock (_lock) { return [.. _requests]; } }
    }

    /// <summary>When the newest outcome the panel recorded was reported; null before the first.</summary>
    public DateTimeOffset? Recorded
    {
        get { lock (_lock) { return _recorded; } }
    }

    public Task RequestAsync(ReleaseVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        lock (_lock)
        {
            _requests.Add(version);
        }

        Requested?.Invoke(this, version);
        return Task.CompletedTask;
    }

    public Task<UpdaterStatus?> ReadStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(Status);

    public Task<DateTimeOffset?> ReadRecordedAsync(CancellationToken cancellationToken = default) => Task.FromResult(Recorded);

    public Task SetRecordedAsync(DateTimeOffset reportedAt, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            _recorded = reportedAt;
        }

        return Task.CompletedTask;
    }
}
