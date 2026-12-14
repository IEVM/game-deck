using Microsoft.AspNetCore.Identity;

namespace GameDeck.Core.Accounts;

internal static class IdentityResultExtensions
{
    /// <summary>Turns Identity's refusal (a short password, a taken name) into an <see cref="Error"/>.</summary>
    public static Error ToError(this IdentityResult result) =>
        AccountErrors.Rejected(string.Join(" ", result.Errors.Select(error => error.Description)));
}
