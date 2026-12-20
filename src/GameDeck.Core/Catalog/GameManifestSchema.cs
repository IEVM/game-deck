using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;

namespace GameDeck.Core.Catalog;

/// <summary>
/// The JSON Schema of manifests, generated from <see cref="GameManifest"/> and its
/// attributes, so it says what <see cref="GameManifestReader"/> accepts. Checked in as
/// schemas/game-manifest.schema.json, where the catalog's checks find it; a test
/// keeps that file as this makes it.
/// </summary>
public static class GameManifestSchema
{
    /// <summary>Where the schema is published.</summary>
    public const string Address = "https://raw.githubusercontent.com/IEVM/game-deck/main/schemas/game-manifest.schema.json";

    /// <summary>The schema as the published file holds it: indented by two spaces, with a line break at the end.</summary>
    public static string Text()
    {
        var schema = new JsonObject
        {
            ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
            ["$id"] = Address,
            ["title"] = "GameDeck game manifest",
        };
        foreach (var (name, value) in Generate().AsObject().ToList())
        {
            schema[name] = value?.DeepClone();
        }

        return schema.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n";
    }

    private static JsonNode Generate() => ManifestJson.Options.GetJsonSchemaAsNode(typeof(GameManifest), new JsonSchemaExporterOptions
    {
        TreatNullObliviousAsNonNullable = true,
        TransformSchemaNode = (context, node) =>
        {
            if (node is not JsonObject schema)
            {
                return node;
            }

            // A step has a form of its own, which its converter reads, so the exporter
            // cannot say what it looks like.
            if (context.TypeInfo.Type == typeof(IReadOnlyList<GameStep>))
            {
                schema["items"] = Step();
            }

            // A field's own attributes; the type's description for the manifest itself.
            var source = context.PropertyInfo is { } property ? property.AttributeProvider : context.Path.IsEmpty ? context.TypeInfo.Type : null;
            if (source is null)
            {
                return node;
            }

            foreach (var attribute in source.GetCustomAttributes(inherit: false))
            {
                switch (attribute)
                {
                    case DescriptionAttribute description:
                        schema["description"] = description.Description;
                        break;
                    case RegularExpressionAttribute expression:
                        schema["pattern"] = expression.Pattern;
                        break;
                    case StringLengthAttribute length:
                        if (length.MinimumLength > 0)
                        {
                            schema["minLength"] = length.MinimumLength;
                        }

                        schema["maxLength"] = length.MaximumLength;
                        break;
                    case LengthAttribute length:
                        schema["minItems"] = length.MinimumLength;
                        schema["maxItems"] = length.MaximumLength;
                        break;
                    case RangeAttribute range:
                        schema["minimum"] = Convert.ToInt32(range.Minimum, CultureInfo.InvariantCulture);
                        schema["maximum"] = Convert.ToInt32(range.Maximum, CultureInfo.InvariantCulture);
                        break;
                }
            }

            return schema;
        },
    });

    private static JsonObject Step() => new()
    {
        ["description"] = "A step of the update: stop, start, delete: <files> or wait-for-log: <text>.",
        ["oneOf"] = new JsonArray(
            new JsonObject
            {
                ["enum"] = new JsonArray(GameStep.Names[GameStepKind.Stop], GameStep.Names[GameStepKind.Start]),
                ["description"] = "stop stops the server, if it runs, and GameDeck then makes an undo point of the world; start starts it again, if it ran before the update.",
            },
            Step(
                GameStepKind.Delete,
                "Deletes the files inside the server's data folder that this names, such as steamapps/appmanifest_*.acf: folders separated by /, none of them . or .., then a file name, in which * stands for any characters and ? for one. Only files, never folders.",
                GameStep.FilesPattern),
            Step(
                GameStepKind.WaitForLog,
                "Waits until the server's log has a line holding this text, as written, such as Server is ready.",
                GameStep.LogTextPattern)),
    };

    private static JsonObject Step(GameStepKind kind, string description, string pattern)
    {
        var name = GameStep.Names[kind];
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                [name] = new JsonObject
                {
                    ["type"] = "string",
                    ["description"] = description,
                    ["pattern"] = pattern,
                    ["minLength"] = 1,
                    ["maxLength"] = GameStep.MaxTextLength,
                },
            },
            ["required"] = new JsonArray(name),
            ["additionalProperties"] = false,
        };
    }
}
