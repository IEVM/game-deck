using GameDeck.Core.Accounts;

namespace GameDeck.Core.Tests.Accounts;

public sealed class TemporaryPasswordTests
{
    [Fact]
    public void Is_sixteen_characters_without_lookalikes()
    {
        TemporaryPassword.For("anna").Password.ShouldMatch("^[a-km-np-zA-HJ-NP-Z2-9]{16}$");
    }

    [Fact]
    public void Does_not_reveal_the_password_when_logged()
    {
        var password = TemporaryPassword.For("anna");

        password.ToString().ShouldNotContain(password.Password);
        password.ToString().ShouldContain("anna");
    }
}
