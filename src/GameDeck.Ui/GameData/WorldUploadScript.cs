namespace GameDeck.Ui.GameData;

/// <summary>
/// world-upload.js, the panel's script that sends a zip of a world to
/// <see cref="WorldUploadEndpoint"/> straight from the browser, with progress.
/// </summary>
public static class WorldUploadScript
{
    /// <summary>Where the script is, as the page imports it; the import map gives its fingerprinted name.</summary>
    public const string Module = "./_content/GameDeck.Ui/world-upload.js";
}

/// <summary>The file chosen to upload.</summary>
/// <param name="Name">Its name, without the folder it is in.</param>
/// <param name="Size">How many bytes it holds.</param>
public sealed record WorldUploadFile(string Name, long Size);

/// <summary>How sending a file ended.</summary>
/// <param name="Outcome">One of the outcomes below.</param>
/// <param name="Status">The status the panel answered with, if it answered.</param>
/// <param name="Message">Why the panel refused it, if it did and said so.</param>
public sealed record WorldUploadEnd(string Outcome, int Status, string? Message)
{
    /// <summary>The panel answered: it took the file with 202, or refused it.</summary>
    public const string Answered = "answered";

    /// <summary>The panel sent the request to sign in, as it does for someone no longer signed in.</summary>
    public const string SignedOut = "signedOut";

    /// <summary>The connection broke before the panel answered.</summary>
    public const string Broken = "broken";

    /// <summary>The user cancelled it.</summary>
    public const string Cancelled = "cancelled";
}
