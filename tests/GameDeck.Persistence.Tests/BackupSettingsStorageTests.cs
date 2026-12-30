using System.Text;
using GameDeck.Core.Backups;
using GameDeck.Persistence.Secrets;
using GameDeck.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class BackupSettingsStorageTests : IAsyncLifetime
{
    private const string Password = "the backup password the owner kept";

    private readonly TestSecretKey _key = new();
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IBackupSettingsStore Store => _services.Provider.GetRequiredService<IBackupSettingsStore>();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync(_key.AddTo);

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Keeps_the_password_and_the_destinations_listed_by_name()
    {
        Store.KeepsSecrets.ShouldBeTrue();
        (await Store.LoadAsync(Cancellation)).Value.ShouldBe(BackupSettings.None);

        var ssd = new BackupDestination(BackupDestinationId.New(), "Second SSD", new FolderBackupLocation("gamedeck"), Paused: false);
        var b2 = new BackupDestination(BackupDestinationId.New(), "b2", new B2BackupLocation("homelab-backups", "gamedeck", "0055id", "K005secret"), Paused: true);
        await Store.AddAsync(ssd, Password, Cancellation);
        await Store.AddAsync(b2, null, Cancellation);

        var loaded = (await Store.LoadAsync(Cancellation)).Value;
        loaded.Password.ShouldBe(Password);
        loaded.Destinations.ShouldBe([b2, ssd]);
    }

    [Fact]
    public async Task Keeps_the_secrets_sealed_and_says_nothing_of_them()
    {
        var b2 = new BackupDestination(BackupDestinationId.New(), "B2", new B2BackupLocation("homelab-backups", "gamedeck", "0055id", "K005secret"), Paused: false);
        await Store.AddAsync(b2, Password, Cancellation);

        var database = await DumpAsync();
        database.ShouldContain("homelab-backups");
        database.ShouldContain("0055id");
        database.ShouldNotContain("K005secret");
        database.ShouldNotContain(Password);
        (await Store.LoadAsync(Cancellation)).Value.ToString().ShouldNotContain(Password);
    }

    [Fact]
    public async Task Replaces_a_destination_and_removes_one()
    {
        var ssd = new BackupDestination(BackupDestinationId.New(), "Second SSD", new FolderBackupLocation("gamedeck"), Paused: false);
        var b2 = new BackupDestination(BackupDestinationId.New(), "B2", new B2BackupLocation("homelab-backups", "gamedeck", "0055id", "K005secret"), Paused: false);
        await Store.AddAsync(ssd, Password, Cancellation);
        await Store.AddAsync(b2, null, Cancellation);

        var replaced = b2 with { Name = "Cloud", Location = new B2BackupLocation("homelab-backups", "gamedeck", "0055other", "K005other"), Paused = true };
        await Store.UpdateAsync(replaced, Cancellation);
        await Store.RemoveAsync(ssd.Id, Cancellation);

        var loaded = (await Store.LoadAsync(Cancellation)).Value;
        loaded.Password.ShouldBe(Password);
        loaded.Destinations.ShouldBe([replaced]);
    }

    [Fact]
    public async Task Forgets_everything_but_the_backups()
    {
        await Store.AddAsync(new BackupDestination(BackupDestinationId.New(), "Second SSD", new FolderBackupLocation("gamedeck"), Paused: false), Password, Cancellation);

        await Store.ForgetAsync(Cancellation);

        (await Store.LoadAsync(Cancellation)).Value.ShouldBe(BackupSettings.None);
    }

    [Fact]
    public async Task Settings_stored_with_another_secret_key_are_locked()
    {
        await Store.AddAsync(new BackupDestination(BackupDestinationId.New(), "Second SSD", new FolderBackupLocation("gamedeck"), Paused: false), Password, Cancellation);
        using var other = new TestSecretKey();
        SecretKey.TryRead(other.File, out var otherKey).ShouldBeTrue();
        var sealedElsewhere = otherKey.Encrypt(Encoding.UTF8.GetBytes(Password), "Backup password");

        await using (var context = _services.CreateDbContext())
        {
            await context.Database.ExecuteSqlAsync($"UPDATE BackupPassword SET SealedPassword = {sealedElsewhere}", Cancellation);
        }

        (await Store.LoadAsync(Cancellation)).Error.ShouldBe(BackupDestinationErrors.Locked);
    }

    [Fact]
    public async Task A_b2_key_opens_only_in_the_row_it_was_stored_in()
    {
        var first = new BackupDestination(BackupDestinationId.New(), "B2", new B2BackupLocation("homelab-backups", "gamedeck", "0055id", "K005secret"), Paused: false);
        var second = new BackupDestination(BackupDestinationId.New(), "Other", new B2BackupLocation("other-backups", "gamedeck", "0055other", "K005other"), Paused: false);
        await Store.AddAsync(first, Password, Cancellation);
        await Store.AddAsync(second, null, Cancellation);

        await using (var context = _services.CreateDbContext())
        {
            await context.Database.ExecuteSqlAsync(
                $"UPDATE BackupDestinations SET SealedB2Key = (SELECT SealedB2Key FROM BackupDestinations WHERE Name = 'B2') WHERE Name = 'Other'",
                Cancellation);
        }

        (await Store.LoadAsync(Cancellation)).Error.ShouldBe(BackupDestinationErrors.Locked);
    }

    [Fact]
    public async Task Without_a_secret_key_it_keeps_no_secrets()
    {
        await using var services = await TestServices.StartAsync();
        var store = services.Provider.GetRequiredService<IBackupSettingsStore>();

        store.KeepsSecrets.ShouldBeFalse();
        (await store.LoadAsync(Cancellation)).Value.ShouldBe(BackupSettings.None);
        await Should.ThrowAsync<InvalidOperationException>(() => store.AddAsync(
            new BackupDestination(BackupDestinationId.New(), "Second SSD", new FolderBackupLocation("gamedeck"), Paused: false), Password, Cancellation));
    }

    [Theory]
    [InlineData("INSERT INTO BackupPassword (Id, SealedPassword) VALUES (2, x'00')")]
    [InlineData("INSERT INTO BackupDestinations (Id, Name, Kind, Path, Paused) VALUES ('0195a5c0-0000-7000-8000-000000000001', 'B2', 'B2', 'gamedeck', 0)")]
    [InlineData("INSERT INTO BackupDestinations (Id, Name, Kind, Path, Bucket, B2KeyId, SealedB2Key, Paused) VALUES ('0195a5c0-0000-7000-8000-000000000001', 'SSD', 'Folder', 'gamedeck', 'bucket', 'id', x'00', 0)")]
    public async Task Database_refuses_a_second_password_or_a_destination_of_mixed_kinds(string insert)
    {
        await using var context = _services.CreateDbContext();

        await Should.ThrowAsync<SqliteException>(() => context.Database.ExecuteSqlRawAsync(insert, Cancellation));
    }

    // Every value in the backup tables, as text, as someone with a copy of the database reads them.
    private async Task<string> DumpAsync()
    {
        await using var context = _services.CreateDbContext();
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync(Cancellation);
        var text = new StringBuilder();
        foreach (var table in new[] { "BackupPassword", "BackupDestinations" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table}";
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            while (await reader.ReadAsync(Cancellation))
            {
                for (var column = 0; column < reader.FieldCount; column++)
                {
                    text.AppendLine(reader.GetValue(column) is byte[] bytes ? Encoding.UTF8.GetString(bytes) : reader.GetValue(column).ToString());
                }
            }
        }

        return text.ToString();
    }
}
