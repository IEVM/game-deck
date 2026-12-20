using GameDeck.Core.Updates;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Catalog;

/// <summary>
/// Fetches the newest catalog version when it is newer than the one in use and the one
/// waiting, checks it, and keeps it as the one waiting for the owner. A version is taken
/// whole or not at all: if its archive is not the one published, or the panel cannot read
/// one of its manifests, it is refused, and the versions kept stay as they are. It puts the
/// version that waits in use only when the owner says so, through <see cref="CatalogVersions"/>.
/// </summary>
public sealed partial class CatalogDownloads(ICatalogFeed feed, ICatalogStore store, TimeProvider time, ILogger<CatalogDownloads> logger) : IDisposable
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private volatile CatalogRefusal? _refused;
    private volatile CatalogRelease? _waiting;
    private volatile bool _waitingKnown;

    /// <summary>Raised when a version starts or stops waiting, or another one is refused; on the thread that changed it.</summary>
    public event EventHandler? Changed;

    /// <summary>The newest version it refused, and why, until it takes a version or finds nothing newer.</summary>
    public CatalogRefusal? Refused => _refused;

    /// <summary>The version that waits for the owner; null if none does.</summary>
    public async Task<CatalogRelease?> FindWaitingAsync(CancellationToken cancellationToken = default)
    {
        if (_waitingKnown)
        {
            return _waiting;
        }

        await _one.WaitAsync(cancellationToken);
        try
        {
            if (!_waitingKnown)
            {
                _waiting = (await store.FindAsync(CatalogVersionState.Waiting, cancellationToken))?.Release;
                _waitingKnown = true;
            }

            return _waiting;
        }
        finally
        {
            _one.Release();
        }
    }

    /// <summary>Asks for the newest version and keeps it waiting if it is newer and can be used. One at a time.</summary>
    public async Task<Result> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _one.WaitAsync(cancellationToken);
        var (waiting, refused) = (_waiting, _refused);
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
            _waiting = latest;
            _refused = null;
            LogWaiting(logger, latest.Version);
            return Result.Success();
        }
        finally
        {
            _one.Release();
            if (_waiting != waiting || _refused != refused)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Puts the version that waits, if it is that one, in use, in place of the one in use;
    /// false if no version or another one waits. Only for the owner's say, which
    /// <see cref="CatalogVersions"/> checks.
    /// </summary>
    internal async Task<bool> UseWaitingAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken);
        try
        {
            if (!await store.UseWaitingAsync(version, cancellationToken))
            {
                return false;
            }

            _waiting = null;
            _waitingKnown = true;
        }
        finally
        {
            _one.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Dispose() => _one.Dispose();

    // Whether the version is the one in use or waiting, or older than either. Notes the one
    // waiting on the way.
    private async Task<bool> IsKeptAsync(ReleaseVersion version, CancellationToken cancellationToken)
    {
        var inUse = await store.FindAsync(CatalogVersionState.InUse, cancellationToken);
        var waiting = await store.FindAsync(CatalogVersionState.Waiting, cancellationToken);
        _waiting = waiting?.Release;
        _waitingKnown = true;
        return new[] { inUse, waiting }.Any(kept => kept is not null && version <= kept.Release.Version);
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
