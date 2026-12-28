using System.Globalization;
using GameDeck.Core;
using Microsoft.AspNetCore.Http;

namespace GameDeck.Ui.GameData;

/// <summary>What uploading a world does, and how the page says that an upload went wrong.</summary>
public static class WorldUploadText
{
    /// <summary>What putting the zip in place does, as the dialog that asks first says it.</summary>
    /// <param name="file">The zip's name.</param>
    /// <param name="running">Whether the server runs.</param>
    public static string Confirm(string file, bool running) =>
        $"The panel will take in {file} and check it first. "
        + (running
            ? "Then everyone playing on it is disconnected until it is back: the panel will stop it, put the world from the zip in place and start it again."
            : "It stays off; the panel will put the world from the zip in place.")
        + " The world there now becomes an undo point, so this can be undone.";

    /// <summary>How much of the zip has gone, such as "33 %, 1 MiB of 3 MiB"; only the share for one under 1 MiB.</summary>
    public static string Progress(long sent, long size)
    {
        var share = string.Create(CultureInfo.InvariantCulture, $"{(size > 0 ? 100 * sent / size : 0)} %");
        return size < MemorySize.FromMebibytes(1).Bytes ? share : $"{share}, {new MemorySize(sent)} of {new MemorySize(size)}";
    }

    /// <summary>What went wrong, or nothing if the panel took the zip or the user cancelled it.</summary>
    public static string? Problem(WorldUploadEnd end)
    {
        ArgumentNullException.ThrowIfNull(end);

        return end.Outcome switch
        {
            WorldUploadEnd.Answered when end.Status == StatusCodes.Status202Accepted => null,
            WorldUploadEnd.Answered => end.Message ?? $"The panel answered {end.Status} and did not take the upload. The server and its world are as they were.",
            WorldUploadEnd.SignedOut => "You are no longer signed in. Sign in again and upload the world once more.",
            WorldUploadEnd.Cancelled => null,
            _ => "The upload broke off before the panel had all of it. The server and its world are as they were.",
        };
    }
}
