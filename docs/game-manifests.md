# Game manifests

GameDeck knows a game from its manifest: a YAML file in the game catalog that says what the game is called and where a server of it keeps its world. The panel's catalog is a version of [game-deck-catalog](https://github.com/IEVM/game-deck-catalog), published there as a release, that the owner has agreed to use. The panel downloads the newest version and checks that its archive is the one published and that it can read every manifest in it, each named for its game; a version that fails any of that is not offered at all, and the **Catalog** page says why. A version that passes waits there, with the games it adds, removes or changes, the servers that run each, every changed manifest line by line, and the release notes. **Use** puts it in use; the version in use before is not kept. A server whose game a version removes keeps it as its game, which the panel then no longer knows, until the owner chooses another. Later steps add how to back a game up safely, its actions, such as updating it, and the settings for creating a server of it; see the [implementation plan](implementation-plan.md#game-catalog).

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
| `schema` | The version of the manifest schema it is written for, now 1. A panel too old for it leaves the game out and says that a newer GameDeck reads it. |
| `id` | What GameDeck knows the game by, such as `minecraft`: lower-case letters and digits, with single hyphens between them, at most 40. Two manifests for the same id: the one whose file name sorts first counts. |
| `name` | The game's name as people know it, at most 64 characters. |
| `description` | Optional: a sentence about the game or the image it runs in, at most 300 characters. |
| `world.folder` | The world's folder inside the server's data folder, such as `world`, or `.` for the data folder itself. Folders are separated by `/`; none may be `.` or `..`, so it cannot lead out of the data folder. |
| `world.marker` | A file in the world's folder that shows a world is there, such as `level.dat`. `*` stands for any characters and `?` for one, as in `*.ksd`. |

Any other field is refused, so a misspelt one does not go unnoticed.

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

The schema checks the fields, but not that the YAML is kept plain, nor that two manifests are for the same game. The panel's image checks a folder of manifests exactly as the panel reads its catalog, and says which games it knows, or which manifests it would leave out and why; it exits with 1 if it would leave one out, or finds none:

```sh
docker run --rm --network none -v "$PWD:/catalog:ro" ghcr.io/ievm/game-deck:latest --check-catalog /catalog
```

The catalog's own checks run both, with the newest release of the panel, so the catalog never publishes a manifest that GameDeck cannot read.

After changing the rules, run the tests with `GAMEDECK_WRITE_SCHEMA=1` to write the schema anew; without it, a test fails while the file and the rules differ.
