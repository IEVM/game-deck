using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace GameDeck.Core.Catalog;

/// <summary>
/// Reads a manifest: YAML as plain as JSON, one document of mappings, lists and values,
/// without anchors, aliases or tags, so a manifest says what it means where it says it and
/// cannot grow when read. Values follow YAML 1.2's core schema: unquoted true, false, null,
/// ~ and numbers are what they look like, and anything else is text. A manifest must have
/// exactly the fields of <see cref="GameManifest"/>, within its rules, and its update's
/// steps must be ones the panel can run (<see cref="GameStep.Problems"/>); it says which
/// version of the schema it is written for, and one newer than this panel reads is refused
/// as such.
/// </summary>
public static partial class GameManifestReader
{
    /// <summary>The most characters a manifest may have.</summary>
    public const int MaxLength = 64 * 1024;

    // Deeper than any manifest needs, and shallow enough for the stack.
    private const int MaxDepth = 32;

    public static Result<GameManifest> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxLength)
        {
            return CatalogErrors.TooLong;
        }

        JsonNode? document;
        try
        {
            document = Parse(text);
        }
        catch (ManifestException exception)
        {
            return CatalogErrors.Invalid([exception.Message]);
        }
        catch (YamlException exception)
        {
            return CatalogErrors.Invalid([$"Line {exception.Start.Line}: {Unlocated(exception.Message)}"]);
        }

        if (document is not JsonObject fields)
        {
            return CatalogErrors.Invalid(["It must be a mapping of fields, such as id: minecraft."]);
        }

        // Read first: a newer schema may have other fields.
        if (fields["schema"] is JsonValue schema && schema.TryGetValue(out long version) && version > GameManifest.SchemaVersion)
        {
            return CatalogErrors.Newer((int)Math.Min(version, int.MaxValue));
        }

        var problems = new List<string>();
        Check(fields, ManifestJson.Options.GetTypeInfo<GameManifest>(), "", problems);
        if (problems.Count > 0)
        {
            return CatalogErrors.Invalid(problems);
        }

        var manifest = fields.Deserialize<GameManifest>(ManifestJson.Options)!;
        Validate(manifest, "", problems);
        if (manifest.Update is not null && manifest.Schema < GameManifest.UpdateSchemaVersion)
        {
            problems.Add($"update needs schema: {GameManifest.UpdateSchemaVersion} or later, so a GameDeck too old for it says so.");
        }

        if (manifest.Backup is not null && manifest.Schema < GameManifest.BackupSchemaVersion)
        {
            problems.Add($"backup needs schema: {GameManifest.BackupSchemaVersion} or later, so a GameDeck too old for it says so.");
        }

        CheckRcon(manifest, problems);

        return problems.Count > 0 ? CatalogErrors.Invalid(problems) : manifest;
    }

    // Schema 4 moved backup's RCON settings to the top level, where the whitelist uses them too.
    private static void CheckRcon(GameManifest manifest, List<string> problems)
    {
        const int Version = GameManifest.RconSchemaVersion;
        if (manifest.Schema < Version)
        {
            if (manifest.Rcon is not null)
            {
                problems.Add($"rcon needs schema: {Version} or later, so a GameDeck too old for it says so; before, backup has it, as backup.rcon.");
            }

            if (manifest.Whitelist is not null)
            {
                problems.Add($"whitelist needs schema: {Version} or later, so a GameDeck too old for it says so.");
            }

            if (manifest.Backup is { Rcon: null })
            {
                problems.Add($"backup.rcon is missing: before schema: {Version}, backup has the RCON settings, to tell the game to save.");
            }

            return;
        }

        if (manifest.Backup is { Rcon: not null })
        {
            problems.Add($"backup.rcon is rcon from schema: {Version}, next to backup, where whitelist uses it too.");
        }
        else if (manifest.Backup is not null && manifest.Rcon is null)
        {
            problems.Add("backup needs rcon, to tell the game to save.");
        }

        if (manifest.Whitelist is not null && manifest.Rcon is null)
        {
            problems.Add("whitelist needs rcon, to let players in.");
        }
    }

    private static JsonNode? Parse(string text)
    {
        var parser = new Parser(new StringReader(text));
        parser.Consume<StreamStart>();
        if (parser.Accept<StreamEnd>(out _))
        {
            throw new ManifestException("It is empty.");
        }

        parser.Consume<DocumentStart>();
        var document = Node(parser, 0);
        parser.Consume<DocumentEnd>();
        if (parser.Accept<DocumentStart>(out var next))
        {
            throw new ManifestException($"Line {next.Start.Line}: a manifest is one document, and a second starts here.");
        }

        return document;
    }

    private static JsonNode? Node(IParser parser, int depth)
    {
        var current = parser.Current ?? throw new ManifestException("It ends early.");
        if (depth > MaxDepth)
        {
            throw new ManifestException($"Line {current.Start.Line}: it nests deeper than {MaxDepth} levels.");
        }

        switch (current)
        {
            case AnchorAlias:
                throw new ManifestException($"Line {current.Start.Line}: aliases (*name) are not allowed; write the value out.");
            case NodeEvent { Anchor.IsEmpty: false }:
                throw new ManifestException($"Line {current.Start.Line}: anchors (&name) are not allowed.");
            case NodeEvent { Tag.IsEmpty: false }:
                throw new ManifestException($"Line {current.Start.Line}: tags (!name) are not allowed.");
            case Scalar scalar:
                parser.MoveNext();
                return Value(scalar);
            case SequenceStart:
                {
                    parser.MoveNext();
                    var list = new JsonArray();
                    while (!parser.TryConsume<SequenceEnd>(out _))
                    {
                        list.Add(Node(parser, depth + 1));
                    }

                    return list;
                }

            case MappingStart:
                {
                    parser.MoveNext();
                    var mapping = new JsonObject();
                    while (!parser.TryConsume<MappingEnd>(out _))
                    {
                        if (parser.Current is not Scalar { Anchor.IsEmpty: true, Tag.IsEmpty: true } key)
                        {
                            throw new ManifestException($"Line {parser.Current?.Start.Line}: a field's name must be plain text.");
                        }

                        parser.MoveNext();
                        if (mapping.ContainsKey(key.Value))
                        {
                            throw new ManifestException($"Line {key.Start.Line}: {key.Value} is there twice.");
                        }

                        mapping[key.Value] = Node(parser, depth + 1);
                    }

                    return mapping;
                }

            default:
                throw new ManifestException($"Line {current.Start.Line}: unexpected {current.GetType().Name}.");
        }
    }

    // YAML 1.2's core schema, for unquoted values; quoted ones are always text.
    private static JsonValue? Value(Scalar scalar)
    {
        var text = scalar.Value;
        if (scalar.Style != ScalarStyle.Plain)
        {
            return JsonValue.Create(text);
        }

        return text switch
        {
            "" or "~" or "null" or "Null" or "NULL" => null,
            "true" or "True" or "TRUE" => JsonValue.Create(true),
            "false" or "False" or "FALSE" => JsonValue.Create(false),
            _ when Integer().IsMatch(text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) => JsonValue.Create(whole),
            _ when Fraction().IsMatch(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) => JsonValue.Create(number),
            _ => JsonValue.Create(text),
        };
    }

    /// <summary>Whether the fields are those of the record, each of the kind it needs: the reasons, said for a person, if not.</summary>
    private static void Check(JsonObject fields, JsonTypeInfo type, string path, List<string> problems)
    {
        var known = type.Properties.ToDictionary(property => property.Name, StringComparer.Ordinal);
        foreach (var (name, _) in fields)
        {
            if (!known.ContainsKey(name))
            {
                problems.Add($"{Field(path, name)} is not a field of {(path.Length == 0 ? "a manifest" : path)}, which has {Names(known.Keys)}.");
            }
        }

        foreach (var property in type.Properties)
        {
            var field = Field(path, property.Name);
            var value = fields.TryGetPropertyValue(property.Name, out var given) ? given : null;
            var optional = property.AssociatedParameter is { HasDefaultValue: true };
            if (value is null)
            {
                if (!fields.ContainsKey(property.Name) && !optional)
                {
                    problems.Add($"{field} is missing.");
                }
                else if (fields.ContainsKey(property.Name) && property.AssociatedParameter is { IsNullable: false })
                {
                    problems.Add($"{field} is empty.");
                }

                continue;
            }

            var kind = Kind(property.PropertyType);
            switch (kind)
            {
                case "text" when value.GetValueKind() != JsonValueKind.String:
                    problems.Add($"{field} must be text; quote it if it looks like something else.");
                    break;
                case "a whole number" when !IsWhole(value):
                    problems.Add($"{field} must be a whole number.");
                    break;
                case "fields" when value is not JsonObject:
                    problems.Add($"{field} must be a mapping of fields, which has {Names(ManifestJson.Options.GetTypeInfo(property.PropertyType).Properties.Select(inner => inner.Name))}.");
                    break;
                case "fields":
                    Check((JsonObject)value, ManifestJson.Options.GetTypeInfo(property.PropertyType), field, problems);
                    break;
                case "steps" when value is not JsonArray:
                    problems.Add($"{field} must be a list of steps, each {GameStep.Forms}.");
                    break;
                case "steps":
                    var steps = (JsonArray)value;
                    for (var index = 0; index < steps.Count; index++)
                    {
                        if (GameStep.FromNode(steps[index]) is null)
                        {
                            problems.Add($"{field}[{index}] must be {GameStep.Forms}.");
                        }
                    }

                    break;
            }
        }
    }

    private static bool IsWhole(JsonNode value) =>
        value is JsonValue number && number.TryGetValue<long>(out var whole) && whole is >= int.MinValue and <= int.MaxValue;

    private static string Kind(Type type) =>
        type == typeof(string) ? "text"
        : type == typeof(int) ? "a whole number"
        : type == typeof(IReadOnlyList<GameStep>) ? "steps"
        : type.IsClass && type.Namespace == typeof(GameManifest).Namespace ? "fields"
        : throw new NotSupportedException($"Manifests have no fields of type {type}.");

    /// <summary>The rules of each record's attributes, with the field's name before each message.</summary>
    private static void Validate(object record, string path, List<string> problems)
    {
        var type = ManifestJson.Options.GetTypeInfo(record.GetType());
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(record, new ValidationContext(record), results, validateAllProperties: true);
        foreach (var result in results)
        {
            var member = result.MemberNames.Single();
            var name = type.Properties.Single(property => property.AttributeProvider is System.Reflection.PropertyInfo info && info.Name == member).Name;
            problems.Add($"{Field(path, name)} {result.ErrorMessage}.");
        }

        foreach (var property in type.Properties)
        {
            switch (Kind(property.PropertyType), property.Get!(record))
            {
                case ("fields", { } inner):
                    Validate(inner, Field(path, property.Name), problems);
                    break;
                case ("steps", IReadOnlyList<GameStep> steps):
                    problems.AddRange(GameStep.Problems(steps, Field(path, property.Name)));
                    break;
            }
        }
    }

    private static string Field(string path, string name) => path.Length == 0 ? name : $"{path}.{name}";

    private static string Names(IEnumerable<string> names) => string.Join(", ", names);

    // YamlDotNet starts its messages with where it went wrong, which the line says already.
    private static string Unlocated(string message) => Location().Replace(message, "");

    [GeneratedRegex(@"^[-+]?[0-9]+$")]
    private static partial Regex Integer();

    [GeneratedRegex(@"^[-+]?(\.[0-9]+|[0-9]+(\.[0-9]*)?)([eE][-+]?[0-9]+)?$")]
    private static partial Regex Fraction();

    [GeneratedRegex(@"^\(Line: \d+, Col: \d+, Idx: \d+\) - \(Line: \d+, Col: \d+, Idx: \d+\): ")]
    private static partial Regex Location();

    private sealed class ManifestException(string message) : Exception(message);
}
