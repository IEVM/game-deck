# Trying GameDeck on the homelab

CI installs, updates and rolls back GameDeck on GitHub's machines, which have no game servers, no Tailscale and no history. This checklist tries the same on the machine it runs on, before the schedule may install updates there on its own. It takes about an hour. Do it while nobody plays: it stops and restarts servers, the panel and the machine.

Work through it in order and tick what behaves as described. Whatever does not is a bug: note the release, what you did and what happened, and open an issue. The commands assume the installation folder is `/opt/gamedeck`; use yours.

## Before

- [ ] Each game server's world is backed up somewhere GameDeck does not touch. GameDeck backs up a world only when asked or on a schedule someone has set, and its own backups hold only the panel's database.
- [ ] `docker version` and `docker compose version` are new enough for the [deployment guide](deployment.md#what-you-need), and `id` lists the `docker` group.
- [ ] `df -h /var/lib/docker` leaves a few GiB free.
- [ ] `tailscale serve status` shows what is served now, to compare with afterwards.

## Installing

Install the release before the newest one, so there is something to update to: from the [releases page](https://github.com/IEVM/game-deck/releases), take the second one's `install.sh`.

- [ ] `sh install.sh`, as your own user, not with `sudo`, starts GameDeck and prints the setup code.
- [ ] `ls -la /opt/gamedeck` shows the folder and every file as yours, readable by everyone (`drwxr-xr-x`, `-rw-r--r--`).
- [ ] `tailscale serve status` serves GameDeck at `https://<machine>.<tailnet>.ts.net`, and still serves what it did before.
- [ ] The address opens on a phone or laptop on the tailnet, with a valid certificate, and creating the owner with the setup code asks for an authenticator app. Save the recovery codes.
- [ ] `docker compose logs panel | grep "host's clock"` names the time zone that `timedatectl` shows.

## Servers

- [ ] Each game server can be adopted by its container name. Its state matches `docker ps`, and changes on the page within seconds when you start or stop it with `docker`.
- [ ] Start, stop and restart from the page work, and the logs show the game's output. The old panel, if it still runs, shows the same states.
- [ ] A friend's account that may only start one server sees every server, can start that one, and cannot stop it or start the others.
- [ ] The RAM bar shows the host's RAM. A start that would not fit is refused for the friend, and the owner can override it.
- [ ] With a backup destination on **Backups**, **Back up** on a running server's card stops it, backs it up and starts it again. The activity log says how large the backup was and where it went, and a folder destination's folder on the second SSD is no longer empty.
- [ ] **World…** on the same card lists the backup. **Restore** on it stops the server, puts the backup back and starts it again, and the world before is an undo point.
- [ ] **Download** on the backup saves a zip whose files are the world's, and the activity log has the download.
- [ ] With **Keep** on **Backups** set to the last 2 and nothing else, a third **Back up** of the same server leaves two backups in **World…**, and its activity log entry says it forgot 1 old backup in each destination. Set **Keep** back after.
- [ ] On the Sunday after, the activity log has a prune and a check of each destination that is not paused.
- [ ] **Schedule…** on a running server's card, with a backup at the next hour and a restart at the hour after, backs it up and then restarts it. The activity log has both, by "Schedule". Turn them off after, or set the hours you want.
- [ ] **Update** on Enshrouded's card says it backs the world up, and the update's activity log entry says where to. A scheduled update at the next hour does the same, and the hour's backup and restart, if set, do not run as well.
- [ ] With Minecraft's compose on the `gamedeck_games` network and the catalog at schema 3, **Back up** on its running card says it keeps running, and it does: players stay on, and the activity log says "while it ran". With `enable-rcon=false` in its `server.properties` and the server restarted, **Back up** stops and starts it, and the activity log says RCON is off. Set it back after.
- [ ] With the catalog at schema 4 and Minecraft's whitelist on, a player not on it who tries to join is listed in **Players…** on its card. **Let in** adds them, they can join, and the activity log says so.
- [ ] After the update that brought old backups, a server backed up in the last 7 days has no "Newest backup" line on its card, and one that was not says when its newest backup was, or "No backup yet". With **Old backups** on **Backups** set to 1 day, a server backed up yesterday says so; set it back after.
- [ ] **Check now** on each destination's row on **Backups** passes, and its activity log entry names the servers whose newest backup it read.

## Updating

- [ ] Turn on **Check for new releases every hour** and **Save**. Within a minute, **Updates** has a dot in the menu and the page shows the newest release.
- [ ] **Update to …**: the page follows the update, the panel is back within about a minute, and **Running** shows the new release.
- [ ] The activity log has the update. `ls -la /opt/gamedeck` still shows every file as yours.
- [ ] The servers kept running through the update, and their worlds are as before.

## Your own changes

- [ ] Write a `compose.override.yaml` as in the [deployment guide](deployment.md#your-own-changes), `chmod 644` it, and run `docker compose up --detach`. `docker compose config` shows the change.
- [ ] It is still there, unchanged and in effect, after each of the next steps.

## Going back

- [ ] `docker compose exec updater sh "$PWD/updater.sh" restore` lists the backup from before the update.
- [ ] Going back to it ends with `rolled-back` in `/updates/status`, and the panel runs the older release, with the accounts and servers it had then.

## When something goes wrong

- [ ] Ask for the newest release from the host (`updater.sh request <version>`, as in the guide), and run `sudo systemctl restart docker` while `/updates/status` says it is under way. Once Docker is back, the update ends on its own as the guide describes, with the panel running, and the servers that ran before run again if their restart policy says so.
- [ ] **Update to …** on the page then installs the newest release.
- [ ] `sudo reboot`. Afterwards `docker compose ps` shows the panel, the proxy and the updater running and healthy, `tailscale serve status` still serves GameDeck, and the panel opens without signing in again.
- [ ] `docker compose exec updater ls /updates/backups` lists at most three backups, and `docker system df -v` shows the `updates` volume no larger than a few times the panel's data.

## After

- [ ] Turn on **Install them at**, at an hour when nobody plays. If a newer release came out before then, the next morning the activity log shows its update by "Schedule".
- [ ] Note the release and the date this checklist passed on, in the issue tracker or here.
