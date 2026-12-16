# 7. Self-update

- **Date:** 2026-12-16
- **Status:** Accepted

## Context

Every green `main` is a release ([ADR 6](0006-releases-and-running-on-the-host.md)), and the homelab should run it without anyone logging in to the host. An update replaces the panel's container, so something other than the panel has to do it, and that something needs Docker's socket, which is root on the host. A release can also change the Compose files, the proxy's allow-list and the database, so an update is more than a new image tag, and a release that fails to start must not leave the panel down or its data changed.

## Decision

- **An updater sidecar**, `deploy/updater.sh` in the `docker:cli` image, defined in `compose.yaml` next to the panel. It holds Docker's socket and the installation folder, and has no network at all. The panel never gets the socket: it asks for an update by writing the version to a file in `requests/` of the `updates` volume, the one folder there it may write to, which the updater gives to the user the panel runs as. It reads where the update stands from `/updates/status`. A request is a version and nothing else.
- **Only signed, newer releases.** The updater takes a version only in the release format, newer than the installed one. It pulls the image and checks with cosign that its SLSA provenance was signed by this repository's `ci.yml` on `refs/heads/main`, for the digest it pulled. Anything else is refused before anything changes.
- **An update runs the release's own `install.sh`**, which every image carries at `/app/install.sh` and which the release job publishes. So an update does exactly what installing or repairing that release does, including new Compose files and a new updater, and there is one way to install, tested once.
- **In a container of its own.** Installing a release can replace the updater's container, so the updater starts the update in a separate, short-lived container from its own image, which outlives that. It runs as root without network, read-only, with only the capabilities needed to write the folder of whoever installed GameDeck and to restore the panel's data with its owner.
- **Back up, then roll back.** Before installing, the panel is stopped and its data and the installation's files are backed up in the `updates` volume; the last three backups are kept. If the new release does not become healthy, the data and the files are put back and the previous release starts again. The data has to go back too: a new release may migrate the database when it starts, and the old release cannot read a newer database.
- **The panel decides when.** The owner checks for the newest release, which asks GitHub's public API without a token, and asks for it. A schedule, off until the owner turns it on, does the same on its own: it checks every hour, and if the owner chose so, asks for a newer release once a day in the owner's hour, on the host's clock, which `compose.yaml` mounts from `/etc/localtime`. It does not ask again on its own for a release whose last update was rolled back, refused or failed, so a release that does not start cannot take the panel down every night. The panel asks GitHub only then. It records the request in the activity log before writing it, so the backup the updater makes has the entry, and a rollback keeps it. It records how each update ended once, also for updates asked for on the host. Which outcome it recorded last is kept in `requests/`, not in the database, which a rollback puts back.

## Consequences

- Whoever can write to `requests/` in the `updates` volume, the panel included, can ask for an update, but only to a newer release this repository built from `main`. The worst a request can do is install a newer release before the owner chose to.
- The identity is fixed in `updater.sh`: a fork, a renamed repository or a changed workflow file needs a new updater, installed by running the new release's `install.sh` by hand.
- The panel is down while it is backed up and while the new release starts, usually under a minute. Rolling back throws away only what the failed release changed.
- Backups take space in the `updates` volume, three copies of the panel's data, which is small (accounts, settings and the activity log). They are not the game servers' backups.
- An installation from before the updater gets it by running a newer release's `install.sh` once by hand.
- With the schedule installing, a release reaches the homelab within a day of its merge, without anyone looking at it first. The updater's checks and the rollback are what stand between a bad merge and a broken panel, and the schedule stops at the first release that fails.
