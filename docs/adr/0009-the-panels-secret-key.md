# 9. The panel's secret key

- **Date:** 2026-12-28
- **Status:** Accepted

## Context

Step 4 has the panel back up worlds to destinations whose settings hold secrets: the restic password of each repository and a B2 application key. The panel has to read them whenever it backs up, so they cannot be hashed; they have to be stored encrypted, with a key the panel holds.

The panel's database is copied: the updater backs it up to the `updates` volume before every update, and anyone who gets a copy of the `data` volume has all of it. ASP.NET Core Data Protection, which signs the sign-in cookies and would encrypt these secrets, keeps its own keys in the same database, unencrypted. A copy of the database is then all it takes to forge a sign-in cookie or read a protected secret.

The key that protects them must therefore live outside the database and its volume. The places considered:

- **`.env`.** Everyone on the host may read it, as the updater reads it as a root without the right to read other users' files, and the guide says it holds no secret.
- **A file in the `data` volume.** It would go wherever the volume goes, the updater's backups included.
- **A certificate for Data Protection's own encryption.** It needs the same protected file, with more to it: a certificate's expiry and a store to load it from.
- **A file in the installation's folder, given to the panel as a Compose secret.**

## Decision

- **`install.sh` makes the key once**: 32 random bytes in base64, in `secret-key` in the installation's folder, readable by the game data's owner alone (mode 400), as the panel runs as that user. Running it again, and every update, keep the key as it is and give it to that user. An update to a release from before makes it, as root, and then gives it away.
- **Compose hands it to the panel** as a file secret at `/run/secrets/secret-key`, which `Secrets__KeyFile` names. Compose mounts the file, so the updater, which runs Compose, never reads it. It is not among the files the updater backs up.
- **The panel encrypts with subkeys of it**, one per purpose, made with HKDF-SHA256, and AES-GCM. The first purpose is Data Protection's own keys, so everything Data Protection protects, the backup settings included, needs the secret key as well as the database. Keys stored without a secret key are taken away when the panel starts with one.
- **A panel without `Secrets:KeyFile`**, as in development and the playground, stores Data Protection's keys as before. One with a key file that does not hold a key does not start.

## Consequences

- A copy of the database, or of the updater's backups, is not enough to sign in as anyone or to read the backup settings.
- Losing the key, or replacing it, signs everyone out, and the backup destinations have to be set up again, with their restic passwords; the backups in them stay readable with those. Moving GameDeck to another machine needs the key copied along, so the guide asks the owner to keep a copy with the backups' password.
- It does not protect against anyone who can read the key: root on the host, the `docker` group, the game data's owner, and a compromised panel, which holds it.
- An installation from before this signs everyone in again once, when the panel first starts with the key.
