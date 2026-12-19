# 8. The panel runs as the game data's owner

- **Date:** 2026-12-19
- **Status:** Accepted

## Context

Step 4 has the panel update games, upload and restore worlds, and back them up. All of that is work on the game servers' files, which live in folders of the host that each server's compose mounts into its container. The panel could reach them in two ways: through Docker, by creating containers that mount the folders or by running commands in the game servers' containers, or directly, with the folders mounted into its own container.

Creating containers and running commands in them amount to root on the host, which is why step 2.5 took them out of the socket proxy's allow-list ([ADR 6](0006-releases-and-running-on-the-host.md)). Widening the proxy again for files would undo that.

Mounted directly, the files have an owner: the user the game servers run as, usually the host's first user (1000). The panel's image runs as a user of its own (1654), which may not write them, and files the panel created as that user would not be the game servers' to change.

## Decision

- **One game data folder,** the host's folder that holds every game server's data, is mounted into the panel at `/games`, writable. Each server's data folder is a folder in it, which the owner names on the server's card. The proxy's allow-list stays as it is.
- **The panel runs as the folder's owner.** `compose.yaml` runs it as `GAMEDECK_UID:GAMEDECK_GID` from `.env`, so what it writes belongs to the same user as the game servers' own files. Root is refused, and the panel keeps its read-only container, its dropped capabilities and `no-new-privileges`.
- **`install.sh` finds both.** It takes the folder from `--games`, from an earlier run's `.env`, or else suggests the folder that holds the folders the running containers mount from the host, leaving out GameDeck's own containers, the host's system folders and folders that belong to root. It asks on a terminal, and takes the owner from the folder. It refuses a folder that belongs to root, one that holds GameDeck's installation, whose files the updater runs as root, and a home folder or a folder of the host's own. An update cannot see the folder, so it keeps what `.env` says.
- **A one-shot `data-owner` container gives the panel's data volume to that user** before the panel starts, on every start, as a new volume and a release from before both leave it to the image's user. It has nothing but the data volume, no network, and only the capabilities to change owners. The updater gives `requests/` in the `updates` volume to the same user.

## Consequences

- The panel never needs more of Docker for files than it has now. Moving files, unpacking a game update and running restic happen in the panel's own container, which needs restic in the image (part 4).
- A compromised panel can change or delete everything in the game data folder, but nothing else on the host. Backups to a destination it cannot delete from are what protects the worlds.
- A game server that writes as root leaves files the panel cannot change. The owner has to give them to the user and run such a server as that user.
- An installation from before this gets the game data folder by running a newer release's `install.sh` by hand; an update to it on its own fails before it changes anything and goes back.
- Going back to a backup from before this release puts the data back with the image user's files, as that release needs; the backup keeps the owners.
