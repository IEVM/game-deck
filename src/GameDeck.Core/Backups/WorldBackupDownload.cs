using System.Globalization;
using System.Text;
using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;

namespace GameDeck.Core.Backups;

/// <summary>
/// A backup of a server's world, found for one who may download it, as
/// <see cref="WorldBackups.DownloadAsync"/> gives it: the name its zip goes by, and the
/// zip itself, from the first destination that gives it, folders first.
/// </summary>
public sealed class WorldBackupDownload
{
    private readonly User _user;
    private readonly string _server;
    private readonly WorldBackup _backup;
    private readonly IReadOnlyList<BackupCopy> _copies;
    private readonly IBackupStore _backups;
    private readonly IActivityLog _activity;
    private readonly TimeProvider _time;

    internal WorldBackupDownload(User user, string server, WorldBackup backup, IReadOnlyList<BackupCopy> copies, IBackupStore backups, IActivityLog activity, TimeProvider time)
    {
        _user = user;
        _server = server;
        _backup = backup;
        _copies = copies;
        _backups = backups;
        _activity = activity;
        _time = time;
        FileName = $"{Slug(server)}-{backup.At.ToUniversalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.zip";
    }

    /// <summary>What the zip is called: the server's name, in letters and digits, and when the backup was made, in UTC.</summary>
    public string FileName { get; }

    /// <summary>
    /// Writes the zip to <paramref name="output"/> as it comes, and notes the download in
    /// the activity log. A destination that fails before writing anything is passed over
    /// for the next. One that fails after leaves <paramref name="output"/> short of a
    /// whole zip, which nothing can mend then, so it fails.
    /// </summary>
    public async Task<Result> WriteToAsync(Stream output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);

        var counted = new CountedStream(output);
        List<(string, Error)> failures = [];
        foreach (var copy in _copies)
        {
            var written = await _backups.WriteZipAsync(copy.Target.Repository, copy.Snapshot, counted, cancellationToken);
            if (written.Succeeded)
            {
                var details = $"the backup of {_backup.At.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC from {copy.Target.Name}, {new MemorySize(counted.Written)} zipped";
                await _activity.RecordAsync(
                    new ActivityEntry(_time.GetUtcNow(), ActivityAction.BackupDownloaded, _user.UserId, _user.UserName, _server, details),
                    CancellationToken.None);
                return Result.Success();
            }

            failures.Add((copy.Target.Name, written.Error));
            if (counted.Written > 0)
            {
                break;
            }
        }

        return WorldBackupErrors.NotDownloaded(failures);
    }

    // Letters and digits as they are, anything else as one hyphen: a name every browser and
    // file system takes.
    private static string Slug(string name)
    {
        var slug = new StringBuilder();
        foreach (var character in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                slug.Append(character);
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        var trimmed = slug.ToString().TrimEnd('-');
        return trimmed.Length == 0 ? "world" : trimmed;
    }

    /// <summary>Passes writes on, counting the bytes, so a failure knows whether any went.</summary>
    private sealed class CountedStream(Stream inner) : Stream
    {
        public long Written { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            Written += count;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken);
            Written += buffer.Length;
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
            Written += count;
        }
    }
}
