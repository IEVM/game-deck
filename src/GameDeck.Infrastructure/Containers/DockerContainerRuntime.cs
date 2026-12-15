using System.Globalization;
using System.Threading.Channels;
using Docker.DotNet;
using Docker.DotNet.Models;
using GameDeck.Core;
using GameDeck.Core.Containers;

namespace GameDeck.Infrastructure.Containers;

/// <summary>The containers of the Docker daemon the panel runs next to.</summary>
internal sealed class DockerContainerRuntime(IDockerClient docker, TimeProvider time) : IContainerRuntime
{
    private const string ComposeProjectLabel = "com.docker.compose.project";
    private const string ComposeConfigFilesLabel = "com.docker.compose.project.config_files";

    // Only events that can change what ContainerInfo shows. Health checks alone cause an
    // exec event every few seconds per container, which the panel does not need.
    private static readonly string[] _stateEvents = ["create", "start", "die", "pause", "unpause", "destroy", "rename"];

    public async Task<IReadOnlyList<ContainerInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        var containers = await docker.Containers.ListContainersAsync(
            new ContainersListParameters { All = true },
            cancellationToken);

        return
        [
            .. containers
                .Select(container => new ContainerInfo(
                    Bare(container.Names?.FirstOrDefault() ?? container.ID),
                    container.Image,
                    ParseState(container.State),
                    Label(container.Labels, ComposeProjectLabel),
                    Label(container.Labels, ComposeConfigFilesLabel)))
                .OrderBy(container => container.Name, StringComparer.Ordinal),
        ];
    }

    public Task<Result> StartAsync(string name, CancellationToken cancellationToken = default) =>
        WithContainerAsync(name, id => docker.Containers.StartContainerAsync(id, new ContainerStartParameters(), cancellationToken), cancellationToken);

    public Task<Result> StopAsync(string name, CancellationToken cancellationToken = default) =>
        Detached(
            WithContainerAsync(name, id => docker.Containers.StopContainerAsync(id, new ContainerStopParameters(), CancellationToken.None), CancellationToken.None),
            cancellationToken);

    public Task<Result> RestartAsync(string name, CancellationToken cancellationToken = default) =>
        Detached(
            WithContainerAsync(name, id => docker.Containers.RestartContainerAsync(id, new ContainerRestartParameters(), CancellationToken.None), CancellationToken.None),
            cancellationToken);

    public IAsyncEnumerable<ContainerChange> Watch(CancellationToken cancellationToken)
    {
        // Docker replays events from this second on, so nothing between this call and the
        // stream's start is lost. An event replayed twice does no harm: each one is turned
        // into the container's current state.
        var since = time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        var events = Channel.CreateUnbounded<Message>(new UnboundedChannelOptions { SingleReader = true });
        var changes = Channel.CreateUnbounded<ContainerChange>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        _ = ReceiveAsync(since, events.Writer, cancellationToken);
        _ = TranslateAsync(events.Reader, changes.Writer, cancellationToken);

        return changes.Reader.ReadAllAsync(cancellationToken);
    }

    private async Task ReceiveAsync(string since, ChannelWriter<Message> events, CancellationToken cancellationToken)
    {
        var parameters = new ContainerEventsParameters
        {
            Since = since,
            Filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["type"] = new Dictionary<string, bool> { ["container"] = true },
                ["event"] = _stateEvents.ToDictionary(action => action, _ => true),
            },
        };

        try
        {
            await docker.System.MonitorEventsAsync(parameters, new InOrder(events), cancellationToken);
            events.TryComplete(new IOException("Docker ended the event stream."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            events.TryComplete();
        }
        catch (Exception exception)
        {
            // Whatever went wrong reaches the reader, who watches again.
            events.TryComplete(exception);
        }
    }

    private async Task TranslateAsync(
        ChannelReader<Message> events,
        ChannelWriter<ContainerChange> changes,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var message in events.ReadAllAsync(cancellationToken))
            {
                if (message.Actor is not { ID: { } id, Attributes: { } attributes } || !attributes.TryGetValue("name", out var name))
                {
                    continue;
                }

                if (message.Action == "rename" && attributes.TryGetValue("oldName", out var oldName))
                {
                    changes.TryWrite(new ContainerChange(Bare(oldName), null));
                }

                var container = message.Action == "destroy" ? null : await InspectAsync(id, cancellationToken);
                changes.TryWrite(new ContainerChange(Bare(name), container));
            }

            changes.TryComplete();
        }
        catch (Exception exception)
        {
            // Including a lost stream from ReceiveAsync: the reader gets it.
            changes.TryComplete(exception);
        }
    }

    /// <summary>The container as it is now, or null if it is gone already.</summary>
    private async Task<ContainerInfo?> InspectAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            var container = await docker.Containers.InspectContainerAsync(id, cancellationToken);
            return new ContainerInfo(
                Bare(container.Name),
                container.Config?.Image ?? string.Empty,
                ParseState(container.State?.Status),
                Label(container.Config?.Labels, ComposeProjectLabel),
                Label(container.Config?.Labels, ComposeConfigFilesLabel));
        }
        catch (DockerContainerNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Runs an operation on the container with exactly this name.</summary>
    private async Task<Result> WithContainerAsync(string name, Func<string, Task> operation, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        try
        {
            // Docker also takes an ID, or just the start of one, where a name goes. Without
            // this check, a missing server's container name could start another container
            // whose ID happens to begin with it.
            var container = await docker.Containers.InspectContainerAsync(name, cancellationToken);
            if (container.Name != "/" + name)
            {
                return ContainerErrors.NotFound(name);
            }

            await operation(container.ID);
            return Result.Success();
        }
        catch (DockerContainerNotFoundException)
        {
            return ContainerErrors.NotFound(name);
        }
    }

    /// <summary>
    /// Runs a stop or restart to the end whatever the caller's token does, so a server is
    /// never left half stopped because someone closed the page. Cancelling only stops the
    /// waiting.
    /// </summary>
    private static Task<Result> Detached(Task<Result> operation, CancellationToken cancellationToken) =>
        operation.WaitAsync(cancellationToken);

    private static ContainerState ParseState(string? state) => state switch
    {
        "created" => ContainerState.Created,
        "running" => ContainerState.Running,
        "paused" => ContainerState.Paused,
        "restarting" => ContainerState.Restarting,
        "removing" => ContainerState.Removing,
        "exited" => ContainerState.Exited,
        "dead" => ContainerState.Dead,
        _ => throw new InvalidOperationException($"Docker reported a container state the panel does not know: {state}."),
    };

    private static string? Label(IDictionary<string, string>? labels, string key) =>
        labels is not null && labels.TryGetValue(key, out var value) ? value : null;

    /// <summary>Docker shows names with a leading slash in some places.</summary>
    private static string Bare(string name) => name.StartsWith('/') ? name[1..] : name;

    /// <summary>
    /// Docker.DotNet reports events through <see cref="IProgress{T}"/>. The usual
    /// <see cref="Progress{T}"/> hands each to the thread pool, where they can overtake
    /// each other; this keeps them in order.
    /// </summary>
    private sealed class InOrder(ChannelWriter<Message> events) : IProgress<Message>
    {
        public void Report(Message value) => events.TryWrite(value);
    }
}
