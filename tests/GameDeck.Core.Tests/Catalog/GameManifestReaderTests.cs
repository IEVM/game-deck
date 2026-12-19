using GameDeck.Core.Catalog;
using GameDeck.Simulation.Catalog;

namespace GameDeck.Core.Tests.Catalog;

public sealed class GameManifestReaderTests
{
    private const string Minecraft = """
        schema: 1
        id: minecraft
        name: Minecraft
        world:
          folder: world
          marker: level.dat
        """;

    [Fact]
    public void Reads_a_manifest()
    {
        var read = GameManifestReader.Read(Minecraft + "\ndescription: Java Edition.\n");

        read.Value.ShouldBe(new GameManifest(1, "minecraft", "Minecraft", new WorldManifest("world", "level.dat"), "Java Edition."));
    }

    [Fact]
    public void Reads_the_samples()
    {
        var samples = SimulatedCatalogSource.Samples().ToDictionary(file => file.Name, file => GameManifestReader.Read(file.Text));

        samples.Keys.ShouldBe(["enshrouded.yaml", "minecraft.yaml"], ignoreOrder: true);
        samples["enshrouded.yaml"].Value.World.ShouldBe(new WorldManifest("savegame", "*.ksd"));
        samples["minecraft.yaml"].Value.Id.ShouldBe("minecraft");
    }

    [Theory]
    [InlineData("name: '1.21'", "1.21")]
    [InlineData("name: \"yes\"", "yes")]
    [InlineData("name: |-\n  Two\n  lines", "Two\nlines")]
    public void Quoted_values_are_text(string line, string name) =>
        GameManifestReader.Read(Replace("name: Minecraft", line)).Value.Name.ShouldBe(name);

    [Theory]
    [InlineData("name: 1.21", "name must be text; quote it if it looks like something else.")]
    [InlineData("name: true", "name must be text; quote it if it looks like something else.")]
    [InlineData("name:", "name is empty.")]
    [InlineData("name: ~", "name is empty.")]
    [InlineData("name: ''", "name must be from 1 to 64 characters long.")]
    [InlineData("schema: '1'", "schema must be a whole number.")]
    [InlineData("schema: 1.5", "schema must be a whole number.")]
    [InlineData("schema: 0", "schema must be from 1 to 1.")]
    [InlineData("id: Minecraft", "id must be lower-case letters and digits, with single hyphens between them, such as minecraft.")]
    [InlineData("id: mine--craft", "id must be lower-case letters and digits, with single hyphens between them, such as minecraft.")]
    [InlineData("id: ''", "id must be from 1 to 40 characters long.")]
    [InlineData("colour: green", "colour is not a field of a manifest, which has schema, id, name, world, description.")]
    public void Says_what_is_wrong_with_a_field(string line, string problem)
    {
        var key = line[..line.IndexOf(':', StringComparison.Ordinal)];
        var text = Minecraft.Contains(key + ":", StringComparison.Ordinal) ? Replace(Original(key), line) : Minecraft + "\n" + line;

        Refused(text).ShouldBe(problem);
    }

    [Fact]
    public void Says_when_a_field_needs_fields_of_its_own() =>
        Refused("schema: 1\nid: minecraft\nname: Minecraft\nworld: here\n").ShouldBe("world must be a mapping of fields, which has folder, marker.");

    [Fact]
    public void Says_everything_that_is_wrong_at_once()
    {
        var text = """
            schema: 1
            id: Minecraft
            world:
              folder: world
              maker: level.dat
            """;

        Refused(text).ShouldBe(
            "name is missing. world.maker is not a field of world, which has folder, marker. world.marker is missing.");
    }

    [Theory]
    [InlineData("world")]
    [InlineData(".")]
    [InlineData("saves/world one")]
    [InlineData(".hidden/world")]
    [InlineData("world..old")]
    public void Takes_a_folder_inside_the_data_folder(string folder) =>
        GameManifestReader.Read(Replace("folder: world", $"folder: '{folder}'")).Value.World.Folder.ShouldBe(folder);

    [Theory]
    [InlineData("..")]
    [InlineData("../world")]
    [InlineData("saves/../../world")]
    [InlineData("./world")]
    [InlineData("saves/./world")]
    [InlineData("/srv/world")]
    [InlineData("saves//world")]
    [InlineData("world/")]
    [InlineData("saves\\\\world")]
    [InlineData("C:world")]
    [InlineData("world\\tone")]
    public void Refuses_a_folder_that_could_lead_out_of_the_data_folder(string folder) =>
        Refused(Replace("folder: world", $"folder: \"{folder}\"")).ShouldStartWith("world.folder must be a folder inside the server's data folder");

    [Theory]
    [InlineData("level.dat", true)]
    [InlineData("*.ksd", true)]
    [InlineData("world?.dat", true)]
    [InlineData("region/r.0.0.mca", false)]
    [InlineData("..", false)]
    [InlineData(".", false)]
    public void Takes_a_file_name_as_marker(string marker, bool taken) =>
        GameManifestReader.Read(Replace("marker: level.dat", $"marker: '{marker}'")).Succeeded.ShouldBe(taken);

    [Fact]
    public void Refuses_a_manifest_for_a_newer_schema_whatever_else_it_says()
    {
        var read = GameManifestReader.Read("schema: 2\nid: minecraft\nsomething: new\n");

        read.Error!.Code.ShouldBe("catalog.newer-schema");
        read.Error.Message.ShouldBe(
            "It is written for version 2 of the manifest schema, and this GameDeck reads up to version 1. A newer GameDeck reads it.");
    }

    [Theory]
    [InlineData("", "It is empty.")]
    [InlineData("# Only a comment.", "It is empty.")]
    [InlineData("- minecraft", "It must be a mapping of fields, such as id: minecraft.")]
    [InlineData("minecraft", "It must be a mapping of fields, such as id: minecraft.")]
    public void Refuses_what_is_not_a_mapping(string text, string problem) =>
        Refused(text).ShouldBe(problem);

    [Theory]
    [InlineData("name: &name Minecraft\ndescription: *name", "Line 3: anchors (&name) are not allowed.")]
    [InlineData("name: !!str Minecraft", "Line 3: tags (!name) are not allowed.")]
    [InlineData("name: Minecraft\nname: Again", "Line 4: name is there twice.")]
    [InlineData("? [a, b]\n: c", "Line 3: a field's name must be plain text.")]
    [InlineData("name: Minecraft\n---\nname: Again", "Line 4: a manifest is one document, and a second starts here.")]
    public void Refuses_what_YAML_could_hide(string lines, string problem) =>
        Refused("schema: 1\nid: minecraft\n" + lines).ShouldBe(problem);

    [Fact]
    public void Says_where_YAML_cannot_be_read() =>
        Refused("schema: 1\nid: minecraft\nname: [Minecraft\n").ShouldBe("Line 4: While parsing a flow sequence, did not find expected ',' or ']'.");

    [Fact]
    public void Refuses_what_nests_too_deep() =>
        Refused("description: " + new string('[', 40) + new string(']', 40)).ShouldBe("Line 1: it nests deeper than 32 levels.");

    [Fact]
    public void Refuses_a_manifest_longer_than_any_needs()
    {
        var read = GameManifestReader.Read(Minecraft + "\n#" + new string('x', GameManifestReader.MaxLength));

        read.Error!.Message.ShouldBe("It is longer than 64 KiB, more than any manifest needs.");
    }

    private static string Refused(string text)
    {
        var read = GameManifestReader.Read(text);
        read.Error.ShouldNotBeNull();
        read.Error.Code.ShouldNotBe("catalog.newer-schema");
        return read.Error.Message;
    }

    private static string Original(string key) =>
        Minecraft.Split('\n').Single(line => line.TrimStart().StartsWith(key + ":", StringComparison.Ordinal)).Trim();

    private static string Replace(string original, string replacement)
    {
        Minecraft.ShouldContain(original);
        return Minecraft.Replace(original, replacement, StringComparison.Ordinal);
    }
}
