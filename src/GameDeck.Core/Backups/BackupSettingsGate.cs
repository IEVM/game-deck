namespace GameDeck.Core.Backups;

/// <summary>
/// Lets one change of the backup settings through at a time, so two first destinations
/// added at once cannot both bring a backup password.
/// </summary>
public sealed class BackupSettingsGate : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Waits for the changes before to finish; disposing the result lets the next through.</summary>
    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        return new Passage(_gate);
    }

    public void Dispose() => _gate.Dispose();

    private sealed class Passage(SemaphoreSlim gate) : IDisposable
    {
        private int _left;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _left, 1) == 0)
            {
                gate.Release();
            }
        }
    }
}
