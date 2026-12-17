using Docker.DotNet;
using Docker.DotNet.Models;
using GameDeck.Core.Containers;
using GameDeck.Infrastructure.Containers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Infrastructure.Tests.Containers;

/// <summary>
/// The panel's Docker runtime, wired as the host wires it, plus throwaway containers to try
/// it on. Tests touch only containers made here: their names start with
/// <c>gamedeck-test-</c> and they carry the <c>gamedeck.test</c> label. Disposing removes
/// them all.
/// </summary>
internal sealed class DockerTestContainers : IAsyncDisposable
{
    public const string Image = "busybox:1.37";

    private static readonly SemaphoreSlim _pulling = new(1, 1);
    private static bool _pulled;

    private readonly ServiceProvider _services;
    private readonly ServiceProvider _panel;
    private readonly List<string> _createdIds = [];

    /// <param name="endpoint">
    /// Where the runtime under test reaches Docker, such as a socket proxy; Docker's own
    /// socket if null. The containers are always made through Docker's own socket.
    /// </param>
    public DockerTestContainers(Uri? endpoint = null)
    {
        _services = Panel(endpoint: null);
        _panel = endpoint is null ? _services : Panel(endpoint);

        Runtime = _panel.GetRequiredService<IContainerRuntime>();
        Docker = _services.GetRequiredService<IDockerClient>();
    }

    public IContainerRuntime Runtime { get; }

    /// <summary>Docker itself, for doing what the panel does not, such as renaming.</summary>
    public IDockerClient Docker { get; }

    /// <summary>Creates a container: running, or exited after having run.</summary>
    /// <param name="running">Whether it is left running.</param>
    /// <param name="composeProject">The Compose project to label it with, if any.</param>
    /// <param name="stopDuration">How long it takes to exit once asked to stop, like a game saving.</param>
    /// <param name="terminal">Whether it gets a terminal, as Compose's <c>tty: true</c> gives, which many game images ask for.</param>
    /// <param name="partOfGameDeck">Whether it is labelled as one of GameDeck's own containers, as deploy/compose.yaml labels them.</param>
    /// <param name="cpuLimit">The cores it may use at most, as Compose's <c>cpus:</c> sets; null for no limit.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    public async Task<(string Name, string Id)> CreateAsync(
        bool running,
        string? composeProject = null,
        TimeSpan stopDuration = default,
        bool terminal = false,
        bool partOfGameDeck = false,
        double? cpuLimit = null,
        CancellationToken cancellationToken = default)
    {
        await PullImageOnceAsync(cancellationToken);

        var name = $"gamedeck-test-{Guid.NewGuid():N}";
        var labels = new Dictionary<string, string> { ["gamedeck.test"] = "true" };
        if (composeProject is not null)
        {
            labels["com.docker.compose.project"] = composeProject;
        }

        if (partOfGameDeck)
        {
            labels["gamedeck.role"] = "test";
        }

        var saving = (int)Math.Ceiling(stopDuration.TotalSeconds);
        var created = await Docker.Containers.CreateContainerAsync(
            new CreateContainerParameters
            {
                Name = name,
                Image = Image,
                Labels = labels,
                Cmd = saving > 0
                    ? ["sh", "-c", $"trap 'sleep {saving}; exit 0' TERM; while true; do sleep 1; done"]
                    : ["sleep", "3600"],
                StopTimeout = TimeSpan.FromSeconds(saving + 10),
                Tty = terminal,

                // An init process passes the stop signal on, so a plain sleep stops at once.
                HostConfig = new HostConfig
                {
                    Init = true,
                    NanoCPUs = cpuLimit is { } cores ? (long)(cores * 1_000_000_000) : 0,
                },
            },
            cancellationToken);
        _createdIds.Add(created.ID);

        await Docker.Containers.StartContainerAsync(created.ID, new ContainerStartParameters(), cancellationToken);
        if (!running)
        {
            await Docker.Containers.StopContainerAsync(created.ID, new ContainerStopParameters(), cancellationToken);
        }

        return (name, created.ID);
    }

    /// <summary>Makes a running container write a line to its output, as the game in it would.</summary>
    /// <param name="name">The container.</param>
    /// <param name="line">What it writes.</param>
    /// <param name="lineBreak">Whether a line break follows, as it usually does.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    public async Task WriteLogAsync(string name, string line, bool lineBreak = true, CancellationToken cancellationToken = default)
    {
        // Written to the output of the container's first process, which is what Docker logs.
        await RunAsync(name, ["sh", "-c", (lineBreak ? "echo \"$0\"" : "printf %s \"$0\"") + " > /proc/1/fd/1", line], cancellationToken);
    }

    /// <summary>Keeps one core busy in a running container for a while, as a game under load would.</summary>
    /// <param name="name">The container.</param>
    /// <param name="duration">For how long, in whole seconds.</param>
    /// <param name="cancellationToken">Cancels the waiting.</param>
    public Task KeepBusyAsync(string name, TimeSpan duration, CancellationToken cancellationToken = default) =>
        RunAsync(name, ["timeout", $"{(int)duration.TotalSeconds}", "sh", "-c", "while :; do :; done"], cancellationToken);

    /// <summary>Runs a command in a running container and waits until it ends.</summary>
    private async Task RunAsync(string name, IList<string> command, CancellationToken cancellationToken)
    {
        var exec = await Docker.Exec.CreateContainerExecAsync(
            name,
            new ContainerExecCreateParameters { Cmd = command, AttachStdout = true },
            cancellationToken);

        // Reading the exec's own output to its end waits until the command ends.
        using var output = await Docker.Exec.StartContainerExecAsync(exec.ID, new ContainerExecStartParameters(), cancellationToken);
        await output.ReadOutputToEndAsync(cancellationToken);
    }

    public Task RemoveAsync(string nameOrId, CancellationToken cancellationToken = default) =>
        Docker.Containers.RemoveContainerAsync(nameOrId, new ContainerRemoveParameters { Force = true }, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        foreach (var id in _createdIds)
        {
            try
            {
                await RemoveAsync(id);
            }
            catch (DockerContainerNotFoundException)
            {
                // The test removed it already.
            }
        }

        await _services.DisposeAsync();
        if (_panel != _services)
        {
            await _panel.DisposeAsync();
        }
    }

    private static ServiceProvider Panel(Uri? endpoint)
    {
        var settings = new Dictionary<string, string?> { [$"{DockerOptions.Section}:{nameof(DockerOptions.Endpoint)}"] = endpoint?.ToString() };
        return new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .AddSingleton(TimeProvider.System)
            .AddInfrastructure()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private async Task PullImageOnceAsync(CancellationToken cancellationToken)
    {
        await _pulling.WaitAsync(cancellationToken);
        try
        {
            if (_pulled)
            {
                return;
            }

            try
            {
                await Docker.Images.InspectImageAsync(Image, cancellationToken);
            }
            catch (DockerImageNotFoundException)
            {
                await Docker.Images.CreateImageAsync(
                    new ImagesCreateParameters { FromImage = "busybox", Tag = "1.37" },
                    null,
                    new Progress<JSONMessage>(),
                    cancellationToken);
            }

            _pulled = true;
        }
        finally
        {
            _pulling.Release();
        }
    }
}
