using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Docker.DotNet;
using Docker.DotNet.Models;
using GameDeck.Core;
using GameDeck.Core.Containers;

namespace GameDeck.Infrastructure.Containers;

/// <summary>
/// The containers of the Docker daemon the panel runs next to. It finds them only through
/// Docker's list of containers, never by inspecting one, which would show its settings,
/// environment variables included: the socket proxy does not let the panel inspect.
/// </summary>
internal sealed partial class DockerContainerRuntime(IDockerClient docker, DockerLogs logs, TimeProvider time) : IContainerRuntime
{
    private const string ComposeProjectLabel = "com.docker.compose.project";
    private const string ComposeConfigFilesLabel = "com.docker.compose.project.config_files";

    // On GameDeck's own containers, in deploy/compose.yaml, saying which part each is.
    private const string GameDeckRoleLabel = "gamedeck.role";

    // Only events that can change what ContainerInfo shows. Health checks alone cause an
    // exec event every few seconds per container, which the panel does not need.
    private static readonly string[] _stateEvents = ["create", "start", "die", "pause", "unpause", "destroy", "rename"];

    // Docker counts CPU time in nanoseconds; a TimeSpan tick is 100 of them.
    private const ulong NanosecondsPerTick = 100;

    public async Task<IReadOnlyList<ContainerInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        var containers = await docker.Containers.ListContainersAsync(
            new ContainersListParameters { All = true },
            cancellationToken);

        return [.. containers.Select(Info).OrderBy(container => container.Name, StringComparer.Ordinal)];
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

    public Task<Result<IAsyncEnumerable<string>>> FollowLogsAsync(string name, int tail, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tail);
        return FollowAsync(name, DockerLogs.From.Tail(tail), cancellationToken);
    }

    public Task<Result<IAsyncEnumerable<string>>> FollowLogsSinceAsync(string name, DateTimeOffset since, CancellationToken cancellationToken = default) =>
        FollowAsync(name, DockerLogs.From.Since(since), cancellationToken);

    private async Task<Result<IAsyncEnumerable<string>>> FollowAsync(string name, DockerLogs.From from, CancellationToken cancellationToken)
    {
        if (await FindAsync(name, cancellationToken) is not { } container)
        {
            return ContainerErrors.NotFound(name);
        }

        if (IsPartOfGameDeck(container))
        {
            return ContainerErrors.PartOfGameDeck(name);
        }

        // Removed in the meantime, the container has no log either.
        return await logs.FollowAsync(container.ID, from, cancellationToken) is { } output
            ? Result.Success(ReadLinesAsync(output, cancellationToken))
            : ContainerErrors.NotFound(name);
    }

    public async Task<Result<IReadOnlyList<LogLine>>> ReadLogsAsync(string name, int tail, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tail);

        if (await FindAsync(name, cancellationToken) is not { } container)
        {
            return ContainerErrors.NotFound(name);
        }

        if (IsPartOfGameDeck(container))
        {
            return ContainerErrors.PartOfGameDeck(name);
        }

        if (await logs.ReadAsync(container.ID, tail, cancellationToken) is not { } output)
        {
            return ContainerErrors.NotFound(name);
        }

        // stdout and stderr come one after the other, so the times put them in order.
        List<LogLine> lines = [];
        await foreach (var line in ReadLinesAsync(output, cancellationToken))
        {
            lines.Add(Timed(line));
        }

        return lines.OrderBy(line => line.At).ToList();
    }

    /// <summary>
    /// A line as Docker gives it with its time: RFC 3339 to the nanosecond, a space, then the
    /// line. .NET keeps time to a tenth of a microsecond, so the rest of the digits go.
    /// </summary>
    private static LogLine Timed(string line)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);
        var stamp = space < 0 ? line : line[..space];
        var text = space < 0 ? "" : line[(space + 1)..];
        var match = DockerTime().Match(stamp);
        if (!match.Success)
        {
            throw new InvalidDataException($"Docker gave a log line without its time: {line}");
        }

        var fraction = match.Groups["fraction"].Value;
        var trimmed = $"{match.Groups["seconds"].Value}{(fraction.Length > 8 ? fraction[..8] : fraction)}{match.Groups["zone"].Value}";
        return new LogLine(DateTimeOffset.Parse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal), text);
    }

    [GeneratedRegex(@"^(?<seconds>\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?<fraction>\.\d+)?(?<zone>Z|[+-]\d\d:\d\d)$", RegexOptions.CultureInvariant)]
    private static partial Regex DockerTime();

    public async Task<IReadOnlyDictionary<string, ContainerUsage>> ReadUsageAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(names);

        // Docker lists only running containers unless asked for all.
        var running = await docker.Containers.ListContainersAsync(new ContainersListParameters(), cancellationToken);
        var wanted = names.ToHashSet(StringComparer.Ordinal);
        var readings = await Task.WhenAll(running
            .Select(container => (container.ID, Info: Info(container)))
            .Where(container => wanted.Contains(container.Info.Name) && !container.Info.IsPartOfGameDeck)
            .Select(async container => (container.Info.Name, Usage: await ReadUsageAsync(container.ID, cancellationToken))));

        return readings
            .Where(reading => reading.Usage is not null)
            .ToDictionary(reading => reading.Name, reading => reading.Usage!, StringComparer.Ordinal);
    }

    public async Task<MemorySize> GetHostMemoryAsync(CancellationToken cancellationToken = default) =>
        new((await docker.System.GetSystemInfoAsync(cancellationToken)).MemTotal);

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

                var container = message.Action == "destroy" ? null : await FindByIdAsync(id, cancellationToken);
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

    /// <summary>What the container uses now, or null if it has stopped or gone in the meantime.</summary>
    private async Task<ContainerUsage?> ReadUsageAsync(string id, CancellationToken cancellationToken)
    {
        // Once, without waiting a second for a reading to compare with, as the panel
        // compares readings itself.
        var stats = new Last<ContainerStatsResponse>();
        try
        {
            await docker.Containers.GetContainerStatsAsync(id, new ContainerStatsParameters { Stream = false, OneShot = true }, stats, cancellationToken);
        }
        catch (DockerContainerNotFoundException)
        {
            return null;
        }

        // A container that is not running is read as all zeros, at no time.
        if (stats.Value is not
            {
                Read: var read,
                MemoryStats: { Usage: { } used } memory,
                CPUStats: { CPUUsage: { } cpu } cpuStats,
            }
            || read == default)
        {
            return null;
        }

        return new ContainerUsage(
            new DateTimeOffset(DateTime.SpecifyKind(read, DateTimeKind.Utc)),
            new MemorySize(checked((long)(used - Math.Min(used, DroppableCache(memory.Stats))))),
            TimeSpan.FromTicks(checked((long)(cpu.TotalUsage / NanosecondsPerTick))),
            checked((long)(cpuStats.ThrottlingData?.Periods ?? 0)),
            checked((long)(cpuStats.ThrottlingData?.ThrottledPeriods ?? 0)));
    }

    /// <summary>
    /// The file cache the kernel may drop, which <c>docker stats</c> does not count as used:
    /// <c>inactive_file</c> with cgroup v2, <c>total_inactive_file</c> with v1.
    /// </summary>
    private static ulong DroppableCache(IDictionary<string, ulong>? stats) =>
        stats is null ? 0
        : stats.TryGetValue("inactive_file", out var cache) ? cache
        : stats.TryGetValue("total_inactive_file", out cache) ? cache
        : 0;

    /// <summary>The container with this ID as it is now, or null if it is gone already.</summary>
    private async Task<ContainerInfo?> FindByIdAsync(string id, CancellationToken cancellationToken)
    {
        // Docker matches the start of an ID; the whole one names exactly one container.
        var containers = await docker.Containers.ListContainersAsync(
            new ContainersListParameters
            {
                All = true,
                Filters = new Dictionary<string, IDictionary<string, bool>>
                {
                    ["id"] = new Dictionary<string, bool> { [id] = true },
                },
            },
            cancellationToken);

        return containers.FirstOrDefault(container => container.ID == id) is { } found ? Info(found) : null;
    }

    /// <summary>Runs an operation on the container with exactly this name.</summary>
    private async Task<Result> WithContainerAsync(string name, Func<string, Task> operation, CancellationToken cancellationToken)
    {
        if (await FindAsync(name, cancellationToken) is not { } container)
        {
            return ContainerErrors.NotFound(name);
        }

        if (IsPartOfGameDeck(container))
        {
            return ContainerErrors.PartOfGameDeck(name);
        }

        try
        {
            await operation(container.ID);
            return Result.Success();
        }
        catch (DockerContainerNotFoundException)
        {
            // Removed in the meantime.
            return ContainerErrors.NotFound(name);
        }
    }

    /// <summary>The container with exactly this name, or null if there is none.</summary>
    private async Task<ContainerListResponse?> FindAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // By the whole name, from all of them: Docker's name filter is a pattern that also
        // matches part of a name, and an ID, or the start of one, is no name at all.
        var containers = await docker.Containers.ListContainersAsync(new ContainersListParameters { All = true }, cancellationToken);
        return containers.FirstOrDefault(container => container.Names?.Contains("/" + name, StringComparer.Ordinal) == true);
    }

    private static ContainerInfo Info(ContainerListResponse container) => new(
        Bare(container.Names?.FirstOrDefault() ?? container.ID),
        container.Image,
        ParseState(container.State),
        Label(container.Labels, ComposeProjectLabel),
        Label(container.Labels, ComposeConfigFilesLabel),
        IsPartOfGameDeck(container));

    private static bool IsPartOfGameDeck(ContainerListResponse container) =>
        container.Labels?.ContainsKey(GameDeckRoleLabel) == true;

    /// <summary>
    /// Splits Docker's log stream into lines. Stdout and stderr arrive in chunks that can
    /// interleave mid-line, so each gets its own decoder and partial line.
    /// </summary>
    private static async IAsyncEnumerable<string> ReadLinesAsync(
        MultiplexedStream output,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using (output)
        {
            var buffer = new byte[16 * 1024];
            var streams = new Dictionary<MultiplexedStream.TargetStream, LineReader>();
            while (true)
            {
                var read = await output.ReadOutputAsync(buffer, 0, buffer.Length, cancellationToken);
                if (read.EOF)
                {
                    break;
                }

                if (!streams.TryGetValue(read.Target, out var reader))
                {
                    reader = new LineReader();
                    streams.Add(read.Target, reader);
                }

                foreach (var line in reader.Read(buffer.AsSpan(0, read.Count)))
                {
                    yield return line;
                }
            }

            foreach (var reader in streams.Values)
            {
                if (reader.Rest() is { } rest)
                {
                    yield return rest;
                }
            }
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

    /// <summary>Turns one stream's bytes into lines, keeping the unfinished last one.</summary>
    private sealed class LineReader
    {
        private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
        private readonly StringBuilder _line = new();

        public List<string> Read(ReadOnlySpan<byte> bytes)
        {
            var characters = new char[_decoder.GetCharCount(bytes, flush: false)];
            _decoder.GetChars(bytes, characters, flush: false);

            var lines = new List<string>();
            foreach (var character in characters)
            {
                if (character == '\n')
                {
                    lines.Add(TakeLine());
                }
                else
                {
                    _line.Append(character);
                }
            }

            return lines;
        }

        /// <summary>The last line, if the output ended without a line break.</summary>
        public string? Rest() => _line.Length > 0 ? TakeLine() : null;

        private string TakeLine()
        {
            // Programs that write for a terminal end lines with \r\n.
            var line = _line.ToString().TrimEnd('\r');
            _line.Clear();
            return line;
        }
    }

    /// <summary>
    /// Keeps what Docker.DotNet reports through <see cref="IProgress{T}"/>, as it reports it,
    /// so it is there once the call returns; <see cref="Progress{T}"/> would hand it to the
    /// thread pool and could be late.
    /// </summary>
    private sealed class Last<T> : IProgress<T>
        where T : class
    {
        public T? Value { get; private set; }

        public void Report(T value) => Value = value;
    }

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
