using System.Globalization;
using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Core.Backups;
using GameDeck.Core.Capacity;
using GameDeck.Core.Catalog;
using GameDeck.Core.Combinations;
using GameDeck.Core.Containers;
using GameDeck.Core.GameData;
using GameDeck.Core.Servers;
using GameDeck.Playground.Accounts;
using GameDeck.Simulation.Catalog;
using GameDeck.Simulation.Containers;
using GameDeck.Simulation.GameData;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Playground.Servers;

/// <summary>
/// The containers the playground's host starts with, some with a few lines of log, and the
/// servers the owner has made of them: two running, two stopped, one slow to stop, one
/// whose container is gone, and a container that is not a server. The sample friend may do
/// a little more with some servers than with others. The host has 32 GiB, and with
/// Minecraft and Enshrouded running, Palworld does not fit; Valheim would, but shares the
/// exclusive group Survival with Enshrouded. Each game uses about what it would on a real
/// host, and Enshrouded is held to 2 cores, which it wants more of. Of the quick
/// combinations, Weekend fits and the sample friend may switch to it; Big night does not
/// fit; All off stops everything. The catalog in use is the sample one, downloaded and put
/// in use as the owner would. In the game data folder, Minecraft's world is where its game
/// keeps it, with undo points from a day and from three days before, and RCON on, so it
/// is backed up while it runs; it was last backed up 9 days before, which its card says
/// once there is a backup destination. Its whitelist turned away two players, whom the
/// owner can let in. Enshrouded has not
/// saved one yet, and Valheim's data folder is set without a
/// game, which the sample catalog does not have. A newer catalog version waits for the
/// owner: it adds Valheim, changes Minecraft's description, and drops Enshrouded, which a
/// server runs.
/// </summary>
internal static class SampleServers
{
    private const string Valheim = """
        # Valheim's dedicated server, as the lloesche/valheim-server image runs it. The
        # server's data folder is the one the image keeps at /config.
        schema: 1
        id: valheim
        name: Valheim
        description: The dedicated server, in the lloesche/valheim-server image.
        world:
          folder: worlds_local
          marker: "*.db"

        """;

    public static async Task CreateAsync(IServiceProvider services)
    {
        var containers = services.GetRequiredService<SimulatedContainerRuntime>();
        containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server:java21")
        {
            State = ContainerState.Running,
            StartLog = ["[Server thread/INFO]: Preparing level \"world\"", "[Server thread/INFO]: Done (4.215s)! For help, type \"help\""],
            ComposeProject = "minecraft",
            ComposeConfigFiles = "/srv/minecraft/compose.yaml",
            Memory = MemorySize.FromGibibytes(4.5m),
            Cpu = 1.2,
        });
        containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server")
        {
            Memory = MemorySize.FromGibibytes(3),
            Cpu = 1,
        });
        containers.Add(new SimulatedContainer("palworld", "thijsvanloef/palworld-server-docker")
        {
            Memory = MemorySize.FromGibibytes(10),
            Cpu = 2,
        });
        containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = ContainerState.Running,
            StopDuration = TimeSpan.FromSeconds(20),
            StartLog = ["[Session] 'HostOnline' (up)!"],
            Memory = MemorySize.FromGibibytes(12),
            Cpu = 2.5,
            CpuLimit = 2,
        });
        containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin")
        {
            State = ContainerState.Running,
            Memory = MemorySize.FromGibibytes(1.5m),
            Cpu = 0.3,
        });
        // Not offered as a server: the panel leaves its own containers alone.
        containers.Add(new SimulatedContainer("gamedeck-panel-1", "ghcr.io/ievm/game-deck:latest")
        {
            State = ContainerState.Running,
            ComposeProject = "gamedeck",
            IsPartOfGameDeck = true,
            Memory = MemorySize.FromMebibytes(256),
            Cpu = 0.05,
        });

        foreach (var line in (string[])[
            "[Server thread/INFO]: Starting minecraft server version 1.21.4",
            "[Server thread/INFO]: Preparing level \"world\"",
            "[Server thread/INFO]: Preparing spawn area: 100%",
            "[Server thread/INFO]: Done (4.215s)! For help, type \"help\"",
            "[Server thread/INFO]: anna joined the game",
        ])
        {
            containers.WriteLog("minecraft", line);
        }

        containers.WriteLog("enshrouded", "[Session] 'HostOnline' (up)!");

        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var owner = await users.FindByNameAsync(SampleAccounts.OwnerName)
            ?? throw new InvalidOperationException("Create the sample accounts before the sample servers.");
        var friend = await users.FindByNameAsync(SampleAccounts.FriendName)
            ?? throw new InvalidOperationException("Create the sample accounts before the sample servers.");
        var servers = scope.ServiceProvider.GetRequiredService<ServerManagement>();
        var access = scope.ServiceProvider.GetRequiredService<ServerAccess>();
        var capacity = scope.ServiceProvider.GetRequiredService<ServerCapacity>();
        var asOwner = Actor.ForUser(owner.UserId);
        var ids = new Dictionary<string, ServerId>();

        foreach (var (name, containerName, friendMay, plannedGibibytes, group) in new (string, string, ServerPermissions, int?, string?)[]
        {
            ("Minecraft", "minecraft", ServerPermissions.Start | ServerPermissions.Logs, 6, null),
            ("Valheim", "valheim", ServerPermissions.Start, 4, "Survival"),
            ("Enshrouded", "enshrouded", ServerPermissions.All, 16, "Survival"),
            ("Palworld", "palworld", ServerPermissions.Start, 12, null),
            ("Terraria", "terraria", ServerPermissions.None, null, null),
        })
        {
            var adopted = await servers.AdoptAsync(asOwner, name, containerName);
            if (!adopted.Succeeded)
            {
                throw new InvalidOperationException($"Could not add the sample server {name}: {adopted.Error.Message}");
            }

            var granted = await access.SetAsync(asOwner, friend.UserId, adopted.Value.Id, friendMay);
            if (!granted.Succeeded)
            {
                throw new InvalidOperationException($"Could not grant the sample friend permissions on {name}: {granted.Error.Message}");
            }

            var planned = await capacity.PlanForAsync(asOwner, adopted.Value.Id, plannedGibibytes is { } gibibytes ? MemorySize.FromGibibytes(gibibytes) : null);
            if (!planned.Succeeded)
            {
                throw new InvalidOperationException($"Could not plan the RAM of {name}: {planned.Error.Message}");
            }

            var grouped = await capacity.SetExclusiveGroupAsync(asOwner, adopted.Value.Id, group);
            if (!grouped.Succeeded)
            {
                throw new InvalidOperationException($"Could not put {name} in its exclusive group: {grouped.Error.Message}");
            }

            ids[name] = adopted.Value.Id;
        }

        var files = services.GetRequiredService<SimulatedGameFiles>();
        files.AddFile("minecraft/data/world/level.dat", 180L * 1024 * 1024);
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        foreach (var (daysAgo, size) in (ReadOnlySpan<(int, long)>)[(1, 176L * 1024 * 1024), (3, 151L * 1024 * 1024)])
        {
            files.AddFile(string.Create(CultureInfo.InvariantCulture, $"minecraft/data/world.backup-{now.AddDays(-daysAgo):yyyyMMdd-HHmmss}/level.dat"), size);
        }

        // Backed up so long ago that its card says so, once there is a destination.
        await services.GetRequiredService<INewestBackupStore>().RecordAsync(ids["Minecraft"], now.AddDays(-9));

        files.AddFile("minecraft/data/server.properties", "enable-rcon=true\nrcon.port=25575\nrcon.password=made up by the image\n");
        services.GetRequiredService<SimulatedRcon>().Listen("minecraft", 25575, "made up by the image", "minecraft/data/whitelist.json");

        // Its whitelist turned away two players, and Steve, whom it lets in since.
        files.AddFile("minecraft/data/whitelist.json", """[{"uuid":"8667ba71-b85a-4004-af54-457a9734eed7","name":"Steve"}]""");
        foreach (var (player, address) in (ReadOnlySpan<(string, string)>)[("Steve", "10.0.0.4:50211"), ("Pixel_Fox", "10.0.0.7:50273"), ("oakleaf", "10.0.0.8:50311"), ("Pixel_Fox", "10.0.0.7:50290")])
        {
            containers.WriteLog("minecraft", $"[Server thread/INFO]: {player} (/{address}) lost connection: You are not white-listed on this server!");
        }

        files.AddFolder("enshrouded/data/savegame");
        files.AddFile("enshrouded/data/enshrouded_server.json");
        files.AddFile("enshrouded/data/enshrouded_server.exe");
        files.AddFile("enshrouded/data/steamapps/appmanifest_2278520.acf");
        files.AddFolder("valheim/data/worlds_local");
        files.AddFolder("palworld/data");

        var catalog = services.GetRequiredService<SimulatedCatalogFeed>()
            .Publish("2026.12.19.1", SampleCatalog.Manifests(), "Minecraft and Enshrouded.");
        var downloaded = await services.GetRequiredService<CatalogDownloads>().RefreshAsync();
        var used = downloaded.Succeeded
            ? await scope.ServiceProvider.GetRequiredService<CatalogVersions>().UseAsync(asOwner, catalog.Version)
            : downloaded;
        if (!used.Succeeded)
        {
            throw new InvalidOperationException($"Could not use the sample catalog: {used.Error.Message}");
        }

        var games = scope.ServiceProvider.GetRequiredService<ServerGames>();
        foreach (var (name, game, folder) in new (string, string?, string)[]
        {
            ("Minecraft", "minecraft", "minecraft/data"),
            ("Enshrouded", "enshrouded", "enshrouded/data"),
            ("Valheim", null, "valheim/data"),
        })
        {
            var set = await games.SetAsync(asOwner, ids[name], game, folder);
            if (!set.Succeeded)
            {
                throw new InvalidOperationException($"Could not set the game of {name}: {set.Error.Message}");
            }
        }

        var minecraft = SampleCatalog.Manifests().Single(file => file.Name == "minecraft.yaml");
        services.GetRequiredService<SimulatedCatalogFeed>().Publish(
            "2026.12.20.1",
            [
                minecraft with { Text = minecraft.Text.Replace("in the itzg/minecraft-server image.", "with or without mods, in the itzg/minecraft-server image.", StringComparison.Ordinal) },
                new CatalogFile("valheim.yaml", Valheim),
            ],
            "Adds Valheim.\n\nMinecraft's description says the image runs modded servers too.\n\nEnshrouded is gone for now.");
        var waits = await services.GetRequiredService<CatalogDownloads>().RefreshAsync();
        if (!waits.Succeeded)
        {
            throw new InvalidOperationException($"Could not download the newer sample catalog: {waits.Error.Message}");
        }

        var combinations = scope.ServiceProvider.GetRequiredService<ServerCombinations>();
        foreach (var (name, members) in new (string, string[])[]
        {
            ("Weekend", ["Minecraft", "Valheim"]),
            ("Big night", ["Palworld", "Enshrouded"]),
            ("All off", []),
        })
        {
            var added = await combinations.AddAsync(asOwner, name, [.. members.Select(member => ids[member])]);
            if (!added.Succeeded)
            {
                throw new InvalidOperationException($"Could not add the sample combination {name}: {added.Error.Message}");
            }
        }
    }
}
