using GameDeck.Core;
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
    /// <param name="partOfGameDeck">Whether it is marked as one of GameDeck's own containers.</param>
    protected abstract Task<string> CreateContainerAsync(bool running, string? composeProject = null, TimeSpan stopDuration = default, bool partOfGameDeck = false);

    /// <summary>Removes a container, as <c>docker rm --force</c> would.</summary>
    protected abstract Task RemoveContainerAsync(string name);

    /// <summary>Makes a running container write a line to its output, as the game in it would.</summary>
    protected abstract Task WriteLogAsync(string name, string line);

    [Fact]
    public async Task Lists_containers_with_their_image_state_and_compose_project()
    {
        var running = await CreateContainerAsync(running: true, composeProject: "gamedeck-test");
        var exited = await CreateContainerAsync(running: false);
        var own = await CreateContainerAsync(running: true, partOfGameDeck: true);

        var containers = await Runtime.ListAsync(Cancellation);

        containers.ShouldContain(new ContainerInfo(running, Image, ContainerState.Running, "gamedeck-test"));
        containers.ShouldContain(new ContainerInfo(exited, Image, ContainerState.Exited));
        containers.ShouldContain(new ContainerInfo(own, Image, ContainerState.Running, IsPartOfGameDeck: true));
    }

    [Fact]
    public async Task Never_starts_stops_restarts_or_reads_GameDecks_own_containers()
    {
        var running = await CreateContainerAsync(running: true, partOfGameDeck: true);
        var exited = await CreateContainerAsync(running: false, partOfGameDeck: true);

        (await Runtime.StopAsync(running, Cancellation)).Error.ShouldBe(ContainerErrors.PartOfGameDeck(running));
        (await Runtime.RestartAsync(running, Cancellation)).Error.ShouldBe(ContainerErrors.PartOfGameDeck(running));
        (await Runtime.FollowLogsAsync(running, tail: 10, Cancellation)).Error.ShouldBe(ContainerErrors.PartOfGameDeck(running));
        (await Runtime.FollowLogsSinceAsync(running, DateTimeOffset.UnixEpoch, Cancellation)).Error.ShouldBe(ContainerErrors.PartOfGameDeck(running));
        (await Runtime.ReadLogsAsync(exited, tail: 10, Cancellation)).Error.ShouldBe(ContainerErrors.PartOfGameDeck(exited));
        (await Runtime.StartAsync(exited, Cancellation)).Error.ShouldBe(ContainerErrors.PartOfGameDeck(exited));

        (await StateOfAsync(running)).ShouldBe(ContainerState.Running);
        (await StateOfAsync(exited)).ShouldBe(ContainerState.Exited);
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
        (await Runtime.FollowLogsAsync(name, tail: 10, Cancellation)).Error.ShouldBe(missing);
        (await Runtime.FollowLogsSinceAsync(name, DateTimeOffset.UnixEpoch, Cancellation)).Error.ShouldBe(missing);
        (await Runtime.ReadLogsAsync(name, tail: 10, Cancellation)).Error.ShouldBe(missing);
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

    [Fact]
    public async Task Logs_start_with_the_last_lines_and_follow_new_ones()
    {
        var name = await CreateContainerAsync(running: true);
        await WriteLogAsync(name, "Loading world");
        await WriteLogAsync(name, "Preparing spawn area");
        await WriteLogAsync(name, "Done! For help, type \"help\"");
        using var following = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var logs = await Runtime.FollowLogsAsync(name, tail: 2, following.Token);

        await using var lines = logs.Value.GetAsyncEnumerator(following.Token);
        (await NextLineAsync(lines)).ShouldBe("Preparing spawn area");
        (await NextLineAsync(lines)).ShouldBe("Done! For help, type \"help\"");
        await WriteLogAsync(name, "anna joined the game");
        (await NextLineAsync(lines)).ShouldBe("anna joined the game");
        await following.CancelAsync();
    }

    [Fact]
    public async Task Logs_since_a_time_leave_out_the_lines_before_it_and_follow_new_ones()
    {
        var name = await CreateContainerAsync(running: true);
        await WriteLogAsync(name, "Done! For help, type \"help\"");
        var since = await BetweenLinesAsync();
        await WriteLogAsync(name, "Loading world");
        using var following = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var logs = await Runtime.FollowLogsSinceAsync(name, since, following.Token);

        await using var lines = logs.Value.GetAsyncEnumerator(following.Token);
        (await NextLineAsync(lines)).ShouldBe("Loading world");
        await WriteLogAsync(name, "Done! For help, type \"help\"");
        (await NextLineAsync(lines)).ShouldBe("Done! For help, type \"help\"");
        await following.CancelAsync();
    }

    [Fact]
    public async Task Reading_the_logs_gives_the_last_lines_each_with_its_time_without_waiting_for_more()
    {
        var name = await CreateContainerAsync(running: true);
        await WriteLogAsync(name, "Loading world");
        var between = await BetweenLinesAsync();
        await WriteLogAsync(name, "anna (/10.0.0.7:50273) lost connection: You are not white-listed on this server!");
        await WriteLogAsync(name, "Done! For help, type \"help\"");

        var read = await Runtime.ReadLogsAsync(name, tail: 2, Cancellation).WaitAsync(_patience, Cancellation);

        read.Value.Select(line => line.Text).ShouldBe(["anna (/10.0.0.7:50273) lost connection: You are not white-listed on this server!", "Done! For help, type \"help\""]);
        read.Value.ShouldAllBe(line => line.At > between && line.At < DateTimeOffset.UtcNow.AddMinutes(1));
        read.Value[0].At.ShouldBeLessThanOrEqualTo(read.Value[1].At);
    }

    [Fact]
    public async Task A_stopped_containers_logs_can_be_read()
    {
        var name = await CreateContainerAsync(running: true);
        await WriteLogAsync(name, "Stopping the server");
        await Runtime.StopAsync(name, Cancellation);

        var read = await Runtime.ReadLogsAsync(name, tail: 10, Cancellation).WaitAsync(_patience, Cancellation);

        read.Value.Select(line => line.Text).ShouldContain("Stopping the server");
    }

    [Fact]
    public async Task Following_the_logs_ends_when_the_container_stops()
    {
        var name = await CreateContainerAsync(running: true);
        await WriteLogAsync(name, "Saving the world");
        var logs = await Runtime.FollowLogsAsync(name, tail: 10, Cancellation);
        var reading = ReadToEndAsync(logs.Value);

        await Runtime.StopAsync(name, Cancellation);

        (await reading.WaitAsync(_patience, Cancellation)).ShouldBe(["Saving the world"]);
    }

    [Fact]
    public async Task A_stopped_containers_logs_end_after_its_last_lines()
    {
        var name = await CreateContainerAsync(running: true);
        await WriteLogAsync(name, "Saving the world");
        await WriteLogAsync(name, "Stopped");
        await Runtime.StopAsync(name, Cancellation);

        var logs = await Runtime.FollowLogsAsync(name, tail: 1, Cancellation);

        (await ReadToEndAsync(logs.Value).WaitAsync(_patience, Cancellation)).ShouldBe(["Stopped"]);
    }

    [Fact]
    public async Task Reads_what_running_containers_use_and_leaves_out_the_others()
    {
        var running = await CreateContainerAsync(running: true);
        var exited = await CreateContainerAsync(running: false);
        var own = await CreateContainerAsync(running: true, partOfGameDeck: true);
        var unknown = $"gamedeck-test-{Guid.NewGuid():N}";

        var usage = await Runtime.ReadUsageAsync([running, exited, own, unknown], Cancellation);

        usage.Keys.ShouldBe([running]);
        usage[running].Memory.ShouldBeGreaterThan(MemorySize.Zero);
        usage[running].ReadAt.ShouldNotBe(default);
    }

    [Fact]
    public async Task What_a_container_used_only_grows_while_it_runs()
    {
        var name = await CreateContainerAsync(running: true);

        var first = (await Runtime.ReadUsageAsync([name], Cancellation))[name];
        await Task.Delay(TimeSpan.FromMilliseconds(100), Cancellation);
        var second = (await Runtime.ReadUsageAsync([name], Cancellation))[name];

        second.ReadAt.ShouldBeGreaterThan(first.ReadAt);
        second.CpuTime.ShouldBeGreaterThanOrEqualTo(first.CpuTime);
        second.CpuPeriods.ShouldBeGreaterThanOrEqualTo(first.CpuPeriods);
        second.ThrottledPeriods.ShouldBeGreaterThanOrEqualTo(first.ThrottledPeriods);
    }

    [Fact]
    public async Task Reading_nothing_reads_nothing()
    {
        await CreateContainerAsync(running: true);

        (await Runtime.ReadUsageAsync([], Cancellation)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Reports_the_RAM_of_the_host()
    {
        var memory = await Runtime.GetHostMemoryAsync(Cancellation);

        // Any machine that runs game servers has more than this.
        memory.ShouldBeGreaterThan(MemorySize.FromMebibytes(512));
    }

    // A time between the lines written before it and those written after, on the host's
    // clock, which the runtime stamps each line by.
    private static async Task<DateTimeOffset> BetweenLinesAsync()
    {
        await Task.Delay(TimeSpan.FromMilliseconds(100), Cancellation);
        var now = DateTimeOffset.UtcNow;
        await Task.Delay(TimeSpan.FromMilliseconds(100), Cancellation);
        return now;
    }

    private static async Task<string> NextLineAsync(IAsyncEnumerator<string> lines)
    {
        (await lines.MoveNextAsync().AsTask().WaitAsync(_patience, Cancellation)).ShouldBeTrue();
        return lines.Current;
    }

    private static async Task<List<string>> ReadToEndAsync(IAsyncEnumerable<string> lines)
    {
        var read = new List<string>();
        await foreach (var line in lines)
        {
            read.Add(line);
        }

        return read;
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
