using Microsoft.Data.Sqlite;

namespace GameDeck.Persistence;

/// <summary>
/// A private SQLite database in memory, for the playground and tests. It lives as long as
/// this object: SQLite drops an in-memory database when its last connection closes, so
/// one connection is kept open.
/// </summary>
public sealed class InMemoryDatabase : IDisposable
{
    private readonly SqliteConnection _keepAlive;

    public InMemoryDatabase()
    {
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"gamedeck-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
        }.ToString();

        _keepAlive = new SqliteConnection(ConnectionString);
        _keepAlive.Open();
    }

    public string ConnectionString { get; }

    public void Dispose() => _keepAlive.Dispose();
}
