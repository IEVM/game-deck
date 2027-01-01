using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace GameDeck.Core.Catalog;

/// <summary>
/// A game the panel knows, as the catalog describes it in a manifest: what it is called,
/// where a server of it keeps its world, how to update it, how to back it up while it
/// runs, and whether the panel manages its whitelist. Manifests are YAML, read by
/// <see cref="GameManifestReader"/>. The attributes are the rules both for that reader and
/// for schemas/game-manifest.schema.json, which <see cref="GameManifestSchema"/>
/// generates from these records. Their messages follow the field's name.
/// </summary>
[Description("A game that GameDeck knows: what it is called, where a server of it keeps its world, how to update it, how to back it up while it runs, and whether GameDeck manages its whitelist.")]
public sealed record GameManifest(
    [property: Description("The version of this schema the manifest is written for. A GameDeck too old for it leaves the game out and says so.")]
    [property: Range(1, GameManifest.SchemaVersion, ErrorMessage = "must be from {1} to {2}")]
    int Schema,

    [property: Description("What GameDeck knows the game by, such as minecraft: lower-case letters and digits, with single hyphens between them.")]
    [property: RegularExpression(GameManifest.IdPattern, ErrorMessage = "must be lower-case letters and digits, with single hyphens between them, such as minecraft")]
    [property: StringLength(GameManifest.MaxIdLength, MinimumLength = 1, ErrorMessage = "must be from {2} to {1} characters long")]
    string Id,

    [property: Description("The game's name as people know it, such as Minecraft.")]
    [property: StringLength(GameManifest.MaxNameLength, MinimumLength = 1, ErrorMessage = "must be from {2} to {1} characters long")]
    string Name,

    [property: Description("Where a server of the game keeps its world.")]
    WorldManifest World,

    [property: Description("A sentence about the game or the image it runs in.")]
    [property: StringLength(GameManifest.MaxDescriptionLength, ErrorMessage = "must be at most {1} characters long")]
    string? Description = null,

    [property: Description("How to update the game, from schema 2: steps GameDeck runs in order, starting with stop. Each is stop, start, delete: <files> or wait-for-log: <text>. Once the server has stopped, GameDeck makes an undo point of the world; a server that was not running stays off, and start and wait-for-log are left out. Without update, a server of the game cannot be updated from GameDeck.")]
    [property: Length(1, GameStep.MaxSteps, ErrorMessage = "must have from {1} to {2} steps")]
    IReadOnlyList<GameStep>? Update = null,

    [property: Description("How to back up a running server of the game without stopping it, from schema 3. Without backup, GameDeck stops the server while it backs up its world, and starts it again after.")]
    BackupManifest? Backup = null,

    [property: Description("Where the server keeps its RCON settings, from schema 4, which backup and whitelist use to send the game commands. In schema 3, backup has them.")]
    RconManifest? Rcon = null,

    [property: Description("How GameDeck manages the game's whitelist, from schema 4: minecraft, which lists the players the whitelist turned away, from the server's log, and lets them in with whitelist add over RCON. Needs rcon.")]
    [property: RegularExpression(GameManifest.WhitelistPattern, ErrorMessage = "must be minecraft, the one whitelist GameDeck knows")]
    string? Whitelist = null)
{
    /// <summary>The newest version of the schema this panel reads.</summary>
    public const int SchemaVersion = 4;

    /// <summary>The first version of the schema with <see cref="Update"/>.</summary>
    public const int UpdateSchemaVersion = 2;

    /// <summary>The first version of the schema with <see cref="Backup"/>.</summary>
    public const int BackupSchemaVersion = 3;

    /// <summary>The first version of the schema with <see cref="Rcon"/> and <see cref="Whitelist"/>, where backup's RCON settings moved to.</summary>
    public const int RconSchemaVersion = 4;

    public const string WhitelistPattern = "^minecraft$";

    public const string IdPattern = "^[a-z0-9]+(-[a-z0-9]+)*$";
    public const int MaxIdLength = 40;
    public const int MaxNameLength = 64;
    public const int MaxDescriptionLength = 300;

    /// <summary>
    /// The server's RCON settings, wherever the manifest's schema keeps them; null if it has
    /// none. A method, as the manifest's fields are its properties.
    /// </summary>
    public RconManifest? RconSettings() => Rcon ?? Backup?.Rcon;
}

/// <summary>Where a server of the game keeps its world, inside the server's data folder.</summary>
[Description("Where a server of the game keeps its world, inside the server's data folder.")]
public sealed record WorldManifest(
    [property: Description("The world's folder inside the server's data folder, such as world, or . for the data folder itself. Folders are separated by /, and none may be . or ..")]
    [property: RegularExpression(WorldManifest.FolderPattern, ErrorMessage = "must be a folder inside the server's data folder, such as world, or . for the data folder itself, with / between folders and none of them . or ..")]
    [property: StringLength(WorldManifest.MaxPathLength, MinimumLength = 1, ErrorMessage = "must be from {2} to {1} characters long")]
    string Folder,

    [property: Description("A file in the world's folder that shows a world is there, such as level.dat. * stands for any characters and ? for one, as in *.ksd.")]
    [property: RegularExpression(WorldManifest.MarkerPattern, ErrorMessage = "must be the name of a file in the world's folder, such as level.dat or *.ksd")]
    [property: StringLength(WorldManifest.MaxPathLength, MinimumLength = 1, ErrorMessage = "must be from {2} to {1} characters long")]
    string Marker)
{
    // One part of a path: not . or .., and none of / \ : or a control character.
    internal const string Part = @"(?!\.\.?(/|$))[^/\\:\x00-\x1f]+";

    /// <summary>A path inside the data folder that cannot lead out of it: . alone, or parts separated by /.</summary>
    public const string FolderPattern = @"^(\.|" + Part + "(/" + Part + ")*)$";

    /// <summary>A file name, which may hold * and ?.</summary>
    public const string MarkerPattern = "^" + Part + "$";

    public const int MaxPathLength = 200;
}

/// <summary>How to back up a running server of the game without stopping it: have the game hold its files still.</summary>
[Description("How to back up a running server of the game without stopping it: GameDeck has the game stop saving, save all it has, and save again once the world is backed up.")]
public sealed record BackupManifest(
    [property: Description("How the game is told to save, as GameDeck knows it: minecraft, which sends save-off, save-all flush and save-on over RCON. If the server cannot be reached, GameDeck stops it for the backup instead.")]
    [property: RegularExpression(BackupManifest.SavePattern, ErrorMessage = "must be minecraft, the one way GameDeck knows to have a game save")]
    string Save,

    [property: Description("Where the server keeps its RCON settings, in schema 3, which GameDeck reads before each backup. From schema 4, they are rcon, next to backup.")]
    RconManifest? Rcon = null)
{
    public const string SavePattern = "^minecraft$";
}

/// <summary>Where the server keeps its RCON settings: a file of key=value lines in its data folder, and the keys.</summary>
[Description("Where the server keeps its RCON settings: a file of key=value lines in the server's data folder, such as server.properties, and the keys in it.")]
public sealed record RconManifest(
    [property: Description("The file, in the server's data folder, such as server.properties. Folders are separated by /, and none may be . or ..")]
    [property: RegularExpression(RconManifest.SettingsPattern, ErrorMessage = "must be a file in the server's data folder, such as server.properties, with / between folders and none of them . or ..")]
    [property: StringLength(WorldManifest.MaxPathLength, MinimumLength = 1, ErrorMessage = "must be from {2} to {1} characters long")]
    string Settings,

    [property: Description("The key that says whether RCON is on, such as enable-rcon; GameDeck uses RCON only while it is true.")]
    [property: RegularExpression(RconManifest.KeyPattern, ErrorMessage = "must be a key of the settings file, such as enable-rcon")]
    [property: StringLength(RconManifest.MaxKeyLength, MinimumLength = 1, ErrorMessage = "must be from {2} to {1} characters long")]
    string Enabled,

    [property: Description("The key of the port RCON listens on in the server's container, such as rcon.port.")]
    [property: RegularExpression(RconManifest.KeyPattern, ErrorMessage = "must be a key of the settings file, such as rcon.port")]
    [property: StringLength(RconManifest.MaxKeyLength, MinimumLength = 1, ErrorMessage = "must be from {2} to {1} characters long")]
    string Port,

    [property: Description("The key of RCON's password, such as rcon.password.")]
    [property: RegularExpression(RconManifest.KeyPattern, ErrorMessage = "must be a key of the settings file, such as rcon.password")]
    [property: StringLength(RconManifest.MaxKeyLength, MinimumLength = 1, ErrorMessage = "must be from {2} to {1} characters long")]
    string Password)
{
    /// <summary>A file inside the data folder that cannot lead out of it: parts separated by /.</summary>
    public const string SettingsPattern = "^" + WorldManifest.Part + "(/" + WorldManifest.Part + ")*$";

    /// <summary>Letters, digits, dots, hyphens and underscores, starting with a letter or digit.</summary>
    public const string KeyPattern = "^[A-Za-z0-9][A-Za-z0-9._-]*$";

    public const int MaxKeyLength = 100;
}
