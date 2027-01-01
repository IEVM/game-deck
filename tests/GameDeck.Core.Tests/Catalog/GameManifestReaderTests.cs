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

    // How Minecraft is backed up while it runs, for a manifest of schema 3.
    private const string Backup = """

        backup:
          save: minecraft
          rcon:
            settings: server.properties
            enabled: enable-rcon
            port: rcon.port
            password: rcon.password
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
        var samples = SampleCatalog.Manifests().ToDictionary(file => file.Name, file => GameManifestReader.Read(file.Text));

        samples.Keys.ShouldBe(["enshrouded.yaml", "minecraft.yaml"], ignoreOrder: true);
        samples["enshrouded.yaml"].Value.World.ShouldBe(new WorldManifest("savegame", "*.ksd"));
        samples["enshrouded.yaml"].Value.Update.ShouldBe([
            new GameStep(GameStepKind.Stop),
            new GameStep(GameStepKind.Delete, "steamapps/appmanifest_*.acf"),
            new GameStep(GameStepKind.Delete, "enshrouded_server.exe"),
            new GameStep(GameStepKind.Start),
            new GameStep(GameStepKind.WaitForLog, "[Session] 'HostOnline' (up)!"),
        ]);
        samples["minecraft.yaml"].Value.Backup.ShouldBe(new BackupManifest(
            "minecraft", new RconManifest("server.properties", "enable-rcon", "rcon.port", "rcon.password")));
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
    [InlineData("schema: 0", "schema must be from 1 to 3.")]
    [InlineData("id: Minecraft", "id must be lower-case letters and digits, with single hyphens between them, such as minecraft.")]
    [InlineData("id: mine--craft", "id must be lower-case letters and digits, with single hyphens between them, such as minecraft.")]
    [InlineData("id: ''", "id must be from 1 to 40 characters long.")]
    [InlineData("colour: green", "colour is not a field of a manifest, which has schema, id, name, world, description, update, backup.")]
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
        var read = GameManifestReader.Read("schema: 99\nid: minecraft\nsomething: new\n");

        read.Error!.Code.ShouldBe("catalog.newer-schema");
        read.Error.Message.ShouldBe(
            $"It is written for version 99 of the manifest schema, and this GameDeck reads up to version {GameManifest.SchemaVersion}. A newer GameDeck reads it.");
    }

    [Fact]
    public void Reads_the_steps_of_an_update()
    {
        var read = GameManifestReader.Read(Updated("""
              - stop
              - delete: steamapps/appmanifest_*.acf
              - start
              - wait-for-log: "Server is ready"
            """));

        read.Value.Update.ShouldBe(
        [
            new GameStep(GameStepKind.Stop),
            new GameStep(GameStepKind.Delete, "steamapps/appmanifest_*.acf"),
            new GameStep(GameStepKind.Start),
            new GameStep(GameStepKind.WaitForLog, "Server is ready"),
        ]);
    }

    [Fact]
    public void Takes_a_manifest_without_an_update() =>
        GameManifestReader.Read(Minecraft.Replace("schema: 1", "schema: 2", StringComparison.Ordinal)).Value.Update.ShouldBeNull();

    [Theory]
    [InlineData("  - stop\n  - restart", "update[1] must be stop, start, or a mapping of delete or wait-for-log to its text, such as delete: steamapps/appmanifest_*.acf.")]
    [InlineData("  - stop\n  - delete: 5", "update[1] must be stop, start, or a mapping of delete or wait-for-log to its text, such as delete: steamapps/appmanifest_*.acf.")]
    [InlineData("  - stop\n  - delete: a.acf\n    start: now", "update[1] must be stop, start, or a mapping of delete or wait-for-log to its text, such as delete: steamapps/appmanifest_*.acf.")]
    [InlineData("  - start\n  - stop", "update must start with stop, so the panel can make an undo point of the world before anything changes.")]
    [InlineData("  - stop\n  - wait-for-log: ready\n  - start", "update[1] wait-for-log must come after a start, as only a running server writes to its log.")]
    [InlineData("  - stop\n  - start\n  - stop\n  - wait-for-log: ready", "update[3] wait-for-log must come after a start, as only a running server writes to its log.")]
    [InlineData("  - stop\n  - start\n  - wait-for-log: \"ready\\tnow\"", "update[2] wait-for-log must be the text of a log line, or part of one, on one line, from 1 to 200 characters long.")]
    public void Says_what_is_wrong_with_an_update(string steps, string problem) =>
        Refused(Updated(steps)).ShouldBe(problem);

    [Theory]
    [InlineData("update: stop", "update must be a list of steps, each stop, start, or a mapping of delete or wait-for-log to its text, such as delete: steamapps/appmanifest_*.acf.")]
    [InlineData("update: []", "update must have from 1 to 20 steps.")]
    public void Says_when_an_update_is_not_a_list_of_steps(string line, string problem) =>
        Refused(Minecraft.Replace("schema: 1", "schema: 2", StringComparison.Ordinal) + "\n" + line).ShouldBe(problem);

    [Fact]
    public void Refuses_an_update_in_a_manifest_for_schema_1() =>
        Refused(Minecraft + "\nupdate:\n  - stop\n").ShouldBe("update needs schema: 2 or later, so a GameDeck too old for it says so.");

    [Fact]
    public void Reads_how_to_back_up_a_running_server() =>
        GameManifestReader.Read(Schema3(Minecraft) + Backup).Value.Backup.ShouldBe(
            new BackupManifest("minecraft", new RconManifest("server.properties", "enable-rcon", "rcon.port", "rcon.password")));

    [Fact]
    public void Refuses_a_backup_in_a_manifest_for_an_older_schema() =>
        Refused(Replace("schema: 1", "schema: 2") + Backup).ShouldBe("backup needs schema: 3 or later, so a GameDeck too old for it says so.");

    [Theory]
    [InlineData("save: minecraft", "save: paper", "backup.save must be minecraft, the one way GameDeck knows to have a game save.")]
    [InlineData("settings: server.properties", "settings: ../server.properties", "backup.rcon.settings must be a file in the server's data folder, such as server.properties, with / between folders and none of them . or ...")]
    [InlineData("settings: server.properties", "settings: '.'", "backup.rcon.settings must be a file in the server's data folder, such as server.properties, with / between folders and none of them . or ...")]
    [InlineData("port: rcon.port", "port: 'rcon port'", "backup.rcon.port must be a key of the settings file, such as rcon.port.")]
    [InlineData("password: rcon.password", "password: 25575", "backup.rcon.password must be text; quote it if it looks like something else.")]
    public void Says_what_is_wrong_with_a_backup(string line, string wrong, string problem) =>
        Refused(Schema3(Minecraft) + Backup.Replace(line, wrong, StringComparison.Ordinal)).ShouldBe(problem);

    [Fact]
    public void A_backup_needs_the_rcon_settings() =>
        Refused(Schema3(Minecraft) + "\nbackup:\n  save: minecraft\n").ShouldBe("backup.rcon is missing.");

    [Theory]
    [InlineData("steamapps/appmanifest_*.acf", true)]
    [InlineData("server.jar", true)]
    [InlineData("logs/*.log.gz", true)]
    [InlineData("libraries/net/old?.jar", true)]
    [InlineData("../server.jar", false)]
    [InlineData("/srv/server.jar", false)]
    [InlineData("steam*/appmanifest.acf", false)]
    [InlineData("steamapps/", false)]
    [InlineData("steamapps/..", false)]
    [InlineData("./server.jar", false)]
    [InlineData("C:server.jar", false)]
    public void Deletes_only_files_inside_the_data_folder(string files, bool taken) =>
        GameManifestReader.Read(Updated($"  - stop\n  - delete: '{files}'")).Succeeded.ShouldBe(taken);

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

    // Minecraft, as written for schema 2, with these steps as its update.
    private static string Updated(string steps) =>
        Minecraft.Replace("schema: 1", "schema: 2", StringComparison.Ordinal) + "\nupdate:\n" + steps.TrimEnd() + "\n";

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

    private static string Schema3(string manifest) => manifest.Replace("schema: 1", "schema: 3", StringComparison.Ordinal);
}
