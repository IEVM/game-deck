namespace GameDeck.Ui.Accounts;

/// <summary>The addresses of the account pages, in one place for links and redirects.</summary>
public static class AccountPaths
{
    public const string SignIn = "/account/sign-in";
    public const string SignInTwoFactor = "/account/sign-in/two-factor";
    public const string SignInRecovery = "/account/sign-in/recovery";
    public const string SignOut = "/account/sign-out";
    public const string Setup = "/account/setup";
    public const string ChangePassword = "/account/password";
    public const string TwoFactor = "/account/two-factor";
    public const string AccessDenied = "/account/access-denied";

    /// <summary>
    /// The address to continue to after signing in. Only paths on this site are allowed,
    /// so a crafted link cannot send someone elsewhere after they sign in.
    /// </summary>
    public static string SafeReturnUrl(string? returnUrl)
    {
        // "//host" and "/\host" are addresses on another site, and browsers drop tabs and
        // line breaks, so "/\t/host" becomes one too.
        var isLocalPath = returnUrl is "/" or ['/', not ('/' or '\\'), ..]
            && !returnUrl.Any(character => char.IsControl(character) || char.IsWhiteSpace(character));
        return isLocalPath ? returnUrl! : "/";
    }
}
