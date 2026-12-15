using Docker.DotNet;
using Docker.DotNet.Models;
using GameDeck.Core.Containers;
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
    private readonly List<string> _createdIds = [];

    public DockerTestContainers()
    {
        _services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton(TimeProvider.System)
            .AddInfrastructure()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

        Runtime = _services.GetRequiredService<IContainerRuntime>();
        Docker = _services.GetRequiredService<IDockerClient>();
    }

    public IContainerRuntime Runtime { get; }

    /// <summary>Docker itself, for doing what the panel does not, such as renaming.</summary>
    public IDockerClient Docker { get; }

    /// <summary>Creates a container: running, or exited after having run.</summary>
    /// <param name="running">Whether it is left running.</param>
    /// <param name="composeProject">The Compose project to label it with, if any.</param>
    /// <param name="stopDuration">How long it takes to exit once asked to stop, like a game saving.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    public async Task<(string Name, string Id)> CreateAsync(
        bool running,
        string? composeProject = null,
        TimeSpan stopDuration = default,
        CancellationToken cancellationToken = default)
    {
        await PullImageOnceAsync(cancellationToken);

        var name = $"gamedeck-test-{Guid.NewGuid():N}";
        var labels = new Dictionary<string, string> { ["gamedeck.test"] = "true" };
        if (composeProject is not null)
        {
            labels["com.docker.compose.project"] = composeProject;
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

                // An init process passes the stop signal on, so a plain sleep stops at once.
                HostConfig = new HostConfig { Init = true },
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
