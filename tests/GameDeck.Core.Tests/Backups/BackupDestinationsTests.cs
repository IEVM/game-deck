using GameDeck.Core.Activity;
using GameDeck.Core.Backups;
using GameDeck.Core.Servers;
using GameDeck.Simulation.Backups;
using GameDeck.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Backups;

public sealed class BackupDestinationsTests : IAsyncLifetime
{
    private const string Password = "the backup password the owner kept";

    private static FolderBackupLocation Ssd { get; } = new("gamedeck");
    private static B2BackupLocation B2 { get; } = new("homelab-backups", "gamedeck", "0055id", "K005secret");

    private readonly TestSecretKey _key = new();
    private TestServices _services = null!;
    private Actor _owner = null!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private SimulatedBackupStore Backups => _services.Provider.GetRequiredService<SimulatedBackupStore>();

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync(_key.AddTo);
        _owner = await _services.CreateOwnerAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        _key.Dispose();
    }

    [Fact]
    public async Task The_first_destination_brings_the_password_and_makes_its_repository()
    {
        await ShouldHaveNoneAsync();

        var added = (await WithAsync(destinations => destinations.AddAsync(_owner, "  Second SSD ", new FolderBackupLocation(" /gamedeck/ "), Password, Cancellation))).Value;

        added.NewRepository.ShouldBeTrue();
        added.Destination.ShouldBe(new BackupDestinationSummary(added.Destination.Id, "Second SSD", Ssd.Name, null, Paused: false));
        (await Backups.OpenAsync(new BackupRepository(Ssd, Password), Cancellation)).Succeeded.ShouldBeTrue();
        var listed = (await WithAsync(destinations => destinations.ListAsync(_owner, Cancellation))).Value;
        listed.HasPassword.ShouldBeTrue();
        listed.Destinations.ShouldBe([added.Destination]);
    }

    [Fact]
    public async Task Later_destinations_use_the_same_password_and_take_none()
    {
        await AddFirstAsync();

        (await WithAsync(destinations => destinations.AddAsync(_owner, "B2", B2, "another", Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.PasswordKept);
        var added = (await WithAsync(destinations => destinations.AddAsync(_owner, "B2", B2, null, Cancellation))).Value;

        added.Destination.ShouldBe(new BackupDestinationSummary(added.Destination.Id, "B2", B2.Name, "0055id", Paused: false));
        (await Backups.OpenAsync(new BackupRepository(B2, Password), Cancellation)).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_repository_made_before_is_used_as_it_is_with_its_password()
    {
        (await Backups.CreateAsync(new BackupRepository(Ssd, "from the old panel"), Cancellation)).Succeeded.ShouldBeTrue();

        (await WithAsync(destinations => destinations.AddAsync(_owner, "Second SSD", Ssd, "wrong", Cancellation))).Error
            .ShouldBe(BackupErrors.WrongPassword(Ssd));
        (await WithAsync(destinations => destinations.ListAsync(_owner, Cancellation))).Value.HasPassword.ShouldBeFalse();

        var added = (await WithAsync(destinations => destinations.AddAsync(_owner, "Second SSD", Ssd, "from the old panel", Cancellation))).Value;
        added.NewRepository.ShouldBeFalse();

        // Later destinations take the password of the first.
        (await Backups.CreateAsync(new BackupRepository(B2, Password), Cancellation)).Succeeded.ShouldBeTrue();
        (await WithAsync(destinations => destinations.AddAsync(_owner, "B2", B2, null, Cancellation))).Error
            .ShouldBe(BackupErrors.WrongPassword(B2));
    }

    [Fact]
    public async Task The_first_destination_needs_a_password()
    {
        (await WithAsync(destinations => destinations.AddAsync(_owner, "Second SSD", Ssd, null, Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.PasswordNeeded);
        (await WithAsync(destinations => destinations.AddAsync(_owner, "Second SSD", Ssd, "", Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.PasswordNeeded);
        (await WithAsync(destinations => destinations.AddAsync(_owner, "Second SSD", Ssd, new string('x', BackupPassword.MaxLength + 1), Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.PasswordNeeded);
    }

    [Fact]
    public async Task Without_a_backups_folder_destinations_are_b2_buckets_only()
    {
        Backups.HasBackupsFolder = false;

        (await WithAsync(destinations => destinations.ListAsync(_owner, Cancellation))).Value.HasBackupsFolder.ShouldBeFalse();
        (await WithAsync(destinations => destinations.AddAsync(_owner, "Second SSD", Ssd, Password, Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.NoBackupsFolder);
        (await WithAsync(destinations => destinations.AddAsync(_owner, "B2", B2, Password, Cancellation))).Succeeded.ShouldBeTrue();
    }

    [Fact]
    public async Task A_destination_that_cannot_be_reached_is_not_added()
    {
        Backups.Disconnect(B2);

        var refused = await WithAsync(destinations => destinations.AddAsync(_owner, "B2", B2, Password, Cancellation));

        refused.Error!.Code.ShouldBe(BackupErrors.UnreachableCode);
        await ShouldHaveNoneAsync();
    }

    [Theory]
    [InlineData("", "gamedeck", "backup-destinations.invalid-name")]
    [InlineData("an awfully long name for a backup destination, longer than anyone needs", "gamedeck", "backup-destinations.invalid-name")]
    [InlineData("Tab\there", "gamedeck", "backup-destinations.invalid-name")]
    [InlineData("Second SSD", "", "backup-destinations.invalid-folder")]
    [InlineData("Second SSD", "..", "backup-destinations.invalid-folder")]
    [InlineData("Second SSD", "gamedeck/../../etc", "backup-destinations.invalid-folder")]
    public async Task Refuses_a_name_or_folder_that_is_not_one(string name, string folder, string code)
    {
        var refused = await WithAsync(destinations => destinations.AddAsync(_owner, name, new FolderBackupLocation(folder), Password, Cancellation));

        refused.Error!.Code.ShouldBe(code);
    }

    [Theory]
    [InlineData("short", "gamedeck", "0055id", "K005secret", "backup-destinations.invalid-bucket")]
    [InlineData("homelab_backups", "gamedeck", "0055id", "K005secret", "backup-destinations.invalid-bucket")]
    [InlineData("homelab-backups", "../gamedeck", "0055id", "K005secret", "backup-destinations.invalid-folder")]
    [InlineData("homelab-backups", "gamedeck", "", "K005secret", "backup-destinations.invalid-b2-key")]
    [InlineData("homelab-backups", "gamedeck", "0055id", "K005 secret", "backup-destinations.invalid-b2-key")]
    public async Task Refuses_a_b2_location_that_is_not_one(string bucket, string path, string keyId, string key, string code)
    {
        var refused = await WithAsync(destinations => destinations.AddAsync(_owner, "B2", new B2BackupLocation(bucket, path, keyId, key), Password, Cancellation));

        refused.Error!.Code.ShouldBe(code);
    }

    [Fact]
    public async Task Refuses_a_second_destination_of_the_same_name_or_repository()
    {
        await AddFirstAsync();

        (await WithAsync(destinations => destinations.AddAsync(_owner, "second ssd", new FolderBackupLocation("other"), null, Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.NameTaken);
        (await WithAsync(destinations => destinations.AddAsync(_owner, "Again", Ssd, null, Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.AlreadyAdded("Second SSD"));
        await WithAsync(destinations => destinations.AddAsync(_owner, "B2", B2, null, Cancellation));
        (await WithAsync(destinations => destinations.AddAsync(_owner, "B2 again", B2 with { Bucket = "HOMELAB-backups", KeyId = "0055other" }, null, Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.AlreadyAdded("B2"));
    }

    [Fact]
    public async Task The_owner_renames_pauses_resumes_and_removes_destinations_and_each_is_logged()
    {
        var ssd = await AddFirstAsync();

        (await WithAsync(destinations => destinations.RenameAsync(_owner, ssd, "Second SSD", Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(destinations => destinations.RenameAsync(_owner, ssd, " Disk ", Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(destinations => destinations.PauseAsync(_owner, ssd, Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(destinations => destinations.PauseAsync(_owner, ssd, Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(destinations => destinations.ListAsync(_owner, Cancellation))).Value.Destinations
            .ShouldHaveSingleItem().ShouldBe(new BackupDestinationSummary(ssd, "Disk", Ssd.Name, null, Paused: true));
        (await WithAsync(destinations => destinations.ResumeAsync(_owner, ssd, Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(destinations => destinations.RemoveAsync(_owner, ssd, Cancellation))).Succeeded.ShouldBeTrue();

        // The password stays, for destinations added later, and so do the backups.
        var listed = (await WithAsync(destinations => destinations.ListAsync(_owner, Cancellation))).Value;
        listed.HasPassword.ShouldBeTrue();
        listed.Destinations.ShouldBeEmpty();
        (await Backups.OpenAsync(new BackupRepository(Ssd, Password), Cancellation)).Succeeded.ShouldBeTrue();

        // What changed nothing is not logged.
        (await ActivityAsync()).Select(entry => (entry.Action, entry.SubjectName, entry.Details)).ShouldBe(
        [
            (ActivityAction.BackupDestinationRemoved, "Disk", Ssd.Name),
            (ActivityAction.BackupDestinationResumed, "Disk", null),
            (ActivityAction.BackupDestinationPaused, "Disk", null),
            (ActivityAction.BackupDestinationRenamed, "Disk", "was Second SSD"),
            (ActivityAction.BackupDestinationAdded, "Second SSD", $"{Ssd.Name}, in a new repository"),
        ]);
    }

    [Fact]
    public async Task Replaces_a_b2_key_once_the_repository_opens_with_it()
    {
        await AddFirstAsync();
        var b2 = (await WithAsync(destinations => destinations.AddAsync(_owner, "B2", B2, null, Cancellation))).Value.Destination.Id;

        (await WithAsync(destinations => destinations.ReplaceB2KeyAsync(_owner, b2, " 0055new ", "K005new", Cancellation))).Succeeded.ShouldBeTrue();
        (await WithAsync(destinations => destinations.ReplaceB2KeyAsync(_owner, b2, "0055new", "with space", Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.InvalidB2Key);
        Backups.Disconnect(B2);
        (await WithAsync(destinations => destinations.ReplaceB2KeyAsync(_owner, b2, "0055newer", "K005newer", Cancellation))).Error!.Code
            .ShouldBe(BackupErrors.UnreachableCode);

        (await LoadAsync()).Destinations.Single(destination => destination.Id == b2).Location
            .ShouldBe(B2 with { KeyId = "0055new", Key = "K005new" });
        (await ActivityAsync())[0].ShouldSatisfyAllConditions(
            entry => entry.Action.ShouldBe(ActivityAction.BackupDestinationKeyReplaced),
            entry => entry.Details.ShouldBe("the key 0055new in place of 0055id"));
    }

    [Fact]
    public async Task A_folder_has_no_b2_key_to_replace()
    {
        var ssd = await AddFirstAsync();

        (await WithAsync(destinations => destinations.ReplaceB2KeyAsync(_owner, ssd, "0055id", "K005secret", Cancellation))).Error
            .ShouldBe(BackupDestinationErrors.NotB2);
    }

    [Fact]
    public async Task Only_the_owner_sees_and_changes_destinations()
    {
        var ssd = await AddFirstAsync();
        var (friend, _) = await _services.CreateFriendAsync(_owner, "anna");

        (await WithAsync(destinations => destinations.ListAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(destinations => destinations.ListAsync(Actor.Anonymous, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(destinations => destinations.AddAsync(friend, "B2", B2, null, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(destinations => destinations.RenameAsync(friend, ssd, "Disk", Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(destinations => destinations.ReplaceB2KeyAsync(friend, ssd, "0055id", "K005secret", Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(destinations => destinations.PauseAsync(friend, ssd, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(destinations => destinations.ResumeAsync(friend, ssd, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(destinations => destinations.RemoveAsync(friend, ssd, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);
        (await WithAsync(destinations => destinations.ForgetLockedAsync(friend, Cancellation))).Error.ShouldBe(ServerErrors.OwnerOnly);

        var gone = BackupDestinationId.New();
        (await WithAsync(destinations => destinations.RenameAsync(_owner, gone, "Disk", Cancellation))).Error.ShouldBe(BackupDestinationErrors.NotFound);
        (await WithAsync(destinations => destinations.PauseAsync(_owner, gone, Cancellation))).Error.ShouldBe(BackupDestinationErrors.NotFound);
        (await WithAsync(destinations => destinations.RemoveAsync(_owner, gone, Cancellation))).Error.ShouldBe(BackupDestinationErrors.NotFound);
    }

    [Fact]
    public async Task Without_a_secret_key_there_are_no_destinations()
    {
        await using var services = await TestServices.StartAsync();
        var owner = await services.CreateOwnerAsync();
        await using var scope = services.CreateScope();
        var destinations = scope.ServiceProvider.GetRequiredService<BackupDestinations>();

        (await destinations.ListAsync(owner, Cancellation)).Error.ShouldBe(BackupDestinationErrors.NoSecretKey);
        (await destinations.AddAsync(owner, "Second SSD", Ssd, Password, Cancellation)).Error.ShouldBe(BackupDestinationErrors.NoSecretKey);
        (await destinations.ForgetLockedAsync(owner, Cancellation)).Error.ShouldBe(BackupDestinationErrors.NoSecretKey);
    }

    [Fact]
    public async Task Settings_stored_with_another_secret_key_are_forgotten_and_set_up_again()
    {
        await AddFirstAsync();
        (await WithAsync(destinations => destinations.ForgetLockedAsync(_owner, Cancellation))).Error.ShouldBe(BackupDestinationErrors.NotLocked);
        await using (var context = _services.CreateDbContext())
        {
            await context.Database.ExecuteSqlAsync($"UPDATE BackupPassword SET SealedPassword = x'00'", Cancellation);
        }

        (await WithAsync(destinations => destinations.ListAsync(_owner, Cancellation))).Error.ShouldBe(BackupDestinationErrors.Locked);
        (await WithAsync(destinations => destinations.AddAsync(_owner, "B2", B2, Password, Cancellation))).Error.ShouldBe(BackupDestinationErrors.Locked);
        (await WithAsync(destinations => destinations.ForgetLockedAsync(_owner, Cancellation))).Succeeded.ShouldBeTrue();

        // With the password kept, the repository is the one from before.
        var added = (await WithAsync(destinations => destinations.AddAsync(_owner, "Second SSD", Ssd, Password, Cancellation))).Value;
        added.NewRepository.ShouldBeFalse();
        (await ActivityAsync()).Select(entry => entry.Action).ShouldBe(
        [
            ActivityAction.BackupDestinationAdded,
            ActivityAction.BackupSettingsForgotten,
            ActivityAction.BackupDestinationAdded,
        ]);
    }

    [Fact]
    public void Generated_passwords_are_long_random_and_easy_to_copy()
    {
        var passwords = Enumerable.Range(0, 100).Select(_ => BackupPassword.Generate()).ToList();

        passwords.ShouldAllBe(password => System.Text.RegularExpressions.Regex.IsMatch(password, "^[a-km-zA-HJ-NP-Z2-9]{5}(-[a-km-zA-HJ-NP-Z2-9]{5}){5}$"));
        passwords.Distinct().Count().ShouldBe(100);
        passwords.ShouldAllBe(password => BackupPassword.IsAcceptable(password));
    }

    private async Task<BackupDestinationId> AddFirstAsync()
    {
        var added = await WithAsync(destinations => destinations.AddAsync(_owner, "Second SSD", Ssd, Password, Cancellation));
        added.Succeeded.ShouldBeTrue(added.Error?.Message);
        return added.Value.Destination.Id;
    }

    private async Task ShouldHaveNoneAsync()
    {
        var listed = (await WithAsync(destinations => destinations.ListAsync(_owner, Cancellation))).Value;
        listed.HasPassword.ShouldBeFalse();
        listed.HasBackupsFolder.ShouldBeTrue();
        listed.Destinations.ShouldBeEmpty();
    }

    private async Task<BackupSettings> LoadAsync() =>
        (await _services.Provider.GetRequiredService<IBackupSettingsStore>().LoadAsync(Cancellation)).Value;

    private async Task<T> WithAsync<T>(Func<BackupDestinations, Task<T>> action)
    {
        await using var scope = _services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<BackupDestinations>());
    }

    private async Task<IReadOnlyList<ActivityEntry>> ActivityAsync() =>
        await _services.Provider.GetRequiredService<IActivityLog>().ListRecentAsync(50, BackupDestinations.Actions, Cancellation);
}
