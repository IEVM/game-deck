# GameDeck

A self-hosted control panel for game servers that run as Docker containers on a homelab: start and stop servers, share control with friends through per-server permissions, create new servers from a game catalog, and keep worlds backed up and games updated without logging in to the host.

**Status:** being rewritten in .NET. It controls existing servers, updates itself and their games, and backs up their worlds; creating servers from the catalog comes next. What is planned, and in which order, is in the [implementation plan](docs/implementation-plan.md).

### What works

- **Accounts.** The owner's account, made with a one-time setup code from the panel's log, with two-factor required. Friends' accounts, which the owner makes, resets and disables. An activity log of who did what.
- **Servers.** Game servers that already run as Docker containers, adopted by name: their live state, start, stop, restart and logs. The owner grants each friend, per server: starting it; stopping and restarting it, and updating and backing up its game, which may do both; reading its logs; changing its world (Files); setting its schedule (Configure); and letting in players (Players).
- **RAM planning.** Each server has a "plan for" value. A start is refused when the servers running would need more than the host's RAM, after what is kept back for the host and as a reserve, unless the owner overrides it. What the host uses besides the servers is measured from the usage history, or set by the owner. Each server shows the most RAM it used in the last 30 days next to its plan. Servers can be grouped so only one of a group runs at a time. Quick combinations switch several servers in one go: everything else stops first, then the combination's servers start. This is a plan, not a limit: Docker does not hold a server to its value, and a server that needs more than planned still gets it.
- **Games.** Each server can be set to a game from the catalog and its data folder in the host's game data folder, and its card says whether the game's world is there. The catalog's games are [manifests](docs/game-manifests.md), from releases of [game-deck-catalog](https://github.com/IEVM/game-deck-catalog); the panel downloads and checks each new version, and the owner uses it on the Catalog page after seeing what it changes.
- **Worlds.** **Update** on a server's card runs the update steps its game's manifest gives. **World…** uploads a world as a zip and puts back an earlier one. Before an update, upload or restore changes a world, the one there is kept next to it as an undo point, so the change can be undone.
- **Backups.** Worlds are backed up with [restic](https://restic.net), encrypted, to every destination the owner adds on **Backups**: folders on another disk of the host, and Backblaze B2 buckets, with a key that can keep the panel from deleting them. A server is backed up by hand, before every game update, and on its schedule, which also updates its game and restarts it at set hours. Minecraft is told over RCON to save and hold still, so it keeps running; other games are stopped for their backup. Old backups are thinned out by one policy; every week the panel checks each destination and reads each server's newest backup whole. **World…** restores a backup, or downloads it as a zip. A server's card says when its newest backup is old.
- **Players.** For Minecraft, **Players…** lists those its whitelist turned away, from the server's log, and adds them to the whitelist over RCON.
- **Usage.** What the host and each server use: RAM, CPU and more, live and in charts over the last 10 minutes, hour, day, week or 30 days.
- **Releases and updates.** Every change merged into `main` is a signed release, installed with its `install.sh`. The updater installs a newer one when the owner asks, or once a day if the owner turns that on. It first backs up the panel's database and files, and goes back to them if the new release does not start or does not work. The owner can also go back to one of the last three backups by hand.

### What does not work yet

- Creating servers from the game catalog, and adopting compose projects that have never been started (step 5). Until then, a server is made on the host and adopted by name.

### How it is tested

CI runs the tests and, on GitHub's machines, installs the release image, updates it, rolls back failed and interrupted updates, goes back to a backup, uses it in a browser and scans it with ZAP and Trivy. Before letting it install updates on its own, try it on the machine it runs on with the [homelab checklist](docs/homelab-checklist.md).

## Releases

Every change merged into `main` that passes CI is released: a [GitHub release](https://github.com/IEVM/game-deck/releases) named by its date and the number of the release that day, such as `2026.12.16.1`, and the image `ghcr.io/ievm/game-deck`, tagged with that version and `latest`. Each image comes with a signed attestation that this repository's workflow built it, from which commit:

```sh
gh attestation verify oci://ghcr.io/ievm/game-deck:2026.12.16.1 --repo IEVM/game-deck
```

To install it on your own machine, run the newest release's install script, which the [deployment guide](docs/deployment.md) explains:

```sh
curl -fsSLO https://github.com/IEVM/game-deck/releases/latest/download/install.sh
sh install.sh
```

It also installs an updater, which installs a newer release when asked, only one signed by this repository's workflow, and goes back to the previous release if the new one fails ([ADR 7](docs/adr/0007-self-update.md)).

## Development

### Prerequisites

- [Nix](https://nixos.org/download/) with flakes enabled. It provides the .NET SDK and every other tool, in the versions pinned by `flake.lock`. Nothing else needs installing.
- Optional: [direnv](https://direnv.net/), which loads the development shell when you enter the folder (`direnv allow` once).

### Updating the tools

`nix flake update` moves every tool to the newest nixos-unstable. Run it when Dependabot raises the .NET SDK image in the `Dockerfile`, so the shell builds with the same .NET as the image. With it, raise the SDK in `global.json` and `Microsoft.AspNetCore.Mvc.Testing` in `Directory.Packages.props` to that release, which Dependabot leaves alone (the file says why), and run `dotnet restore GameDeck.slnx --force-evaluate` to update the lock files.

### Everyday commands

Inside `nix develop` (or with direnv active):

```bash
dotnet build                                      # build everything
dotnet test                                       # run all tests
dotnet format GameDeck.slnx                       # apply the code style
dotnet watch --project src/GameDeck.Playground    # the playground on http://localhost:5090, reloading on changes
dotnet ef migrations add <Name> --project src/GameDeck.Persistence --output-dir Migrations   # after changing the database model
```

The tests need a running Docker: `GameDeck.Infrastructure.Tests` checks the Docker adapter against the real daemon. They only touch containers they create (named `gamedeck-test-…`, labelled `gamedeck.test`) and remove them afterwards.

`GameDeck.Browser.Tests` opens the release image in Chromium, so `dotnet test` skips it. To run it, build the image and use the browser shell, which has Chromium:

```bash
docker build --tag gamedeck:local .
nix develop .#browser --command .github/scripts/test-browser.sh gamedeck:local
```

The playground runs the real interface against simulated servers and a database in memory, so it is safe to try anything there, and a restart resets it. It signs you in as a sample owner; the switch in its banner changes to a sample friend or to signed out, to try the sign-in page (the sample passwords are shown there).

The production host, `src/GameDeck.Web`, is started the same way on port 5080. It keeps its database in `src/GameDeck.Web/data/`. On the first start it writes a setup code to its log; open the panel and enter it to create the owner account.

Without entering the shell, prefix a command with `nix develop --command`, which is what CI does.

### Layout

| Folder | Contents |
| --- | --- |
| `src/GameDeck.Core` | What the panel does: rules and use cases. Depends on nothing else in the solution. |
| `src/GameDeck.Persistence` | The database: accounts, the activity log, the usage history, schedules, backup and catalog settings, migrations. |
| `src/GameDeck.Infrastructure` | Adapters for Docker, the host, restic, RCON and GitHub. |
| `src/GameDeck.Simulation` | Simulated adapters for the playground and tests. |
| `src/GameDeck.Ui` | The Blazor interface. |
| `src/GameDeck.Web` | The production host. |
| `src/GameDeck.Playground` | The playground host. |
| `tests/` | One test project per source project that has tests, `GameDeck.Browser.Tests`, which uses the release image in a browser, and `GameDeck.Testing` with shared helpers. |
| `docs/` | The implementation plan, the [deployment guide](docs/deployment.md), the [homelab checklist](docs/homelab-checklist.md), [security](docs/security.md), the [UI guidelines](docs/ui-guidelines.md), [game manifests](docs/game-manifests.md) and architecture decision records (`docs/adr/`). |
| `schemas/` | The JSON Schema of game manifests, generated from the panel's rules, for the catalog's checks. |

The reasons behind this layout are in the [implementation plan](docs/implementation-plan.md#architecture).

### Workflow

- Work happens on a branch and reaches `main` only through a pull request that the owner has approved.
- Commit messages follow [Conventional Commits](https://www.conventionalcommits.org/) (`feat:`, `fix:`, `test:`, `refactor:`, `build:`, `ci:`, `docs:`, `chore:`), with a subject of at most 72 characters. Each commit builds and passes the tests.
- CI must pass: build and tests, lint (.NET and Nix formatting, ShellCheck, actionlint), the release image (built, run locked down, installed, updated and rolled back, used in a browser, and scanned with ZAP and Trivy, in parallel jobs), commit messages, a secret scan and CodeQL. A pull request that changes only documentation skips the release image's jobs.
- Pull requests are merged with rebase, so their commits stay in the history as written.

## Security

See [SECURITY.md](SECURITY.md) for how to report a vulnerability.

## License

Copyright (C) 2026 IEVM

GameDeck is free software: you can redistribute it and/or modify it under the terms of the GNU Affero General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. See [LICENSE](LICENSE).
