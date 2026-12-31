using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Enumeration;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Servers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Backups;

/// <summary>
/// Checks backup destinations, one check of each at a time: restic's check of the
/// repository's structure and of one 52nd of its data, this week's, so a year reads it all;
/// then the newest backup of each server is read whole, as restoring it would, and must hold
/// its game's marker file. Each check is kept as the destination's last, and goes in the
/// activity log. A check the owner asks for runs after the request, until the panel stops.
/// </summary>
public sealed partial class BackupCheckRun(
    IBackupStore backups,
    IBackupCheckStore checks,
    IServerStore servers,
    GameCatalog catalog,
    IActivityLog activity,
    TimeProvider time,
    ILogger<BackupCheckRun> logger) : IAsyncDisposable
{
    /// <summary>How many parts the data is read in, one a week.</summary>
    public const int Parts = 52;

    private readonly ConcurrentDictionary<BackupDestinationId, Task> _running = new();
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>Raised when a check begins and when it ends.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether the destination is being checked.</summary>
    public bool IsChecking(BackupDestinationId destination) => _running.ContainsKey(destination);

    /// <summary>Whether some destination's last check found a problem, for a menu only the owner sees.</summary>
    public async Task<bool> AnyFailedAsync(CancellationToken cancellationToken = default) =>
        (await checks.ListAsync(cancellationToken)).Any(check => !check.Passed);

    /// <summary>The part of the data to read on that day: its week of the year, the 53rd as the first.</summary>
    public static int PartOn(DateOnly day) => ((ISOWeek.GetWeekOfYear(day.ToDateTime(TimeOnly.MinValue)) - 1) % Parts) + 1;

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        await Task.WhenAll(_running.Values);
        _stopping.Dispose();
    }

    /// <summary>Begins checking the destination and returns; false if it is being checked already.</summary>
    /// <param name="target">The destination.</param>
    /// <param name="by">Who asked, as the activity log names them.</param>
    internal bool TryBegin(BackupTarget target, CheckedBy by)
    {
        ArgumentNullException.ThrowIfNull(target);
        return TryRun(target, by, _stopping.Token, out _);
    }

    /// <summary>Checks the destination; nothing if it is being checked already.</summary>
    internal Task RunAsync(BackupTarget target, CheckedBy by, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        return TryRun(target, by, cancellationToken, out var running) ? running : Task.CompletedTask;
    }

    private bool TryRun(BackupTarget target, CheckedBy by, CancellationToken cancellationToken, out Task running)
    {
        var began = new TaskCompletionSource();
        if (!_running.TryAdd(target.Id, began.Task))
        {
            running = Task.CompletedTask;
            return false;
        }

        running = Task.Run(
            async () =>
            {
                try
                {
                    Changed?.Invoke(this, EventArgs.Empty);
                    await CheckAndKeepAsync(target, by, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Cut off as the panel stops: nothing is kept, and the next check is next week's.
                }
                finally
                {
                    _running.TryRemove(target.Id, out _);
                    began.SetResult();
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            },
            CancellationToken.None);
        return true;
    }

    private async Task CheckAndKeepAsync(BackupTarget target, CheckedBy by, CancellationToken cancellationToken)
    {
        string? problem;
        string? passed = null;
        try
        {
            (problem, passed) = await CheckAsync(target, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogCheckFailed(logger, exception, target.Repository);
            problem = "Something went wrong that the panel's log has the details of.";
        }

        var at = time.GetUtcNow();
        await checks.SetAsync(new BackupCheck(target.Id, at, problem), CancellationToken.None);
        var (action, details) = problem is null ? (ActivityAction.BackupChecked, passed) : (ActivityAction.BackupCheckFailed, problem);
        await activity.RecordAsync(new ActivityEntry(at, action, by.UserId, by.Name, target.Name, details), CancellationToken.None);
    }

    /// <summary>What is wrong, or what was checked: one of them is null.</summary>
    private async Task<(string? Problem, string? Passed)> CheckAsync(BackupTarget target, CancellationToken cancellationToken)
    {
        var part = PartOn(DateOnly.FromDateTime(time.GetLocalNow().DateTime));
        var checkedRepository = await backups.CheckAsync(target.Repository, part, Parts, cancellationToken);
        if (!checkedRepository.Succeeded)
        {
            return (checkedRepository.Error.Message, null);
        }

        var listed = await backups.ListAsync(target.Repository, server: null, cancellationToken);
        if (!listed.Succeeded)
        {
            return (listed.Error.Message, null);
        }

        // Newest first, so the first of each server is its newest.
        List<string> problems = [];
        List<string> read = [];
        foreach (var newest in listed.Value.DistinctBy(backup => backup.Server))
        {
            var (name, marker) = await DescribeAsync(newest.Server, cancellationToken);
            var whole = await backups.ReadAsync(target.Repository, newest, cancellationToken);
            var when = newest.At.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
            if (!whole.Succeeded)
            {
                problems.Add($"The newest backup of {name}, of {when}, could not be read whole: {whole.Error.Message}");
            }
            else if (marker is not null && !whole.Value.Any(file => !file.Contains('/', StringComparison.Ordinal) && FileSystemName.MatchesSimpleExpression(marker, file, ignoreCase: false)))
            {
                problems.Add($"The newest backup of {name}, of {when}, holds no {marker}, so it is no world of its game.");
            }
            else
            {
                read.Add(name);
            }
        }

        if (problems.Count > 0)
        {
            return (string.Join(" ", problems), null);
        }

        var backupsRead = read.Count switch
        {
            0 => "no backups to read",
            1 => $"the newest backup of {read[0]}",
            _ => $"the newest backups of {ServerBackupErrors.List(read)}",
        };
        return (null, $"its structure, part {part} of {Parts} of its data, and {backupsRead}");
    }

    /// <summary>The server's name and its game's marker file, as far as the panel still knows them.</summary>
    private async Task<(string Name, string? Marker)> DescribeAsync(ServerId id, CancellationToken cancellationToken)
    {
        if (await servers.FindAsync(id, cancellationToken) is not { } server)
        {
            return ($"a server no longer in the panel ({id.Value:D})", null);
        }

        var game = server.Game is { } gameId ? await catalog.FindAsync(gameId, cancellationToken) : null;
        return (server.Name, game?.World.Marker);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not check {Repository}")]
    private static partial void LogCheckFailed(ILogger logger, Exception exception, BackupRepository repository);
}

/// <summary>Who has a destination checked, as the activity log names them.</summary>
/// <param name="UserId">The user, or null for the panel's schedule.</param>
/// <param name="Name">The user's name, or the schedule's.</param>
internal readonly record struct CheckedBy(UserId? UserId, string Name);
