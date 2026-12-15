using GameDeck.Core;
using GameDeck.Core.Accounts;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Playground.Accounts;
using GameDeck.Simulation.Containers;
using Microsoft.AspNetCore.Identity;

namespace GameDeck.Playground.Servers;

/// <summary>
/// The containers the playground's host starts with, some with a few lines of log, and the
/// servers the owner has made of them: one running, one stopped, one slow to stop, one
/// whose container is gone, and a container that is not a server. The sample friend may do
/// a little more with some servers than with others.
/// </summary>
internal static class SampleServers
{
    public static async Task CreateAsync(IServiceProvider services)
    {
        var containers = services.GetRequiredService<SimulatedContainerRuntime>();
        containers.Add(new SimulatedContainer("minecraft", "itzg/minecraft-server:java21")
        {
            State = ContainerState.Running,
            ComposeProject = "minecraft",
            ComposeConfigFiles = "/srv/minecraft/compose.yaml",
        });
        containers.Add(new SimulatedContainer("valheim", "lloesche/valheim-server"));
        containers.Add(new SimulatedContainer("enshrouded", "sknnr/enshrouded-dedicated-server")
        {
            State = ContainerState.Running,
            StopDuration = TimeSpan.FromSeconds(20),
        });
        containers.Add(new SimulatedContainer("jellyfin", "jellyfin/jellyfin") { State = ContainerState.Running });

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

        containers.WriteLog("enshrouded", "[Session] Server is ready, waiting for players");

        await using var scope = services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var owner = await users.FindByNameAsync(SampleAccounts.OwnerName)
            ?? throw new InvalidOperationException("Create the sample accounts before the sample servers.");
        var friend = await users.FindByNameAsync(SampleAccounts.FriendName)
            ?? throw new InvalidOperationException("Create the sample accounts before the sample servers.");
        var servers = scope.ServiceProvider.GetRequiredService<ServerManagement>();
        var access = scope.ServiceProvider.GetRequiredService<ServerAccess>();
        var asOwner = Actor.ForUser(owner.UserId);

        foreach (var (name, containerName, friendMay) in new[]
        {
            ("Minecraft", "minecraft", ServerPermissions.Start | ServerPermissions.Logs),
            ("Valheim", "valheim", ServerPermissions.Start),
            ("Enshrouded", "enshrouded", ServerPermissions.All),
            ("Terraria", "terraria", ServerPermissions.None),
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
        }
    }
}
