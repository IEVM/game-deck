using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Usage;

/// <summary>
/// Keeps the history of usage: sums the sampler's samples up into minutes, writes each
/// minute once it has ended, and deletes those older than <see cref="Kept"/>, about once
/// an hour. The minute under way when the panel stops is lost.
/// </summary>
public sealed partial class UsageRecorder(
    UsageSampler sampler,
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<UsageRecorder> logger)
{
    /// <summary>How long minutes are kept.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    /// <summary>How often the oldest minutes are deleted.</summary>
    public static readonly TimeSpan PruneInterval = TimeSpan.FromHours(1);

    private readonly UsageMinutes _minutes = new();
    private DateTimeOffset? _prunedAt;
    private bool _failing;

    /// <summary>Records until cancelled.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // Handed over, so writing to the database never holds up the sampler.
        var samples = Channel.CreateUnbounded<UsageSample>(new UnboundedChannelOptions { SingleReader = true });
        void OnSampled(object? sender, EventArgs e) => samples.Writer.TryWrite(sampler.Recent[^1]);

        sampler.Sampled += OnSampled;
        try
        {
            await foreach (var sample in samples.Reader.ReadAllAsync(cancellationToken))
            {
                var ended = _minutes.Add(sample);
                if (ended.Count > 0)
                {
                    await SaveAsync(ended, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            sampler.Sampled -= OnSampled;
        }
    }

    private async Task SaveAsync(IReadOnlyCollection<UsageMinute> minutes, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var history = scope.ServiceProvider.GetRequiredService<IUsageHistory>();
            var now = time.GetUtcNow();
            if (_prunedAt is not { } pruned || now - pruned >= PruneInterval)
            {
                await history.DeleteBeforeAsync(now - Kept, cancellationToken);
                _prunedAt = now;
            }

            await history.AddAsync(minutes, cancellationToken);

            _failing = false;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The minute is lost; logged once until writing works again.
            if (!_failing)
            {
                LogSaveFailed(logger, exception);
                _failing = true;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not keep the last minute of usage")]
    private static partial void LogSaveFailed(ILogger logger, Exception exception);
}
