using GameDeck.Core;
using GameDeck.Core.Containers;
using GameDeck.Core.Servers;
using GameDeck.Core.Updates;
using GameDeck.Core.Usage;
using GameDeck.Persistence;
using GameDeck.Simulation;
using GameDeck.Simulation.Containers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace GameDeck.Testing;

/// <summary>
/// Core and Persistence wired as the hosts wire them, on a fresh in-memory database with
/// the real migrations, with simulated containers and a clock the test controls. Nothing
/// runs in the background unless a test starts it.
/// </summary>
public sealed class TestServices : IAsyncDisposable
{
    private readonly InMemoryDatabase _database;
    private readonly ServiceProvider _provider;
    private readonly CancellationTokenSource _stopping = new();
    private Task _monitoring = Task.CompletedTask;
    private Task _updates = Task.CompletedTask;
    private Task _sampling = Task.CompletedTask;
    private Task _recording = Task.CompletedTask;

    private TestServices(InMemoryDatabase database, ServiceProvider provider, FakeTimeProvider time)
    {
        _database = database;
        _provider = provider;
        Time = time;
    }

    /// <summary>Starts at 2026-12-14 12:00 UTC; move it with <c>Advance</c>.</summary>
    public FakeTimeProvider Time { get; }

    public IServiceProvider Provider => _provider;

    /// <summary>The simulated containers on the host, empty at the start.</summary>
    public SimulatedContainerRuntime Containers => _provider.GetRequiredService<SimulatedContainerRuntime>();

    /// <param name="configure">Changes to the services after they are added, such as a runtime that wraps the simulated one.</param>
    public static async Task<TestServices> StartAsync(Action<IServiceCollection>? configure = null)
    {
        var database = new InMemoryDatabase();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(time);
        services.AddCore();
        services.AddPersistence(database.ConnectionString);
        services.AddSimulation();
        configure?.Invoke(services);

        var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true,
        });

        await provider.MigrateDatabaseAsync();
        return new TestServices(database, provider, time);
    }

    /// <summary>A new scope, like one request or one page in the app.</summary>
    public AsyncServiceScope CreateScope() => _provider.CreateAsyncScope();

    /// <summary>
    /// Starts the container monitor, as the hosts do in the background, and waits until it
    /// knows the containers. It runs until these services are disposed.
    /// </summary>
    public async Task<ContainerMonitor> StartContainerMonitorAsync()
    {
        var monitor = _provider.GetRequiredService<ContainerMonitor>();
        _monitoring = monitor.RunAsync(_stopping.Token);
        await Eventually.TrueAsync(() => monitor.IsAvailable);
        return monitor;
    }

    /// <summary>
    /// Starts the update monitor, as the hosts do in the background. It reads the updater at
    /// once and then whenever <see cref="Time"/> has moved on by its interval, until these
    /// services are disposed.
    /// </summary>
    public UpdateMonitor StartUpdateMonitor()
    {
        var monitor = _provider.GetRequiredService<UpdateMonitor>();
        _updates = monitor.RunAsync(_stopping.Token);
        return monitor;
    }

    /// <summary>
    /// Starts the usage sampler, as the hosts do in the background. It samples at once and
    /// then whenever <see cref="Time"/> has moved on by its interval, until these services
    /// are disposed.
    /// </summary>
    public UsageSampler StartUsageSampler()
    {
        var sampler = _provider.GetRequiredService<UsageSampler>();
        _sampling = sampler.RunAsync(_stopping.Token);
        return sampler;
    }

    /// <summary>
    /// Starts the usage recorder, as the hosts do in the background, until these services
    /// are disposed. It hears of samples from the moment it starts, so start it before the
    /// sampler for the first sample to count.
    /// </summary>
    public UsageRecorder StartUsageRecorder()
    {
        var recorder = _provider.GetRequiredService<UsageRecorder>();
        _recording = recorder.RunAsync(_stopping.Token);
        return recorder;
    }

    /// <summary>
    /// Adds a running container as a server, one that takes <paramref name="saving"/> to
    /// stop, and begins stopping it as <paramref name="owner"/>: a server operation then
    /// runs until <see cref="Time"/> has moved on that far.
    /// </summary>
    public async Task<ServerSummary> BeginSlowStopAsync(Actor owner, string containerName, TimeSpan saving)
    {
        Containers.Add(new SimulatedContainer(containerName, "itzg/minecraft-server") { State = ContainerState.Running, StopDuration = saving });

        await using var scope = CreateScope();
        var name = char.ToUpperInvariant(containerName[0]) + containerName[1..];
        var adopted = await scope.ServiceProvider.GetRequiredService<ServerManagement>()
            .AdoptAsync(owner, name, containerName, TestContext.Current.CancellationToken);
        var stopping = await scope.ServiceProvider.GetRequiredService<ServerControl>()
            .StopAsync(owner, adopted.Value.Id, TestContext.Current.CancellationToken);
        return stopping.Succeeded ? adopted.Value : throw new InvalidOperationException(stopping.Error!.Message);
    }

    /// <summary>
    /// Stops the background services as the host does when the panel stops: one after the
    /// other, the last added first, each until it is done or <paramref name="cancellationToken"/>
    /// gives up on it.
    /// </summary>
    public async Task StopHostedServicesAsync(CancellationToken cancellationToken)
    {
        foreach (var service in _provider.GetServices<IHostedService>().Reverse())
        {
            await service.StopAsync(cancellationToken);
        }
    }

    public GameDeckDbContext CreateDbContext() =>
        _provider.GetRequiredService<IDbContextFactory<GameDeckDbContext>>().CreateDbContext();

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        await _monitoring;
        await _updates;
        await _sampling;
        await _recording;
        _stopping.Dispose();
        await _provider.DisposeAsync();
        _database.Dispose();
    }
}
