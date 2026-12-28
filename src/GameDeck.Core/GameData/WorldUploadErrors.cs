using System.Globalization;

namespace GameDeck.Core.GameData;

/// <summary>Why a world upload is refused, or how putting it in place went wrong.</summary>
public static class WorldUploadErrors
{
    public static Error NoLength { get; } = new(
        "world-uploads.no-length",
        "The upload did not say how large it is.");

    public static Error TooLarge(long most) => new(
        "world-uploads.too-large",
        $"A world upload may be at most {new MemorySize(most)}.");

    public static Error NoRoom(long size, long free) => new(
        "world-uploads.no-room",
        $"There is no room for the world: it needs {new MemorySize(size)}, with {new MemorySize(UndoPoints.Reserve)} to spare, and the disk has {new MemorySize(free)} free. Make room, then try again.");

    public static Error NoRoomUnpacked(long free) => new(
        "world-uploads.no-room-unpacked",
        $"The zip unpacks to more than there is room for: the disk has {new MemorySize(free)} free, and {new MemorySize(UndoPoints.Reserve)} of it stays spare. Make room, then try again.");

    public static Error CutShort { get; } = new(
        "world-uploads.cut-short",
        "The upload was cut short, so nothing was kept.");

    public static Error NotAsSaid { get; } = new(
        "world-uploads.not-as-said",
        "The upload held more or fewer bytes than it said, so nothing was kept.");

    public static Error NotAZip(string reason) => new(
        "world-uploads.not-a-zip",
        $"The upload is not a zip the panel can read: {reason}");

    public static Error TooManyEntries(int most) => new(
        "world-uploads.too-many-entries",
        string.Create(CultureInfo.InvariantCulture, $"The zip holds more than {most:N0} files and folders."));

    public static Error TooLargeUnpacked(long most) => new(
        "world-uploads.too-large-unpacked",
        $"The zip unpacks to more than {new MemorySize(most)}.");

    public static Error BadName(string name) => new(
        "world-uploads.bad-name",
        $"The zip holds \u201c{name}\u201d, which leads out of its folder or is not a name the panel takes.");

    public static Error Link(string name) => new(
        "world-uploads.link",
        $"The zip holds the link \u201c{name}\u201d, and the panel takes no links.");

    public static Error Twice(string name) => new(
        "world-uploads.twice",
        $"The zip holds \u201c{name}\u201d twice.");

    public static Error NoWorld(string marker) => new(
        "world-uploads.no-world",
        $"The zip holds no folder with {marker} in it, so it holds no world of this game.");

    public static Error TwoWorlds(string first, string second) => new(
        "world-uploads.two-worlds",
        $"The zip holds more than one world, such as \u201c{first}\u201d and \u201c{second}\u201d. Upload one at a time.");

    /// <summary>The upload could not be unpacked or held no world; nothing was changed.</summary>
    public static Error NotTaken(Error reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new("world-uploads.not-taken", $"{reason.Message} The server and its world are as they were.");
    }

    /// <summary>The uploaded world could not take the old one's place; the world is as it was.</summary>
    /// <param name="reason">Why it could not.</param>
    /// <param name="after">What became of the server then, said as a sentence.</param>
    public static Error NotPutInPlace(Error reason, string after)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new("world-uploads.not-put-in-place", $"Could not put the uploaded world in place, so the world is as it was: {reason.Message} {after}");
    }

    /// <summary>The uploaded world is in place, but the server did not start.</summary>
    /// <param name="reason">Why the server did not start.</param>
    /// <param name="before">The undo point the world from before became, if there was one.</param>
    public static Error NotStarted(Error reason, string? before)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var kept = before is null ? "" : $" The undo point {before} keeps the world from before.";
        return new("world-uploads.not-started", $"Put the uploaded world in place, but the server did not start again: {reason.Message}{kept}");
    }
}
