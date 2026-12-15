using Docker.DotNet.Models;
using GameDeck.Core.Containers;

namespace GameDeck.Infrastructure.Tests.Containers;

/// <summary>What only Docker does, and the adapter has to handle.</summary>
public sealed class DockerContainerRuntimeTests : IAsyncDisposable
{
    private readonly DockerTestContainers _containers = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IContainerRuntime Runtime => _containers.Runtime;

    public ValueTask DisposeAsync() => _containers.DisposeAsync();

    [Fact]
    public async Task The_start_of_a_containers_ID_is_not_taken_for_a_name()
    {
        // Docker would accept it in place of a name, and start that container.
        var (name, id) = await _containers.CreateAsync(running: false, cancellationToken: Cancellation);
        var idStart = id[..12];

        var started = await Runtime.StartAsync(idStart, Cancellation);

        started.Error.ShouldBe(ContainerErrors.NotFound(idStart));
        (await Runtime.ListAsync(Cancellation)).Single(container => container.Name == name).State.ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task A_renamed_container_is_reported_gone_under_its_old_name_and_present_under_its_new_one()
    {
        var (name, id) = await _containers.CreateAsync(running: false, cancellationToken: Cancellation);
        var newName = $"{name}-renamed";
        using var watching = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        watching.CancelAfter(TimeSpan.FromSeconds(30));
        await using var changes = Runtime.Watch(watching.Token).GetAsyncEnumerator(watching.Token);

        await _containers.Docker.Containers.RenameContainerAsync(id, new ContainerRenameParameters { NewName = newName }, Cancellation);

        await NextChangeAsync(changes, change => change.Name == name && change.Container is null);
        var renamed = await NextChangeAsync(changes, change => change.Name == newName);
        renamed.Container.ShouldBe(new ContainerInfo(newName, DockerTestContainers.Image, ContainerState.Exited));
    }

    private static async Task<ContainerChange> NextChangeAsync(IAsyncEnumerator<ContainerChange> changes, Func<ContainerChange, bool> wanted)
    {
        while (await changes.MoveNextAsync())
        {
            if (wanted(changes.Current))
            {
                return changes.Current;
            }
        }

        throw new InvalidOperationException("Watching ended without the wanted change.");
    }
}
