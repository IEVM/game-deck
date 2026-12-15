using GameDeck.Core;
using GameDeck.Persistence;
using GameDeck.Simulation;
using GameDeck.Simulation.Containers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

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

    public static async Task<TestServices> StartAsync()
    {
        var database = new InMemoryDatabase();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(time);
        services.AddCore();
        services.AddPersistence(database.ConnectionString);
        services.AddSimulation();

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

    public GameDeckDbContext CreateDbContext() =>
        _provider.GetRequiredService<IDbContextFactory<GameDeckDbContext>>().CreateDbContext();

    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync();
        _database.Dispose();
    }
}
