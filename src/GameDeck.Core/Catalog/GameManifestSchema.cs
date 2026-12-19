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
                    case RangeAttribute range:
                        schema["minimum"] = Convert.ToInt32(range.Minimum, CultureInfo.InvariantCulture);
                        schema["maximum"] = Convert.ToInt32(range.Maximum, CultureInfo.InvariantCulture);
                        break;
                }
            }

            return schema;
        },
    });
}
