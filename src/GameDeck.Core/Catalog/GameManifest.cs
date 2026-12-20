using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace GameDeck.Core.Catalog;

/// <summary>
/// A game the panel knows, as the catalog describes it in a manifest: what it is called,
/// where a server of it keeps its world, and how to update it. Manifests are YAML, read by
/// <see cref="GameManifestReader"/>. The attributes are the rules both for that reader and
/// for schemas/game-manifest.schema.json, which <see cref="GameManifestSchema"/>
/// generates from these records. Their messages follow the field's name.
/// </summary>
[Description("A game that GameDeck knows: what it is called, where a server of it keeps its world, and how to update it.")]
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
    IReadOnlyList<GameStep>? Update = null)
{
    /// <summary>The newest version of the schema this panel reads.</summary>
    public const int SchemaVersion = 2;

    /// <summary>The first version of the schema with <see cref="Update"/>.</summary>
    public const int UpdateSchemaVersion = 2;

    public const string IdPattern = "^[a-z0-9]+(-[a-z0-9]+)*$";
    public const int MaxIdLength = 40;
    public const int MaxNameLength = 64;
    public const int MaxDescriptionLength = 300;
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
    private const string Part = @"(?!\.\.?(/|$))[^/\\:\x00-\x1f]+";

    /// <summary>A path inside the data folder that cannot lead out of it: . alone, or parts separated by /.</summary>
    public const string FolderPattern = @"^(\.|" + Part + "(/" + Part + ")*)$";

    /// <summary>A file name, which may hold * and ?.</summary>
    public const string MarkerPattern = "^" + Part + "$";

    public const int MaxPathLength = 200;
}
