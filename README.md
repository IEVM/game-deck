# GameDeck

A self-hosted control panel for game servers that run as Docker containers on a homelab: start and stop servers, share control with friends through per-server permissions, create new servers from a game catalog, and keep worlds backed up and games updated without logging in to the host.

**Status:** being rewritten in .NET. Not usable yet. What is planned, and in which order, is in the [implementation plan](docs/implementation-plan.md).

## Development

### Prerequisites

- [Nix](https://nixos.org/download/) with flakes enabled. It provides the .NET SDK and every other tool, in the versions pinned by `flake.lock`. Nothing else needs installing.
- Optional: [direnv](https://direnv.net/), which loads the development shell when you enter the folder (`direnv allow` once).

### Everyday commands

Inside `nix develop` (or with direnv active):

```bash
dotnet build                                      # build everything
dotnet test                                       # run all tests
dotnet format GameDeck.slnx                       # apply the code style
dotnet watch --project src/GameDeck.Playground    # the playground on http://localhost:5090, reloading on changes
```

The playground runs the real interface against simulated servers, so it is safe to try anything there. The production host, `src/GameDeck.Web`, is started the same way on port 5080.

Without entering the shell, prefix a command with `nix develop --command`, which is what CI does.

### Layout

| Folder | Contents |
| --- | --- |
| `src/GameDeck.Core` | What the panel does: rules and use cases. Depends on nothing else in the solution. |
| `src/GameDeck.Infrastructure` | Database, Docker and host adapters. |
| `src/GameDeck.Simulation` | Simulated adapters for the playground and tests. |
| `src/GameDeck.Ui` | The Blazor interface. |
| `src/GameDeck.Web` | The production host. |
| `src/GameDeck.Playground` | The playground host. |
| `tests/` | One test project per source project that has tests. |
| `docs/` | The implementation plan, the [UI guidelines](docs/ui-guidelines.md) and architecture decision records (`docs/adr/`). |

The reasons behind this layout are in the [implementation plan](docs/implementation-plan.md#architecture).

### Workflow

- Work happens on a branch and reaches `main` only through a pull request that the owner has approved.
- Commit messages follow [Conventional Commits](https://www.conventionalcommits.org/) (`feat:`, `fix:`, `test:`, `refactor:`, `build:`, `ci:`, `docs:`, `chore:`), with a subject of at most 72 characters. Each commit builds and passes the tests.
- CI must pass: build and tests, lint (.NET and Nix formatting, ShellCheck, actionlint), commit messages, a secret scan and CodeQL.
- Pull requests are merged with rebase, so their commits stay in the history as written.

## Security

See [SECURITY.md](SECURITY.md) for how to report a vulnerability.

## License

Copyright (C) 2026 IEVM

GameDeck is free software: you can redistribute it and/or modify it under the terms of the GNU Affero General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. See [LICENSE](LICENSE).
