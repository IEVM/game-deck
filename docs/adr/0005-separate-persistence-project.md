# 5. A separate persistence project

- **Date:** 2026-12-14
- **Status:** Accepted

## Context

The plan put the database and the Docker and host adapters together in `GameDeck.Infrastructure`. Accounts made the playground need a real database: it signs in with real cookies and stores real accounts. But it must never be able to reach Docker or the host's files. With one project, the playground would have to ship the Docker adapter and simply not register it, which is the kind of "a setting decides" safety the architecture avoids.

## Decision

The database moves to its own project, `GameDeck.Persistence`: the EF Core context, Identity's stores, migrations, the activity log, and the read models for pages. `GameDeck.Infrastructure` keeps only adapters to the outside world: Docker, the host's counters, the catalog download.

- The production host uses Core, Persistence, Infrastructure and Ui.
- The playground uses Core, Persistence, Simulation and Ui, with an in-memory SQLite database that is created fresh on each start.
- Tests that need the database use Persistence directly, through the shared `GameDeck.Testing` helpers.

## Consequences

- The playground uses the real database and real migrations, but cannot ship Docker code. Like the simulation in production, this is decided by project references, not by settings.
- One more project. The dependency rules stay simple: Persistence and Infrastructure both depend only on Core.
