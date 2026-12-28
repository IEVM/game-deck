using System.IO.Compression;

namespace GameDeck.Core.GameData;

/// <summary>
/// Unpacks an uploaded zip into the game data folder, and finds the world in it. It trusts
/// nothing the zip says: every name must stay inside the folder it is unpacked into, links
/// are refused, and the bytes are counted as they are written, not as the zip claims, so a
/// zip that unpacks to far more than it says stops at the limit. Folders of macOS's own
/// metadata are left out.
/// </summary>
internal static class WorldZip
{
    private const string MacMetadata = "__MACOSX/";

    // In the upper half of a zip entry's external attributes, as Unix zip tools write them.
    private const int FileTypeMask = 0xF000;
    private const int LinkType = 0xA000;

    /// <summary>Unpacks the zip into a new folder: how many files it holds, and their bytes.</summary>
    /// <param name="files">The game data folder.</param>
    /// <param name="zip">The zip, in the game data folder.</param>
    /// <param name="into">The folder to unpack into, which must not be there yet.</param>
    /// <param name="limits">The most it may unpack to.</param>
    /// <param name="free">How many bytes the disk has free.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public static async Task<Result<Unpacked>> UnpackAsync(
        IGameFiles files,
        string zip,
        string into,
        WorldUploadLimits limits,
        long free,
        CancellationToken cancellationToken)
    {
        var opened = await files.OpenFileAsync(zip, cancellationToken);
        if (!opened.Succeeded)
        {
            return opened.Error;
        }

        await using var stream = opened.Value;
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            return await UnpackAsync(files, archive, into, limits, free, cancellationToken);
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return WorldUploadErrors.NotAZip(exception.Message);
        }
    }

    /// <summary>
    /// The world's folder in what was unpacked: the one nearest the top with the marker in
    /// it, which must be the only one that near.
    /// </summary>
    public static async Task<Result<string>> FindWorldAsync(IGameFiles files, string unpacked, string marker, CancellationToken cancellationToken)
    {
        var level = new List<string> { unpacked };
        while (level.Count > 0)
        {
            var found = new List<string>();
            var next = new List<string>();
            foreach (var folder in level)
            {
                if (await files.HasFileAsync(folder, marker, cancellationToken))
                {
                    found.Add(folder);
                }

                next.AddRange((await files.ListFoldersInAsync(folder, "*", cancellationToken)).Select(name => $"{folder}/{name}"));
            }

            if (found.Count > 1)
            {
                return WorldUploadErrors.TwoWorlds(InZip(found[0]), InZip(found[1]));
            }

            if (found.Count == 1)
            {
                return found[0];
            }

            level = next;
        }

        return WorldUploadErrors.NoWorld(marker);

        string InZip(string folder) => folder.Length == unpacked.Length ? "/" : folder[(unpacked.Length + 1)..];
    }

    private static async Task<Result<Unpacked>> UnpackAsync(
        IGameFiles files,
        ZipArchive archive,
        string into,
        WorldUploadLimits limits,
        long free,
        CancellationToken cancellationToken)
    {
        var entries = archive.Entries.Where(entry => !entry.FullName.StartsWith(MacMetadata, StringComparison.Ordinal)).ToList();
        if (entries.Count > limits.MostEntries)
        {
            return WorldUploadErrors.TooManyEntries(limits.MostEntries);
        }

        // What the zip claims first, so a zip that says it is too large stops before
        // anything is written; then what it really holds, as it is written.
        var room = free - UndoPoints.Reserve;
        var claimed = 0L;
        foreach (var entry in entries)
        {
            claimed += Math.Min(entry.Length, limits.MostUnpackedBytes + 1);
            if (claimed > limits.MostUnpackedBytes)
            {
                return WorldUploadErrors.TooLargeUnpacked(limits.MostUnpackedBytes);
            }
        }

        if (claimed > room)
        {
            return WorldUploadErrors.NoRoom(claimed, free);
        }

        var made = await files.CreateFolderAsync(into, cancellationToken);
        if (!made.Succeeded)
        {
            return made.Error;
        }

        // What it may still write: up to the limit, or what the disk has room for, if less.
        var folders = new HashSet<string>(StringComparer.Ordinal);
        var roomIsLess = room < limits.MostUnpackedBytes;
        var left = roomIsLess ? room : limits.MostUnpackedBytes;
        var unpacked = new Unpacked(0, 0);
        foreach (var entry in entries)
        {
            var name = entry.FullName;
            var isFolder = name.EndsWith('/');
            var path = isFolder ? name[..^1] : name;
            if (name.Contains('\\', StringComparison.Ordinal) || !GameFolder.IsInside(path))
            {
                return WorldUploadErrors.BadName(name);
            }

            if (((entry.ExternalAttributes >> 16) & FileTypeMask) == LinkType)
            {
                return WorldUploadErrors.Link(name);
            }

            var slash = path.LastIndexOf('/');
            var on = await MakeFoldersAsync(isFolder ? path : slash < 0 ? "" : path[..slash]);
            if (!on.Succeeded)
            {
                return on.Error;
            }

            if (isFolder)
            {
                continue;
            }

            await using var content = entry.Open();
            var written = await files.WriteFileAsync($"{into}/{path}", content, left, cancellationToken);
            if (!written.Succeeded)
            {
                return written.Error.Code switch
                {
                    GameDataErrors.TooLargeCode when roomIsLess => WorldUploadErrors.NoRoomUnpacked(free),
                    GameDataErrors.TooLargeCode => WorldUploadErrors.TooLargeUnpacked(limits.MostUnpackedBytes),
                    GameDataErrors.FolderTakenCode => WorldUploadErrors.Twice(name),
                    _ => written.Error,
                };
            }

            left -= written.Value;
            unpacked = new Unpacked(unpacked.Files + 1, unpacked.Bytes + written.Value);
        }

        return unpacked;

        // Each folder on the way to the path, made once; a file of the same name is there twice.
        async Task<Result> MakeFoldersAsync(string path)
        {
            if (path.Length == 0)
            {
                return Result.Success();
            }

            var parts = path.Split('/');
            for (var count = 1; count <= parts.Length; count++)
            {
                var folder = string.Join('/', parts[..count]);
                if (!folders.Add(folder))
                {
                    continue;
                }

                var created = await files.CreateFolderAsync($"{into}/{folder}", cancellationToken);
                if (!created.Succeeded)
                {
                    return created.Error.Code == GameDataErrors.FolderTakenCode ? WorldUploadErrors.Twice(folder) : created.Error;
                }
            }

            return Result.Success();
        }
    }
}

/// <summary>What an upload unpacked to.</summary>
/// <param name="Files">How many files.</param>
/// <param name="Bytes">How many bytes they hold.</param>
internal readonly record struct Unpacked(int Files, long Bytes);
