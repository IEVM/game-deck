using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameDeck.Core;
using GameDeck.Core.Backups;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Infrastructure.GameData;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.Backups;

/// <summary>
/// Backups with restic, run as a program of its own for each request. It gets an environment
/// of its own too, with nothing of the panel's: the repository, its password and the key
/// that reaches it go in as the variables restic reads, never as arguments, which other
/// users of the host could see. Every backup says which server it is of and why it was
/// made in its tags, and is made as host <see cref="Host"/>, so each backup of a folder
/// builds on the last whatever the panel's container is called.
/// </summary>
public sealed class ResticBackupStore(IOptions<BackupOptions> options, IOptions<GameDataOptions> gameData, IGameFiles files) : IBackupStore
{
    public bool HasBackupsFolder => options.Value.Directory is not null;

    /// <summary>The host every backup is made as.</summary>
    public const string Host = "gamedeck";

    private const string ServerTag = "gamedeck-server=";
    private const string ReasonTag = "gamedeck-reason=";

    // restic's exit codes, since 0.17.
    private const int MissingRepository = 10;
    private const int Locked = 11;
    private const int WrongPassword = 12;
    private const int SomeFilesUnread = 3;

    // Forgetting and pruning lock the repository for themselves, and backups wait for that
    // rather than fail; so do they for the backups of other servers.
    private const string LockWait = "10m";

    // How long restic may take to end once interrupted, which on B2 takes a request.
    private static readonly TimeSpan _stopWait = TimeSpan.FromSeconds(10);

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public async Task<Result> OpenAsync(BackupRepository repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);

        var ran = await RunAsync(repository, ["cat", "config"], cancellationToken);
        return ran.Succeeded ? Result.Success() : ran.Error;
    }

    public async Task<Result> CreateAsync(BackupRepository repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);

        // init on a repository that is there fails too, but says so only in words.
        var there = await RunAsync(repository, ["cat", "config"], cancellationToken);
        if (there.Succeeded || there.Error.Code == BackupErrors.WrongPasswordCode)
        {
            return BackupErrors.AlreadyThere(repository.Location);
        }

        if (there.Error.Code != BackupErrors.MissingCode)
        {
            return there.Error;
        }

        var made = await RunAsync(repository, ["init"], cancellationToken);
        return made.Succeeded ? Result.Success() : made.Error;
    }

    public async Task<Result<BackupSnapshot>> BackUpAsync(BackupRepository repository, BackupRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(request);

        var opened = await OpenAsync(repository, cancellationToken);
        if (!opened.Succeeded)
        {
            return opened.Error;
        }

        if (gameData.Value.Directory is not { } root || !GameFolder.IsInside(request.Folder) || !await files.FolderExistsAsync(request.Folder, cancellationToken))
        {
            return BackupErrors.NoFolder(request.Folder);
        }

        var at = request.At.ToUniversalTime();
        var ran = await RunAsync(
            repository,
            [
                "backup", "--json", "--retry-lock", LockWait, "--host", Host,
                "--time", at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                "--tag", ServerTag + request.Server.Value.ToString("D"),
                "--tag", ReasonTag + request.Reason,
                "--", Path.Combine(root, request.Folder),
            ],
            cancellationToken);
        if (!ran.Succeeded)
        {
            return ran.Error;
        }

        var summary = ran.Value.Split('\n')
            .Where(line => line.StartsWith('{'))
            .Select(line => JsonSerializer.Deserialize<BackupMessage>(line, _json))
            .LastOrDefault(message => message?.MessageType == "summary");
        if (summary?.SnapshotId is not { } id)
        {
            return BackupErrors.Failed(repository.Location, "restic said nothing of the backup it made.");
        }

        return new BackupSnapshot(id, request.Server, request.Folder, request.Reason, at.AddTicks(-(at.Ticks % TimeSpan.TicksPerSecond)), summary.TotalBytesProcessed);
    }

    public async Task<Result> RestoreAsync(BackupRepository repository, BackupSnapshot backup, string folder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(backup);
        if (!GameFolder.IsInside(folder))
        {
            throw new ArgumentException("Not a folder inside the game data folder.", nameof(folder));
        }

        if (gameData.Value.Directory is not { } root)
        {
            return GameDataErrors.NoGameData;
        }

        if (await files.FolderExistsAsync(folder, cancellationToken))
        {
            return BackupErrors.FolderThere(folder);
        }

        // The backup holds the folder by the path it had then, from which restic restores
        // what is inside, into the new folder.
        var restored = false;
        try
        {
            var ran = await RunAsync(
                repository,
                ["restore", "--target", Path.Combine(root, folder), "--", $"{backup.Id}:{Path.Combine(root, backup.Folder)}"],
                cancellationToken);
            restored = ran.Succeeded;
            return ran.Succeeded ? Result.Success() : Unless(ran.Error, repository, backup);
        }
        finally
        {
            if (!restored)
            {
                await files.DeleteFolderAsync(folder, CancellationToken.None);
            }
        }
    }

    public async Task<Result> WriteZipAsync(BackupRepository repository, BackupSnapshot backup, Stream output, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(backup);
        ArgumentNullException.ThrowIfNull(output);

        if (gameData.Value.Directory is not { } root)
        {
            return GameDataErrors.NoGameData;
        }

        // The backup's folder, by the path it had, as the zip's top.
        var ran = await RunAsync(
            repository,
            ["dump", "--archive", "zip", "--", $"{backup.Id}:{Path.Combine(root, backup.Folder)}", "/"],
            cancellationToken,
            (said, cancelled) => said.CopyToAsync(output, cancelled));
        return ran.Succeeded ? Result.Success() : Unless(ran.Error, repository, backup);
    }

    public async Task<Result<IReadOnlyList<BackupSnapshot>>> ListAsync(BackupRepository repository, ServerId? server, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);

        List<string> arguments = ["snapshots", "--json", "--host", Host];
        if (server is { } only)
        {
            arguments.AddRange(["--tag", ServerTag + only.Value.ToString("D")]);
        }

        var ran = await RunAsync(repository, arguments, cancellationToken);
        if (!ran.Succeeded)
        {
            return ran.Error;
        }

        var root = gameData.Value.Directory;
        IReadOnlyList<BackupSnapshot> snapshots = [.. (JsonSerializer.Deserialize<List<Snapshot>>(ran.Value, _json) ?? [])
            .Select(snapshot => ToBackup(snapshot, root))
            .OfType<BackupSnapshot>()
            .OrderByDescending(snapshot => snapshot.At)];
        return Result.Success(snapshots);
    }

    public async Task<Result<int>> ForgetAsync(BackupRepository repository, ServerId server, BackupRetention keep, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(keep);
        if (!keep.IsValid)
        {
            throw new ArgumentException("Not a policy that keeps some backup.", nameof(keep));
        }

        // All of the server's backups as one group, whatever their reasons and paths.
        List<string> arguments =
        [
            "forget", "--json", "--retry-lock", LockWait,
            "--host", Host, "--tag", ServerTag + server.Value.ToString("D"), "--group-by", "host",
        ];
        foreach (var (option, count) in new[] { ("--keep-last", keep.Last), ("--keep-daily", keep.Daily), ("--keep-weekly", keep.Weekly), ("--keep-monthly", keep.Monthly) })
        {
            if (count > 0)
            {
                arguments.AddRange([option, count.ToString(CultureInfo.InvariantCulture)]);
            }
        }

        var ran = await RunAsync(repository, arguments, cancellationToken);
        if (!ran.Succeeded)
        {
            return ran.Error;
        }

        // With no backups to look at, it says nothing at all.
        var groups = string.IsNullOrWhiteSpace(ran.Value) ? [] : JsonSerializer.Deserialize<List<ForgetGroup>>(ran.Value, _json) ?? [];
        return groups.Sum(group => group.Remove?.Count ?? 0);
    }

    public async Task<Result> PruneAsync(BackupRepository repository, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);

        // Only packs no backup uses at all: repacking those used in part would download them,
        // which costs on B2. On a key that may not delete, B2 hides them instead.
        var ran = await RunAsync(repository, ["prune", "--retry-lock", LockWait, "--max-unused", "unlimited"], cancellationToken);
        return ran.Succeeded ? Result.Success() : ran.Error;
    }

    public async Task<Result> CheckAsync(BackupRepository repository, int part, int parts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentOutOfRangeException.ThrowIfLessThan(parts, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(part, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(part, parts);

        var ran = await RunAsync(
            repository,
            ["check", "--retry-lock", LockWait, "--read-data-subset", string.Create(CultureInfo.InvariantCulture, $"{part}/{parts}")],
            cancellationToken);
        return ran.Succeeded ? Result.Success() : ran.Error;
    }

    public async Task<Result<IReadOnlyList<string>>> ReadAsync(BackupRepository repository, BackupSnapshot backup, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(backup);

        if (gameData.Value.Directory is not { } root)
        {
            return GameDataErrors.NoGameData;
        }

        // A tar is read as it comes, and restic checks each piece of each file as it reads it.
        List<string> files = [];
        var whole = true;
        var ran = await RunAsync(
            repository,
            ["dump", "--archive", "tar", "--", $"{backup.Id}:{Path.Combine(root, backup.Folder)}", "/"],
            cancellationToken,
            async (tar, cancelled) => whole = await ReadTarAsync(tar, files, cancelled));
        if (!ran.Succeeded)
        {
            return Unless(ran.Error, repository, backup);
        }

        return whole ? files : BackupErrors.NotRestored(repository.Location, "what restic gave was not a whole tar.");
    }

    /// <summary>Reads a tar to its end, with every file's data; whether it was one.</summary>
    private static async Task<bool> ReadTarAsync(Stream tar, List<string> files, CancellationToken cancellationToken)
    {
        try
        {
            var reader = new TarReader(tar, leaveOpen: true);
            await using (reader)
            {
                while (await reader.GetNextEntryAsync(copyData: false, cancellationToken) is { } entry)
                {
                    if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                    {
                        files.Add(entry.Name);
                        if (entry.DataStream is { } data)
                        {
                            await data.CopyToAsync(Stream.Null, cancellationToken);
                        }
                    }
                }
            }

            return true;
        }
        catch (Exception exception) when (exception is InvalidDataException or EndOfStreamException)
        {
            // Such as nothing at all, from a restic that could not begin.
            return false;
        }
        finally
        {
            // What follows the tar's end, so restic is never left waiting to write it.
            await tar.CopyToAsync(Stream.Null, cancellationToken);
        }
    }

    // A snapshot the panel made, or nothing for one someone else put in the repository.
    private static BackupSnapshot? ToBackup(Snapshot snapshot, string? root)
    {
        var tags = snapshot.Tags ?? [];
        var server = tags.Where(tag => tag.StartsWith(ServerTag, StringComparison.Ordinal)).Select(tag => Guid.TryParse(tag.AsSpan(ServerTag.Length), out var id) ? id : (Guid?)null).FirstOrDefault();
        var reason = tags.Where(tag => tag.StartsWith(ReasonTag, StringComparison.Ordinal)).Select(tag => Enum.TryParse<BackupReason>(tag.AsSpan(ReasonTag.Length), out var why) ? why : (BackupReason?)null).FirstOrDefault();
        if (server is not { } id || reason is not { } why || snapshot.Paths is not [var path])
        {
            return null;
        }

        var folder = root is not null && path.StartsWith(Path.TrimEndingDirectorySeparator(root) + "/", StringComparison.Ordinal)
            ? path[(Path.TrimEndingDirectorySeparator(root).Length + 1)..]
            : path;
        return new BackupSnapshot(snapshot.Id, new ServerId(id), folder, why, snapshot.Time.ToUniversalTime(), snapshot.Summary?.TotalBytesProcessed ?? 0);
    }

    // restic says only in words that a repository has no such backup.
    private static Error Unless(Error error, BackupRepository repository, BackupSnapshot backup) =>
        error.Message.Contains("no matching ID found", StringComparison.Ordinal) ? BackupErrors.NoBackup(repository.Location, backup.Id) : error;

    /// <summary>
    /// Runs restic on the repository; what it wrote, or what went wrong in the panel's terms.
    /// With <paramref name="read"/>, that reads what it writes, as it comes, instead.
    /// </summary>
    private async Task<Result<string>> RunAsync(
        BackupRepository repository,
        List<string> arguments,
        CancellationToken cancellationToken,
        Func<Stream, CancellationToken, Task>? read = null)
    {
        var start = Start(repository, arguments);
        if (!start.Succeeded)
        {
            return start.Error;
        }

        using var process = new Process { StartInfo = start.Value };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            return BackupErrors.Unreachable(repository.Location, $"restic does not run here ({exception.Message}).");
        }

        try
        {
            process.StandardInput.Close();
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            var said = "";
            if (read is null)
            {
                said = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            }
            else
            {
                await read(process.StandardOutput.BaseStream, cancellationToken);
            }

            await process.WaitForExitAsync(cancellationToken);
            var reason = Reason(await error);
            var location = repository.Location;
            Func<string, Error> failed = arguments[0] switch
            {
                "backup" => why => BackupErrors.Failed(location, why),
                "restore" or "dump" => why => BackupErrors.NotRestored(location, why),
                "forget" => why => BackupErrors.NotForgotten(location, why),
                "prune" => why => BackupErrors.NotPruned(location, why),
                "check" => why => BackupErrors.NotChecked(location, why),
                _ => why => BackupErrors.Unreachable(location, why),
            };
            return process.ExitCode switch
            {
                0 => said,
                MissingRepository => BackupErrors.Missing(location),
                WrongPassword => BackupErrors.WrongPassword(location),
                Locked => failed($"another restic is using the repository. {reason}"),
                SomeFilesUnread => BackupErrors.Failed(location, $"restic could not read every file, so the backup it made is not whole. {reason}"),
                _ => failed(reason),
            };
        }
        catch
        {
            // Cancelled, as when the panel stops, or where its output goes is gone, such as a
            // browser that left: nothing reads what it writes any more.
            await StopAsync(process);
            throw;
        }
    }

    /// <summary>
    /// Interrupts restic as Ctrl+C does, so it takes its lock off the repository, and kills
    /// it only if it has not ended within ten seconds. Killed, it would leave the
    /// lock, which other runs then wait for until it is half an hour old.
    /// </summary>
    private static async Task StopAsync(Process process)
    {
        try
        {
            if (!OperatingSystem.IsWindows() && process.Signal(PosixSignal.SIGINT))
            {
                using var waiting = new CancellationTokenSource(_stopWait);
                await process.WaitForExitAsync(waiting.Token);
                return;
            }
        }
        catch (OperationCanceledException)
        {
            // Still running, so it is killed after all.
        }

        process.Kill(entireProcessTree: true);
    }

    private Result<ProcessStartInfo> Start(BackupRepository repository, List<string> arguments)
    {
        var settings = options.Value;
        var start = new ProcessStartInfo(settings.Restic)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment.Clear();
        start.Environment["RESTIC_PASSWORD"] = repository.Password;

        // --time is read in the program's own time zone.
        start.Environment["TZ"] = "UTC";
        switch (repository.Location)
        {
            case FolderBackupLocation folder:
                if (settings.Directory is not { } backups)
                {
                    return BackupErrors.Unreachable(folder, "the panel has no backups folder. install.sh mounts one with --backups.");
                }

                if (!GameFolder.IsInside(folder.Folder))
                {
                    return BackupErrors.Unreachable(folder, "that is not a folder inside the backups folder.");
                }

                start.Environment["RESTIC_REPOSITORY"] = Path.Combine(backups, folder.Folder);
                break;

            case B2BackupLocation b2:
                start.Environment["RESTIC_REPOSITORY"] = $"b2:{b2.Bucket}:{b2.Path}";
                start.Environment["B2_ACCOUNT_ID"] = b2.KeyId;
                start.Environment["B2_ACCOUNT_KEY"] = b2.Key;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(repository), repository.Location, "A kind of location restic is not set up for.");
        }

        if (settings.CacheDirectory is { } cache)
        {
            start.Environment["RESTIC_CACHE_DIR"] = cache;
        }
        else
        {
            start.ArgumentList.Add("--no-cache");
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    // restic's last words, without its "Fatal: ".
    private static string Reason(string error)
    {
        var last = error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        if (string.IsNullOrEmpty(last))
        {
            return "restic gave no reason.";
        }

        last = last.StartsWith("Fatal: ", StringComparison.Ordinal) ? last["Fatal: ".Length..] : last;
        return last.EndsWith('.') ? last : last + ".";
    }

    private sealed record BackupMessage(
        [property: JsonPropertyName("message_type")] string? MessageType,
        [property: JsonPropertyName("snapshot_id")] string? SnapshotId,
        [property: JsonPropertyName("total_bytes_processed")] long TotalBytesProcessed);

    private sealed record Snapshot(string Id, DateTimeOffset Time, IReadOnlyList<string>? Paths, IReadOnlyList<string>? Tags, SnapshotSummary? Summary);

    private sealed record ForgetGroup(IReadOnlyList<JsonElement>? Remove);

    private sealed record SnapshotSummary([property: JsonPropertyName("total_bytes_processed")] long TotalBytesProcessed);
}
