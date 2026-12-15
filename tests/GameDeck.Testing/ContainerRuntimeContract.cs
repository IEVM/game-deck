using GameDeck.Core.Containers;
using Shouldly;
using Xunit;

namespace GameDeck.Testing;

/// <summary>
/// What every <see cref="IContainerRuntime"/> must do. Written once and run against the
/// simulated runtime and against real Docker, so the playground and the tests behave the
/// way production does. A test class inherits this and says how to make containers.
/// </summary>
public abstract class ContainerRuntimeContract
{
    // Generous, for a slow Docker; the simulated runtime answers at once.
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

    protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    protected abstract IContainerRuntime Runtime { get; }

    /// <summary>The image the containers made by <see cref="CreateContainerAsync"/> report.</summary>
    protected abstract string Image { get; }

    /// <summary>
    /// Creates a container that only this test uses: running, or exited after having run.
    /// Returns its name.
    /// </summary>
    /// <param name="running">Whether it is running.</param>
    /// <param name="composeProject">The Compose project to label it with, if any.</param>
    /// <param name="stopDuration">How long it takes to stop, like a game saving its world.</param>
    protected abstract Task<string> CreateContainerAsync(bool running, string? composeProject = null, TimeSpan stopDuration = default);

    /// <summary>Removes a container, as <c>docker rm --force</c> would.</summary>
    protected abstract Task RemoveContainerAsync(string name);

    [Fact]
    public async Task Lists_containers_with_their_image_state_and_compose_project()
    {
        var running = await CreateContainerAsync(running: true, composeProject: "gamedeck-test");
        var exited = await CreateContainerAsync(running: false);

        var containers = await Runtime.ListAsync(Cancellation);

        containers.ShouldContain(new ContainerInfo(running, Image, ContainerState.Running, "gamedeck-test"));
        containers.ShouldContain(new ContainerInfo(exited, Image, ContainerState.Exited));
    }

    [Fact]
    public async Task Starting_runs_a_container_and_starting_it_again_does_nothing()
    {
        var name = await CreateContainerAsync(running: false);

        (await Runtime.StartAsync(name, Cancellation)).Succeeded.ShouldBeTrue();
        (await Runtime.StartAsync(name, Cancellation)).Succeeded.ShouldBeTrue();

        (await StateOfAsync(name)).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task Stopping_returns_once_the_container_has_stopped_and_stopping_again_does_nothing()
    {
        var name = await CreateContainerAsync(running: true);

        (await Runtime.StopAsync(name, Cancellation)).Succeeded.ShouldBeTrue();
        (await StateOfAsync(name)).ShouldBe(ContainerState.Exited);

        (await Runtime.StopAsync(name, Cancellation)).Succeeded.ShouldBeTrue();
        (await StateOfAsync(name)).ShouldBe(ContainerState.Exited);
    }

    [Fact]
    public async Task Cancelling_a_stop_only_stops_the_waiting()
    {
        var name = await CreateContainerAsync(running: true, stopDuration: TimeSpan.FromSeconds(2));
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var stopping = Runtime.StopAsync(name, waiting.Token);
        await waiting.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => stopping);
        await WaitForStateAsync(name, ContainerState.Exited);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Restarting_leaves_the_container_running(bool running)
    {
        var name = await CreateContainerAsync(running);

        (await Runtime.RestartAsync(name, Cancellation)).Succeeded.ShouldBeTrue();

        (await StateOfAsync(name)).ShouldBe(ContainerState.Running);
    }

    [Fact]
    public async Task A_missing_container_is_reported_missing()
    {
        var name = $"gamedeck-test-missing-{Guid.NewGuid():N}";
        var missing = ContainerErrors.NotFound(name);

        (await Runtime.StartAsync(name, Cancellation)).Error.ShouldBe(missing);
        (await Runtime.StopAsync(name, Cancellation)).Error.ShouldBe(missing);
        (await Runtime.RestartAsync(name, Cancellation)).Error.ShouldBe(missing);
    }

    [Fact]
    public async Task Watching_reports_changes_made_before_reading_starts()
    {
        var name = await CreateContainerAsync(running: false);
        using var watching = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        watching.CancelAfter(_patience);

        await using var changes = Runtime.Watch(watching.Token).GetAsyncEnumerator(watching.Token);
        await Runtime.StartAsync(name, Cancellation);

        var started = await NextChangeAsync(changes, name, change => change.Container?.State == ContainerState.Running);
        started.Container.ShouldBe(new ContainerInfo(name, Image, ContainerState.Running));
    }

    [Fact]
    public async Task Watching_reports_a_container_that_stops_and_one_that_is_removed()
    {
        var stopping = await CreateContainerAsync(running: true);
        var removed = await CreateContainerAsync(running: false);
        using var watching = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        watching.CancelAfter(_patience);

        await using var changes = Runtime.Watch(watching.Token).GetAsyncEnumerator(watching.Token);
        await Runtime.StopAsync(stopping, Cancellation);
        await RemoveContainerAsync(removed);

        await NextChangeAsync(changes, stopping, change => change.Container?.State == ContainerState.Exited);
        await NextChangeAsync(changes, removed, change => change.Container is null);
    }

    private async Task<ContainerState?> StateOfAsync(string name) =>
        (await Runtime.ListAsync(Cancellation)).SingleOrDefault(container => container.Name == name)?.State;

    private async Task WaitForStateAsync(string name, ContainerState state)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(_patience);
        while (await StateOfAsync(name) != state)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), patience.Token);
        }
    }

    /// <summary>Reads on until the wanted change to the named container, skipping others.</summary>
    private static async Task<ContainerChange> NextChangeAsync(
        IAsyncEnumerator<ContainerChange> changes,
        string name,
        Func<ContainerChange, bool> wanted)
    {
        while (await changes.MoveNextAsync())
        {
            if (changes.Current.Name == name && wanted(changes.Current))
            {
                return changes.Current;
            }
        }

        throw new InvalidOperationException($"Watching ended without the change to {name}.");
    }
}
