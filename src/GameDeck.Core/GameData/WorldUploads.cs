using System.Globalization;
using System.Security.Cryptography;
using GameDeck.Core.Servers;

namespace GameDeck.Core.GameData;

/// <summary>
/// Takes an uploaded zip of a world and puts it in place of a server's world, as an
/// operation of <see cref="ServerOperations"/>, so it never runs alongside a start, a stop,
/// an update or a restore of the same server. The zip is kept in a hidden folder next to
/// the world, on the same disk, while it comes in; it is unpacked there while the server
/// runs on, and only then is the server stopped, the world swapped and the server started
/// again. One that was off stays off. The world it replaces becomes an undo point. It
/// needs the Files permission.
/// </summary>
public sealed class WorldUploads(
    WorldAccess access,
    IGameFiles files,
    ServerOperations operations,
    WorldUploadRun run,
    WorldUploadLimits limits,
    TimeProvider time)
{
    /// <summary>How long a folder of an upload may be left before the next upload takes it away.</summary>
    public static TimeSpan LeftOverAfter { get; } = TimeSpan.FromDays(1);

    private const string Mark = ".upload-";
    private const string Stamp = "yyyyMMdd-HHmmss";

    /// <summary>
    /// Keeps the zip, and begins putting it in place once it is all there;
    /// <see cref="ServerOperations"/> tells how that goes.
    /// </summary>
    /// <param name="actor">Who uploads it.</param>
    /// <param name="id">The server.</param>
    /// <param name="content">The zip, as it comes in.</param>
    /// <param name="length">How many bytes the upload says it holds.</param>
    /// <param name="cancellationToken">Ends the upload, such as when its request is cut short.</param>
    public async Task<Result> UploadAsync(Actor actor, ServerId id, Stream content, long? length, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var found = await access.FindAsync(actor, id, cancellationToken);
        if (!found.Succeeded)
        {
            return found.Error;
        }

        var (user, server, world, marker) = found.Value;
        if (length is not { } size)
        {
            return WorldUploadErrors.NoLength;
        }

        if (size > limits.MostBytes)
        {
            return WorldUploadErrors.TooLarge(limits.MostBytes);
        }

        if (access.IsRunning(server) is not { } running)
        {
            return WorldRestoreErrors.NotNow(server.Name);
        }

        if (operations.Find(id) is { IsRunning: true } busy)
        {
            return ServerErrors.Busy(server.Name, busy.Operation);
        }

        await TakeLeftOversAwayAsync(world, cancellationToken);
        var free = await files.FreeSpaceAsync(cancellationToken);
        if (size > free - UndoPoints.Reserve)
        {
            return WorldUploadErrors.NoRoom(size, free);
        }

        var folder = Folder(world, time.GetUtcNow());
        var made = await files.CreateFolderAsync(folder, cancellationToken);
        if (!made.Succeeded)
        {
            return made.Error;
        }

        var kept = await KeepAsync(folder, content, size, cancellationToken);
        if (!kept.Succeeded)
        {
            await files.DeleteFolderAsync(folder, CancellationToken.None);
            return kept.Error;
        }

        var plan = new WorldUploadPlan(server.ContainerName, world, marker, folder, running);
        var begun = operations.BeginWork(server, ServerOperation.Upload, user, () => run.RunAsync(plan));
        if (!begun.Succeeded)
        {
            await files.DeleteFolderAsync(folder, CancellationToken.None);
            return begun.Error;
        }

        return Result.Success();
    }

    // The zip, all of it: no more than it said, and no less.
    private async Task<Result> KeepAsync(string folder, Stream content, long size, CancellationToken cancellationToken)
    {
        Result<long> written;
        try
        {
            written = await files.WriteFileAsync($"{folder}/{WorldUploadPlan.ZipName}", content, size, cancellationToken);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException)
        {
            return WorldUploadErrors.CutShort;
        }

        return !written.Succeeded
            ? written.Error.Code == GameDataErrors.TooLargeCode ? WorldUploadErrors.NotAsSaid : written.Error
            : written.Value < size ? WorldUploadErrors.NotAsSaid
            : Result.Success();
    }

    // Left by a panel that stopped while it took one in; one that is still coming in is younger.
    private async Task TakeLeftOversAwayAsync(string world, CancellationToken cancellationToken)
    {
        var (parent, name) = Split(world);
        var prefix = $".{name}{Mark}";
        foreach (var folder in await files.ListFoldersInAsync(parent, prefix + "*", cancellationToken))
        {
            if (DateTime.TryParseExact(folder.AsSpan(prefix.Length, Math.Min(Stamp.Length, folder.Length - prefix.Length)), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
                && time.GetUtcNow() - new DateTimeOffset(at, TimeSpan.Zero) > LeftOverAfter)
            {
                await files.DeleteFolderAsync(Join(parent, folder), CancellationToken.None);
            }
        }
    }

    // Hidden, next to the world, named for when it began and something no other upload has.
    private static string Folder(string world, DateTimeOffset now)
    {
        var (parent, name) = Split(world);
        return Join(parent, $".{name}{Mark}{now.ToString(Stamp, CultureInfo.InvariantCulture)}-{RandomNumberGenerator.GetHexString(8, lowercase: true)}");
    }

    private static (string Parent, string Name) Split(string world) =>
        world.LastIndexOf('/') is var slash and >= 0 ? (world[..slash], world[(slash + 1)..]) : ("", world);

    private static string Join(string parent, string name) => parent.Length == 0 ? name : $"{parent}/{name}";
}

/// <summary>What putting an uploaded world in place does to a server.</summary>
/// <param name="Container">The server's container.</param>
/// <param name="World">The world's folder, in the game data folder.</param>
/// <param name="Marker">The file that shows a world is in a folder.</param>
/// <param name="Folder">The folder the upload is kept in, next to the world, with <see cref="ZipName"/> in it.</param>
/// <param name="WasRunning">Whether the server ran when the upload was all there.</param>
public sealed record WorldUploadPlan(string Container, string World, string Marker, string Folder, bool WasRunning)
{
    /// <summary>The name of the zip in <see cref="Folder"/>.</summary>
    public const string ZipName = "upload.zip";

    /// <summary>The folder in <see cref="Folder"/> the zip is unpacked into.</summary>
    public string Unpacked => $"{Folder}/unpacked";
}
