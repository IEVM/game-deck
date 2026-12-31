using GameDeck.Core.Backups;
using GameDeck.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class BackupCheckStorageTests : IAsyncLifetime
{
    private static DateTimeOffset Sunday { get; } = new(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);

    private readonly TestSecretKey _key = new();
    private TestServices _services = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private IBackupCheckStore Checks => _services.Provider.GetRequiredService<IBackupCheckStore>();

    private IBackupSettingsStore Settings => _services.Provider.GetRequiredService<IBackupSettingsStore>();

    public async ValueTask InitializeAsync() => _services = await TestServices.StartAsync(_key.AddTo);

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task Keeps_the_last_check_of_each_destination()
    {
        var ssd = await AddAsync("Second SSD", "the backup password");
        var b2 = await AddAsync("B2", null);
        (await Checks.ListAsync(Cancellation)).ShouldBeEmpty();

        await Checks.SetAsync(new BackupCheck(ssd, Sunday, "Checking it failed: repository contains errors."), Cancellation);
        await Checks.SetAsync(new BackupCheck(ssd, Sunday.AddDays(7), null), Cancellation);
        await Checks.SetAsync(new BackupCheck(b2, Sunday, new string('x', 3000)), Cancellation);

        var checks = await Checks.ListAsync(Cancellation);
        checks.Single(check => check.Destination == ssd).ShouldBe(new BackupCheck(ssd, Sunday.AddDays(7), null));
        var kept = checks.Single(check => check.Destination == b2).Problem!;
        kept.Length.ShouldBe(BackupCheck.MaxProblemLength);
        kept.ShouldEndWith("…");
    }

    [Fact]
    public async Task A_check_goes_with_its_destination()
    {
        var ssd = await AddAsync("Second SSD", "the backup password");
        await Checks.SetAsync(new BackupCheck(ssd, Sunday, null), Cancellation);

        await Settings.RemoveAsync(ssd, Cancellation);
        await Checks.SetAsync(new BackupCheck(ssd, Sunday.AddDays(7), null), Cancellation);

        (await Checks.ListAsync(Cancellation)).ShouldBeEmpty();
    }

    private async Task<BackupDestinationId> AddAsync(string name, string? password)
    {
        var destination = new BackupDestination(BackupDestinationId.New(), name, new FolderBackupLocation(name.ToLowerInvariant().Replace(' ', '-')), Paused: false);
        await Settings.AddAsync(destination, password, Cancellation);
        return destination.Id;
    }
}
