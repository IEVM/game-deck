namespace GameDeck.Core.Containers;

/// <summary>
/// The containers on the host, shaped by what the panel needs rather than by Docker's API.
/// Containers are named by Docker's container name. Docker stands behind this in
/// production and a simulation in the playground and in tests; both pass the same
/// contract tests. Neither starts, stops, restarts or reads the log of one of GameDeck's
/// own containers (<see cref="ContainerInfo.IsPartOfGameDeck"/>): each answers
/// <see cref="ContainerErrors.PartOfGameDeck"/> instead, and their usage is not read.
/// </summary>
public interface IContainerRuntime
{
    /// <summary>All containers on the host, running or not, by name.</summary>
    Task<IReadOnlyList<ContainerInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts a container. Starting one that is running already does nothing.</summary>
    Task<Result> StartAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops a container and returns once it has stopped. That takes as long as the game
    /// needs to shut down, up to the container's stop timeout, which Compose's
    /// <c>stop_grace_period</c> sets. Cancelling only stops the waiting: the container
    /// still stops. Stopping one that is not running does nothing.
    /// </summary>
    Task<Result> StopAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Stops a container as <see cref="StopAsync"/> does, then starts it.</summary>
    Task<Result> RestartAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// The container's output, stdout and stderr together, line by line: first its last
    /// <paramref name="tail"/> lines, then each new line as it is written. The lines end
    /// when the container stops, at once if it is not running, or when the token is
    /// cancelled. If the connection to the runtime is lost, reading throws.
    /// </summary>
    Task<Result<IAsyncEnumerable<string>>> FollowLogsAsync(string name, int tail, CancellationToken cancellationToken = default);

    /// <summary>
    /// The container's output as <see cref="FollowLogsAsync"/> gives it, but first every line
    /// written since <paramref name="since"/>, and none from before, such as the lines of
    /// the last time it ran.
    /// </summary>
    Task<Result<IAsyncEnumerable<string>>> FollowLogsSinceAsync(string name, DateTimeOffset since, CancellationToken cancellationToken = default);

    /// <summary>
    /// The container's last <paramref name="tail"/> lines, stdout and stderr together, each
    /// with when it was written, without waiting for more: a stopped container's too.
    /// </summary>
    Task<Result<IReadOnlyList<LogLine>>> ReadLogsAsync(string name, int tail, CancellationToken cancellationToken = default);

    /// <summary>
    /// What each of the named containers uses now. Only those that are running are in it:
    /// one that is stopped, gone or one of GameDeck's own is left out.
    /// </summary>
    Task<IReadOnlyDictionary<string, ContainerUsage>> ReadUsageAsync(
        IReadOnlyCollection<string> names,
        CancellationToken cancellationToken = default);

    /// <summary>The RAM of the host the containers run on, as the runtime sees it.</summary>
    Task<MemorySize> GetHostMemoryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Reports every change to every container, from the moment this is called until the
    /// token is cancelled, including changes made before the caller starts reading. So
    /// call this first and list afterwards, and nothing is missed in between. If the
    /// connection to the runtime is lost, reading throws; watch and list again.
    /// </summary>
    IAsyncEnumerable<ContainerChange> Watch(CancellationToken cancellationToken);
}
