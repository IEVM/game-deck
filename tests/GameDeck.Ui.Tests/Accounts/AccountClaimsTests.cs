using GameDeck.Core.Accounts;
using GameDeck.Ui.Accounts;

namespace GameDeck.Ui.Tests.Accounts;

public sealed class AccountClaimsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_owner_without_two_factor_has_to_add_it()
    {
        var owner = new User("lukas", AccountRole.Owner, _now);

        AccountClaims.PendingStep(owner).ShouldBe(AccountClaims.PendingTwoFactor);
    }

    [Fact]
    public void A_friend_without_two_factor_is_ready()
    {
        AccountClaims.PendingStep(new User("anna", AccountRole.Friend, _now)).ShouldBeNull();
    }

    [Fact]
    public void A_temporary_password_comes_first()
    {
        var friend = new User("anna", AccountRole.Friend, _now) { MustChangePassword = true };

        AccountClaims.PendingStep(friend).ShouldBe(AccountClaims.PendingPassword);
    }
}
