using GameDeck.Core.Containers;

namespace GameDeck.Core.Servers;

public static class ServerStates
{
    /// <summary>
    /// What the server is doing now, from its container's state. Reads only what the
    /// monitor already knows, so a page can ask on every change without asking Docker or
    /// the database.
    /// </summary>
    public static ServerState StateOf(this ContainerMonitor monitor, ServerSummary server)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(server);

        // Containers are known only while Docker can be reached, so a container found here
        // was there a moment ago. The two reads may straddle a change; the monitor raises
        // Changed after each one, so a page that asks again then shows the latest.
        if (!monitor.Containers.TryGetValue(server.ContainerName, out var container))
        {
            return monitor.IsAvailable ? ServerState.Missing : ServerState.Unknown;
        }

        return container.State switch
        {
            ContainerState.Running => ServerState.Running,
            ContainerState.Restarting => ServerState.Restarting,
            ContainerState.Paused => ServerState.Paused,
            ContainerState.Removing => ServerState.Missing,
            ContainerState.Created or ContainerState.Exited or ContainerState.Dead => ServerState.Stopped,
            _ => throw new ArgumentOutOfRangeException(nameof(server), container.State, "A container state the panel does not know."),
        };
    }
}
