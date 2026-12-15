using GameDeck.Core.Containers;
using GameDeck.Testing;

namespace GameDeck.Infrastructure.Tests.Containers;

/// <summary>The Docker adapter keeps the contract the simulation keeps.</summary>
public sealed class DockerContainerRuntimeContractTests : ContainerRuntimeContract, IAsyncDisposable
{
    private readonly DockerTestContainers _containers = new();

    protected override IContainerRuntime Runtime => _containers.Runtime;

    protected override string Image => DockerTestContainers.Image;

    protected override async Task<string> CreateContainerAsync(bool running, string? composeProject = null, TimeSpan stopDuration = default) =>
        (await _containers.CreateAsync(running, composeProject, stopDuration, cancellationToken: Cancellation)).Name;

    protected override Task WriteLogAsync(string name, string line) => _containers.WriteLogAsync(name, line, cancellationToken: Cancellation);

    protected override Task RemoveContainerAsync(string name) => _containers.RemoveAsync(name, Cancellation);

    public ValueTask DisposeAsync() => _containers.DisposeAsync();
}
