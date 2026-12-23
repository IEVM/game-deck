using System.Globalization;

namespace GameDeck.Core.GameData;

/// <summary>
/// A world's undo points: copies of it, or the world itself moved aside, in folders next to
/// it named for when they were made, in UTC, such as world.backup-20261221-093000. They
/// make a change to a world undoable at once, on the same disk; they are not backups, which
/// keep a world elsewhere. The newest <see cref="Kept"/> of each world are kept.
/// </summary>
public sealed class UndoPoints(IGameFiles files, TimeProvider time)
{
    /// <summary>How many undo points of each world are kept.</summary>
    public const int Kept = 3;

    /// <summary>The bytes a copy leaves free on the disk, for the games to go on writing.</summary>
    public const long Reserve = 512L * 1024 * 1024;

    private const string Mark = ".backup-";
    private const string Stamp = "yyyyMMdd-HHmmss";

    /// <summary>The world's undo points, newest first, with their sizes.</summary>
    public async Task<IReadOnlyList<UndoPoint>> ListAsync(string world, CancellationToken cancellationToken = default)
    {
        var points = new List<UndoPoint>();
        foreach (var (folder, at) in await FindAsync(world, cancellationToken))
        {
            points.Add(new UndoPoint(folder, at, await files.MeasureAsync(folder, cancellationToken)));
        }

        return points;
    }

    /// <summary>Whether the folder is one of the world's undo points.</summary>
    public async Task<bool> HasAsync(string world, string point, CancellationToken cancellationToken = default) =>
        (await FindAsync(world, cancellationToken)).Any(found => found.Folder == point);

    /// <summary>
    /// Copies the world to a new undo point, if the disk has room for it and
    /// <see cref="Reserve"/> to spare, for a change made in place, such as a game update.
    /// </summary>
    public async Task<Result<UndoPoint>> CopyAsync(string world, CancellationToken cancellationToken = default)
    {
        if (!await files.FolderExistsAsync(world, cancellationToken))
        {
            return GameDataErrors.FolderMissing(world);
        }

        var size = await files.MeasureAsync(world, cancellationToken);
        var free = await files.FreeSpaceAsync(cancellationToken);
        if (size > free - Reserve)
        {
            return GameDataErrors.NoRoom(world, size, free);
        }

        var point = await NextAsync(world, cancellationToken);
        var copied = await files.CopyFolderAsync(world, point.Folder, cancellationToken);
        if (!copied.Succeeded)
        {
            return copied.Error;
        }

        await PruneAsync(world, cancellationToken);
        return point with { Size = size };
    }

    /// <summary>
    /// Moves the world aside as a new undo point, so another can take its place, such as
    /// one uploaded; null if there is no world to move.
    /// </summary>
    public async Task<Result<UndoPoint?>> SetAsideAsync(string world, CancellationToken cancellationToken = default)
    {
        var aside = await MoveAsideAsync(world, cancellationToken);
        if (aside.Succeeded)
        {
            await PruneAsync(world, cancellationToken);
        }

        return aside;
    }

    /// <summary>
    /// Puts the undo point back as the world. The world there now becomes an undo point in
    /// turn, so this, too, can be undone; it is put back if the undo point cannot be.
    /// </summary>
    public async Task<Result<UndoPoint?>> RestoreAsync(string world, string point, CancellationToken cancellationToken = default)
    {
        if (!await HasAsync(world, point, cancellationToken))
        {
            return GameDataErrors.NotAnUndoPoint(point);
        }

        var aside = await MoveAsideAsync(world, cancellationToken);
        if (!aside.Succeeded)
        {
            return aside;
        }

        var restored = await files.MoveFolderAsync(point, world, cancellationToken);
        if (!restored.Succeeded)
        {
            if (aside.Value is { } current)
            {
                await files.MoveFolderAsync(current.Folder, world, CancellationToken.None);
            }

            return restored.Error;
        }

        await PruneAsync(world, cancellationToken);
        return aside;
    }

    private async Task<Result<UndoPoint?>> MoveAsideAsync(string world, CancellationToken cancellationToken)
    {
        if (!await files.FolderExistsAsync(world, cancellationToken))
        {
            return (UndoPoint?)null;
        }

        var size = await files.MeasureAsync(world, cancellationToken);
        var point = await NextAsync(world, cancellationToken);
        var moved = await files.MoveFolderAsync(world, point.Folder, cancellationToken);
        return moved.Succeeded ? point with { Size = size } : moved.Error;
    }

    // The undo point a change now makes: named for this second, and numbered after any
    // made in the same second.
    private async Task<UndoPoint> NextAsync(string world, CancellationToken cancellationToken)
    {
        var (parent, name) = Split(world);
        var now = time.GetUtcNow();
        var stamp = name + Mark + now.ToString(Stamp, CultureInfo.InvariantCulture);
        var taken = (await files.ListFoldersInAsync(parent, stamp + "*", cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var folder = stamp;
        for (var number = 2; taken.Contains(folder); number++)
        {
            folder = $"{stamp}-{number}";
        }

        return new UndoPoint(Join(parent, folder), new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero), 0);
    }

    private async Task PruneAsync(string world, CancellationToken cancellationToken)
    {
        foreach (var (folder, _) in (await FindAsync(world, cancellationToken)).Skip(Kept))
        {
            // One left over is only a folder too many; the next change tries again.
            await files.DeleteFolderAsync(folder, CancellationToken.None);
        }
    }

    // The world's undo points, newest first: folders next to it named for it and a time.
    private async Task<IReadOnlyList<(string Folder, DateTimeOffset At)>> FindAsync(string world, CancellationToken cancellationToken)
    {
        var (parent, name) = Split(world);
        var points = new List<(string Folder, string Name, DateTimeOffset At)>();
        foreach (var folder in await files.ListFoldersInAsync(parent, name + Mark + "*", cancellationToken))
        {
            if (At(folder[(name.Length + Mark.Length)..]) is { } at)
            {
                points.Add((Join(parent, folder), folder, at));
            }
        }

        return [.. points
            .OrderByDescending(point => point.At)
            .ThenByDescending(point => point.Name.Length)
            .ThenByDescending(point => point.Name, StringComparer.Ordinal)
            .Select(point => (point.Folder, point.At))];
    }

    // When an undo point was made, from what follows its mark: the time, and a number if
    // more were made in that second.
    private static DateTimeOffset? At(string suffix)
    {
        var number = suffix.Length > Stamp.Length ? suffix[Stamp.Length..] : "";
        if (number.Length > 0 && !(number[0] == '-' && int.TryParse(number.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 2))
        {
            return null;
        }

        return DateTime.TryParseExact(suffix[..Math.Min(Stamp.Length, suffix.Length)], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? new DateTimeOffset(at, TimeSpan.Zero)
            : null;
    }

    private static (string Parent, string Name) Split(string world) =>
        world.LastIndexOf('/') is var slash and >= 0 ? (world[..slash], world[(slash + 1)..]) : ("", world);

    private static string Join(string parent, string name) => parent.Length == 0 ? name : $"{parent}/{name}";
}

/// <summary>An undo point of a world: its folder, when it was made, and how many bytes its files hold.</summary>
public sealed record UndoPoint(string Folder, DateTimeOffset At, long Size);
