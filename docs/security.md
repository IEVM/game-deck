# Security

How GameDeck is protected, what each part of it may do, and what it does not protect against. This page describes GameDeck as it is now. The ADRs record why it came to be this way: accounts in [ADR 4](adr/0004-accounts-and-sign-in.md), the image, the socket proxy and HTTPS in [ADR 6](adr/0006-releases-and-running-on-the-host.md), the updater in [ADR 7](adr/0007-self-update.md), and the secret key in [ADR 9](adr/0009-the-panels-secret-key.md). A change that makes this page wrong updates it.

## What is worth protecting

- **The host.** Whatever can use Docker's socket is root on the machine, and the machine runs other services as well as the game servers.
- **The other containers on the host**, which the panel can see, start and stop.
- **The panel's data**: accounts with their password hashes and authenticator keys, what friends may do, settings, the activity log, 30 days of what the host and each server used, the backup destinations with the backup password and their B2 keys, and the keys that sign sign-in cookies. It is one SQLite database in the `data` volume. The updater's backups in the `updates` volume hold copies of it.
- **The panel's secret key**, which encrypts the keys that sign sign-in cookies and the backup secrets, so that a copy of the database is not enough to sign in or to read the backups.

## Who can reach the panel

The panel listens on `127.0.0.1` only. `tailscale serve` serves it at `https://<machine>.<tailnet>.ts.net`, so only devices on your tailnet, and people you share the machine with, can open it, and only over HTTPS. Tailscale decides who gets that far. Your tailnet's access rules can narrow it further, to the panel and the game ports.

Tailscale does not decide who signs in: everyone who reaches the panel still needs an account. Nor does it protect the panel from the host. Anything on the machine that can open `127.0.0.1:<port>` reaches the panel as if through `tailscale serve`, and can fake the client address the panel logs, but cannot get past sign-in.

## Accounts

- **The owner** may do everything: add containers as servers, start, stop and read every server, manage friends' accounts and what they may do, read the activity log, set up backup destinations, and update GameDeck. The owner must use an authenticator app. A new panel can only be claimed with the one-time setup code it writes to its log, which only someone on the host can read.
- **Friends** see only the servers the owner granted them something on, and may do only what was granted on each: start it (within the capacity rules), stop and restart it, which also lets them update its game and back up its world, read its console, and change its files, which lets them restore its world from an undo point or a backup, download a backup, or upload a world in its place, stopping and starting it for that. They cannot add servers, see other accounts or the backup destinations, read the activity log or update GameDeck. When a backup or a restore fails, the card tells them only that, or how many destinations failed; the owner sees which, and why.

Passwords, lockout, two-factor, sessions and forged requests are handled by ASP.NET Core Identity and the framework's antiforgery protection ([ADR 4](adr/0004-accounts-and-sign-in.md)). A disabled account or a reset password ends its sessions within a minute. Every account event, failed sign-ins included, goes in the activity log.

The pages send a strict Content Security Policy with a nonce per request, HSTS, and headers that forbid framing. CI scans the release image with OWASP ZAP before every release, signed out and signed in as the owner with two-factor, so every page is scanned. The scans only look and follow links; they do not attack. A browser test then uses the image in Chromium and fails on anything the policy blocks.

## What the panel may ask of Docker

The panel has no access to Docker's socket. It asks the socket proxy, which passes on only what [`deploy/socket-proxy.env`](../deploy/socket-proxy.env) allows, only from the panel, and refuses everything else:

| Request | What the panel needs it for |
| --- | --- |
| `GET /info` | The host's RAM, for the capacity rules. |
| `GET /containers/json` | Finding containers and their state. The list shows names, images, labels, ports and mounts, but not environment variables. |
| `GET /events` | Noticing at once when a container starts or stops. |
| `GET /containers/<id>/logs` | Servers' consoles. |
| `GET /containers/<id>/stats` | The RAM and CPU each server uses. The answer holds numbers only: memory, CPU, network and disk traffic, processes counted. |
| `POST /containers/<id>/start`, `stop`, `restart` | Starting, stopping and restarting servers. |

Inspecting a container (`GET /containers/<id>/json`) is refused, because it shows the container's environment variables, passwords included, and so is listing its processes (`GET /containers/<id>/top`), whose command lines may hold them too. So are creating, removing, killing, updating or executing anything in a container, copying files in or out, and anything about images, volumes or builds, any of which would amount to root on the host. Tests run the panel's Docker adapter through the proxy with this allow-list, so the panel cannot need more than it allows, and check that the proxy refuses each of those requests.

The proxy cannot narrow these requests to the panel's servers. A compromised panel could start, stop and restart any container on the host, and read any container's logs, which may hold secrets. The panel itself never does so for a container that is not one of its servers, and refuses outright GameDeck's own containers, which `compose.yaml` labels with `gamedeck.role`, so the owner cannot cut the panel off by mistake.

The panel's container runs read-only and without Linux capabilities, as the user who owns the game data folder, never as root. Its only way to Docker is the proxy, on a network that leads nowhere else. It can reach the internet, to ask GitHub for the newest release of itself and of the game catalog.

## The game catalog

The panel downloads the game catalog's releases from [game-deck-catalog](https://github.com/IEVM/game-deck-catalog) over HTTPS, without a token. It takes a version only whole: its archive must match the checksum published next to it, hold nothing but manifest files named for their games, and every manifest must be one the panel reads. It does not check who built the archive; the release has an attestation, which `gh attestation verify catalog.tar.gz --repo IEVM/game-deck-catalog` checks by hand. A new version waits until the owner puts it in use on the **Catalog** page, which shows every changed manifest line by line and the release notes as plain text, never as markup; the activity log records it.

A manifest says how a game keeps its data, in the panel's own terms. It never names a container, an image setting or a folder of the host, so a catalog cannot make the panel do more than it already may; the most a bad catalog version can do is point the panel at the wrong files inside the game data folder, or have a game's update delete files, never folders, inside a server's data folder. Its world has an undo point before any step changes anything. Whoever can merge into the catalog's `main` decides what its next version holds, which is why none is used before the owner agrees.

## The game data folder

The panel reads and writes the game data folder, which holds the game servers' data, as that folder's owner ([ADR 8](adr/0008-the-panel-runs-as-the-game-data-owner.md)). That user's rights matter only for what is mounted into the panel's container: the game data folder, the panel's own data and `requests/` in the `updates` volume. A compromised panel can change or delete every game server's data, as their owner could, and so can a friend's account only as far as the panel lets it. Backups to a destination the panel cannot delete from, a B2 bucket with a key that cannot delete files, are what protects the worlds.

`install.sh` refuses a game data folder the panel should not have: one that belongs to root, so the panel never runs as root; one that holds GameDeck's own folder, whose files the updater, root on the host, reads and runs, including the owner's `compose.override.yaml`; and a home folder or a folder of the host's own, such as `/home` or `/etc`. The folder can still hold anything else its owner puts there, which the panel then may change.

An uploaded world is a zip from someone with the Files permission, which the panel treats as hostile until it has checked it:

- It comes as the body of a POST to `/servers/{id}/world`, only from a page of the panel: the request carries the page's antiforgery token in a header, which the endpoint checks itself, as it reads no form. The panel streams it to disk as it comes and never holds it in memory.
- It may be 4 GiB at most, and must say how large it is; the panel refuses one larger before reading it, and stops reading one that sends more than it said. It must fit on the disk with 512 MiB to spare.
- Unpacked, it may hold at most 16 GiB and 100,000 files and folders. The panel counts what it actually writes, not what the zip claims, so a zip bomb stops at the limit.
- It may not hold links, absolute paths, `..`, backslashes, names Linux would not take, or the same name twice. The panel creates every file new, follows no link in the game data folder, and writes only inside the upload's own hidden folder next to the world until the world is swapped in.
- Nothing changes until all of it is unpacked and checked. Then the world it replaces becomes an undo point, so an upload can be undone like a restore.

The backups folder, if the installation has one, is a folder on another disk, mounted at `/backups`, which the panel writes as the same user. A compromised panel can delete the backups there too, so it protects against the game data's disk failing, not against the panel. `install.sh` refuses a backups folder that does not belong to that user, that is, holds or is inside the game data folder or GameDeck's own folder, or that the panel may not have as its game data folder; it warns of one on the game data's disk. Without one, `/backups` is `/dev/null`, which holds nothing.

Before the panel starts, a one-shot container, `data-owner`, gives the panel's data to that user. It has the panel's data volume and nothing else, no network, and only the capabilities to change owners.

## The updater

The updater has Docker's socket, so **whoever controls the updater controls the host**. It is the most sensitive part of GameDeck, and is kept small and closed:

- It has no network at all. Its image and cosign's are pinned by digest.
- It takes one input from the panel: a version, in a file in `requests/` of the `updates` volume, the one folder there the panel may write to. A request in any other format, or for a release that is not newer than the installed one, is refused.
- It installs only images whose provenance was signed by this repository's release workflow on `main`, checked with cosign for the exact digest it pulled, and refuses anything else before changing anything.
- An update runs in a short-lived container of its own, as root but with only the capabilities it needs to write the installation's folder and restore the panel's data with its owner.

The worst a request from the panel can do is install a newer release of GameDeck before the owner chose to.

## What a signed release guarantees

A release's image and `install.sh` come with SLSA provenance signed by GitHub Actions for this repository's `ci.yml` on `refs/heads/main`. That proves the image was built by GameDeck's own workflow from a commit on `main`, after its tests and scans passed. The release job checks each new image with the updater's own command before tagging it `latest`, and CI checks the newest release the same way on every change. It does not prove the code is harmless: whoever can merge into `main` decides what a release contains, and with the schedule installing, a merged change reaches the host within a day.

## Files on the host

The installation's folder holds `compose.yaml`, `socket-proxy.env`, `updater.sh`, `.env` and `secret-key`. `install.sh` writes the first four whole every time, so an update replaces any change made to the first three; settings belong in `.env`, whose other lines are kept.

The folder and those four files belong to whoever the folder belongs to, also after the updater has written them as root, so its owner can change `.env` without `sudo`. Everyone on the host may read them, whatever the umask: the updater reads them as a root that may not read other users' private files. None of them holds a secret, and `.env` is no place for one.

## The secret key

`secret-key` holds the panel's secret key, which `install.sh` makes once and then keeps: 32 random bytes, readable only by the game data's owner, whom the panel runs as. Compose gives it to the panel as a secret, at `/run/secrets/secret-key`; the updater runs Compose but never reads the file, nor backs it up.

The panel encrypts Data Protection's keys with it, which sign the sign-in cookies, and seals the backup password and the B2 application keys of the backup destinations with it. A copy of the database, from the `data` volume or the updater's backups, is then not enough to sign in as anyone or to read those secrets. Without a secret key, the panel keeps no backup destinations. Keys stored without a secret key, by a release from before, are taken away when the panel starts with one, which signs everyone out once.

Losing the key, or making a new one, signs everyone out. It does not protect against anyone who can read it: root on the host, the `docker` group, the game data's owner, and a compromised panel.

## Not protected against

- **Someone with root on the host, or in the `docker` group.** They can do everything the updater can, read the panel's data, and take over the owner's account with `--reset-owner`, which the activity log records.
- **Someone who can merge into `main`**, or who controls the repository's GitHub account. They decide what the next release does.
- **A compromised Tailscale account** that can reach the machine. It gets as far as the sign-in page.
- **The game servers themselves.** GameDeck starts and stops their containers; what runs inside them, and how they are exposed to players, is up to their own configuration.
- **Denial of service from inside the tailnet**, beyond the lockout of an account after five failed sign-ins.

## After a compromise

- **A friend's account:** disable it on **Users**; its sessions end within a minute. The activity log shows what it did.
- **The owner's account:** sign in, change the password, set up the authenticator app again, and check the activity log, the friends' accounts and what they may do. If whoever took it changed the password, reset the owner on the host, as the [deployment guide](deployment.md#locked-out-as-the-owner) says. Whoever held it could start, stop and read any container that is not part of GameDeck, and update GameDeck to a newer release, but could not run code on the host.
- **The panel's container:** treat every container on the host as possibly started, stopped or read, and change any secret that a container's logs show. Recreate the panel's container (`docker compose up -d --force-recreate panel`). Its data and its secret key may have been read, password hashes and authenticator keys included, so change every password and set up every authenticator app again, and make a new secret key, as the [deployment guide](deployment.md#the-panels-secret-key) says.
- **The updater, the socket proxy, or anything else with Docker's socket:** treat the host as compromised and set it up again. Restore the panel's data only from a backup made before the compromise.
