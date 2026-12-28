using System.Text.RegularExpressions;
using GameDeck.Core.Catalog;

namespace GameDeck.Core.GameData;

/// <summary>Paths in the game data folder, as servers and manifests give them.</summary>
public static partial class GameFolder
{
    /// <summary>The longest path the panel takes, as Linux has it.</summary>
    public const int MaxPathLength = 4096;

    /// <summary>The longest name of a file or folder the panel takes, as Linux has it.</summary>
    public const int MaxNameLength = 255;

    /// <summary>
    /// Whether the path names a file or folder inside the game data folder, not the folder
    /// itself: parts separated by /, none of them . or .., so it cannot lead out.
    /// </summary>
    public static bool IsInside(string path) =>
        path != "."
        && path.Length <= MaxPathLength
        && Inside().IsMatch(path)
        && path.Split('/').All(name => name.Length <= MaxNameLength);

    /// <summary>The world's folder of a server whose data is in the folder given.</summary>
    public static string World(string dataFolder, WorldManifest world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return world.Folder == "." ? dataFolder : $"{dataFolder}/{world.Folder}";
    }

    [GeneratedRegex(WorldManifest.FolderPattern)]
    private static partial Regex Inside();
}
