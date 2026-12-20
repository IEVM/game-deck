using GameDeck.Core.Updates;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Catalog;

/// <summary>
/// Fetches the newest catalog version when it is newer than the one in use and the one
/// waiting, checks it, and keeps it as the one waiting for the owner. A version is taken
/// whole or not at all: if its archive is not the one published, or the panel cannot read
/// one of its manifests, it is refused, and the versions kept stay as they are. It never
/// puts a version in use; only the owner does.
/// </summary>
public sealed partial class CatalogDownloads(ICatalogFeed feed, ICatalogStore store, TimeProvider time, ILogger<CatalogDownloads> logger) : IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private volatile CatalogRefusal? _refused;

    /// <summary>The newest version it refused, and why, until it takes a version or finds nothing newer.</summary>
    public CatalogRefusal? Refused => _refused;

    /// <summary>Asks for the newest version and keeps it waiting if it is newer and can be used. One at a time.</summary>
    public async Task<Result> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken);
        try
        {
            CatalogRelease latest;
            try
            {
                latest = await feed.GetLatestAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                LogFeedUnreachable(logger, exception);
                return CatalogErrors.FeedUnreachable;
            }

            if (await IsKeptAsync(latest.Version, cancellationToken))
            {
                _refused = null;
                return Result.Success();
            }

            var files = await DownloadAsync(latest.Version, cancellationToken);
            if (files.Error is { } error)
            {
                if (_refused != new CatalogRefusal(latest.Version, error))
                {
                    LogRefused(logger, latest.Version, error.Message);
                }

                _refused = new CatalogRefusal(latest.Version, error);
                return error;
            }

            await store.KeepWaitingAsync(new CatalogVersion(latest, time.GetUtcNow(), files.Value), cancellationToken);
            _refused = null;
            LogWaiting(logger, latest.Version);
            return Result.Success();
        }
        finally
        {
            _one.Release();
        }
    }

    public void Dispose() => _one.Dispose();

    // Whether the version is the one in use or waiting, or older than either.
    private async Task<bool> IsKeptAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        foreach (var state in Enum.GetValues<CatalogVersionState>())
        {
            if (await store.FindAsync(state, cancellationToken) is { } kept && version <= kept.Release.Version)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<Result<IReadOnlyList<CatalogFile>>> DownloadAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        CatalogDownload download;
        try
        {
            download = await feed.DownloadAsync(version, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogFeedUnreachable(logger, exception);
            return CatalogErrors.FeedUnreachable;
        }

        var files = CatalogArchive.Open(download);
        if (files.Error is { } error)
        {
            return error;
        }

        // Each manifest is one the panel reads whole, for the game its file is named for.
        foreach (var file in files.Value)
        {
            var manifest = GameManifestReader.Read(file.Text);
            if (manifest.Error is { } unreadable)
            {
                return CatalogErrors.Unreadable(file.Name, unreadable);
            }

            if (file.Name != $"{manifest.Value.Id}.yaml")
            {
                return CatalogErrors.Misnamed(file.Name, manifest.Value.Id);
            }
        }

        return files;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "GitHub could not be asked for the newest catalog")]
    private static partial void LogFeedUnreachable(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Catalog version {Version} is not offered: {Reason}")]
    private static partial void LogRefused(ILogger logger, ReleaseVersion version, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Catalog version {Version} waits for the owner to use it")]
    private static partial void LogWaiting(ILogger logger, ReleaseVersion version);
}

/// <summary>A catalog version that was not offered, and why.</summary>
public sealed record CatalogRefusal(ReleaseVersion Version, Error Error);
