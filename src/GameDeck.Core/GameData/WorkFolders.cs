using System.Globalization;
using System.Security.Cryptography;

namespace GameDeck.Core.GameData;

/// <summary>
/// Hidden folders next to a world that a change of it works in, such as an upload while it
/// is unpacked or a backup while it is restored: on the world's disk, so what is made there
/// takes the world's place at once. Each is named for its work and when it began, so one
/// left by a panel that stopped midway is taken away once it is <see cref="LeftOverAfter"/>
/// old.
/// </summary>
public sealed class WorkFolders(IGameFiles files, TimeProvider time)
{
    /// <summary>How long a work folder may be left before the next work of its kind takes it away.</summary>
    public static TimeSpan LeftOverAfter { get; } = TimeSpan.FromDays(1);

    private const string Stamp = "yyyyMMdd-HHmmss";

    /// <summary>
    /// Where to do the work: a folder next to the world, named for the work, now, and
    /// something no other has, such as <c>minecraft/data/.world.upload-20261214-120000-1a2b3c4d</c>.
    /// It is not made yet.
    /// </summary>
    /// <param name="world">The world's folder, in the game data folder.</param>
    /// <param name="work">What the folder is for, such as <c>upload</c>.</param>
    public string Next(string world, string work)
    {
        var (parent, name) = Split(world);
        return Join(parent, $"{Prefix(name, work)}{time.GetUtcNow().ToString(Stamp, CultureInfo.InvariantCulture)}-{RandomNumberGenerator.GetHexString(8, lowercase: true)}");
    }

    /// <summary>Takes away the world's folders for the work that are older than <see cref="LeftOverAfter"/>; one still in use is younger.</summary>
    public async Task TakeLeftOversAwayAsync(string world, string work, CancellationToken cancellationToken)
    {
        var (parent, name) = Split(world);
        var prefix = Prefix(name, work);
        foreach (var folder in await files.ListFoldersInAsync(parent, prefix + "*", cancellationToken))
        {
            if (DateTime.TryParseExact(folder.AsSpan(prefix.Length, Math.Min(Stamp.Length, folder.Length - prefix.Length)), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
                && time.GetUtcNow() - new DateTimeOffset(at, TimeSpan.Zero) > LeftOverAfter)
            {
                await files.DeleteFolderAsync(Join(parent, folder), CancellationToken.None);
            }
        }
    }

    private static string Prefix(string name, string work) => $".{name}.{work}-";

    private static (string Parent, string Name) Split(string world) =>
        world.LastIndexOf('/') is var slash and >= 0 ? (world[..slash], world[(slash + 1)..]) : ("", world);

    private static string Join(string parent, string name) => parent.Length == 0 ? name : $"{parent}/{name}";
}
