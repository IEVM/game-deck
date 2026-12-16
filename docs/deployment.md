# Deploying GameDeck

This guide installs GameDeck on the machine that runs the game servers, with the install script or by hand. You end up with:

- **The panel**, listening only on `127.0.0.1` of that machine.
- **A socket proxy**, the only container with access to Docker. It passes on to Docker only what the panel needs, and only for the panel ([ADR 6](adr/0006-releases-and-running-on-the-host.md)).
- **`tailscale serve`**, which serves the panel at `https://<machine>.<tailnet>.ts.net` with a certificate from Tailscale. Only devices on your tailnet, and people you share the machine with, can open it.


## What you need

- Debian or Ubuntu, with [Docker Engine and the Compose plugin](https://docs.docker.com/engine/install/). `docker compose version` should print 2.20 or newer.
- Your user in the `docker` group, so the commands below work without `sudo`.
- [Tailscale](https://tailscale.com/download/linux) 1.52 or newer on the machine, signed in to your tailnet (`sudo tailscale up`).
- In the Tailscale admin console, under **DNS**: **MagicDNS** and **HTTPS Certificates** enabled.

## Install with the script

Each release comes with `install.sh`, which installs that release: it checks for Docker and Compose, writes the Compose files and `.env` to a folder, starts GameDeck, sets up `tailscale serve`, and shows the setup code. It asks for the folder (`/opt/gamedeck`) and the port (`5080`); Enter takes the default. It uses `sudo` only to create the folder and for `tailscale serve`.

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

Options, for running it without questions: `--dir <folder>`, `--port <port>`, `--no-tailscale` to leave Tailscale alone, and `--yes` to take the defaults. If `tailscale serve` already serves something else on the machine, the script leaves it alone and prints the command to serve GameDeck instead.

Running it again repairs an installation: it rewrites the Compose files and starts GameDeck again, and keeps the port, any lines you added to `.env`, and the panel's data.

## Install by hand

These are the steps the script takes.

1. Pick the release to install, normally the newest from the [releases page](https://github.com/IEVM/game-deck/releases):

   ```sh
   VERSION=$(curl -fsSL https://api.github.com/repos/IEVM/game-deck/releases/latest | sed -n 's/.*"tag_name": *"\([^"]*\)".*/\1/p')
   echo "$VERSION"
   ```

2. Make a folder for GameDeck and fetch that release's Compose files into it:

   ```sh
   sudo mkdir -p /opt/gamedeck && sudo chown "$USER": /opt/gamedeck && cd /opt/gamedeck
   for file in compose.yaml socket-proxy.env; do
     curl -fsSLO "https://raw.githubusercontent.com/IEVM/game-deck/$VERSION/deploy/$file"
   done
   ```

3. Write the settings. The proxy needs the `docker` group's ID to open Docker's socket; the image is pinned to the release, so it changes only when you update:

   ```sh
   cat > .env <<EOF
   DOCKER_GID=$(getent group docker | cut -d: -f3)
   GAMEDECK_IMAGE=ghcr.io/ievm/game-deck:$VERSION
   EOF
   ```

   The panel listens on `127.0.0.1:5080`. If that port is taken, add `GAMEDECK_PORT=<another port>` and use that port below.

4. Optional, with the [GitHub CLI](https://cli.github.com/): check that GitHub's workflow for this repository built the image, from its source:

   ```sh
   gh attestation verify "oci://ghcr.io/ievm/game-deck:$VERSION" --repo IEVM/game-deck
   ```

5. Start it, and wait until both containers are healthy:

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

## Next to the old panel

GameDeck can run next to the old panel: both see the same containers, and nothing needs changing in either. The capacity check counts whatever is running, whichever panel started it. The old panel keeps its own settings, so set up servers' RAM and exclusive groups in GameDeck again. Stop the old one once GameDeck does everything you use it for.

## Sharing the machine with a friend on another tailnet

1. In the Tailscale admin console, under **Machines**, open the machine's menu, choose **Share…** and send the invite. See [Sharing your machines](https://tailscale.com/kb/1084/sharing) for what the friend can reach, and how your tailnet's access rules can limit it to the panel and the game ports.
2. Once they have accepted, they open the same address, `https://<machine>.<tailnet>.ts.net`.
3. In GameDeck, on **Users**, create their account and give them the temporary password. They choose their own at the first sign-in. Grant them what they may do on each server.

## Preparing the second SSD for backups

Backups (a later step) go to a second disk, mounted at `/mnt/backups`. Formatting **erases the disk**, so find the right one first:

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

## Updating

Until the panel updates itself, run the new release's `install.sh` in the same folder; it keeps your settings and data. By hand:

1. Pick the new release and verify it, as in steps 1 and 4 of the installation.
2. Fetch its `compose.yaml` and `socket-proxy.env` again, as in step 2, as a release can change them.
3. Set `GAMEDECK_IMAGE` in `.env` to the new version, then:

   ```sh
   docker compose pull
   docker compose up --detach --wait
   ```

A new version may change the database when it starts. Going back to an older version is then not safe, so keep the previous release's version at hand only for a release that fails to start.

## When something is wrong

- `docker compose ps` shows whether both containers are running and healthy.
- `docker compose logs panel` shows the panel's log. "Lost the connection to the container runtime" means it cannot reach Docker through the proxy.
- `docker compose logs docker-proxy | grep "blocked request"` lists what the proxy refused. The panel never asks for anything else, so an entry here is a bug: please report it.
- `tailscale serve status` shows what Tailscale serves.

## Removing

```sh
sudo tailscale serve --https=443 off
docker compose down             # keeps the panel's data, in the volume gamedeck_data
docker compose down --volumes   # also deletes it: accounts, settings, the activity log
```
