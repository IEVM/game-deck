using System.Text.RegularExpressions;
using Docker.DotNet;
using Docker.DotNet.Models;

namespace GameDeck.Infrastructure.Tests.Containers;

/// <summary>
/// The socket proxy that stands between the panel and Docker on the host, as
/// deploy/compose.yaml runs it: the same image, with the allow-list of
/// deploy/socket-proxy.env. It listens on a free port of 127.0.0.1. Its container is a
/// test container like the others, and disposing removes it.
/// </summary>
public sealed partial class SocketProxy : IAsyncLifetime
{
    private readonly DockerClient _docker = new DockerClientBuilder().Build();
    private string? _id;

    /// <summary>The proxy, as the panel's Docker endpoint.</summary>
    public Uri Endpoint { get; private set; } = null!;

    /// <summary>A client for asking the proxy anything, allowed or not.</summary>
    public HttpClient Http { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var image = ComposeImage().Match(File.ReadAllText(RepositoryFile("deploy/compose.yaml"))).Groups["image"].Value;
        await PullOnceAsync(image);

        var created = await _docker.Containers.CreateContainerAsync(new CreateContainerParameters
        {
            Name = $"gamedeck-test-proxy-{Guid.NewGuid():N}",
            Image = image,
            Labels = new Dictionary<string, string> { ["gamedeck.test"] = "true" },
            Env = [.. AllowList(), "SP_LISTENIP=0.0.0.0", "SP_ALLOWFROM=0.0.0.0/0"],

            // Root, as the docker group's ID is not known here; compose runs it as nobody
            // in that group.
            User = "0",
            ExposedPorts = new Dictionary<string, EmptyStruct> { ["2375/tcp"] = default },
            HostConfig = new HostConfig
            {
                Binds = ["/var/run/docker.sock:/var/run/docker.sock:ro"],
                PortBindings = new Dictionary<string, IList<PortBinding>>
                {
                    ["2375/tcp"] = [new PortBinding { HostIP = "127.0.0.1", HostPort = "0" }],
                },
                ReadonlyRootfs = true,
            },
        });
        _id = created.ID;
        await _docker.Containers.StartContainerAsync(_id, new ContainerStartParameters());

        var inspected = await _docker.Containers.InspectContainerAsync(_id);
        var port = inspected.NetworkSettings?.Ports is { } ports && ports.TryGetValue("2375/tcp", out var published) && published is [{ } binding, ..]
            ? binding.HostPort
            : throw new InvalidOperationException("Docker published no port for the proxy.");
        Endpoint = new Uri($"tcp://127.0.0.1:{port}");
        Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        await WaitUntilListeningAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Http?.Dispose();
        if (_id is not null)
        {
            await _docker.Containers.RemoveContainerAsync(_id, new ContainerRemoveParameters { Force = true });
        }

        _docker.Dispose();
    }

    private static IEnumerable<string> AllowList() =>
        File.ReadLines(RepositoryFile("deploy/socket-proxy.env"))
            .Where(line => line.Length > 0 && !line.StartsWith('#'));

    private static string RepositoryFile(string path)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GameDeck.slnx")))
            {
                return Path.Combine(directory.FullName, path);
            }
        }

        throw new InvalidOperationException("The tests run outside the repository.");
    }

    private async Task PullOnceAsync(string image)
    {
        try
        {
            await _docker.Images.InspectImageAsync(image);
        }
        catch (DockerImageNotFoundException)
        {
            var (name, digest) = (image[..image.IndexOf('@', StringComparison.Ordinal)], image[(image.IndexOf('@', StringComparison.Ordinal) + 1)..]);
            await _docker.Images.CreateImageAsync(
                new ImagesCreateParameters { FromImage = name[..name.LastIndexOf(':')], Tag = digest },
                null,
                new Progress<JSONMessage>());
        }
    }

    private async Task WaitUntilListeningAsync()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await Http.GetAsync(new Uri("/info", UriKind.Relative));
                if (response.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException) when (attempt < 50)
            {
                // Not listening yet.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200));
        }
    }

    [GeneratedRegex(@"^\s*image:\s*(?<image>\S*/socket-proxy:\S+@sha256:[0-9a-f]+)\s*$", RegexOptions.Multiline)]
    private static partial Regex ComposeImage();
}
