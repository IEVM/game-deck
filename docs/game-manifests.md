# Game manifests

GameDeck knows a game from its manifest: a YAML file in the game catalog that says what the game is called, where a server of it keeps its world, and how to [update](#updating-a-game) it. The panel's catalog is a version of [game-deck-catalog](https://github.com/IEVM/game-deck-catalog), published there as a release, that the owner has agreed to use. The panel downloads the newest version and checks that its archive is the one published and that it can read every manifest in it, each named for its game; a version that fails any of that is not offered at all, and the **Catalog** page says why. A version that passes waits there, with the games it adds, removes or changes, the servers that run each, every changed manifest line by line, and the release notes. **Use** puts it in use; the version in use before is not kept. A server whose game a version removes keeps it as its game, which the panel then no longer knows, until the owner chooses another. Later steps add how to back a game up safely and the settings for creating a server of it; see the [implementation plan](implementation-plan.md#game-catalog).

## An example

```yaml
# Enshrouded's dedicated server, as the mbround18/enshrouded-docker image runs it. The
# server's data folder is the one the image keeps at /home/steam/enshrouded.
schema: 1
id: enshrouded
name: Enshrouded
description: The dedicated server, in the mbround18/enshrouded-docker image.
world:
  folder: savegame
  # Quoted, as an unquoted * starts an alias.
  marker: "*.ksd"
```

The panel's own samples, which the playground uses, are in [`src/GameDeck.Simulation/Catalog`](../src/GameDeck.Simulation/Catalog).

## Fields

| Field | What it is |
| --- | --- |
| `schema` | The version of the manifest schema it is written for: 1, 2 for a manifest with `update`, 3 for one with `backup`, or 4 for one with `rcon` or `whitelist`. A panel too old for it leaves the game out and says that a newer GameDeck reads it. |
| `id` | What GameDeck knows the game by, such as `minecraft`: lower-case letters and digits, with single hyphens between them, at most 40. Two manifests for the same id: the one whose file name sorts first counts. |
| `name` | The game's name as people know it, at most 64 characters. |
| `description` | Optional: a sentence about the game or the image it runs in, at most 300 characters. |
| `world.folder` | The world's folder inside the server's data folder, such as `world`, or `.` for the data folder itself. Folders are separated by `/`; none may be `.` or `..`, so it cannot lead out of the data folder. |
| `world.marker` | A file in the world's folder that shows a world is there, such as `level.dat`. `*` stands for any characters and `?` for one, as in `*.ksd`. |
| `update` | Optional, from schema 2: the steps that update the game, at most 20; see [Updating a game](#updating-a-game). Without it, a server of the game is not updated from GameDeck. |
| `backup` | Optional, from schema 3: how to tell the game to hold its files still, so it is backed up while it runs; see [Backing up while it runs](#backing-up-while-it-runs). Without it, a server that runs is stopped while it is backed up. |
| `rcon` | Optional, from schema 4: where the game keeps its RCON settings, which GameDeck uses to send it commands; see [Backing up while it runs](#backing-up-while-it-runs). In schema 3, `backup` holds them, as `backup.rcon`. |
| `whitelist` | Optional, from schema 4: the whitelist the game keeps, `minecraft`, the one GameDeck knows; see [Letting players in](#letting-players-in). It needs `rcon`. |

Any other field is refused, so a misspelt one does not go unnoticed.

## Updating a game

`update` lists the steps that update a server of the game, which GameDeck runs in order. Many images update their game when they start, so an update is often a restart, such as Minecraft's. Some need files removed first, so their game updater runs, or sees there is something to do. Enshrouded's, from the catalog:

```yaml
schema: 2
# The other fields, as above.
update:
  - stop
  # Without its app manifest, SteamCMD does not take the game for up to date.
  - delete: steamapps/appmanifest_*.acf
  # The image runs SteamCMD when it starts only if the server's exe is missing.
  - delete: enshrouded_server.exe
  - start
  - wait-for-log: "[Session] 'HostOnline' (up)!"
```

Check what an image does when it starts before writing its steps: an update whose steps change nothing still ends as updated.

| Step | What it does |
| --- | --- |
| `stop` | Stops the server, if it runs. The first step is always `stop`: once the server has stopped, GameDeck copies the world to an undo point next to it, so the update can be undone, and backs it up to every [backup destination](deployment.md#backup-destinations) that is not paused. |
| `start` | Starts the server again, if it was running before the update. A server that was off stays off, and `wait-for-log` is left out with it. |
| `delete: <files>` | Deletes the files inside the server's data folder that it names, such as `steamapps/appmanifest_*.acf`: folders separated by `/`, none of them `.` or `..`, then a file name, in which `*` stands for any characters and `?` for one. Only files, never folders, and none through a link. |
| `wait-for-log: <text>` | Waits until the server's log has a line holding the text, as written, so the update ends once the game is up. It comes after a `start`. |

GameDeck runs these steps itself; a manifest cannot run commands or reach outside the server's data folder.

**Update** on a server's card runs them, for a server whose game has `update` steps and whose data folder is set, once it is running or stopped. It says first what it will do, then runs in the background like a start or a stop, and the card shows "Updating…" until it ends. The owner may update every server; a friend needs the Stop/Restart permission on it, as an update stops and starts it.

- A `wait-for-log` step counts only what the server writes after the update started it, never a line from the time before, and waits at most 15 minutes.
- If no destination gets the backup, the update goes no further: nothing is changed, and a server that was running is started again. A destination that fails while another gets the backup does not stop the update. Without any destination, the undo point is all the update keeps, and it says so first.
- If a step fails, the update ends there. A server that was running and is stopped then is started again, so its players are not left without it. The card says which step failed and why, and where the undo point is.
- A game that has not saved a world yet is updated without an undo point.
- The activity log has each update, with its undo point, where it was backed up to and the files it deleted, or the step it failed at. Once it ends, the destinations forget the server's backups the [policy](deployment.md#keeping-backups) does not keep, as after a backup.

A server's [schedule](deployment.md#backing-up-updating-and-restarting-on-a-schedule) may also update it every day.

## Backing up while it runs

A backup copies the world's files, which a game changes as it saves. So GameDeck stops a server while it backs it up, unless its manifest says how to have the game hold still instead. Minecraft's, from the catalog:

```yaml
schema: 4
# The other fields, as above.
rcon:
  settings: server.properties
  enabled: enable-rcon
  port: rcon.port
  password: rcon.password
backup:
  save: minecraft
```

In schema 3, the same settings are `backup.rcon`, inside `backup`; from schema 4, they are `rcon`, next to it, and `backup.rcon` is refused.

| Field | What it is |
| --- | --- |
| `backup.save` | How the game is told: `minecraft`, the one way GameDeck knows. Over RCON, it sends `save-off` and `save-all flush` before the backup, so the game has saved everything and writes nothing more, and `save-on` after. |
| `rcon.settings` | The file inside the server's data folder where the game keeps its RCON settings, as `key=value` lines, such as `server.properties`. |
| `rcon.enabled` | The key in that file that is `true` when RCON is on, such as `enable-rcon`. |
| `rcon.port` | The key that holds RCON's port, such as `rcon.port`. |
| `rcon.password` | The key that holds RCON's password, such as `rcon.password`. |

`backup` needs `rcon`.

GameDeck reads the file each time it backs the server up, and reaches the game at its container's name, over the [games network](deployment.md#letting-the-panel-reach-game-servers). The password never leaves the panel and is not shown.

- If RCON is off, the file cannot be read, or the game cannot be reached or refuses the password, the server is stopped for the backup as it would be without `backup`. The activity log says why.
- If the game is not told to save again after, as `save-on` fails twice, the server is restarted, so it never runs on without saving. The activity log says so.
- A server that is off is backed up as it is, and told nothing. An [update](#updating-a-game) stops the server anyway, so it backs up as before.

## Letting players in

A game with a whitelist turns away the players not on it. For a manifest with `whitelist`, **Players…** on a server's card lists those its log says were turned away, and lets one in. Minecraft's, from the catalog, adds to the `rcon` above:

```yaml
whitelist: minecraft
```

GameDeck reads the last 10,000 lines of the server's log for each player Minecraft turned away, as newer and older versions write it, and as Paper does, with when they last tried and how often. It leaves out the players in `whitelist.json`, in the server's data folder, as those are let in now. **Let in** tells the game `whitelist add` and the player's name over RCON, so the game adds them to `whitelist.json` itself; the server has to run for it. The activity log says who let whom in.

## Restoring a world

The panel keeps the newest 3 undo points of each world, in folders next to it named for when they were made, in UTC, such as `world.backup-20261222-180000`. They are on the same disk as the world, so they undo a change at once, but they are not backups.

**World…** on a server's card shows its world's folder and size, and its undo points, newest first, with when each was made and its size. Below them are its [backups](deployment.md#restoring-a-backup). It is there for a server whose game and data folder are set; the owner may use it on every server, a friend needs the Files permission on it.

**Restore** on an undo point says first what it does, then runs in the background, and the card shows "Restoring…" until it ends. It waits while the server is busy, or its container is missing, paused or restarting.

- A server that runs is stopped for it and started again; one that was off stays off.
- The world there now becomes an undo point in turn, so a restore can be undone too.
- If the undo point cannot be put back, the world is as it was, and a server that ran is started again. The card says why.
- The activity log has each restore, with the undo point put back and the one the world before became.

## Uploading a world

**Upload a world** in the World… dialog puts a zip of a world in place of the server's, such as one from another host or one kept from before. Choose the zip, then **Upload**; the panel says first what it does, then shows how much has gone. The dialog stays open until all of it is there; then the card shows "Replacing world…" until it ends, as for a restore, and it waits for the same states.

- The zip holds the world's folder, under any name and at any depth: the panel takes the shallowest folder that holds the game's `marker`, such as the folder with `level.dat` for Minecraft. Two at the same depth are refused, as the panel cannot tell which is meant.
- The zip may be 4 GiB, 16 GiB unpacked, with 100,000 files and folders at most. [Security](security.md#the-game-data-folder) says what else the panel refuses.
- The panel unpacks and checks it while the server runs on. Only then is a server that runs stopped, the world swapped and the server started again; one that was off stays off.
- The world there before becomes an undo point, so an upload can be undone with **Restore**.
- If the zip is refused, the server and its world are as they were, and the card says why. The activity log has each upload, with the number of files, its size and the undo point the world before became.

## YAML, kept plain

A manifest is one YAML document of fields, lists and values, as plain as JSON:

- Anchors (`&name`), aliases (`*name`) and tags (`!name`) are refused, so a manifest says what it means where it says it and cannot grow when read. Quote a value that starts with `*`, `&` or `!`.
- Unquoted `true`, `false`, `null`, `~` and numbers are what they look like, as in YAML 1.2; anything else is text. Quote text that looks like something else, such as a version: `name: '1.21'`.
- A manifest is at most 64 KiB.

## Checking a manifest

[`schemas/game-manifest.schema.json`](../schemas/game-manifest.schema.json) is the manifests' JSON Schema, generated from the panel's own rules (`GameManifest` in `src/GameDeck.Core/Catalog`), so what it accepts the panel accepts. To check manifests against it, with [check-jsonschema](https://github.com/python-jsonschema/check-jsonschema):

```sh
check-jsonschema --schemafile https://raw.githubusercontent.com/IEVM/game-deck/main/schemas/game-manifest.schema.json *.yaml
```

The schema checks the fields, but not that the YAML is kept plain, that an update's steps come in an order GameDeck can run, nor that two manifests are for the same game. The panel's image checks a folder of manifests exactly as the panel reads its catalog, and says which games it knows, or which manifests it would leave out and why; it exits with 1 if it would leave one out, or finds none:

```sh
docker run --rm --network none -v "$PWD:/catalog:ro" ghcr.io/ievm/game-deck:latest --check-catalog /catalog
```

The catalog's own checks run both, with the newest release of the panel, so the catalog never publishes a manifest that GameDeck cannot read.

After changing the rules, run the tests with `GAMEDECK_WRITE_SCHEMA=1` to write the schema anew; without it, a test fails while the file and the rules differ.
