using GameDeck.Core.Servers;

namespace GameDeck.Core.Updates;

/// <summary>
/// Lets one update request through at a time, whether the owner or the schedule asks, and
/// only while no update is asked for or under way. It waits for running server operations
/// first, as an update stops the panel.
/// </summary>
public sealed class UpdateAdmission(IUpdater updater, ServerOperations operations) : IDisposable
{
    private readonly SemaphoreSlim _admitting = new(1, 1);

    /// <summary>How long a request waits for running server operations to finish.</summary>
    public static TimeSpan ServerWait { get; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Runs <paramref name="request"/>, which asks the updater for a release, once nothing
    /// stands in its way, and answers how that went; otherwise refuses with why.
    /// </summary>
    internal async Task<Result> AdmitAsync(Func<CancellationToken, Task<Result>> request, CancellationToken cancellationToken)
    {
        // Another request being admitted is busy too, rather than next in line.
        if (!await _admitting.WaitAsync(TimeSpan.Zero, cancellationToken))
        {
            return UpdateErrors.Busy;
        }

        try
        {
            if (await updater.HasRequestAsync(cancellationToken)
                || await updater.ReadStatusAsync(cancellationToken) is { IsFinished: false })
            {
                return UpdateErrors.Busy;
            }

            if (!await operations.WaitUntilIdleAsync(ServerWait, cancellationToken))
            {
                return UpdateErrors.ServersBusy;
            }

            return await request(cancellationToken);
        }
        finally
        {
            _admitting.Release();
        }
    }

    public void Dispose() => _admitting.Dispose();
}
