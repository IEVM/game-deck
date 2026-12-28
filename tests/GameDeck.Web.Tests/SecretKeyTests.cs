using System.Net;
using GameDeck.Persistence;
using GameDeck.Persistence.Secrets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GameDeck.Web.Tests;

/// <summary>
/// The panel's secret key in the real host: Data Protection's keys, which sign everyone in,
/// are stored encrypted with it, and none that are not stay once the panel has one.
/// </summary>
public sealed class SecretKeyTests
{
    private const string FriendName = "anna";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Keeps_the_sign_in_keys_encrypted_and_sign_ins_across_restarts()
    {
        await using var panel = new PanelFactory();
        var signIn = await SignInAsync(panel);

        (await KeysAsync(panel)).ShouldNotBeEmpty();
        (await KeysAsync(panel)).ShouldAllBe(key => key.Contains("<encryptedKey ") && !key.Contains("requiresEncryption"));

        await using var restarted = await panel.RestartAsync();
        (await IsSignedInAsync(restarted, signIn)).ShouldBeTrue();
    }

    [Fact]
    public async Task Taking_a_secret_key_into_use_takes_away_the_keys_stored_without_one()
    {
        await using var panel = PanelFactory.WithoutSecretKey();
        var signIn = await SignInAsync(panel);
        (await KeysAsync(panel)).ShouldContain(key => key.Contains("requiresEncryption=\"true\""));

        await using var restarted = await panel.RestartAsync(SecretKey.Generate());

        // The panel makes a new key, encrypted, as it starts.
        (await KeysAsync(restarted)).ShouldAllBe(key => key.Contains("<encryptedKey ") && !key.Contains("requiresEncryption"));
        (await IsSignedInAsync(restarted, signIn)).ShouldBeFalse();
        restarted.Logs.GetSnapshot().ShouldContain(record => record.Message == "Took away 1 sign-in keys that were stored without the secret key; everyone signs in again");

        await SignInAgainAsync(restarted, signIn);
        (await IsSignedInAsync(restarted, signIn)).ShouldBeTrue();
    }

    [Fact]
    public async Task With_another_secret_key_everyone_signs_in_again()
    {
        await using var panel = new PanelFactory();
        var signIn = await SignInAsync(panel);

        await using var restarted = await panel.RestartAsync(SecretKey.Generate());

        (await IsSignedInAsync(restarted, signIn)).ShouldBeFalse();
        await SignInAgainAsync(restarted, signIn);
        (await IsSignedInAsync(restarted, signIn)).ShouldBeTrue();
    }

    // A friend with a temporary password, who is sent to choose their own once signed in.
    private static async Task<SignIn> SignInAsync(PanelFactory panel)
    {
        await panel.CreateOwnerAsync();
        var signIn = new SignIn(new CookieContainer(), await panel.CreateFriendAsync(FriendName));
        await SignInAgainAsync(panel, signIn);
        return signIn;
    }

    private static async Task SignInAgainAsync(PanelFactory panel, SignIn signIn)
    {
        var browser = panel.CreateBrowser(signIn.Cookies);
        var page = await browser.OpenAsync("/account/sign-in", Cancellation);
        var signedIn = await browser.SubmitAsync(page, "sign-in", new Dictionary<string, string>
        {
            ["Input.UserName"] = FriendName,
            ["Input.Password"] = signIn.Password,
        }, Cancellation);
        signedIn.Path.ShouldBe("/account/password");
    }

    private static async Task<bool> IsSignedInAsync(PanelFactory panel, SignIn signIn) =>
        (await panel.CreateBrowser(signIn.Cookies).OpenAsync("/account/password", Cancellation)).Path == "/account/password";

    private static async Task<IReadOnlyList<string>> KeysAsync(PanelFactory panel)
    {
        await using var context = await panel.Services.GetRequiredService<IDbContextFactory<GameDeckDbContext>>().CreateDbContextAsync(Cancellation);
        return await context.DataProtectionKeys.Select(key => key.Xml ?? "").ToListAsync(Cancellation);
    }

    private sealed record SignIn(CookieContainer Cookies, string Password);
}
