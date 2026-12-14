namespace GameDeck.Core.Accounts;

/// <summary>What an authenticator app needs to start producing codes for an account.</summary>
/// <param name="SharedKey">The secret, in groups of four for typing it in by hand.</param>
/// <param name="Uri">An <c>otpauth://</c> link with the secret, shown as a QR code.</param>
public sealed record AuthenticatorSetup(string SharedKey, string Uri)
{
    // The secret must not end up in logs through the generated ToString.
    public override string ToString() => "AuthenticatorSetup { … }";
}
