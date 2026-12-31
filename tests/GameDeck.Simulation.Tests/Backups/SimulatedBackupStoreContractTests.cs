using GameDeck.Core.Backups;
using GameDeck.Simulation.Backups;
using GameDeck.Simulation.GameData;
using GameDeck.Testing;

namespace GameDeck.Simulation.Tests.Backups;

public sealed class SimulatedBackupStoreContractTests : BackupStoreContract
{
    private readonly SimulatedGameFiles _files = new();
    private readonly SimulatedBackupStore _store;
    private int _locations;

    public SimulatedBackupStoreContractTests() => _store = new SimulatedBackupStore(_files);

    protected override IBackupStore Store => _store;

    protected override BackupLocation NewLocation() => new FolderBackupLocation($"repository-{++_locations}");

    protected override void CreateFile(string path, int size) => _files.AddFile(path, size);

    protected override IReadOnlyDictionary<string, long> FilesIn(string folder) =>
        _files.Sizes()
            .Where(file => file.Key.StartsWith(folder + "/", StringComparison.Ordinal))
            .ToDictionary(file => file.Key[(folder.Length + 1)..], file => file.Value, StringComparer.Ordinal);

    protected override void Damage(BackupLocation location) => _store.Damage(location);

    [Fact]
    public async Task Keeps_the_files_a_backup_holds()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 10);
        CreateFile($"{World}/region/r.0.0.mca", 20);

        var snapshot = (await _store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;
        _files.Remove(World);

        _store.FilesOf(snapshot.Id).ShouldBe(new Dictionary<string, long>
        {
            [$"{World}/level.dat"] = 10,
            [$"{World}/region/r.0.0.mca"] = 20,
        });
    }

    [Fact]
    public async Task Tells_repositories_apart_by_where_they_are_not_by_the_key_that_reaches_them()
    {
        var repository = new BackupRepository(new B2BackupLocation("homelab", "gamedeck", "first-key-id", "first-key"), "password");
        (await _store.CreateAsync(repository, Cancellation)).Succeeded.ShouldBeTrue();

        var otherKey = repository with { Location = new B2BackupLocation("homelab", "gamedeck", "second-key-id", "second-key") };

        (await _store.OpenAsync(otherKey, Cancellation)).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_location_it_is_told_to_disconnect_cannot_be_reached()
    {
        var repository = await CreateAsync();

        _store.Disconnect(repository.Location);

        (await _store.OpenAsync(repository, Cancellation)).Error!.Code.ShouldBe(BackupErrors.UnreachableCode);
        (await _store.CreateAsync(repository, Cancellation)).Error!.Code.ShouldBe(BackupErrors.UnreachableCode);
    }
}
