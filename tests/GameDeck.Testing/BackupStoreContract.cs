using System.IO.Compression;
using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using Shouldly;
using Xunit;

namespace GameDeck.Testing;

/// <summary>
/// What every <see cref="IBackupStore"/> must do, run against restic and against the
/// simulated store. A test class inherits this, says where new repositories go, and how to
/// put files into a game data folder of its own, which starts empty.
/// </summary>
public abstract class BackupStoreContract
{
    protected const string World = "minecraft/data/world";

    protected static readonly ServerId Minecraft = new(Guid.Parse("8d4c6f0e-0b7a-4f53-9a0e-2f1d3c4b5a69"));
    protected static readonly ServerId Valheim = new(Guid.Parse("1f0e9d8c-7b6a-4c5d-8e3f-a2b1c0d9e8f7"));

    // Whole seconds, as a backup keeps the time.
    protected static readonly DateTimeOffset Noon = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    protected abstract IBackupStore Store { get; }

    /// <summary>A location no repository is in yet, of its own for each call.</summary>
    protected abstract BackupLocation NewLocation();

    /// <summary>Puts a file of that many bytes there, and the folders it is in.</summary>
    protected abstract void CreateFile(string path, int size);

    /// <summary>The files in the folder of the game data folder, by their paths inside it, with their sizes; none if it is not there.</summary>
    protected abstract IReadOnlyDictionary<string, long> FilesIn(string folder);

    /// <summary>Damages the data of the repository there, as a failing disk would, but leaves its list of backups.</summary>
    protected abstract void Damage(BackupLocation location);

    [Fact]
    public async Task Makes_a_repository_where_there_is_none_and_opens_it()
    {
        var repository = new BackupRepository(NewLocation(), "correct horse battery staple");

        (await Store.OpenAsync(repository, Cancellation)).Error!.Code.ShouldBe(BackupErrors.MissingCode);
        (await Store.CreateAsync(repository, Cancellation)).Succeeded.ShouldBeTrue();

        (await Store.OpenAsync(repository, Cancellation)).Succeeded.ShouldBeTrue();
        (await Store.ListAsync(repository, server: null, Cancellation)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task Leaves_a_repository_that_is_there_alone()
    {
        var repository = await CreateAsync();

        var again = await Store.CreateAsync(repository with { Password = "another password" }, Cancellation);

        again.Error!.Code.ShouldBe(BackupErrors.AlreadyThereCode);
        (await Store.OpenAsync(repository, Cancellation)).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task Opens_a_repository_only_with_its_password()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 10);
        var wrong = repository with { Password = "not the password" };

        (await Store.OpenAsync(wrong, Cancellation)).Error!.Code.ShouldBe(BackupErrors.WrongPasswordCode);
        (await Store.ListAsync(wrong, server: null, Cancellation)).Error!.Code.ShouldBe(BackupErrors.WrongPasswordCode);
        (await Store.BackUpAsync(wrong, Request(Minecraft, World), Cancellation)).Error!.Code.ShouldBe(BackupErrors.WrongPasswordCode);
    }

    [Fact]
    public async Task Backs_up_a_folder_and_says_what_it_holds()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        CreateFile($"{World}/region/r.0.0.mca", 4000);
        CreateFile("minecraft/data/server.properties", 100);

        var made = await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation);

        made.Succeeded.ShouldBeTrue(made.Error?.Message);
        var snapshot = made.Value;
        snapshot.Id.ShouldNotBeEmpty();
        snapshot.ShouldBe(new BackupSnapshot(snapshot.Id, Minecraft, World, BackupReason.ByHand, Noon, 5000));
        (await Store.ListAsync(repository, server: null, Cancellation)).Value.ShouldBe([snapshot]);
    }

    [Fact]
    public async Task Lists_the_backups_of_one_server_or_all_newest_first()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 10);
        CreateFile("valheim/data/worlds_local/dedicated.db", 20);

        var first = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;
        var valheim = (await Store.BackUpAsync(repository, Request(Valheim, "valheim/data/worlds_local", Noon.AddHours(1), BackupReason.Scheduled), Cancellation)).Value;
        var second = (await Store.BackUpAsync(repository, Request(Minecraft, World, Noon.AddHours(2), BackupReason.BeforeUpdate), Cancellation)).Value;

        (await Store.ListAsync(repository, Minecraft, Cancellation)).Value.ShouldBe([second, first]);
        (await Store.ListAsync(repository, server: null, Cancellation)).Value.ShouldBe([second, valheim, first]);
        second.Reason.ShouldBe(BackupReason.BeforeUpdate);
        valheim.Reason.ShouldBe(BackupReason.Scheduled);
        valheim.Size.ShouldBe(20);
    }

    [Fact]
    public async Task Keeps_the_time_to_the_second()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 10);

        var made = await Store.BackUpAsync(repository, Request(Minecraft, World, Noon.AddMilliseconds(750)), Cancellation);

        made.Value.At.ShouldBe(Noon);
    }

    [Fact]
    public async Task Backs_up_only_a_folder_there_is_into_a_repository_there_is()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 10);

        (await Store.BackUpAsync(repository, Request(Minecraft, "minecraft/data/missing"), Cancellation)).Error!.Code.ShouldBe(BackupErrors.NoFolderCode);
        var nowhere = new BackupRepository(NewLocation(), repository.Password);
        (await Store.BackUpAsync(nowhere, Request(Minecraft, World), Cancellation)).Error!.Code.ShouldBe(BackupErrors.MissingCode);
        (await Store.ListAsync(nowhere, server: null, Cancellation)).Error!.Code.ShouldBe(BackupErrors.MissingCode);
        (await Store.ListAsync(repository, server: null, Cancellation)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task Restores_what_a_backup_held_into_a_new_folder()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        CreateFile($"{World}/region/r.0.0.mca", 4000);
        var backup = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;
        CreateFile($"{World}/level.dat", 1500);
        CreateFile($"{World}/region/r.1.0.mca", 2000);

        var restored = await Store.RestoreAsync(repository, backup, "minecraft/data/.world.restore", Cancellation);

        restored.Succeeded.ShouldBeTrue(restored.Error?.Message);
        FilesIn("minecraft/data/.world.restore").ShouldBe(new Dictionary<string, long>
        {
            ["level.dat"] = 1000,
            ["region/r.0.0.mca"] = 4000,
        });
        FilesIn(World).Count.ShouldBe(3);
    }

    [Fact]
    public async Task Restores_only_into_a_folder_that_is_not_there()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        var backup = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;

        var restored = await Store.RestoreAsync(repository, backup, World, Cancellation);

        restored.Error!.Code.ShouldBe(BackupErrors.FolderThereCode);
        FilesIn(World).ShouldBe(new Dictionary<string, long> { ["level.dat"] = 1000 });
    }

    [Fact]
    public async Task Restores_only_a_backup_in_the_repository_and_leaves_nothing_when_it_cannot()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        var backup = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;
        const string Target = "minecraft/data/.world.restore";

        (await Store.RestoreAsync(repository, backup with { Id = "deadbeef" }, Target, Cancellation)).Error!.Code.ShouldBe(BackupErrors.NoBackupCode);
        (await Store.RestoreAsync(repository with { Password = "not the password" }, backup, Target, Cancellation)).Error!.Code.ShouldBe(BackupErrors.WrongPasswordCode);
        var nowhere = new BackupRepository(NewLocation(), repository.Password);
        (await Store.RestoreAsync(nowhere, backup, Target, Cancellation)).Error!.Code.ShouldBe(BackupErrors.MissingCode);

        FilesIn(Target).ShouldBeEmpty();
    }

    [Fact]
    public async Task Writes_a_zip_of_what_a_backup_held_as_it_reads_it()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        CreateFile($"{World}/region/r.0.0.mca", 4000);
        var backup = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;
        CreateFile($"{World}/level.dat", 1500);
        using var output = new MemoryStream();

        // As a response to a browser is, it cannot go back.
        var written = await Store.WriteZipAsync(repository, backup, new ForwardOnlyStream(output), Cancellation);

        written.Succeeded.ShouldBeTrue(written.Error?.Message);
        output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        zip.Entries.Where(entry => !entry.FullName.EndsWith('/')).ToDictionary(entry => entry.FullName, entry => entry.Length).ShouldBe(new Dictionary<string, long>
        {
            ["level.dat"] = 1000,
            ["region/r.0.0.mca"] = 4000,
        });
    }

    [Fact]
    public async Task Writes_nothing_for_a_backup_it_cannot_read()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        var backup = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;
        using var output = new MemoryStream();

        (await Store.WriteZipAsync(repository, backup with { Id = "deadbeef" }, output, Cancellation)).Error!.Code.ShouldBe(BackupErrors.NoBackupCode);
        (await Store.WriteZipAsync(repository with { Password = "not the password" }, backup, output, Cancellation)).Error!.Code.ShouldBe(BackupErrors.WrongPasswordCode);

        output.Length.ShouldBe(0);
    }

    [Fact]
    public async Task Forgets_the_backups_of_a_server_the_policy_does_not_keep()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 10);
        CreateFile("valheim/data/worlds_local/dedicated.db", 20);
        var first = (await Store.BackUpAsync(repository, Request(Minecraft, World, Day(1)), Cancellation)).Value;
        var valheim = (await Store.BackUpAsync(repository, Request(Valheim, "valheim/data/worlds_local", Day(2)), Cancellation)).Value;
        await Store.BackUpAsync(repository, Request(Minecraft, World, Day(14).AddHours(-3)), Cancellation);
        await Store.BackUpAsync(repository, Request(Minecraft, World, Day(14), BackupReason.BeforeUpdate), Cancellation);
        var tuesday = (await Store.BackUpAsync(repository, Request(Minecraft, World, Day(15), BackupReason.Scheduled), Cancellation)).Value;
        var newest = (await Store.BackUpAsync(repository, Request(Minecraft, World, Day(21)), Cancellation)).Value;

        // The newest by the last and the daily count, the day before by the daily count, and
        // the first by the monthly one, which it still has left when it reaches the oldest.
        var forgotten = await Store.ForgetAsync(repository, Minecraft, new BackupRetention(Last: 1, Daily: 2, Weekly: 0, Monthly: 2), Cancellation);

        forgotten.Succeeded.ShouldBeTrue(forgotten.Error?.Message);
        forgotten.Value.ShouldBe(2);
        (await Store.ListAsync(repository, server: null, Cancellation)).Value.ShouldBe([newest, tuesday, valheim, first]);
    }

    [Fact]
    public async Task Keeps_the_newest_of_each_week_counted_back_from_the_newest_that_has_one()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 10);

        // Mondays and Sundays of the weeks of the 7th, 14th and 28th; none in the week of the 21st.
        DateTimeOffset[] times = [Day(7), Day(13), Day(14), Day(20), Day(28), Day(28).AddDays(6)];
        List<BackupSnapshot> made = [];
        foreach (var at in times)
        {
            made.Add((await Store.BackUpAsync(repository, Request(Minecraft, World, at), Cancellation)).Value);
        }

        var forgotten = await Store.ForgetAsync(repository, Minecraft, new BackupRetention(Last: 0, Daily: 0, Weekly: 2, Monthly: 0), Cancellation);

        forgotten.Value.ShouldBe(4);
        (await Store.ListAsync(repository, Minecraft, Cancellation)).Value.ShouldBe([made[5], made[3]]);
    }

    [Fact]
    public async Task Forgets_and_prunes_only_in_a_repository_there_is()
    {
        var repository = await CreateAsync();
        var keep = BackupRetention.Default;

        (await Store.ForgetAsync(repository, Minecraft, keep, Cancellation)).Value.ShouldBe(0);
        (await Store.PruneAsync(repository, Cancellation)).Succeeded.ShouldBeTrue();
        (await Store.ForgetAsync(repository with { Password = "not the password" }, Minecraft, keep, Cancellation)).Error!.Code.ShouldBe(BackupErrors.WrongPasswordCode);
        (await Store.PruneAsync(repository with { Password = "not the password" }, Cancellation)).Error!.Code.ShouldBe(BackupErrors.WrongPasswordCode);
        var nowhere = new BackupRepository(NewLocation(), repository.Password);
        (await Store.ForgetAsync(nowhere, Minecraft, keep, Cancellation)).Error!.Code.ShouldBe(BackupErrors.MissingCode);
        (await Store.PruneAsync(nowhere, Cancellation)).Error!.Code.ShouldBe(BackupErrors.MissingCode);
    }

    [Fact]
    public async Task Prunes_and_still_restores_the_backups_it_kept()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        await Store.BackUpAsync(repository, Request(Minecraft, World, Day(13)), Cancellation);
        CreateFile($"{World}/level.dat", 2000);
        var kept = (await Store.BackUpAsync(repository, Request(Minecraft, World, Day(14)), Cancellation)).Value;
        await Store.ForgetAsync(repository, Minecraft, new BackupRetention(Last: 1, Daily: 0, Weekly: 0, Monthly: 0), Cancellation);

        var pruned = await Store.PruneAsync(repository, Cancellation);

        pruned.Succeeded.ShouldBeTrue(pruned.Error?.Message);
        (await Store.RestoreAsync(repository, kept, "minecraft/data/.world.restore", Cancellation)).Succeeded.ShouldBeTrue();
        FilesIn("minecraft/data/.world.restore").ShouldBe(new Dictionary<string, long> { ["level.dat"] = 2000 });
    }

    [Fact]
    public async Task Checks_a_repository_in_parts_and_reads_a_backup_whole()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        CreateFile($"{World}/region/r.0.0.mca", 4000);
        var backup = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;

        (await Store.CheckAsync(repository, 1, 52, Cancellation)).Succeeded.ShouldBeTrue();
        (await Store.CheckAsync(repository, 1, 1, Cancellation)).Succeeded.ShouldBeTrue();
        var read = await Store.ReadAsync(repository, backup, Cancellation);

        read.Succeeded.ShouldBeTrue(read.Error?.Message);
        read.Value.ShouldBe(["level.dat", "region/r.0.0.mca"], ignoreOrder: true);
        FilesIn("minecraft/data").Count.ShouldBe(2);
    }

    [Fact]
    public async Task Finds_the_damage_of_a_repository()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        var backup = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;

        Damage(repository.Location);

        (await Store.CheckAsync(repository, 1, 1, Cancellation)).Error!.Code.ShouldBe(BackupErrors.NotCheckedCode);
        (await Store.ReadAsync(repository, backup, Cancellation)).Error!.Code.ShouldBe(BackupErrors.NotRestoredCode);
    }

    [Fact]
    public async Task Checks_and_reads_only_what_is_there()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 1000);
        var backup = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;
        var nowhere = new BackupRepository(NewLocation(), repository.Password);

        (await Store.CheckAsync(nowhere, 1, 52, Cancellation)).Error!.Code.ShouldBe(BackupErrors.MissingCode);
        (await Store.CheckAsync(repository with { Password = "not the password" }, 1, 52, Cancellation)).Error!.Code.ShouldBe(BackupErrors.WrongPasswordCode);
        (await Store.ReadAsync(repository, backup with { Id = "deadbeef" }, Cancellation)).Error!.Code.ShouldBe(BackupErrors.NoBackupCode);
        (await Store.ReadAsync(nowhere, backup, Cancellation)).Error!.Code.ShouldBe(BackupErrors.MissingCode);
    }

    [Fact]
    public void Never_shows_its_secrets()
    {
        var b2 = new B2BackupLocation("homelab-backups", "gamedeck", "0051a2b3c4d5e6f0000000001", "K005secretsecretsecret");
        var repository = new BackupRepository(b2, "correct horse battery staple");

        repository.ToString().ShouldBe("the folder gamedeck of the B2 bucket homelab-backups");
        b2.ToString().ShouldNotContain("K005");
        BackupErrors.WrongPassword(b2).Message.ShouldNotContain("K005");
    }

    protected async Task<BackupRepository> CreateAsync()
    {
        var repository = new BackupRepository(NewLocation(), "correct horse battery staple");
        var created = await Store.CreateAsync(repository, Cancellation);
        created.Succeeded.ShouldBeTrue(created.Error?.Message);
        return repository;
    }

    /// <summary>A stream that only goes forward, as a response does.</summary>
    private sealed class ForwardOnlyStream(Stream inner) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        // As Kestrel's response body, it takes no synchronous writes.
        public override void Write(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Synchronous writes are not allowed.");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => inner.WriteAsync(buffer, cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.WriteAsync(buffer, offset, count, cancellationToken);
    }

    /// <summary>Noon on that day of December 2026, whose 14th is a Monday.</summary>
    protected static DateTimeOffset Day(int day) => new(2026, 12, day, 12, 0, 0, TimeSpan.Zero);

    protected static BackupRequest Request(ServerId server, string folder, DateTimeOffset? at = null, BackupReason reason = BackupReason.ByHand) =>
        new(server, folder, reason, at ?? Noon);
}
