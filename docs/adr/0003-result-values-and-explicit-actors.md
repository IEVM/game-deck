# 3. Result values and explicit actors

- **Date:** 2026-12-14
- **Status:** Accepted

## Context

Most use cases can be refused for reasons that are part of normal use: the user lacks a permission, a name is taken, a server would not fit in memory. The page has to show the reason and carry on. Other failures are faults: the database is gone, or the code has a bug.

If both are exceptions, every caller needs to know which exception types are "expected", nothing reminds it to handle them, and a forgotten catch turns a refusal into an error page. If use cases read the current user from ambient state (the HTTP request), they cannot run from the scheduler or a test without faking a request, and a permission check can silently use the wrong user.

## Decision

- Use cases return `Result` or `Result<T>` for outcomes the caller must handle. A refusal is an `Error` with a stable `Code` for code and tests, and a `Message` written for the person who asked.
- Exceptions remain for faults. Reading `Value` from a failed result is a bug and throws.
- Every use case takes an `Actor` as its first argument: a signed-in user, a part of the panel (such as the scheduler), or someone anonymous. The UI builds it from the sign-in cookie. The use case looks the user up again and does not trust what the cookie says about their role.
- No library: the two types are a few dozen lines in `GameDeck.Core`.

## Consequences

- A caller cannot get a value without deciding what to do about a refusal. Tests assert the exact reason (`result.Error.ShouldBe(AccountErrors.NotAllowed)`).
- Permission checks live in Core and run the same way for the UI, the scheduler and tests.
- Messages are written once, in Core, in English. Translating them later would mean turning messages into keys.
- Looking up the actor costs one query per use case, which is negligible for this panel.
