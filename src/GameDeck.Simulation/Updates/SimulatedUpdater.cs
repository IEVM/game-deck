using GameDeck.Core;
using GameDeck.Core.Updates;

namespace GameDeck.Simulation.Updates;

/// <summary>
/// An updater in memory. It keeps what it is asked for and reports whatever status it is
/// given; it installs nothing. As the real one, it takes a request over by reporting a
/// status.
/// </summary>
public sealed class SimulatedUpdater : IUpdater
{
    private readonly Lock _lock = new();
    private readonly List<ReleaseVersion> _requests = [];
    private UpdaterStatus? _status;
    private bool _hasRequest;
    private DateTimeOffset? _recorded;

    /// <summary>Raised after each request, for whatever plays the updater, such as the playground.</summary>
    public event EventHandler<ReleaseVersion>? Requested;

    public bool IsAvailable { get; set; } = true;

    /// <summary>What the updater reports, as the real one writes it.</summary>
    public UpdaterStatus? Status
    {
        get { lock (_lock) { return _status; } }
        set
        {
            lock (_lock)
            {
                _status = value;
                _hasRequest = false;
            }
        }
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

    /// <summary>Why requests cannot reach it, as when the panel may not write in its folder; null while they can.</summary>
    public Error? Refusal { get; set; }

    public Task<Result> RequestAsync(ReleaseVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (Refusal is { } refusal)
        {
            return Task.FromResult<Result>(refusal);
        }

        lock (_lock)
        {
            _requests.Add(version);
            _hasRequest = true;
        }

        Requested?.Invoke(this, version);
        return Task.FromResult(Result.Success());
    }

    public Task<bool> HasRequestAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(_hasRequest);
        }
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
