using GameDeck.Core.Accounts;
using GameDeck.Core.Activity;
using GameDeck.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Core.Tests.Accounts;

public sealed class OwnerSetupTests : IAsyncLifetime
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private TestServices _services = null!;
    private AsyncServiceScope _scope;

    private OwnerSetup Setup => _scope.ServiceProvider.GetRequiredService<OwnerSetup>();

    private string Code => _scope.ServiceProvider.GetRequiredService<SetupCode>().Value;

    public async ValueTask InitializeAsync()
    {
        _services = await TestServices.StartAsync();
        _scope = _services.CreateScope();
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Fresh_panel_needs_setup()
    {
        (await Setup.IsPendingAsync(Cancellation)).ShouldBeTrue();
    }

    [Fact]
    public async Task Creates_the_owner_with_the_code_from_the_log()
    {
        var result = await Setup.CreateOwnerAsync(Code, "  lukas ", "a long enough password", Cancellation);

        result.Succeeded.ShouldBeTrue();
        (await Setup.IsPendingAsync(Cancellation)).ShouldBeFalse();

        var users = _scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var owner = await users.FindByNameAsync("lukas");
        owner.ShouldNotBeNull();
        owner.IsOwner.ShouldBeTrue();
        owner.MustChangePassword.ShouldBeFalse();
        (await users.CheckPasswordAsync(owner, "a long enough password")).ShouldBeTrue();

        var logged = await _scope.ServiceProvider.GetRequiredService<IActivityLog>().ListRecentAsync(10, Cancellation);
        logged.ShouldHaveSingleItem().Action.ShouldBe(ActivityAction.OwnerCreated);
        logged[0].ActorName.ShouldBe("lukas");
    }

    [Fact]
    public async Task Refuses_a_wrong_code()
    {
        var result = await Setup.CreateOwnerAsync("AAAAA-AAAAA-AAAAA", "lukas", "a long enough password", Cancellation);

        result.Error.ShouldBe(AccountErrors.WrongSetupCode);
        (await Setup.IsPendingAsync(Cancellation)).ShouldBeTrue();
    }

    [Fact]
    public async Task Refuses_once_an_owner_exists()
    {
        await Setup.CreateOwnerAsync(Code, "lukas", "a long enough password", Cancellation);

        var second = await Setup.CreateOwnerAsync(Code, "mallory", "a long enough password", Cancellation);

        second.Error.ShouldBe(AccountErrors.OwnerAlreadyExists);
    }

    [Fact]
    public async Task Refuses_a_password_shorter_than_twelve_characters()
    {
        var result = await Setup.CreateOwnerAsync(Code, "lukas", "elevenchars", Cancellation);

        result.Error!.Code.ShouldBe("accounts.rejected");
        result.Error.Message.ShouldContain("12");
        (await Setup.IsPendingAsync(Cancellation)).ShouldBeTrue();
    }
}
