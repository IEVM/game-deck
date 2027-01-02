# GameDeck implementation plan

GameDeck is a self-hosted panel for running game servers as Docker containers on one homelab host. This is a rewrite of the earlier Node version in .NET. This document records the decisions made so far, the engineering rules the code follows, and the order in which the work is done.

Each step starts with a discussion of its approach; nothing is implemented before that is agreed. Decisions below can still be revisited in those discussions.

## Goals

- **Shared control with permissions.** Several people log in with their own accounts. The owner decides per person and per server what they may do, for example restart one server but not touch its world. Every action records who did it.
- **Reachable from anywhere on the tailnet.** Served by `tailscale serve` at the host's Tailscale name (`https://<machine>.<tailnet>.ts.net`) with a certificate from Tailscale. Never exposed to the public internet.
- **Click and run.** New game servers are created from templates in a game catalog. No compose file has to exist first. Existing containers can be adopted as they are.
- **Hands-off updates.** The panel updates itself to the latest `main` build that passed CI, on a button press or on a schedule, and rolls back if the new version does not come up healthy. Game servers are updated by per-game recipes (Enshrouded: delete the Steam app manifest, then restart) that can be scheduled.
- **Everything the old panel did.** RAM planner with exclusive groups and quick combinations, live and history charts, logs, world upload and restore.
- **A reference codebase.** Clean code, thorough tests and deliberate design are requirements, not extras.

## Decisions

| Topic | Decision | Status |
| --- | --- | --- |
| Runtime | .NET 11, C#. Supported until November 2028, like .NET 10 LTS; move to .NET 12 (LTS) before then | Decided |
| UI | Blazor Web App, interactive server rendering, all C# | Decided |
| UI components | MudBlazor, themed after the old panel (dark navy, teal accent, flat bordered cards); usable on a phone, not designed for it first; see [ADR 0002](adr/0002-mudblazor-for-the-user-interface.md) and the [UI guidelines](ui-guidelines.md) | Decided |
| Login | ASP.NET Core Identity accounts stored by the panel; see [ADR 0004](adr/0004-accounts-and-sign-in.md) | Decided |
| Existing servers | Adopted as they are; the panel manages adopted and catalog-created servers alike | Decided |
| Git | Pull request per change, CI must pass, protected `main`; only the owner merges | Decided |
| Data access | EF Core with SQLite, under the rules in [Data access](#data-access) | Decided |
| Solution layout | See [Architecture](#architecture); the database has its own project ([ADR 0005](adr/0005-separate-persistence-project.md)) | Decided |
| Expected outcomes | Result values and an explicit actor for every use case; see [ADR 0003](adr/0003-result-values-and-explicit-actors.md) | Decided |
| Game catalog | Separate repository of declarative game manifests, see [Game catalog](#game-catalog) | Decided |
| Playground | Separate host with a simulated Docker and host, see [Playground](#playground) | Decided |
| Backups | restic; destinations chosen in the panel: the host's second SSD plus an outside cloud store; schedules set per server; see [Backups](#backups) | Decided |
| Dev environment | Nix flake with a pinned .NET SDK, see [Nix](#nix) | Decided |
| Security tooling | See [Security](#security) | Decided |
| License | AGPL-3.0 | Decided |
| Homelab host | Debian or Ubuntu with Docker Engine and the Compose plugin; the install script targets these | Decided |
| Delivery | A release for every green `main`, as a chiseled image with a signed attestation; Docker only through a socket proxy with an allow-list; HTTPS by `tailscale serve`; see [ADR 0006](adr/0006-releases-and-running-on-the-host.md) and the [deployment guide](deployment.md). Self-update by an updater sidecar that runs the new release's install script, with a backup and rollback; see [ADR 0007](adr/0007-self-update.md) | Decided |

## Architecture

### Projects

```
src/
  GameDeck.Core            What the panel does: domain rules (planner, permissions, catalog manifests),
                           use cases (start a server, grant a permission, …) and the interfaces it needs
                           from the outside world. References nothing else in the solution.
  GameDeck.Persistence     What it remembers: EF Core and SQLite, Identity's tables, migrations,
                           the activity log.
  GameDeck.Infrastructure  How it talks to the world: the Docker adapter, /proc and cgroup readers,
                           catalog download.
  GameDeck.Simulation      A simulated Docker daemon and host: containers that take time to stop,
                           RAM and CPU curves, a local catalog. Used by the playground and by tests.
  GameDeck.Ui              The Blazor components, pages and layout (a Razor class library).
  GameDeck.Web             The production host: Program.cs that wires Core + Persistence + Infrastructure + Ui.
  GameDeck.Playground      The playground host: Program.cs that wires Core + Persistence (in memory) + Simulation + Ui.
tests/
  GameDeck.Testing               helpers shared by the test projects (not a test project)
  GameDeck.Core.Tests            use cases and rules, fast, with an in-memory database where Identity needs one
  GameDeck.Persistence.Tests     migrations and queries against real SQLite
  GameDeck.Simulation.Tests      the simulated adapters keep the same contracts as the real ones
  GameDeck.Infrastructure.Tests  against real Docker
  GameDeck.Ui.Tests              component tests (bUnit)
  GameDeck.Web.Tests             the whole app in memory: login, permissions, security headers
  GameDeck.Playground.Tests      the playground starts and serves the app
```

Dependencies only point one way, and the compiler enforces it:

```
Web ──────────► Infrastructure ─┐
 ├───────────► Persistence ─────┤
 └──► Ui ───────────────────────┼──► Core
Playground ──► Simulation ──────┤
 ├───────────► Persistence ─────┘
 └──► Ui
```

Why this shape:

- **Core cannot depend on a database or on Docker**, so the rules are tested in milliseconds without either, and they cannot quietly grow a dependency on them.
- **Swapping the outside world is a host decision.** Production and playground differ only in which adapters their `Program.cs` registers. The simulated adapters are not part of the production image at all, so the production panel cannot be switched into a fake mode by a setting.
- **The hosts stay tiny.** `Web` and `Playground` hold configuration and wiring only; there is little in them to test beyond "it starts and serves the app". Each host has its own test project, because both define a `Program` class.

A test project is created together with its first real test, not before.

Inside each project, code is grouped by feature (`Servers/`, `Accounts/`, `Catalog/`, `Monitoring/`), not by technical kind (`Services/`, `Models/`).

### Sharing types between layers

Blazor Server runs the UI and the backend in one process, so there is no HTTP API between them and no duplicated request and response classes. The UI calls Core's use cases and displays the records they return. Core's domain classes are also what EF Core stores; the mapping is configured in Infrastructure, so Core needs no database attributes and there is no second set of "entity" classes to copy values between.

The one rule: the UI never gets a tracked EF entity or a `DbContext`. It works with the records the use cases return, so a component cannot save something by accident. The one exception is the account pages, which use Identity's `SignInManager` as Identity intends ([ADR 0004](adr/0004-accounts-and-sign-in.md)).

### Data access

EF Core with SQLite. EF Core avoids the usual Hibernate pain by default, and these rules keep it that way:

- No lazy loading: related data is loaded explicitly, so every query is visible in the code.
- Reads project straight into records (`Select(...)`), untracked.
- A database context lives for one operation, created by `IDbContextFactory`; Blazor Server connections live for hours, so a context per connection would hold stale data.
- The schema comes from the C# model through migrations, which are checked in, reviewed in pull requests and applied on start. Tests run against the real migrations.
- No generic repository on top: the context already is one.

The day-to-day experience is close to Prisma: the model is the schema, queries are typed and checked by the compiler, and migrations are generated.

### Dependency injection

- Constructor injection only. No service locator, no `IServiceProvider` passed around.
- Each project registers its own services in one extension method (`AddCore()`, `AddInfrastructure()`, `AddSimulation()`, `AddUi()`). The hosts' `Program.cs` are the only composition roots.
- Interfaces exist where something replaceable stands behind them: Docker, the host's counters, the catalog source, the filesystem. Classes with a single implementation are not given an interface for its own sake.
- Time comes from `TimeProvider` (the fake one in tests), never from `DateTime.Now`.
- Settings use the options pattern with validation on start, so a wrong setting stops the panel at start rather than failing later.
- Lifetimes are chosen deliberately and tested: the container is built with scope validation on in every environment.

### Patterns in use

Only where they solve a problem here:

- **Adapter**: Docker behind `IContainerRuntime`, shaped by what the panel needs rather than by Docker's API.
- **Strategy / interpreter**: catalog manifests describe game actions as steps; the panel provides the step implementations.
- **Observer**: server state, activity and samples are pushed to open pages.
- **Background work queue**: actions run outside the browser connection, so closing the page does not cancel them. One lock per server, not one for the whole panel.
- **Result values for expected outcomes** ("not enough RAM", "no permission"); exceptions are for faults.

Deliberately not used: a mediator library, CQRS, object mappers, generic repositories.

## Engineering standards

### Code quality gates

Applied to every project through `Directory.Build.props`:

- Nullable reference types on; warnings are errors.
- .NET analyzers at the recommended level, code style enforced in the build, one `.editorconfig`.
- Package versions in one place (central package management).
- Classes `sealed` unless designed for inheritance; records for values.

CI fails when any of these fail, and when `dotnet format` would change a file.

### Testing

- **Core**: unit tests with hand-written fakes (the simulated adapters) rather than mocking frameworks. Use cases built on Identity run against the real Persistence on an in-memory SQLite database, because faking Identity's seven store interfaces would only test the fake.
- **Persistence**: the real migrations against SQLite, including a check that the model has no changes without a migration.
- **Infrastructure**: against the real Docker daemon using throwaway, labelled containers that are removed afterwards.
- **Contract tests**: what an adapter interface promises is written once in `GameDeck.Testing` (such as `ContainerRuntimeContract`) and run against both the simulated and the real adapter. So the playground and Core's tests can rely on the simulation behaving like production.
- **Ui**: unit tests for the UI's own rules; pages rendered with bUnit on the panel's real services (`PageTests`), with simulated containers, so a page is tested with the use cases it calls rather than fakes of them.
- **Web**: the whole app through `WebApplicationFactory`: logging in, being refused without permission, security headers, antiforgery.
- Libraries: xUnit v3, Shouldly, NSubstitute only where a fake would be overkill.
- Test names state the behaviour (`Restart_is_refused_without_control_permission`).
- Coverage is measured and reported in CI. There is no percentage gate; reviews judge whether behaviour is tested.
- Browser end-to-end tests are left out for now (Playwright is awkward on NixOS) and revisited when the UI settles.

### Git workflow

- `main` is protected by a GitHub ruleset: changes only through pull requests, required checks and CodeQL must pass, linear history, rebase merges only, no force pushes, no deletion.
- Only the owner merges. AI-assisted pull requests are opened from the owner's account, so GitHub cannot require an approval (nobody can approve their own pull request); the owner's merge is the approval.
- Conventional Commits (`feat:`, `fix:`, `test:`, `refactor:`, `build:`, `ci:`, `docs:`), checked in CI.
- Commits are small and atomic; each one builds and passes the tests. Pull requests are merged with rebase so these commits stay in history.
- Architecture decisions are recorded as short ADRs in `docs/adr/`.

### Nix

- `flake.nix` provides a development shell with the .NET 11 SDK and the tools CI uses (gitleaks, ShellCheck, nixfmt); `flake.lock` pins the exact versions.
- Build and test with `nix develop -c dotnet build` / `dotnet test`, or inside `nix develop`. With direnv the shell loads on entering the folder.
- CI runs the same `nix develop` commands on GitHub's Ubuntu runners, so local builds and CI use the identical toolchain. `global.json` only sets the minimum SDK.
- When a .NET security release reaches NuGet before nixpkgs, the affected packages are referenced at the patched version, which replaces the runtime's copy, and the flake follows when nixpkgs catches up. Currently: the Identity packages at 11.0.1, while the SDK in `flake.lock` has the 11.0.0 runtime.
- The release image is built from a Dockerfile on Microsoft's .NET images, pinned by digest.

### Security

The panel controls Docker, which is root on the host. Security is designed in, and checked automatically. OWASP ASVS level 2 is the checklist for authentication, sessions and access control.

In the application:

- Permissions are checked in the Core use cases, not only by hiding buttons, so every entry point (UI, scheduler, a future API) passes the same check.
- Every signed-in user sees every server and its status. What they may do is granted per user per server: **Start** (within the capacity rules), **Stop/Restart** (disconnects players, so separate from Start), **Logs**, **Files** (world upload and restore), **Configure**, **Players** (letting in the players a whitelist turned away). New accounts get Start on all servers by default. The owner has everything, plus user management, adopting containers and overriding the RAM budget.
- Destructive actions always make a backup first and keep a configurable number of them; there is no action that deletes a world without one.
- Two-factor authentication (TOTP) for the owner account; account lockout per account, not per address.
- Every action goes to an activity log with its actor (a user, or the scheduler).
- Antiforgery, strict security headers and a content security policy; the container runs as a non-root user with a read-only filesystem and no added capabilities.
- The panel never holds Docker's socket: a socket proxy does, and passes on only the requests the panel's features need, only from the panel ([ADR 0006](adr/0006-releases-and-running-on-the-host.md)).
- Catalog manifests cannot ask for privileged containers, host networking, the Docker socket or host paths outside the panel's game data folder; the panel refuses such manifests.

In CI (the repository is public, so GitHub's security features are free):

| Check | Catches |
| --- | --- |
| CodeQL | Injection, path traversal and similar flaws in the C# code |
| NuGet audit (build fails on known-vulnerable packages, including transitive ones) and Dependabot | Vulnerable dependencies |
| Secret scanning with push protection, plus gitleaks in CI | Committed passwords and tokens |
| ZAP baseline scan (formerly OWASP ZAP) of the release image behind a TLS proxy, as tailscale serve reaches it, before and after setup; accepted alerts are listed with their reasons in `.github/zap/rules.tsv` | Missing headers, cookie flags, common web flaws |
| Trivy on the built image | Vulnerable packages in the container image |
| GitHub Actions pinned by commit hash, minimal token permissions | A compromised third-party action |

For self-updates, every image CI publishes carries a signed build attestation. The updater only installs an image whose signature proves it was built by this repository's workflow from `main` ([ADR 0007](adr/0007-self-update.md)).

## Game catalog

Game support lives in a separate repository, `game-deck-catalog`, so adding a game does not need a panel release.

- Each game is a manifest in YAML, checked against a JSON Schema that the panel generates from its own rules ([game manifests](game-manifests.md)): image, ports, volumes, environment, the settings shown in the "create server" form, and named actions (update, upload world, restore world) written as steps from a fixed vocabulary that the panel implements, such as *stop*, *delete file*, *start*, *wait for log line*, *swap folder with backup*.
- New games and new recipes only change the catalog. A new kind of step needs a panel release.
- The catalog's CI validates every manifest against the schema the panel publishes, and smoke-tests each template by starting it.
- The panel downloads the catalog from the catalog repository's releases, pinned to a version, and shows what changed before using a new version.
- Manifests declare the schema version they need; the panel ignores manifests it is too old for and says so.

Since a manifest can create containers, the catalog is treated as code: same protected-branch workflow, and the panel's restrictions above apply whatever a manifest says.

## Backups

There are two kinds, because they protect against different things.

**Undo points.** Before any action that changes a world (upload, restore, game update) the current world is renamed to `<world>.backup-<time>` on the same disk. This is instant and makes the action reversible. It is not a backup: it shares the world's disk and folder.

**Backups** are made with [restic](https://restic.net), run by the panel itself, from its own image, on the game data folder mounted into it ([Step 4](#step-4-game-catalog-backups-game-actions-and-scheduler)). restic stores only what changed, encrypts everything, verifies its own data and thins out old snapshots by rule.

### Destinations

The owner manages backup destinations on a settings page: add one, test the connection, see when it last received a backup and whether its last check passed.

- Supported kinds: a folder on another disk of the host, and a Backblaze B2 bucket. SFTP (a NAS or a rented storage box) and other S3-compatible storage are not built yet.
- Every backup goes to every enabled destination.
- Credentials are stored encrypted in the panel's database.
- The panel generates the restic password when the first destination is added and shows it once, for the owner's password manager. Without it no backup can be read, so it must not exist only on the host.

The homelab uses two: the host's second SSD, which does **not** hold the game data (fast restores, protects against one disk failing), and a small cloud store outside the house. The cloud store has to allow a key that can add backups but not delete them (Backblaze B2's per-key permissions can do this; to be confirmed when step 4 is built). Only the second protects against theft, fire, a power surge that kills both disks, or a compromised panel: the panel holds the Docker socket and can therefore reach every disk in the host, so only a destination whose key can add backups but not delete them is out of its reach. Old snapshots there are thinned out by the storage's own rules or by a separate key the panel does not hold.

### When backups run

- **On a schedule set per server** by anyone with the **Configure** permission on it. There is no schedule by default. For a game that has to stop to be backed up (Enshrouded), the schedule form says so.
- **Before every game update, always.** This cannot be switched off, so an automatic update can always be undone.
- **On demand** with a button (permission **Stop/Restart**, as a backup may stop and start the server).
- The panel's own database and files are backed up by the updater before every panel update ([ADR 7](adr/0007-self-update.md)). A daily backup of them is not built yet.

A server whose last backup is older than a set number of days is flagged on its card.

### Consistency

Copying a world while the game writes to it can produce a damaged backup. Each catalog manifest says how to back its game up safely: Minecraft runs `save-off` and `save-all flush` over RCON, backs up and runs `save-on`, with no downtime; Enshrouded is stopped, backed up and started again. A game whose manifest says nothing is stopped for the backup.

### Retention

One policy for every server, which the owner can change on **Backups**: by default the last 10 backups of each server, plus the newest of each of 14 days, 8 weeks and 12 months. Each destination that got a backup forgets the server's others right after it; every Sunday the panel prunes each destination, deleting only data no kept backup uses, so it never downloads to repack.

### Restoring and checking

- A server's backup list shows each backup's time, size and reason (scheduled, before an update, by hand).
- **Restore** (permission **Files**) first makes an undo point of the current world, so a restore can itself be undone.
- **Download** (permission **Files**) gives the world as a zip.
- Backups cannot be deleted from the panel.
- Weekly, after pruning, the panel runs restic's own integrity check on each destination, reading a 52nd of the data each week, and reads the newest backup of each server whole, without keeping it, checking that it looks like a world (the manifest names a marker file, such as `level.dat`). Failures show on **Backups** and in the menu until a check passes; **Check now** runs one at any time.

### In the architecture

Core holds the retention rules and the use cases (back up, restore, list) behind an `IBackupStore` interface; Infrastructure implements it with restic; Simulation keeps backups in memory, so the playground shows backup lists and restores without touching disks.

## Playground

`GameDeck.Playground` runs the real UI against `GameDeck.Simulation` instead of Docker and the host:

- Scenarios to start from: a quiet evening, everything over the RAM budget, a server that takes a minute to stop, missing containers, a failing update.
- Simulated time can be sped up, so history charts fill in seconds.
- One click switches between users (owner, restricted friend) to check what each sees.
- Reset brings everything back to the scenario's start. No real container is ever touched.
- Runs with `dotnet watch` for hot reload while working on the UI.

The same simulation runs in the Core and UI tests.

## Steps

Each step is its own branch and pull request (or a few), starts with a methodology discussion, and ends deployable.

### Step 0: Foundation

- README (what GameDeck is, status, how to develop), license, `.gitignore` for .NET, Nix and editors (keeping `legacy/` out).
- Flake, solution skeleton with all projects, `Directory.Build.props`, central package management with lock files, `.editorconfig`.
- CI through Nix: build, tests with coverage, lint (format, nixfmt, ShellCheck), NuGet audit, CodeQL, gitleaks, commit message check. Dependabot. `main` ruleset.
- Playground host that starts and shows a placeholder page; production host likewise. Test that the production host does not ship the simulation.
- ADR 0001, which sets up the decision records.

Done when: an empty app builds, tests and starts in both hosts, locally through Nix and in CI, and `main` is protected.

### Step 1: Accounts, permissions and server control

Delivered as three pull requests:

1. **Accounts.** The MudBlazor theme and app shell first, as a mock in the playground, so the look is settled before anything depends on it. Then EF Core with SQLite and migrations; ASP.NET Core Identity with a one-time setup code for the owner account, password rules (12+ characters, lockout per account), TOTP required for the owner and optional for others, recovery codes; user management by the owner (temporary passwords, reset, disable); the activity log for account events and its page. The database gets its own project ([ADR 0005](adr/0005-separate-persistence-project.md)); the playground signs in automatically as a sample owner and can switch to a sample friend.
2. **Servers.** `IContainerRuntime` with Docker.DotNet.Enhanced and a simulated runtime; adopting existing containers by name, showing the compose project and file when Docker's compose labels name one; live status from Docker's event stream; start, stop, restart and logs, owner only at first; background operations with one lock per server. In eight small pull requests, each opened once the one before is merged:
   1. the server list: adopting a container by name, renaming, removing (Core and database);
   2. `IContainerRuntime` and the simulated runtime;
   3. the Docker adapter, tested against real Docker with throwaway containers only;
   4. live status: a monitor that keeps every container's state current and reconnects when Docker goes away;
   5. the Servers page with each server's state, updating live, and bUnit for testing interactive pages;
   6. adopting, renaming and removing servers on the page;
   7. start, stop and restart in the background, one at a time per server;
   8. logs.
3. **Permissions and capacity.** Start, Stop/Restart, Logs, Files and Configure per user per server, checked in Core; the capacity rules moved forward from step 3 (RAM forecast from each server's "plan for" value plus a reserve, exclusive groups), which friends cannot override and the owner can. In five pull requests, each opened once the one before is merged:
   1. permissions: Start, Stop/Restart and Logs per friend per server, set by the owner on the Users page. Files and Configure come with their features in step 4. A new friend gets Start on the servers that exist when the account is made; servers added later start with no grants;
   2. RAM planning: a "plan for" value per server (4 GiB until the owner sets one), and a baseline for the host and other services plus a safety reserve that the owner sets (step 3 replaces the baseline with a measurement); the host's RAM comes from Docker;
   3. RAM capacity rules: starting is refused when the forecast exceeds the host's RAM, unless the owner overrides it. Running, paused and restarting servers count, and so do starts still in progress; starts are checked one at a time, so two can't both take the last free RAM;
   4. RAM capacity on the Servers page: a capacity bar for everyone, the owner editing the baseline and reserve on it and each server's name and "plan for" value on its card, and confirming an override;
   5. exclusive groups: servers of which only one may run at a time.

Done when: a friend's account can start any server that fits, and restart exactly the servers it is allowed to, and nothing else, proven by tests.

### Step 2: Delivery and self-update

Every push to `main` that passes CI is a release: a GitHub release named by the date and the number of the release that day, such as `2026.12.16.1`, with the image tagged the same and `latest`. The image is .NET's chiseled image: no shell, no package manager, a user that is not root. The panel never mounts Docker's socket; it talks to a socket proxy that allows only what the panel uses. In six parts, each opened once the one before is merged:

1. the release image: a multi-stage Dockerfile on digests that Dependabot keeps current, a `/health` endpoint that checks the database, and a CI job that builds the image and runs it read-only as its own user until it reports healthy;
2. publishing: the image pushed to GitHub's container registry from `main`, with a signed build attestation, a Trivy scan, and the GitHub release;
3. running it: `compose.yaml` with the panel and the socket proxy, `tailscale serve` for HTTPS with the Tailscale certificate in place of Caddy ([ADR 6](adr/0006-releases-and-running-on-the-host.md)), and a [deployment guide](deployment.md) for doing it by hand: Docker Compose, `tailscale serve`, sharing the machine with another Tailscale user, and preparing the second SSD (format, mount) for backups. The homelab is deployed by hand once, following the guide, next to the old panel until this one does what is still used of it;
4. the install script, published with each release: `curl -fsSL <release URL>/install.sh | sh`, or download, read and run it. It checks for Docker and Compose, asks for an install folder, writes `compose.yaml` and its settings, sets up `tailscale serve`, and starts the panel, which then asks for the owner account in the browser. It installs the release it was published with, whose Compose files it carries, a checksum and an attestation are published next to it, and running it again repairs an installation without touching its data. CI runs ShellCheck on it and a full install on a clean runner, with stand-ins for Tailscale and sudo;
5. self-update ([ADR 7](adr/0007-self-update.md)), in three pull requests:
   1. the updater: a sidecar without network that takes a request for a version from a shared volume, checks that the release is newer and that this repository's workflow signed it, backs up the panel's data and the installation's files, runs the release's `install.sh`, and puts both back if the new release does not become healthy. CI runs it on a local registry with a good, a broken and an unsigned release;
   2. the panel's side: an Updates page for the owner with the running and the newest release, an "Update" button, the updater's live status and the last updates, and updates in the activity log. In three pull requests before the page (the folder the panel asks in, checking and asking, following the updater), and the page itself, which the playground tries out with an updater that goes through every outcome in turn;
   3. the schedule: a check for new releases every hour and an optional install once a day, in the owner's hour on the host's clock, both off until the owner turns them on; a release whose update did not work is not installed again on its own. In three pull requests: the setting, the job, and the page with a dot in the menu for a newer release;
6. a ZAP scan in CI, in two pull requests: the security headers and content security policy that every response carries, and the scan itself, which spiders the release image as anyone on the tailnet sees it without signing in and fails on any alert it does not list as accepted.

Done when: merging to `main` ends with the homelab running the new version without anyone logging in to the host.

### Step 2.5: Hardening

Steps 0 to 2 reviewed for reliability and security before new features: what the review found is fixed, and the risks that stay are written down. Steps between the main steps, such as this one, are for cleanups. In five parts, each in one or more pull requests, each opened once the one before is merged:

1. recovering updates: an update interrupted by a restart of Docker or the host goes back to its backup when the updater runs again; a backup has to fit with room to spare and read back whole before older ones go; going back keeps the current data until the backup's is out whole beside it; the status takes a request over before the request goes, so none disappears without an outcome; and `updater.sh restore` goes back to a backup by hand, for a release that starts but turns out broken. CI kills an update while it installs, and sets up what the other stages leave behind;
2. containment: GameDeck's own containers cannot be added or controlled as servers, the proxy no longer lets the panel inspect containers, which shows their environment, files an update writes keep the installation's owner, and a security model says who can do what and which risks are accepted;
3. admission: one update request at a time, a request the updater has not taken yet counts as busy, and an update waits while a server starts, stops or restarts, which the panel also lets finish when it stops;
4. verification: a check that `install.sh` runs once a release is healthy, which renders a page, fetches its scripts and style sheets and lists Docker's containers, so an update goes back on a release that is healthy but does not work; the release workflow checking its image with the updater's own cosign command; the ZAP scan signed in as the owner; and a browser test that signs in and uses a page;
5. docs and hygiene: what the README says works, `.gitignore`, a compose override for local changes, a checklist for trying an installation on the homelab, and small fixes: a scheduled install on the night the clocks skip its hour, and a way back in on the host for an owner who has lost both password and recovery codes.

Done when: an interrupted update ends on its own with the panel running, and the risks that stay are written down.

### Step 3: Monitoring and planning

What the host and each server use, live and over the last 30 days, and the RAM plan measured instead of guessed. Each server's RAM, CPU and throttling come from Docker's stats, through the socket proxy; the host's RAM, swap, CPU, load and the time tasks waited for a core or for memory come from /proc, which describes the whole host from inside the panel's container too. The sampler reads every 2 seconds while someone watches and every 10 seconds otherwise, like the old panel. The old panel's history is not imported. In five parts, each in one or more pull requests, each opened once the one before is merged:

1. the sampler: readings of each server and of the host, in the simulation too, turned into rates, CPU as a share of the whole host, and kept in memory for the last 10 minutes, which the live charts show;
2. live numbers and charts on the Servers page, for everyone signed in, with MudBlazor's charts;
3. history: a summary of each minute, its average weighted by the time each reading covers and its peak, kept in SQLite for 30 days, and charts over the last hour, day, week and 30 days, their averages or their peaks, from minutes combined the same way;
4. the RAM plan measured: the baseline of everything that is not a server taken from the host's readings, what it used in 99 of 100 minutes of the last 7 days unless the owner sets it, and each server's peak of the last 30 days shown next to its "plan for" value;
5. quick combinations: servers the owner groups to switch on together, which stops every other server first, waits until they have stopped, then starts the group; anyone may switch who may stop and start those servers, and the owner even beyond the planned RAM.

### Step 3.5: Cleanups

What came up during step 3. In two pull requests, the second opened once the first is merged:

1. a scheduled update that failed without changing anything, as when the release or cosign could not be downloaded, is asked for again the next night, which the updater's status tells the panel; one that was rolled back, refused, or failed after changing something still is not;
2. the style guide shows the real RAM plan and quick combinations cards, with sample data: the combinations card is split into the card itself, which shows what it is given, and the part that reads and switches through the panel.

Done when: an update that could not be downloaded installs the next night on its own, and every card on the Servers page is on the style guide.

### Step 4: Game catalog, backups, game actions and scheduler

The panel reaches the game servers' files through one folder of the host, mounted into its container, which holds every server's data; it runs as the user who owns them, so what it writes keeps their owner. It moves files and runs restic itself, and the socket proxy's rights stay as they are: no creating containers and no running commands in them. In seven parts, each in one or more pull requests, each opened once the one before is merged:

1. games and their folders: the manifest schema and reader, with Minecraft and Enshrouded as samples; each server's game and data folder, set by the owner; and the game data folder mounted into the panel, which runs as its owner ([ADR 8](adr/0008-the-panel-runs-as-the-game-data-owner.md));
2. the catalog repository, `game-deck-catalog`, with Minecraft and Enshrouded, and the panel downloading its releases, pinned to a version, showing what changed before using a new one;
3. game actions as steps from a fixed vocabulary, run by the panel's interpreter: update (including the Enshrouded manifest fix), world upload and world restore, each with an undo point;
4. backups: the destinations page, restic, and backing up by hand;
5. per-server backup schedules and retention, restore, download and the weekly restore test;
6. the scheduler for backups, game updates, restarts and panel updates, with its runs in the activity log. Each server's schedule is set by anyone with the Configure permission on it. Backups run daily at an hour on the host's clock, or every 12 or 6 hours from it. Game updates and restarts run daily at an hour. Each is off until turned on. In four pull requests:
   1. the Configure permission, the schedules, and the job that backs servers up and restarts them, each once in its hour; then the Schedule dialog on the server card;
   2. a backup before every game update, right after its first stop, which goes on if one destination got it; and scheduled game updates, daily at an hour, only with a backup destination, standing in for that hour's backup and restart;
   3. Minecraft saved with RCON (`save-off`, `save-all flush`, then `save-on`) instead of stopped for a backup, its settings read from `server.properties` as its manifest's `backup` section names them, in schema 3; the panel reaches it at its container name on the `gamedeck_games` network, and stops the server as before when RCON cannot be used, or restarts it when it is not told to save again;
   4. a flag on a server's card when its newest backup is older than a number of days set on **Backups**, 7 by default, or when it has none; the panel notes each backup that one destination got, and takes earlier ones from the activity log.
7. letting in the players Minecraft's whitelist turned away: schema 4 with the RCON settings as `rcon`, shared by `backup` and `whitelist`; the players read from the server's log and `whitelist.json` when **Players…** opens, and `whitelist add` over RCON while it runs, for anyone with the new Players permission. In four pull requests: the schema; RCON shared by backups and the whitelist, and reading a container's latest log lines; the players and letting them in; then the dialog on the server card. The catalog moves Minecraft to schema 4 after a release with all of it.

Backups land before automatic game updates can be switched on.

### Step 5: Creating servers

- "New server" from a catalog template, starting with Valheim.
- Where game data lives on the host, port allocation and conflict checks, removal of a server (keeping its data unless explicitly deleted).
- Compose projects that have never been started: the panel finds `compose.yaml` files in a chosen folder and can adopt and start them (`docker compose up`).

## Open questions

- Which cloud provider for the outside backups (owner is choosing a free or small plan).
- Do friends join the games through Tailscale or through ports forwarded on the router? This decides what a template's port settings mean.
- Which host folder should hold the data of servers the panel creates?
