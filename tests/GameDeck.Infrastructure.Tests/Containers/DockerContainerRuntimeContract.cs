using GameDeck.Core.Containers;
using GameDeck.Testing;

namespace GameDeck.Infrastructure.Tests.Containers;

/// <summary>The contract the simulation keeps, for the Docker adapter reaching Docker at the given endpoint.</summary>
/// <param name="endpoint">Where the adapter reaches Docker; its own socket if null.</param>
public abstract class DockerContainerRuntimeContract(Uri? endpoint) : ContainerRuntimeContract, IAsyncDisposable
{
    private readonly DockerTestContainers _containers = new(endpoint);

    protected override IContainerRuntime Runtime => _containers.Runtime;

    protected override string Image => DockerTestContainers.Image;

    protected override async Task<string> CreateContainerAsync(bool running, string? composeProject = null, TimeSpan stopDuration = default, bool partOfGameDeck = false) =>
        (await _containers.CreateAsync(running, composeProject, stopDuration, partOfGameDeck: partOfGameDeck, cancellationToken: Cancellation)).Name;

    protected override Task WriteLogAsync(string name, string line) => _containers.WriteLogAsync(name, line, cancellationToken: Cancellation);

    protected override Task RemoveContainerAsync(string name) => _containers.RemoveAsync(name, Cancellation);

    public async ValueTask DisposeAsync()
    {
        await _containers.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
