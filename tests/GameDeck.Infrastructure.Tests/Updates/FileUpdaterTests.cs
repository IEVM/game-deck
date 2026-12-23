using System.Runtime.Versioning;
using GameDeck.Core.Updates;
using GameDeck.Infrastructure.Updates;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.Tests.Updates;

/// <summary>Against a folder laid out as the updater lays out its volume.</summary>
public sealed class FileUpdaterTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("gamedeck-updater-tests-");
    private readonly FileUpdater _updater;

    public FileUpdaterTests()
    {
        _folder.CreateSubdirectory("requests");
        _updater = new FileUpdater(Options.Create(new UpdaterOptions { Directory = _folder.FullName }));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Without_a_folder_there_is_no_updater() =>
        new FileUpdater(Options.Create(new UpdaterOptions())).IsAvailable.ShouldBeFalse();

    [Fact]
    public async Task Asks_for_a_release_where_the_updater_looks()
    {
        ReleaseVersion.TryParse("2026.12.17.1", out var version).ShouldBeTrue();

        await _updater.RequestAsync(version, Cancellation);

        _updater.IsAvailable.ShouldBeTrue();
        (await File.ReadAllTextAsync(Path.Combine(_folder.FullName, "requests", "request"), Cancellation)).ShouldBe("2026.12.17.1\n");
        Directory.GetFiles(Path.Combine(_folder.FullName, "requests")).ShouldHaveSingleItem();
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task Says_so_when_it_may_not_write_in_the_updaters_folder()
    {
        // As when the folder still belongs to the user an older release ran as.
        var requests = Path.Combine(_folder.FullName, "requests");
        File.SetUnixFileMode(requests, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        ReleaseVersion.TryParse("2026.12.17.1", out var version).ShouldBeTrue();

        try
        {
            (await _updater.RequestAsync(version, Cancellation)).Error.ShouldBe(UpdateErrors.MayNotAsk);
        }
        finally
        {
            File.SetUnixFileMode(requests, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Directory.GetFiles(requests).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_request_waits_until_the_updater_takes_it()
    {
        ReleaseVersion.TryParse("2026.12.17.1", out var version).ShouldBeTrue();
        (await _updater.HasRequestAsync(Cancellation)).ShouldBeFalse();

        await _updater.RequestAsync(version, Cancellation);
        (await _updater.HasRequestAsync(Cancellation)).ShouldBeTrue();

        // As updater.sh takes it over.
        File.Delete(Path.Combine(_folder.FullName, "requests", "request"));
        (await _updater.HasRequestAsync(Cancellation)).ShouldBeFalse();
    }

    [Fact]
    public async Task Writes_at_once_never_meet_beside_the_file()
    {
        var writes = Enumerable.Range(0, 20).Select(index => _updater.SetRecordedAsync(DateTimeOffset.UnixEpoch.AddDays(index), Cancellation));

        await Task.WhenAll(writes);

        Directory.GetFiles(Path.Combine(_folder.FullName, "requests")).ShouldHaveSingleItem();
        (await _updater.ReadRecordedAsync(Cancellation)).ShouldNotBeNull();
    }

    [Fact]
    public async Task There_is_no_status_before_the_first_update() =>
        (await _updater.ReadStatusAsync(Cancellation)).ShouldBeNull();

    [Fact]
    public async Task Reads_the_status_as_the_updater_writes_it()
    {
        // As updater.sh's report() writes it; a message may hold any character but a line break.
        await WriteStatusAsync(
            "state=rolled-back\nversion=2026.12.17.1\nmessage=Release 2026.12.17.1 did not start; see a=b.\nat=2026-12-16T10:55:51Z\n");

        var status = await _updater.ReadStatusAsync(Cancellation);

        status.ShouldBe(new UpdaterStatus(
            UpdateState.RolledBack,
            "2026.12.17.1",
            "Release 2026.12.17.1 did not start; see a=b.",
            new DateTimeOffset(2026, 12, 16, 10, 55, 51, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData("state=failed\nversion=2026.12.17.1\nmessage=\nat=2026-12-16T10:55:51Z\nchanged=no\n", true)]
    [InlineData("state=failed\nversion=2026.12.17.1\nmessage=\nat=2026-12-16T10:55:51Z\n", false)]
    public async Task Reads_whether_the_update_changed_nothing(string text, bool changedNothing)
    {
        // Without the line, as an updater from before it wrote the status, it may have.
        await WriteStatusAsync(text);

        (await _updater.ReadStatusAsync(Cancellation))!.ChangedNothing.ShouldBe(changedNothing);
    }

    [Theory]
    [InlineData("verifying", UpdateState.Verifying)]
    [InlineData("backing-up", UpdateState.BackingUp)]
    [InlineData("installing", UpdateState.Installing)]
    [InlineData("rolling-back", UpdateState.RollingBack)]
    [InlineData("done", UpdateState.Done)]
    [InlineData("rolled-back", UpdateState.RolledBack)]
    [InlineData("refused", UpdateState.Refused)]
    [InlineData("failed", UpdateState.Failed)]
    public async Task Knows_every_state_the_updater_reports(string text, UpdateState state)
    {
        await WriteStatusAsync($"state={text}\nversion=2026.12.17.1\nmessage=\nat=2026-12-16T10:55:51Z\n");

        (await _updater.ReadStatusAsync(Cancellation))!.State.ShouldBe(state);
    }

    [Theory]
    [InlineData("state=sleeping\nversion=2026.12.17.1\nmessage=\nat=2026-12-16T10:55:51Z\n")]
    [InlineData("state=done\nversion=2026.12.17.1\nmessage=\nat=yesterday\n")]
    [InlineData("state=done\nversion=2026.12.17.1\nmessage=\n")]
    public async Task Refuses_a_status_it_does_not_understand(string text)
    {
        await WriteStatusAsync(text);

        await Should.ThrowAsync<InvalidDataException>(() => _updater.ReadStatusAsync(Cancellation));
    }

    [Fact]
    public async Task Remembers_which_outcome_was_recorded_last()
    {
        var reportedAt = new DateTimeOffset(2026, 12, 16, 10, 55, 51, TimeSpan.Zero);

        (await _updater.ReadRecordedAsync(Cancellation)).ShouldBeNull();
        await _updater.SetRecordedAsync(reportedAt, Cancellation);

        (await _updater.ReadRecordedAsync(Cancellation)).ShouldBe(reportedAt);
        File.Exists(Path.Combine(_folder.FullName, "requests", "request")).ShouldBeFalse();
    }

    private Task WriteStatusAsync(string text) =>
        File.WriteAllTextAsync(Path.Combine(_folder.FullName, "status"), text, Cancellation);
}
