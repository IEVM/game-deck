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
    public async Task Logs_of_a_container_with_a_terminal_read_as_plain_lines()
    {
        // With a terminal Docker sends the output as it is, not split into stdout and
        // stderr, and the terminal ends lines with \r\n.
        var (name, _) = await _containers.CreateAsync(running: true, terminal: true, cancellationToken: Cancellation);
        await _containers.WriteLogAsync(name, "Server started on port 2456", cancellationToken: Cancellation);
        await _containers.WriteLogAsync(name, "Ready", cancellationToken: Cancellation);
        await Runtime.StopAsync(name, Cancellation);

        (await ReadLogsAsync(name)).ShouldBe(["Server started on port 2456", "Ready"]);
    }

    [Fact]
    public async Task A_last_line_without_a_line_break_is_kept()
    {
        var (name, _) = await _containers.CreateAsync(running: true, cancellationToken: Cancellation);
        await _containers.WriteLogAsync(name, "Saving the world", cancellationToken: Cancellation);
        await _containers.WriteLogAsync(name, "Saving chunks...", lineBreak: false, Cancellation);
        await Runtime.StopAsync(name, Cancellation);

        (await ReadLogsAsync(name)).ShouldBe(["Saving the world", "Saving chunks..."]);
    }

    [Fact]
    public async Task CPU_time_is_counted_in_the_time_the_cores_were_busy()
    {
        var (name, _) = await _containers.CreateAsync(running: true, cancellationToken: Cancellation);
        var before = await UsageAsync(name);

        await _containers.KeepBusyAsync(name, TimeSpan.FromSeconds(1), Cancellation);
        var after = await UsageAsync(name);

        // One core for one second, give or take a slow or busy machine.
        (after.CpuTime - before.CpuTime).ShouldBeInRange(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1.5));
    }

    [Fact]
    public async Task A_container_held_to_its_CPU_limit_is_counted_as_throttled()
    {
        var (name, _) = await _containers.CreateAsync(running: true, cpuLimit: 0.2, cancellationToken: Cancellation);
        var before = await UsageAsync(name);

        await _containers.KeepBusyAsync(name, TimeSpan.FromSeconds(1), Cancellation);
        var after = await UsageAsync(name);

        // Docker splits a second into ten periods of 100 ms; with a fifth of a core the
        // loop runs out of time in each of them.
        (after.CpuPeriods - before.CpuPeriods).ShouldBeGreaterThanOrEqualTo(8);
        (after.ThrottledPeriods - before.ThrottledPeriods).ShouldBeGreaterThanOrEqualTo(8);
        (after.CpuTime - before.CpuTime).ShouldBeLessThan(TimeSpan.FromSeconds(0.5));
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

    private async Task<List<string>> ReadLogsAsync(string name)
    {
        var logs = await Runtime.FollowLogsAsync(name, tail: 10, Cancellation);
        var lines = new List<string>();
        await foreach (var line in logs.Value)
        {
            lines.Add(line);
        }

        return lines;
    }

    private async Task<ContainerUsage> UsageAsync(string name) =>
        (await Runtime.ReadUsageAsync([name], Cancellation))[name];
}
