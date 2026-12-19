using System.Text.RegularExpressions;
using GameDeck.Core.Catalog;

namespace GameDeck.Core.GameData;

/// <summary>Paths in the game data folder, as servers and manifests give them.</summary>
public static partial class GameFolder
{
    /// <summary>
    /// Whether the path names a folder inside the game data folder, not the folder itself:
    /// parts separated by /, none of them . or .., so it cannot lead out.
    /// </summary>
    public static bool IsInside(string path) =>
        path != "." && path.Length <= Servers.Server.MaxDataFolderLength && Inside().IsMatch(path);

    /// <summary>The world's folder of a server whose data is in the folder given.</summary>
    public static string World(string dataFolder, WorldManifest world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return world.Folder == "." ? dataFolder : $"{dataFolder}/{world.Folder}";
    }

    [GeneratedRegex(WorldManifest.FolderPattern)]
    private static partial Regex Inside();
}
