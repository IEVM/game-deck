# 1. Record architecture decisions

- **Date:** 2026-12-14
- **Status:** Accepted

## Context

GameDeck's design is discussed before each step of the [implementation plan](../implementation-plan.md) is built. The decisions made before any code existed are listed in the plan's decision table, with the reasoning in the plan's sections.

Later decisions are made in the middle of work, often to settle a trade-off. If only the outcome is kept, a future reader cannot tell whether a choice was deliberate, which alternatives were weighed, or whether the reasons still hold, and decisions are either kept out of caution or undone by accident.

## Decision

Every decision that is hard to reverse, or that a reader would reasonably question, gets an architecture decision record in `docs/adr/`:

- One Markdown file per decision, numbered in order: `NNNN-short-title.md`.
- Sections: **Context** (the situation and the forces at play), **Decision** (what was decided), **Consequences** (what becomes easier, what becomes harder, what to watch).
- A record is written in the pull request that implements the decision, so it is reviewed with the code.
- An accepted record is not rewritten. A changed decision gets a new record, and the old one's status becomes "Superseded by NNNN".
- The plan's decision table links to the record of each decision made after step 0.

## Consequences

- The reasons for the design are kept next to the code and reviewed like it.
- Writing a record takes a few minutes per decision; small, easily reversed choices do not need one.
- The decisions from before step 0 stay in the plan rather than being copied into records, so there is one place for each.
