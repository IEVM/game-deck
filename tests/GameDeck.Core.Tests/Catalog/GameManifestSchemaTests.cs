using System.Text.Json.Nodes;
using GameDeck.Core.Catalog;
using GameDeck.Testing;

namespace GameDeck.Core.Tests.Catalog;

public sealed class GameManifestSchemaTests
{
    private const string Published = "schemas/game-manifest.schema.json";

    [Fact]
    public void The_published_schema_is_the_one_the_records_make()
    {
        var path = Repository.File(Published);
        if (Environment.GetEnvironmentVariable("GAMEDECK_WRITE_SCHEMA") == "1")
        {
            File.WriteAllText(path, GameManifestSchema.Text());
        }

        File.ReadAllText(path).ShouldBe(GameManifestSchema.Text(), $"Run the tests with GAMEDECK_WRITE_SCHEMA=1 to write {Published} anew.");
    }

    [Fact]
    public void Has_the_rules_of_the_reader()
    {
        var schema = JsonNode.Parse(GameManifestSchema.Text())!;

        schema["$id"]!.GetValue<string>().ShouldBe(GameManifestSchema.Address);
        schema["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
        schema["required"]!.AsArray().Select(name => name!.GetValue<string>()).ShouldBe(["schema", "id", "name", "world"]);
        schema["properties"]!["schema"]!["maximum"]!.GetValue<int>().ShouldBe(GameManifest.SchemaVersion);
        schema["properties"]!["id"]!["pattern"]!.GetValue<string>().ShouldBe(GameManifest.IdPattern);

        var world = schema["properties"]!["world"]!;
        world["additionalProperties"]!.GetValue<bool>().ShouldBeFalse();
        world["required"]!.AsArray().Select(name => name!.GetValue<string>()).ShouldBe(["folder", "marker"]);
        world["properties"]!["folder"]!["pattern"]!.GetValue<string>().ShouldBe(WorldManifest.FolderPattern);
        world["description"]!.GetValue<string>().ShouldBe("Where a server of the game keeps its world.");

        var update = schema["properties"]!["update"]!;
        update["maxItems"]!.GetValue<int>().ShouldBe(GameStep.MaxSteps);
        var steps = update["items"]!["oneOf"]!.AsArray();
        steps[0]!["enum"]!.AsArray().Select(name => name!.GetValue<string>()).ShouldBe(["stop", "start"]);
        steps[1]!["properties"]!["delete"]!["pattern"]!.GetValue<string>().ShouldBe(GameStep.FilesPattern);
        steps[2]!["properties"]!["wait-for-log"]!["pattern"]!.GetValue<string>().ShouldBe(GameStep.LogTextPattern);
    }
}
