# Deploying GameDeck

This guide installs GameDeck on the machine that runs the game servers, with the install script or by hand. You end up with:

- **The panel**, listening only on `127.0.0.1` of that machine. It runs as the user who owns the game servers' data, and reaches that data through one folder, the game data folder.
- **A socket proxy**, the only container with access to Docker. It passes on to Docker only what the panel needs, and only for the panel ([ADR 6](adr/0006-releases-and-running-on-the-host.md)).
- **An updater**, which installs a newer release when asked, only one that this repository's release workflow signed, and goes back to the previous one if it fails ([ADR 7](adr/0007-self-update.md)). It has Docker's socket and no network.
- **`tailscale serve`**, which serves the panel at `https://<machine>.<tailnet>.ts.net` with a certificate from Tailscale. Only devices on your tailnet, and people you share the machine with, can open it.

[Security](security.md) explains what each of them may do, and what GameDeck does not protect against.


## What you need

- Debian or Ubuntu, with [Docker Engine and the Compose plugin](https://docs.docker.com/engine/install/). `docker version` should print 23 or newer for the server, and `docker compose version` 2.20 or newer. An older Docker garbles the logs of containers that run with a terminal (`tty: true`).
- Your user in the `docker` group, so the commands below work without `sudo`.
- The game data folder: one folder that holds every game server's data, each server's in a folder of its own that its compose mounts into its container, such as `/srv/games/minecraft/data`. It, and the files in it, belong to the user the game servers run as, which must not be root ([below](#the-game-data-folder)).
- [Tailscale](https://tailscale.com/download/linux) 1.52 or newer on the machine, signed in to your tailnet (`sudo tailscale up`).
- In the Tailscale admin console, under **DNS**: **MagicDNS** and **HTTPS Certificates** enabled.

## Install with the script

Each release comes with `install.sh`, which installs that release: it checks for Docker and Compose, writes the Compose files, the updater and `.env` to a folder, starts GameDeck, sets up `tailscale serve`, and shows the setup code. It asks for the folder (`/opt/gamedeck`), the game data folder, a [backups folder](#preparing-the-second-ssd-for-backups) on another disk (none if you answer `none`), and the port (`5080`); Enter takes the default. For the game data folder it suggests the folder that holds all the folders your running containers mount, if there is one. It also makes the panel's [secret key](#the-panels-secret-key), of which you should keep a copy. It uses `sudo` only to create the folder, to give the secret key to the game data's owner if that is someone else, and for `tailscale serve`.

Download it from the newest release, read it if you like, and run it:

```sh
curl -fsSLO https://github.com/IEVM/game-deck/releases/latest/download/install.sh
sh install.sh
```

Or pipe it straight into `sh`, which still asks its questions on the terminal:

```sh
curl -fsSL https://github.com/IEVM/game-deck/releases/latest/download/install.sh | sh
```

To check the download first, the release has its checksum, `install.sh.sha256`, and with the [GitHub CLI](https://cli.github.com/) you can check that this repository's workflow built it: `gh attestation verify install.sh --repo IEVM/game-deck`.

Options, for running it without questions: `--dir <folder>`, `--games <folder>`, `--backups <folder>` or `--no-backups`, `--port <port>`, `--no-tailscale` to leave Tailscale alone, and `--yes` to take the defaults. If `tailscale serve` already serves something else on the machine, the script leaves it alone and prints the command to serve GameDeck instead.

Running it again repairs an installation: it rewrites the Compose files and starts GameDeck again, and keeps the port, the game data and backups folders, any lines you added to `.env`, the panel's data and its secret key. It also picks up a new owner of the game data folder.

## Install by hand

These are the steps the script takes.

1. Pick the release to install, normally the newest from the [releases page](https://github.com/IEVM/game-deck/releases):

   ```sh
   VERSION=$(curl -fsSL https://api.github.com/repos/IEVM/game-deck/releases/latest | sed -n 's/.*"tag_name": *"\([^"]*\)".*/\1/p')
   echo "$VERSION"
   ```

2. Make a folder for GameDeck and fetch that release's Compose files and updater into it:

   ```sh
   sudo mkdir -p /opt/gamedeck && sudo chown "$USER": /opt/gamedeck && cd /opt/gamedeck
   for file in compose.yaml socket-proxy.env updater.sh; do
     curl -fsSLO "https://raw.githubusercontent.com/IEVM/game-deck/$VERSION/deploy/$file"
   done
   ```

3. Write the settings. The proxy needs the group of Docker's socket to open it, the updater needs the folder's full path, the panel runs as the owner of the game data folder, and the image is pinned to the release, so it changes only when you update:

   ```sh
   GAMES=/srv/games   # your game data folder
   cat > .env <<EOF
   DOCKER_GID=$(stat -c %g /var/run/docker.sock)
   GAMEDECK_DIR=$(pwd)
   GAMEDECK_GAMES=$(realpath "$GAMES")
   GAMEDECK_UID=$(stat -c %u "$GAMES")
   GAMEDECK_GID=$(stat -c %g "$GAMES")
   GAMEDECK_IMAGE=ghcr.io/ievm/game-deck:$VERSION
   EOF
   chmod 755 . && chmod 644 .env compose.yaml socket-proxy.env updater.sh
   ```

   The updater reads these files as a root that may not read other users' private files, so everyone may read them, whatever your umask. None holds a secret.

   Make the panel's [secret key](#the-panels-secret-key), which only the game data's owner, whom the panel runs as, may read. Keep a copy:

   ```sh
   (umask 077 && head -c 32 /dev/urandom | base64 > secret-key)
   chmod 400 secret-key && sudo chown "$(stat -c %u:%g "$GAMES")" secret-key
   ```

   The panel listens on `127.0.0.1:5080`. If that port is taken, add `GAMEDECK_PORT=<another port>` and use that port below.

   For backups in a folder on another disk, add `GAMEDECK_BACKUPS=<folder>`, a folder that belongs to the game data's owner, such as the [second SSD](#preparing-the-second-ssd-for-backups). Without it, backups go to B2 only.

4. Optional, with the [GitHub CLI](https://cli.github.com/): check that GitHub's workflow for this repository built the image, from its source:

   ```sh
   gh attestation verify "oci://ghcr.io/ievm/game-deck:$VERSION" --repo IEVM/game-deck
   ```

5. Start it, and wait until the panel, the proxy and the updater are healthy. A fourth container, `data-owner`, gives the panel's data to the game data's owner before the panel starts, and then stops:

   ```sh
   docker compose up --detach --wait
   docker compose ps
   ```

6. Serve it over HTTPS on the tailnet. This lasts across reboots:

   ```sh
   sudo tailscale serve --bg 5080
   ```

   It prints the address, `https://<machine>.<tailnet>.ts.net`. The first visit can take a few seconds while Tailscale gets the certificate.

7. Create the owner account. A new panel writes a one-time setup code to its log:

   ```sh
   docker compose logs panel | grep "setup code"
   ```

   Open the address, go to `/account/setup`, and enter the code. The panel then asks you to add an authenticator app.

## Your own changes

`install.sh` and every update write GameDeck's files anew, so a change made in them is lost:

| File | Who writes it |
| --- | --- |
| `compose.yaml`, `socket-proxy.env`, `updater.sh` | GameDeck, on every install and update. Do not change them. |
| `.env` | Both. GameDeck sets `DOCKER_GID`, `GAMEDECK_DIR`, `GAMEDECK_GAMES`, `GAMEDECK_UID`, `GAMEDECK_GID`, `GAMEDECK_BACKUPS`, `GAMEDECK_IMAGE` and `GAMEDECK_PORT`; any other line you add stays. |
| `compose.override.yaml` | You. GameDeck never writes it. |
| `secret-key` | `install.sh`, once; see [the panel's secret key](#the-panels-secret-key). |

Changes to the containers go in `compose.override.yaml`, in the installation's folder. Docker Compose reads it together with `compose.yaml` and merges the two, so it only needs what you change. For example, to keep the panel's log smaller:

```yaml
services:
  panel:
    logging:
      driver: json-file
      options:
        max-size: 10m
```

Make it readable by everyone, like GameDeck's files, as the updater reads it without owning it: `chmod 644 compose.override.yaml`. Then run `docker compose up --detach` in the folder. Updates and going back to a backup leave the file as it is and start GameDeck with it, so a change that a newer release no longer accepts makes its update roll back. If `.env` sets `COMPOSE_FILE`, Compose reads only the files that names, so it has to name `compose.yaml` and your file.

An override can also undo what keeps GameDeck contained, such as the read-only containers, the dropped capabilities or the proxy's allow-list. [Security](security.md) assumes it does not.

## The panel's secret key

`secret-key` in the installation's folder holds the panel's secret key, which encrypts the keys that sign the sign-in cookies, and the backup password and B2 keys of the backup destinations. `install.sh` makes it, and keeps it when it runs again; an update to a release from before it makes it too. Only the game data's owner may read it; see [Security](security.md#the-secret-key).

Keep a copy where you keep your backups' passwords, as no backup holds it:

```sh
sudo cat /opt/gamedeck/secret-key
```

Without it, a new installation from the panel's data signs everyone out, and cannot read the backup settings: you forget them and set up the destinations again, with the backup password. To move GameDeck to another machine, put the copy in the new installation's folder, as `secret-key`, before running `install.sh` there, which then keeps it and makes it the game data owner's alone.

To make a new key, as after a compromise, move the old one aside and run the installed release's `install.sh` again. That signs everyone out, and the backup destinations have to be set up again:

```sh
cd /opt/gamedeck
VERSION=$(sed -n 's/^GAMEDECK_IMAGE=.*://p' .env)
curl -fsSLO "https://github.com/IEVM/game-deck/releases/download/$VERSION/install.sh"
mv secret-key secret-key.old
sh install.sh --dir "$PWD"
rm -f install.sh secret-key.old
```

## The game data folder

The panel finds each server's world in the game data folder: the host's folder that holds every server's data, such as `/srv/games`, with one folder for each server's compose to mount into its container, such as `/srv/games/minecraft/data`. On each server's card, **Edit** sets the game it runs and its data folder in there, and the card then says whether the game's world is where the game keeps it. Later releases update games, upload worlds and back them up there.

The panel has the folder at `/games`, and may read and write all of it. So it runs as the folder's owner, which `GAMEDECK_UID` and `GAMEDECK_GID` in `.env` name, and the files it writes are theirs, as the game servers' own are. `install.sh` takes them from the folder, and refuses:

- a folder that belongs to root: the panel never runs as root. Give the folder to the user the game servers run as, such as `sudo chown -R 1000:1000 /srv/games`;
- a folder that holds GameDeck's own folder: from there the panel could change the files the updater runs as root;
- a home folder or a folder of the host's own, such as `/home` or `/etc`.

The game servers' files should all belong to that user too. A game server that writes as root leaves files the panel cannot change; give them back with `chown -R`, and have its container run as the user, such as with `user: "1000:1000"` in its compose.

To move the game data folder, run `install.sh` again with `--games <folder>`; after giving it to another user, run it again as it is. An update keeps the folder and its owner as `.env` names them, as it cannot see the folder.

### From a release without the game data folder

A release from before the game data folder ran the panel as a user of the image's own, and its `.env` names no folder. An update to a newer release cannot choose the folder, so it fails and goes back. Instead, run the newer release's `install.sh` once by hand for the same folder, as for any repair; it asks for the game data folder, keeps your other settings, and gives the panel's data to the folder's owner:

```sh
curl -fsSLO https://github.com/IEVM/game-deck/releases/latest/download/install.sh
sh install.sh --dir /opt/gamedeck
```

If you mounted the folder read-only in `compose.override.yaml` before, take that out: `compose.yaml` mounts it now.

## Letting the panel reach game servers

Some games can be told to save and hold still while they are backed up, so they run on, such as Minecraft over RCON; their [manifest](game-manifests.md#backing-up-while-it-runs) says how. The panel reaches them on the network `gamedeck_games`, which `compose.yaml` makes, at their container names. A game server joins it in its own compose, next to its own network:

```yaml
services:
  minecraft:
    image: itzg/minecraft-server
    container_name: minecraft
    networks:
      - default
      - gamedeck_games

networks:
  gamedeck_games:
    external: true
```

Start GameDeck first, as the network is there only once it runs. Do not publish the RCON port on the host: on that network, the panel reaches it without. The itzg/minecraft-server image turns RCON on and makes up its password, in `server.properties`, where the panel reads it.

A game server that has not joined, or whose RCON is off, is backed up as before: stopped, then started again. The activity log says why it was stopped.

### Letting in players a whitelist turned away

**Players…** on a Minecraft server's card lists the players its whitelist turned away, as its log says, with when each last tried, and **Let in** adds one to the whitelist, over the same network. The server has to run for it. The owner may let players into every server; a friend needs the Players permission on it. A server whose RCON cannot be reached lists the players, but **Let in** says why it cannot.

## Next to the old panel

GameDeck can run next to the old panel: both see the same containers, and nothing needs changing in either. The capacity check counts whatever is running, whichever panel started it. The old panel keeps its own settings, so set up servers' RAM and exclusive groups in GameDeck again. Stop the old one once GameDeck does everything you use it for.

## Sharing the machine with a friend on another tailnet

1. In the Tailscale admin console, under **Machines**, open the machine's menu, choose **Share…** and send the invite. See [Sharing your machines](https://tailscale.com/kb/1084/sharing) for what the friend can reach, and how your tailnet's access rules can limit it to the panel and the game ports.
2. Once they have accepted, they open the same address, `https://<machine>.<tailnet>.ts.net`.
3. In GameDeck, on **Users**, create their account and give them the temporary password. They choose their own at the first sign-in. Grant them what they may do on each server.

## Preparing the second SSD for backups

Backups can go to a folder on a second disk, mounted at `/mnt/backups`, as well as to B2. A backup there outlives the game data's disk, but not a fire, a theft, or a compromised panel, which can delete it; only B2 with a key that cannot delete files keeps backups out of the panel's reach. Formatting **erases the disk**, so find the right one first:

```sh
lsblk -o NAME,SIZE,MODEL,FSTYPE,MOUNTPOINTS
```

The backup SSD is the one of the right size and model with nothing mounted. Then, with its name in place of `sdX`:

```sh
DISK=/dev/sdX   # the backup SSD; check it twice
sudo wipefs --all "$DISK"
sudo parted --script "$DISK" mklabel gpt mkpart backups ext4 0% 100%
lsblk "$DISK"   # shows the new partition, such as sdX1, or nvme1n1p1 for an NVMe disk
sudo mkfs.ext4 -L gamedeck-backups /dev/sdX1   # the partition lsblk showed
```

Mount it by its label, now and at every start. `nofail` lets the machine start without it:

```sh
sudo mkdir -p /mnt/backups
echo 'LABEL=gamedeck-backups /mnt/backups ext4 defaults,nofail 0 2' | sudo tee -a /etc/fstab
sudo systemctl daemon-reload
sudo mount /mnt/backups
findmnt /mnt/backups
```

Give the disk to the game data's owner, whom the panel writes it as, and give it to GameDeck, as a new installation or a repair of one, with this release's `install.sh`:

```sh
sudo chown "$(stat -c %u:%g /srv/games)" /mnt/backups   # the game data folder's owner
sh install.sh --dir /opt/gamedeck --backups /mnt/backups
```

`install.sh` refuses a folder that belongs to someone else, that is or holds the game data folder or GameDeck's own, or that is a home folder or the host's own, and warns if it is on the same disk as the game data. A backup destination in it is then a folder of it, such as `gamedeck`. If the disk is missing when the machine starts, `/mnt/backups` is the empty folder underneath, which belongs to root: the panel starts as always, and backups to the disk fail until it is back. To stop using the disk, run `install.sh --no-backups`; the backups on it stay.

## Backup destinations

On **Backups**, under Owner, add the places backups go: folders of the [backups folder](#preparing-the-second-ssd-for-backups), if the installation has one, and Backblaze B2 buckets. Adding one opens the restic repository there, or makes one if there is none, so it fails at once if the panel cannot reach it. A destination can be renamed, paused and removed; removing one leaves its backups where they are, and adding it again uses them again. Without the [secret key](#the-panels-secret-key), the panel keeps no destinations.

The first destination brings the backup password, which encrypts every backup. GameDeck makes a new one and shows it once; keep a copy with the secret key's, as no backup can be read without it. Or give the password of backups an earlier installation made, to use their repositories again. Every later destination uses the same password.

### A B2 bucket the panel cannot empty

Whatever the panel can delete, a compromised panel can too. A B2 key for one bucket that may write files but not delete them keeps backups out of its reach: restic then hides what it would delete, and B2 deletes hidden files only once the bucket's lifecycle settings allow.

1. On B2's web page, create a private bucket, such as `homelab-backups`. In its **Lifecycle Settings**, choose **Keep prior versions for this number of days**, such as 30: how long a hidden backup can still be brought back.
2. B2's web page only makes keys that may delete, so make the key with the [B2 command line tool](https://www.backblaze.com/docs/cloud-storage-command-line-tools), version 4, signed in with your account's master key:

   ```sh
   b2 account authorize
   b2 key create --bucket homelab-backups gamedeck listBuckets,listFiles,readFiles,writeFiles
   ```

   It prints the key's ID and the key, which B2 never shows again.
3. On **Backups**, add a destination: **A Backblaze B2 bucket**, the bucket's name, a folder in it such as `gamedeck`, and the key's ID and key.

To replace the key later, make a new one the same way, use **Replace key** on its row, and then delete the old one in B2.

### Backing up a world

**Back up** on a server's card backs up its world, the folder its game's [manifest](game-manifests.md) names, to every destination that is not paused, folders first. A server that runs is stopped for it, so the game's files hold still, and started again after, unless its game can be told to save and hold still while it runs, as the panel then does ([Letting the panel reach game servers](#letting-the-panel-reach-game-servers)); one that is off stays off. The card shows "Backing up…" until it ends. The first backup to a destination holds the whole world; each later one only what changed, so it is quick even to B2.

A destination that fails does not keep the others from their backup. The card tells the owner which failed and why, and friends only how many; the activity log has each backup, with its size and where it went, or why it failed. The owner may back up every server; a friend needs the Stop/Restart permission on it, as a backup may stop and start it, and never sees the destinations. The button shows only once there is a destination and the panel has found the server's world.

When the panel stops, it lets a backup finish for up to 90 seconds, like any server operation. One that takes longer is cut off, and its server stays stopped until someone starts it, so stop GameDeck while nothing is being backed up, or restored.

### Backing up, updating and restarting on a schedule

**Schedule…** on a server's card sets when the panel backs the server up, updates its game and restarts it on its own, on the host's clock. Each is off until someone turns it on. Backups run every day at an hour, or every 12 or 6 hours from it. A scheduled backup does as **Back up** does: it stops and starts the server, unless its game can be told to save while it runs, and one that is off stays off. A restart runs every day at an hour and leaves a server that is off alone. The owner may set every server's schedule; a friend needs the Configure permission on it. A backup needs a game the panel knows for the server, in a game data folder it can reach.

An update runs every day at an hour too, for a game whose [manifest](game-manifests.md#updating-a-game) says how. The panel cannot tell when a game has a new version, so it runs the update's steps each day, as **Update** does: it backs the world up first, and on the schedule only with a backup destination to back it up to. In an hour with several jobs, the first that begins stands in for the rest: an update backs the server up and restarts it, and a backup stops and starts it. A job that is refused is logged, and the next job of the hour runs in its place.

Each job runs once in its hour, also when the panel restarts during the hour, as it does for an update at the same hour. While the server is starting, stopping or doing something else, the panel tries again every minute until the hour is over. The activity log has each scheduled backup, update and restart, by "Schedule". It also lists a job that was refused, as when there is no backup destination, and one that could not begin in its hour. On the night the clocks go forward over a job's hour, the job runs an hour later. On the night they go back, it runs once.

### Old backups

A server's card says when its newest backup is more than 7 days old, as "Newest backup 9 days ago", or "No backup yet" if it has none, so a schedule that stopped working, or one never set, does not go unnoticed. It says so for each server whose world the panel finds, once there is a backup destination, paused ones included, and everyone who sees the card sees it. A backup counts once one destination has it: by hand, on a schedule, or before an update. **Old backups** on **Backups** sets after how many days, from 1 to 365, or turns it off; each change is in the activity log.

The panel notes each backup as it makes it. On updating to the release that brought this, it takes each server's newest backup from the activity log, by the server's name; a server renamed since says "No backup yet" until its next backup.

### Keeping backups

**Keep** on **Backups** says which backups of each server every destination keeps: the last 10, and the newest of each of the last 14 days, 8 weeks and 12 months that have a backup, unless the owner sets other numbers, each from 0 to 1000. Days, weeks and months are counted in UTC. While a number is not used up, the oldest backup counts for it, so the history reaches as far back as there are backups.

After each backup of a server, once the server runs again, each destination that got the backup forgets the server's backups that are not kept. The activity log entry of the backup says how many each forgot, or why one could not; the backup counts either way, and the next one tries again. A forgotten backup is no longer listed, but its data stays until the destination is pruned: every Sunday from 04:00 on the host's clock, or as soon as the panel runs after that on the Sunday, the panel deletes the data that no kept backup uses at all. It never downloads data to repack it, so pruning B2 costs no download, and data a kept backup still uses in part stays. The activity log has each prune. A paused destination is neither forgotten in nor pruned.

On a [B2 key that cannot delete](#a-b2-bucket-the-panel-cannot-empty), forgetting and pruning hide the files instead, and B2 deletes them once the bucket's lifecycle settings allow, so a forgotten backup can be brought back until then.

### Checking backups

After pruning a destination on Sunday, the panel checks it, and **Check now** on its row on **Backups** checks it at any time, paused or not:

- restic checks the repository's structure, and reads one 52nd of its data, this week's, so a year reads all of it. On B2 that downloads about 2% of the repository a week.
- The newest backup of each server is read whole, as restoring it would, but nothing is kept, and the game data folder is not touched. It must hold its game's marker file, such as `level.dat`. On B2, that downloads the newest worlds.

The row says when each destination was last checked and whether that passed, and the activity log has each check. A check that finds a problem shows as an alert on **Backups**, and as a red dot next to Backups in the menu, until a check of that destination passes. To see what restic found in detail, run `restic check` by hand against the repository with the backup password.

If the panel stops while restic runs, restic is interrupted as with Ctrl+C, so it takes its lock off the repository, and the next backup does not have to wait for it.

### Restoring a backup

The **World…** dialog on a server's card lists its backups under its undo points, newest first: when each was made, why, in how many destinations, and how large the world was. Paused destinations are asked too, and one that cannot be reached is counted, so its backups are missing from the list. A friend needs the Files permission, as for undo points, and sees how many destinations hold a backup, never which.

**Restore** on a backup says first what it does, then runs in the background, and the card shows "Restoring…" until it ends:

- The backup is restored into a hidden folder next to the world, on its disk, while the server runs on, from the first destination that gives it: folders first, then B2. It needs room for the world, with 512 MiB to spare.
- Only once it is all there and holds the game's marker file is the server stopped, the world swapped and the server started again. One that was off stays off.
- The world there before becomes an undo point, so a restore can be undone.
- If no destination gives the backup, or it holds no world of the game, the world is as it was. The card tells the owner why, and friends only that it failed; the activity log has each restore, with the backup, the destination it came from and the undo point the world before became.

**Download** on a backup saves it as a zip of the world's files, named for the server and when the backup was made in UTC, such as `minecraft-20261230-153400.zip`. The server runs on. The panel streams the zip from the first destination that gives it, folders first, so it keeps no copy, and the activity log has each download. A zip from a download can be uploaded again with **Upload a world**. A download from B2 counts against B2's free download allowance, past which B2 charges for it.

## Updating

The updater installs a newer release when asked. In the panel, open **Updates** (under Owner), press **Check for updates**, and then **Update to …**. The page shows how the update goes, and the last few updates; the panel itself is gone for about a minute while the new release starts, so reload the page then. The panel asks GitHub for the newest release only when you press the button, or every hour if the schedule checks.

The panel asks for one update at a time: while one is asked for or under way, it refuses another, from the button or the schedule. An update stops the panel, so it first waits up to two minutes for servers that are starting, stopping or restarting, and refuses if they have not finished by then; the schedule tries again a minute later. When the panel stops, for an update or `docker compose down`, it lets running server operations finish for up to 90 seconds.

To have it done for you, use **Schedule** on the same page, and press **Save**. Both parts are off until you turn them on:

- **Check for new releases every hour**: the panel asks GitHub every hour, and marks **Updates** in the menu with a dot when a newer release is out. It also asks for the newest version of the [game catalog](game-manifests.md), which then waits for you on **Catalog**, marked in the menu with a dot, until you have seen what it changes and use it; it never uses one on its own.
- **Install them at**: once a day, in the hour you pick, the panel asks the updater for the newest release if it is newer than the one that runs. On the night the clocks go forward over that hour, it asks in the hour after. It does not ask again on its own for a release whose last update was rolled back, refused or failed after changing something, so a broken release does not stop the panel every night; you can still install it with the button. A release whose update failed without changing anything, as when it could not be downloaded, it asks for again the next night. The activity log lists these updates as by "Schedule".

Before letting it install on its own, try updating and going back on the machine with the [homelab checklist](homelab-checklist.md).

The hour is on the host's clock: the panel reads it from the host's `/etc/localtime` when it starts, and the card names the time zone it found. After changing the host's time zone, recreate the panel so that it sees the new one: `docker compose up -d --force-recreate panel`.

The same from the installation folder on the host, with the version from the [releases page](https://github.com/IEVM/game-deck/releases):

```sh
cd /opt/gamedeck
docker compose exec updater sh "$PWD/updater.sh" request 2026.12.17.1
docker compose exec updater cat /updates/status
```

To check a release's image as an update checks it, without installing it, give its digest, which its release notes name:

```sh
docker compose exec updater sh "$PWD/updater.sh" verify ghcr.io/ievm/game-deck@sha256:<digest>
```

The status says where the update stands, and how it ended:

- `done`: the new release runs.
- `rolled-back`: the new release did not become healthy, did not pass the check that its pages and Docker work, or the update was interrupted, so the previous one runs again, with its data as before the update. `/updates/install.log` in the updater says why. Also how going back to a backup by hand ends.
- `refused`: the version is not a release, not newer than the installed one, or not signed by this repository's release workflow. Nothing was changed.
- `failed`: the release, or cosign to check its signature, could not be downloaded, there was no space for the backup, the update was interrupted before it changed the installation, or going back failed too; the message says which.

An update that ended without changing anything adds `changed=no` to the status.

Before installing, the updater stops the panel and backs up its data and the installation's files to the `updates` volume, in `/updates/backups`; it keeps the last three. A backup has to fit with 64 MiB to spare, and the same again beside the data for going back, and it has to read back whole, before the oldest goes. The panel is down for that and while the new release starts, usually under a minute.

If Docker or the host restarts during an update, the updater ends the update when it runs again: it goes back to the backup, or, if the update had not got past the backup, starts the panel as it was. The panel shows the update as under way until then.

An installation from before the updater gets it from a newer release's `install.sh`, run once in the same folder; it keeps your settings and data. One from before the secret key gets it with its next update, which signs everyone out once; keep a copy of it as [above](#the-panels-secret-key). A new release may change the database when it starts, so going back to an older release by changing `GAMEDECK_IMAGE` is not safe once it has run; go back to a backup instead.

### Going back to a backup

If a release starts but turns out broken, go back to the backup made before it was installed. That puts back the release, the installation's files and the panel's data as they were then, so what changed in the panel since (accounts, settings, the activity log) is lost; the updater first backs up the data as it is now, so that can be gone back to as well. The backups are named for when they were made, in UTC, and the release they go back to:

```sh
cd /opt/gamedeck
docker compose exec updater sh "$PWD/updater.sh" restore                                   # lists them
docker compose exec updater sh "$PWD/updater.sh" restore 20261217T031500Z-2026.12.16.5     # goes back
docker compose exec updater cat /updates/status
```

The status names the release gone back from, so the schedule does not install it again; it installs the next newer one.

## Locked out as the owner

If you have lost both your password and your recovery codes, reset the owner on the host, in the installation folder:

```sh
cd /opt/gamedeck
docker compose exec panel dotnet GameDeck.Web.dll --reset-owner
```

It prints a temporary password. Sign in with it; the panel asks you to choose your own password and to add an authenticator app again, and your old recovery codes stop working. The reset signs the owner out everywhere, and the activity log records it, by "Host". Friends' accounts stay as they are.

Only someone who can use Docker on the host can do this, the same people who could read the panel's data anyway ([security](security.md)).

## When something is wrong

- `docker compose ps` shows whether the containers are running and healthy.
- `docker compose logs panel` shows the panel's log. "Lost the connection to the container runtime" means it cannot reach Docker through the proxy.
- `docker compose logs docker-proxy | grep "blocked request"` lists what the proxy refused. The panel never asks for anything else, so an entry here is a bug: please report it.
- `docker compose exec updater cat /updates/status /updates/install.log` shows how the last update went, and what the release's `install.sh` printed.
- "The panel may not leave its request in the updater's folder" means that folder still belongs to the user an older release ran as, which an updater still running an older `updater.sh` leaves as it is. `docker compose restart updater` has it run the current one, which gives the folder to the panel within seconds. Each `install.sh` restarts the updater, so this happens only after an installation by an older one.
- `docker compose logs panel | grep "host's clock"` shows the time zone the panel found. If it is not the one `timedatectl` shows on the host, the host's time zone changed after the panel started: `docker compose up -d --force-recreate panel`.
- `tailscale serve status` shows what Tailscale serves.

## Removing

```sh
sudo tailscale serve --https=443 off
docker compose down             # keeps the panel's data: accounts, settings, the activity log
docker compose down --volumes   # also deletes it, and the updater's backups of it
```
