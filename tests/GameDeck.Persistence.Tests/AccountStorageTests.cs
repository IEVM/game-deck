using GameDeck.Core.Accounts;
using GameDeck.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Persistence.Tests;

public sealed class AccountStorageTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Database_refuses_a_second_owner()
    {
        await using var services = await TestServices.StartAsync();
        await using var context = services.CreateDbContext();
        var now = services.Time.GetUtcNow();
        context.Users.Add(new User("first", AccountRole.Owner, now));
        await context.SaveChangesAsync(Cancellation);

        context.Users.Add(new User("second", AccountRole.Owner, now));

        var refused = await Should.ThrowAsync<DbUpdateException>(() => context.SaveChangesAsync(Cancellation));
        refused.InnerException!.Message.ShouldContain("UNIQUE constraint failed: Users.Role");
    }

    [Fact]
    public async Task Directory_lists_the_owner_first_then_friends_by_name()
    {
        await using var services = await TestServices.StartAsync();
        var directory = services.Provider.GetRequiredService<IAccountDirectory>();
        (await directory.OwnerExistsAsync(Cancellation)).ShouldBeFalse();
        (await directory.FindOwnerAsync(Cancellation)).ShouldBeNull();

        var owner = await services.CreateOwnerAsync();
        await services.CreateFriendAsync(owner, "zoe");
        await services.CreateFriendAsync(owner, "Anna");

        (await directory.OwnerExistsAsync(Cancellation)).ShouldBeTrue();
        (await directory.FindOwnerAsync(Cancellation)).ShouldBe(owner.UserId);
        var accounts = await directory.ListAsync(Cancellation);
        accounts.Select(account => account.UserName).ShouldBe([TestAccounts.OwnerName, "Anna", "zoe"]);
        accounts[0].Role.ShouldBe(AccountRole.Owner);
        accounts[1].ShouldBe(accounts[1] with
        {
            Role = AccountRole.Friend,
            CreatedAt = services.Time.GetUtcNow(),
            MustChangePassword = true,
            IsDisabled = false,
            TwoFactorEnabled = false,
            LockedOutUntil = null,
        });
    }
}
