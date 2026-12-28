using GameDeck.Core;
using GameDeck.Core.GameData;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.GameData;

/// <summary>
/// The game data folder on disk. A path that leads through a link counts as not there,
/// as a link could lead out of the folder; hidden folders, whose names start with a dot,
/// are not offered. Copying, measuring and deleting leave links alone: they are neither
/// followed nor copied, and deleting a folder takes a link in it away, not what it leads to.
/// </summary>
public sealed class FolderGameFiles(IOptions<GameDataOptions> options) : IGameFiles
{
    /// <summary>The most folders offered, however many there are.</summary>
    public const int MostFolders = 500;

    private static readonly EnumerationOptions _exactly = new()
    {
        MatchType = MatchType.Simple,
        MatchCasing = MatchCasing.CaseSensitive,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        IgnoreInaccessible = true,
    };

    // For changes, which must not skip what they cannot read.
    private static readonly EnumerationOptions _all = new()
    {
        MatchType = MatchType.Simple,
        MatchCasing = MatchCasing.CaseSensitive,
        RecurseSubdirectories = false,
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
    };

    public bool IsAvailable => options.Value.Directory is not null;

    public Task<IReadOnlyList<string>> ListFoldersAsync(int depth, CancellationToken cancellationToken = default)
    {
        if (options.Value.Directory is not { } root)
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        var folders = new List<string>();
        Add(new DirectoryInfo(root), "", depth);
        folders.Sort(StringComparer.Ordinal);
        return Task.FromResult<IReadOnlyList<string>>(folders);

        void Add(DirectoryInfo folder, string path, int levels)
        {
            if (levels == 0)
            {
                return;
            }

            foreach (var inner in folder.EnumerateDirectories("*", _exactly).OrderBy(inner => inner.Name, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (folders.Count >= MostFolders)
                {
                    return;
                }

                if (inner.LinkTarget is null && !inner.Name.StartsWith('.'))
                {
                    var innerPath = path.Length == 0 ? inner.Name : $"{path}/{inner.Name}";
                    folders.Add(innerPath);
                    Add(inner, innerPath, levels - 1);
                }
            }
        }
    }

    public Task<bool> FolderExistsAsync(string folder, CancellationToken cancellationToken = default) =>
        Task.FromResult(Find(folder) is not null);

    public Task<bool> HasFileAsync(string folder, string pattern, CancellationToken cancellationToken = default) =>
        Task.FromResult(Find(folder) is { } found && found.EnumerateFiles(pattern, _exactly).Any(file => file.LinkTarget is null));

    public Task<IReadOnlyList<string>> ListFoldersInAsync(string folder, string pattern, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> names = (folder.Length == 0 ? Root() : Find(folder)) is { } found
            ? [.. found.EnumerateDirectories(pattern, _exactly).Where(inner => inner.LinkTarget is null).Select(inner => inner.Name).Order(StringComparer.Ordinal)]
            : [];
        return Task.FromResult(names);
    }

    public Task<long> MeasureAsync(string folder, CancellationToken cancellationToken = default) =>
        Find(folder) is { } found ? Task.Run(() => Measure(found, cancellationToken), cancellationToken) : Task.FromResult(0L);

    public Task<long> FreeSpaceAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Root() is { } root ? new DriveInfo(root.FullName).AvailableFreeSpace : 0);

    public Task<Result> CopyFolderAsync(string from, string to, CancellationToken cancellationToken = default) =>
        ChangeAsync(from, to, (source, target) =>
        {
            try
            {
                Copy(source, target, cancellationToken);
            }
            catch
            {
                if (Directory.Exists(target))
                {
                    Directory.Delete(target, recursive: true);
                }

                throw;
            }
        });

    public Task<Result> MoveFolderAsync(string from, string to, CancellationToken cancellationToken = default) =>
        ChangeAsync(from, to, (source, target) => source.MoveTo(target));

    public Task<Result> DeleteFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        if (Unavailable(folder) is { } refused)
        {
            return Task.FromResult<Result>(refused);
        }

        if (Find(folder) is not { } found)
        {
            return Task.FromResult<Result>(GameDataErrors.FolderMissing(folder));
        }

        return Task.Run(() => Change(folder, () => found.Delete(recursive: true)), CancellationToken.None);
    }

    public Task<Result<int>> DeleteFilesAsync(string folder, string pattern, CancellationToken cancellationToken = default)
    {
        if (Unavailable(folder) is { } refused)
        {
            return Task.FromResult(Result.Failure<int>(refused));
        }

        if (Find(folder) is not { } found)
        {
            return Task.FromResult(Result.Failure<int>(GameDataErrors.FolderMissing(folder)));
        }

        var deleted = 0;
        var changed = Change(folder, () =>
        {
            foreach (var file in found.EnumerateFiles(pattern, _all).Where(file => file.LinkTarget is null))
            {
                file.Delete();
                deleted++;
            }
        });
        return Task.FromResult(changed.Succeeded ? Result.Success(deleted) : Result.Failure<int>(changed.Error));
    }

    public Task<Result> CreateFolderAsync(string folder, CancellationToken cancellationToken = default)
    {
        var place = Place(folder);
        return Task.FromResult(place.Succeeded ? Change(folder, () => Directory.CreateDirectory(place.Value)) : place.Error);
    }

    public async Task<Result<long>> WriteFileAsync(string file, Stream content, long most, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var place = Place(file);
        if (!place.Succeeded)
        {
            return place.Error;
        }

        FileStream written;
        try
        {
            // CreateNew fails if anything is there by now, a link included, rather than follow it.
            written = new FileStream(place.Value, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return GameDataErrors.Unchangeable(file, exception.Message);
        }

        var kept = false;
        try
        {
            await using (written)
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (written.Length + read > most)
                    {
                        return GameDataErrors.TooLarge(file, most);
                    }

                    await written.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }
            }

            kept = true;
            return new FileInfo(place.Value).Length;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return GameDataErrors.Unchangeable(file, exception.Message);
        }
        finally
        {
            if (!kept)
            {
                File.Delete(place.Value);
            }
        }
    }

    public Task<Result<Stream>> OpenFileAsync(string file, CancellationToken cancellationToken = default)
    {
        if (Unavailable(file) is { } refused)
        {
            return Task.FromResult(Result.Failure<Stream>(refused));
        }

        var slash = file.LastIndexOf('/');
        var found = (slash < 0 ? Root() : Find(file[..slash])) is { } folder ? new FileInfo(Path.Combine(folder.FullName, file[(slash + 1)..])) : null;
        if (found is not { Exists: true, LinkTarget: null })
        {
            return Task.FromResult(Result.Failure<Stream>(GameDataErrors.FileMissing(file)));
        }

        try
        {
            return Task.FromResult(Result.Success<Stream>(new FileStream(found.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(Result.Failure<Stream>(GameDataErrors.Unchangeable(file, exception.Message)));
        }
    }

    private static long Measure(DirectoryInfo folder, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = folder.EnumerateFiles("*", _exactly).Where(file => file.LinkTarget is null).Sum(file => file.Length);
        foreach (var inner in folder.EnumerateDirectories("*", _exactly).Where(inner => inner.LinkTarget is null))
        {
            bytes += Measure(inner, cancellationToken);
        }

        return bytes;
    }

    private static void Copy(DirectoryInfo from, string to, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(to);
        foreach (var file in from.EnumerateFiles("*", _all).Where(file => file.LinkTarget is null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            file.CopyTo(Path.Combine(to, file.Name));
        }

        foreach (var inner in from.EnumerateDirectories("*", _all).Where(inner => inner.LinkTarget is null))
        {
            Copy(inner, Path.Combine(to, inner.Name), cancellationToken);
        }
    }

    // Copies or moves a folder there is to one there is not yet, in a folder there is.
    private Task<Result> ChangeAsync(string from, string to, Action<DirectoryInfo, string> change)
    {
        if ((Unavailable(from) ?? Unavailable(to)) is { } refused)
        {
            return Task.FromResult<Result>(refused);
        }

        if (to.StartsWith(from + "/", StringComparison.Ordinal))
        {
            return Task.FromResult<Result>(GameDataErrors.InvalidFolder);
        }

        if (Find(from) is not { } source)
        {
            return Task.FromResult<Result>(GameDataErrors.FolderMissing(from));
        }

        var slash = to.LastIndexOf('/');
        var parent = slash >= 0 ? to[..slash] : "";
        if ((parent.Length == 0 ? Root() : Find(parent)) is not { } into)
        {
            return Task.FromResult<Result>(GameDataErrors.FolderMissing(parent));
        }

        var target = Path.Combine(into.FullName, to[(slash + 1)..]);
        if (File.Exists(target) || Directory.Exists(target) || new FileInfo(target).LinkTarget is not null)
        {
            return Task.FromResult<Result>(GameDataErrors.FolderTaken(to));
        }

        return Task.Run(() => Change(to, () => change(source, target)), CancellationToken.None);
    }

    // Where a new file or folder goes on disk: in a folder there is, where nothing is yet.
    private Result<string> Place(string path)
    {
        if (Unavailable(path) is { } refused)
        {
            return refused;
        }

        var slash = path.LastIndexOf('/');
        var parent = slash >= 0 ? path[..slash] : "";
        if ((parent.Length == 0 ? Root() : Find(parent)) is not { } into)
        {
            return GameDataErrors.FolderMissing(parent);
        }

        var target = Path.Combine(into.FullName, path[(slash + 1)..]);
        return File.Exists(target) || Directory.Exists(target) || new FileInfo(target).LinkTarget is not null
            ? GameDataErrors.FolderTaken(path)
            : target;
    }

    private Error? Unavailable(string path) =>
        !IsAvailable ? GameDataErrors.NoGameData
        : !GameFolder.IsInside(path) ? GameDataErrors.InvalidFolder
        : null;

    // What the disk says when a change cannot be made, for the one who asked.
    private static Result Change(string path, Action change)
    {
        try
        {
            change();
            return Result.Success();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return GameDataErrors.Unchangeable(path, exception.Message);
        }
    }

    private DirectoryInfo? Root() => options.Value.Directory is { } root ? new DirectoryInfo(root) : null;

    // The folder, if each folder on the way to it is there and none is a link.
    private DirectoryInfo? Find(string folder)
    {
        if (options.Value.Directory is not { } root || !GameFolder.IsInside(folder))
        {
            return null;
        }

        var current = new DirectoryInfo(root);
        foreach (var part in folder.Split('/'))
        {
            current = new DirectoryInfo(Path.Combine(current.FullName, part));
            if (!current.Exists || current.LinkTarget is not null)
            {
                return null;
            }
        }

        return current;
    }
}
