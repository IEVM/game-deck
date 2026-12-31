using System.Diagnostics;
using System.Runtime.Versioning;
using GameDeck.Core.Backups;
using GameDeck.Infrastructure.Backups;
using GameDeck.Infrastructure.GameData;
using GameDeck.Testing;
using Microsoft.Extensions.Options;

namespace GameDeck.Infrastructure.Tests.Backups;

/// <summary>
/// Against the real restic, as the panel's image has it, with a game data folder, a backups
/// folder and a cache of its own.
/// </summary>
public sealed class ResticBackupStoreContractTests : BackupStoreContract, IDisposable
{
    private readonly DirectoryInfo _gameData = Directory.CreateTempSubdirectory("gamedeck-restic-game-data-");
    private readonly DirectoryInfo _backups = Directory.CreateTempSubdirectory("gamedeck-restic-backups-");
    private readonly DirectoryInfo _cache = Directory.CreateTempSubdirectory("gamedeck-restic-cache-");
    private int _locations;

    public ResticBackupStoreContractTests() => Store = StoreWith(new BackupOptions { Directory = _backups.FullName, CacheDirectory = _cache.FullName });

    protected override IBackupStore Store { get; }

    public void Dispose()
    {
        _gameData.Delete(recursive: true);
        _backups.Delete(recursive: true);
        _cache.Delete(recursive: true);
    }

    protected override BackupLocation NewLocation() => new FolderBackupLocation($"repository-{++_locations}");

    protected override void CreateFile(string path, int size)
    {
        var file = new FileInfo(Path.Combine(_gameData.FullName, path));
        file.Directory!.Create();
        File.WriteAllBytes(file.FullName, new byte[size]);
    }

    protected override IReadOnlyDictionary<string, long> FilesIn(string folder)
    {
        var root = new DirectoryInfo(Path.Combine(_gameData.FullName, folder));
        return root.Exists
            ? root.EnumerateFiles("*", SearchOption.AllDirectories).ToDictionary(file => Path.GetRelativePath(root.FullName, file.FullName), file => file.Length, StringComparer.Ordinal)
            : new Dictionary<string, long>();
    }

    // Every pack, which restic keeps read-only, gets a few wrong bytes in its first piece of
    // data, after the 16 bytes that start its encryption.
    protected override void Damage(BackupLocation location)
    {
        var data = new DirectoryInfo(Path.Combine(_backups.FullName, ((FolderBackupLocation)location).Folder, "data"));
        foreach (var pack in data.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            pack.Attributes &= ~FileAttributes.ReadOnly;
            using var written = pack.OpenWrite();
            written.Position = 16;
            written.Write("garbage!"u8);
        }
    }

    [Fact]
    public async Task Lists_only_the_backups_the_panel_made()
    {
        var repository = await CreateAsync();
        CreateFile($"{World}/level.dat", 10);
        var made = (await Store.BackUpAsync(repository, Request(Minecraft, World), Cancellation)).Value;

        // As someone with the password might, by hand.
        await ResticAsync(repository, "backup", "--host", ResticBackupStore.Host, Path.Combine(_gameData.FullName, World));

        (await Store.ListAsync(repository, server: null, Cancellation)).Value.ShouldBe([made]);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task Reaches_B2_with_the_key_in_restics_environment_and_nothing_of_the_panels()
    {
        var said = Path.Combine(_backups.FullName, "said");
        var fake = Path.Combine(_backups.FullName, "restic");
        await File.WriteAllTextAsync(fake, $"#!/bin/sh\n/usr/bin/env > '{said}.env'\necho \"$@\" > '{said}.arguments'\necho 'Fatal: repository does not exist' >&2\nexit 10\n", Cancellation);
        File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var store = StoreWith(new BackupOptions { Restic = fake });
        var b2 = new B2BackupLocation("homelab-backups", "gamedeck", "0051a2b3c4d5e6f0000000001", "K005secret");

        var opened = await store.OpenAsync(new BackupRepository(b2, "correct horse battery staple"), Cancellation);

        opened.Error!.Code.ShouldBe(BackupErrors.MissingCode);
        (await File.ReadAllLinesAsync($"{said}.env", Cancellation))
            .Where(line => !line.StartsWith("PWD=", StringComparison.Ordinal) && !line.StartsWith("SHLVL=", StringComparison.Ordinal) && !line.StartsWith("_=", StringComparison.Ordinal))
            .ShouldBe(
                [
                    "RESTIC_PASSWORD=correct horse battery staple",
                    "TZ=UTC",
                    "RESTIC_REPOSITORY=b2:homelab-backups:gamedeck",
                    "B2_ACCOUNT_ID=0051a2b3c4d5e6f0000000001",
                    "B2_ACCOUNT_KEY=K005secret",
                ],
                ignoreOrder: true);
        (await File.ReadAllTextAsync($"{said}.arguments", Cancellation)).Trim().ShouldBe("--no-cache cat config");
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task Forgets_with_the_counts_set_and_prunes_without_repacking()
    {
        var said = Path.Combine(_backups.FullName, "said");
        var fake = Path.Combine(_backups.FullName, "restic");
        await File.WriteAllTextAsync(fake, $"#!/bin/sh\necho \"$@\" >> '{said}'\n[ \"$2\" = forget ] && echo '[]'\nexit 0\n", Cancellation);
        File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var store = StoreWith(new BackupOptions { Restic = fake, Directory = _backups.FullName });
        var repository = new BackupRepository(NewLocation(), "password");

        (await store.ForgetAsync(repository, Minecraft, new BackupRetention(Last: 3, Daily: 0, Weekly: 2, Monthly: 0), Cancellation)).Value.ShouldBe(0);
        (await store.PruneAsync(repository, Cancellation)).Succeeded.ShouldBeTrue();

        (await File.ReadAllLinesAsync(said, Cancellation)).ShouldBe(
            [
                $"--no-cache forget --json --retry-lock 10m --host gamedeck --tag gamedeck-server={Minecraft.Value:D} --group-by host --keep-last 3 --keep-weekly 2",
                "--no-cache prune --retry-lock 10m --max-unused unlimited",
            ]);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task Interrupts_restic_when_cancelled_so_it_takes_its_lock_away()
    {
        var said = Path.Combine(_backups.FullName, "said");
        var fake = Path.Combine(_backups.FullName, "restic");

        // As restic does on Ctrl+C: it takes its lock away and ends.
        await File.WriteAllTextAsync(
            fake,
            $"#!/bin/sh\ntrap 'echo interrupted > \"{said}\"; exit 130' INT\necho started > '{said}'\nwhile :; do :; done\n",
            Cancellation);
        File.SetUnixFileMode(fake, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var store = StoreWith(new BackupOptions { Restic = fake, Directory = _backups.FullName });
        using var cancelling = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var opening = store.OpenAsync(new BackupRepository(NewLocation(), "password"), cancelling.Token);
        await Eventually.TrueAsync(() => File.Exists(said));
        await cancelling.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(opening);
        (await File.ReadAllTextAsync(said, Cancellation)).Trim().ShouldBe("interrupted");
    }

    [Fact]
    public async Task Says_why_it_cannot_reach_a_repository()
    {
        var withoutFolder = StoreWith(new BackupOptions());
        var withoutRestic = StoreWith(new BackupOptions { Restic = Path.Combine(_backups.FullName, "no-restic"), Directory = _backups.FullName });
        var repository = new BackupRepository(NewLocation(), "password");
        Store.HasBackupsFolder.ShouldBeTrue();
        withoutFolder.HasBackupsFolder.ShouldBeFalse();

        (await withoutFolder.OpenAsync(repository, Cancellation)).Error!.Message
            .ShouldBe("The panel cannot reach the folder repository-1 of the backups folder: the panel has no backups folder. install.sh mounts one with --backups.");
        (await withoutRestic.OpenAsync(repository, Cancellation)).Error!.Message.ShouldStartWith("The panel cannot reach the folder repository-1 of the backups folder: restic does not run here");
        (await Store.OpenAsync(new BackupRepository(new FolderBackupLocation("../outside"), "password"), Cancellation)).Error!.Message
            .ShouldBe("The panel cannot reach the folder ../outside of the backups folder: that is not a folder inside the backups folder.");
    }

    private ResticBackupStore StoreWith(BackupOptions options)
    {
        var gameData = Options.Create(new GameDataOptions { Directory = _gameData.FullName });
        return new ResticBackupStore(Options.Create(options), gameData, new FolderGameFiles(gameData));
    }

    private async Task ResticAsync(BackupRepository repository, params string[] arguments)
    {
        var start = new ProcessStartInfo("restic") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["RESTIC_REPOSITORY"] = Path.Combine(_backups.FullName, ((FolderBackupLocation)repository.Location).Folder);
        start.Environment["RESTIC_PASSWORD"] = repository.Password;
        start.Environment["RESTIC_CACHE_DIR"] = _cache.FullName;
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var restic = Process.Start(start)!;
        var error = restic.StandardError.ReadToEndAsync(Cancellation);
        await restic.StandardOutput.ReadToEndAsync(Cancellation);
        await restic.WaitForExitAsync(Cancellation);
        restic.ExitCode.ShouldBe(0, await error);
    }
}
