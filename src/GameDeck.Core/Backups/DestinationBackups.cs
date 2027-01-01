using GameDeck.Core.Servers;
using Microsoft.Extensions.Logging;

namespace GameDeck.Core.Backups;

/// <summary>
/// Backs a world up to each destination in turn, and has each that got it forget the
/// server's backups the retention policy does not keep, for the operations that back up a
/// world they hold still: a backup, and a game update. A destination that fails does not
/// keep the others from their backup. A backup one of them got is noted as the server's
/// newest, for <see cref="OldBackups"/>.
/// </summary>
public sealed partial class DestinationBackups(IBackupStore backups, INewestBackupStore newest, ILogger<DestinationBackups> logger)
{
    /// <summary>Backs the world up to each destination in turn, and says how that went.</summary>
    internal async Task<BackupsMade> BackUpAsync(BackupRequest request, IReadOnlyList<BackupTarget> destinations)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(destinations);

        List<BackupTarget> madeTo = [];
        List<(string, Error)> failures = [];
        long? size = null;
        foreach (var target in destinations)
        {
            var made = await BackUpAsync(target, request);
            if (made.Succeeded)
            {
                madeTo.Add(target);
                size ??= made.Value.Size;
            }
            else
            {
                failures.Add((target.Name, made.Error));
            }
        }

        if (madeTo.Count > 0)
        {
            await newest.RecordAsync(request.Server, request.At, CancellationToken.None);
        }

        return new BackupsMade(madeTo, failures, size ?? 0);
    }

    /// <summary>
    /// Has each destination that got the backup forget the server's backups the policy does
    /// not keep; how many each forgot, as "forgot 2 old backups in A, 1 in B", and why some
    /// could not, as sentences. Either is empty if there is nothing to say.
    /// </summary>
    internal async Task<Forgetting> ForgetAsync(ServerId server, BackupsMade made, BackupRetention keep)
    {
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(keep);

        List<string> counts = [];
        List<string> failures = [];
        foreach (var target in made.MadeTo)
        {
            var forgotten = await ForgetAsync(target, server, keep);
            if (!forgotten.Succeeded)
            {
                failures.Add(forgotten.Error.Message);
            }
            else if (forgotten.Value > 0)
            {
                var what = counts.Count > 0 ? "" : forgotten.Value == 1 ? " old backup" : " old backups";
                counts.Add($"{forgotten.Value}{what} in {target.Name}");
            }
        }

        return new Forgetting(counts.Count == 0 ? "" : $"forgot {string.Join(", ", counts)}", string.Join(" ", failures));
    }

    private async Task<Result<int>> ForgetAsync(BackupTarget target, ServerId server, BackupRetention keep)
    {
        try
        {
            return await backups.ForgetAsync(target.Repository, server, keep, CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogForgetFailed(logger, exception, target.Repository);
            return BackupErrors.NotForgotten(target.Repository.Location, "something went wrong that the panel's log has the details of.");
        }
    }

    private async Task<Result<BackupSnapshot>> BackUpAsync(BackupTarget target, BackupRequest request)
    {
        try
        {
            return await backups.BackUpAsync(target.Repository, request, CancellationToken.None);
        }
        catch (Exception exception)
        {
            LogBackupFailed(logger, exception, request.Folder, target.Repository);
            return new Error("server-backups.broke", "something went wrong that the panel's log has the details of.");
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not back up {Folder} to {Repository}")]
    private static partial void LogBackupFailed(ILogger logger, Exception exception, string folder, BackupRepository repository);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not forget old backups in {Repository}")]
    private static partial void LogForgetFailed(ILogger logger, Exception exception, BackupRepository repository);
}

/// <summary>How backing a world up to the destinations went.</summary>
/// <param name="MadeTo">The destinations that have the backup, in turn.</param>
/// <param name="Failures">Each that failed, by name, with why.</param>
/// <param name="Size">The world's size, as the first destination that has it measured it; 0 if none has.</param>
internal sealed record BackupsMade(IReadOnlyList<BackupTarget> MadeTo, IReadOnlyList<(string Destination, Error Reason)> Failures, long Size)
{
    public IReadOnlyList<string> Names => [.. MadeTo.Select(target => target.Name)];

    /// <summary>"3 MiB to A and B", for the activity log.</summary>
    public string Note => $"{new MemorySize(Size)} to {ServerBackupErrors.List(Names)}";
}

/// <summary>What forgetting old backups said, for the activity log.</summary>
/// <param name="Forgot">How many each destination forgot, as "forgot 2 old backups in A"; empty if none.</param>
/// <param name="NotForgotten">Why some could not, as sentences; empty if all could.</param>
internal sealed record Forgetting(string Forgot, string NotForgotten)
{
    /// <summary>Adds it to a note that ends without a full stop.</summary>
    public string AddTo(string note)
    {
        note = Forgot.Length == 0 ? note : $"{note}; {Forgot}";
        return NotForgotten.Length == 0 ? note : $"{note}. {NotForgotten}";
    }

    /// <summary>Adds it to the details of an error, which only the owner sees.</summary>
    public Error AddTo(Error failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        var said = string.Join(" ", new[] { Forgot.Length == 0 ? "" : $"F{Forgot[1..]}.", NotForgotten }.Where(part => part.Length > 0));
        return said.Length == 0 ? failed : failed with { Details = $"{failed.Details ?? failed.Message} {said}" };
    }
}
