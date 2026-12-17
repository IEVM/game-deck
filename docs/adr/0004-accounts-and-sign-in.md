# 4. Accounts and sign-in

- **Date:** 2026-12-14
- **Status:** Accepted

## Context

The panel controls the Docker socket, which is root on the host, and friends will get accounts. Sign-in has to meet OWASP ASVS level 2: strong passwords, lockout, two-factor authentication for the most powerful account, sessions that end when an account is disabled, and no forged requests. Writing this ourselves would be the riskiest code in the project.

The panel is reachable only through Tailscale, has no e-mail, and is set up by one person. Blazor Server keeps a page connected for hours, which affects how long an account change takes to reach an open page.

## Decision

**ASP.NET Core Identity** handles passwords (hashing, rules, lockout), TOTP authenticator codes, recovery codes and the sign-in cookie.

- `User` lives in Core and derives from Identity's `IdentityUser<Guid>`, using only `Microsoft.Extensions.Identity.Stores`, which has no ASP.NET Core or database dependency. The account use cases (`OwnerSetup`, `AccountManagement`, `AccountSecurity`, `ActivityHistory`) use `UserManager` and are in Core like every other use case. Persistence stores Identity's tables with EF Core.
- Accounts have a user name and no e-mail address. There is one **owner**, enforced in Core and by a unique index in the database; everyone else is a **friend**.
- **Passwords:** at least 12 characters, no composition rules (NIST SP 800-63B). **Lockout:** five failures lock the account for 15 minutes, counted per account, not per address.
- **Setup:** a fresh panel writes a one-time setup code to its log. Creating the owner needs the code, so nobody else on the tailnet can claim a new installation.
- **Two-factor:** the owner must add an authenticator app before doing anything else; friends may. Ten recovery codes are shown once.
- **Friends** get a temporary password from the owner and must replace it when they first sign in. The owner can reset it (a new temporary password; the account is unlocked and its sessions end) and can disable an account. Disabling works through Identity's `IUserConfirmation`, so sign-in refuses it.
- **Pages:** every page requires a signed-in account with its setup finished (a fallback authorization policy), unless it says otherwise. The owner's pages require the owner policy. A cookie claim marks an unfinished step (new password, two-factor), and such accounts are sent to that step.
- **Account pages** (sign-in, setup, password, two-factor) are plain server-rendered forms rather than interactive pages, because signing in sets a cookie, which needs an ordinary response. They work with Identity's `SignInManager` directly. The owner's interactive pages get their own service scope (`OwningComponentBase`), so Identity's database context does not live as long as the connection.
- **Sessions:** the cookie is named `__Host-GameDeck`. It is HTTPS-only, hidden from scripts, `SameSite=Lax`, and lasts 14 days with "keep me signed in". Requests and open pages check it against the database every minute, so a reset password or a disabled account ends sessions within a minute.
- **Keys** that sign cookies are stored in the database, so sign-ins survive restarts and self-updates.
- **Forms** carry antiforgery tokens. Sign-out is a form post that checks the token itself, because the middleware only records the result for endpoints without form parameters.
- **Activity log:** every account event goes in it, including failed sign-ins, with the name that was typed.
- **Playground only:** the playground signs visitors in as a sample owner and can switch to a sample friend or to signed out (see the implementation plan). This code is in `GameDeck.Playground`, and a test proves the production host does not ship that assembly.

## Consequences

- The security-critical parts are Identity's, maintained and reviewed by Microsoft. GameDeck's own code decides who may do what.
- Core depends on one Identity package. Moving away from Identity would touch Core's account use cases, though not the rest of Core.
- Identity security fixes arrive as packages: they are referenced at the patched version even when the SDK in `flake.lock` still has an older runtime. 11.0.1 fixes CVE-2026-133289 and CVE-2026-136581.
- Without e-mail there is no self-service password reset. The owner resets friends' passwords. If the owner loses their password and their recovery codes, recovery needs access to the host: `--reset-owner` in the panel's container gives the owner a temporary password and turns off two-factor, which the owner then sets up again (see the deployment guide).
- The antiforgery cookie is HTTPS-only when the request is HTTPS, rather than always, because the antiforgery system refuses to work otherwise on `http://localhost` while developing. Behind `tailscale serve` every request is HTTPS, which the panel learns from `X-Forwarded-Proto` (ADR 6). The sign-in cookie is HTTPS-only always.
- The account pages cannot use MudBlazor's inputs, which only work on interactive pages. They use a small `AccountField` component styled to match.
