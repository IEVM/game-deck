using System.Globalization;
using GameDeck.Core;
using GameDeck.Core.Updates;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.Updates;

/// <summary>
/// The updater, through the folder it shares with the panel (see deploy/updater.sh). It
/// reads a request from <c>requests/request</c> and writes how the latest update stands to
/// <c>status</c>. The panel may write only in <c>requests</c>, where it also notes which
/// outcome it has recorded. Every file is written beside, under a name of its own, and then
/// moved into place, so the other side never reads half of one.
/// </summary>
public sealed class FileUpdater(IOptions<UpdaterOptions> options) : IUpdater
{
    private readonly string? _directory = options.Value.Directory;

    public bool IsAvailable => _directory is not null;

    private string Directory => _directory ?? throw new InvalidOperationException("The panel runs without the updater.");

    private string Requests => Path.Combine(Directory, "requests");

    public async Task<Result> RequestAsync(ReleaseVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);
        try
        {
            await WriteAsync(Path.Combine(Requests, "request"), version + "\n", cancellationToken);
            return Result.Success();
        }
        catch (UnauthorizedAccessException)
        {
            // The folder is another user's, as when the updater has not given it to the
            // user the panel runs as now.
            return UpdateErrors.MayNotAsk;
        }
        catch (IOException exception)
        {
            return UpdateErrors.CannotAsk(exception.Message);
        }
    }

    public Task<bool> HasRequestAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(File.Exists(Path.Combine(Requests, "request")));

    public async Task<UpdaterStatus?> ReadStatusAsync(CancellationToken cancellationToken = default)
    {
        if (await ReadAsync(Path.Combine(Directory, "status"), cancellationToken) is not { } text)
        {
            return null;
        }

        var fields = text.Split('\n')
            .Select(line => line.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .GroupBy(pair => pair[0], StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last()[1], StringComparer.Ordinal);

        return new UpdaterStatus(
            State(Field("state")),
            Field("version"),
            Field("message"),
            Time(Field("at")),
            fields.GetValueOrDefault("changed") == "no");

        string Field(string name) =>
            fields.TryGetValue(name, out var value) ? value : throw new InvalidDataException($"The updater's status has no {name}.");
    }

    public async Task<DateTimeOffset?> ReadRecordedAsync(CancellationToken cancellationToken = default) =>
        await ReadAsync(Path.Combine(Requests, "recorded"), cancellationToken) is { } text ? Time(text.Trim()) : null;

    public Task SetRecordedAsync(DateTimeOffset reportedAt, CancellationToken cancellationToken = default) =>
        WriteAsync(Path.Combine(Requests, "recorded"), reportedAt.ToString("O", CultureInfo.InvariantCulture) + "\n", cancellationToken);

    private static UpdateState State(string text) => text switch
    {
        "verifying" => UpdateState.Verifying,
        "backing-up" => UpdateState.BackingUp,
        "installing" => UpdateState.Installing,
        "rolling-back" => UpdateState.RollingBack,
        "done" => UpdateState.Done,
        "rolled-back" => UpdateState.RolledBack,
        "refused" => UpdateState.Refused,
        "failed" => UpdateState.Failed,
        _ => throw new InvalidDataException($"The updater reported an unknown state, '{text}'."),
    };

    private static DateTimeOffset Time(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : throw new InvalidDataException($"'{text}' is not a time.");

    private static async Task<string?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(path, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private static async Task WriteAsync(string path, string text, CancellationToken cancellationToken)
    {
        var beside = $"{path}.{Guid.NewGuid():N}.new";
        await File.WriteAllTextAsync(beside, text, cancellationToken);
        File.Move(beside, path, overwrite: true);
    }
}
