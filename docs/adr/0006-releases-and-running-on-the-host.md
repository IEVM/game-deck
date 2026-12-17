# 6. Releases, and running on the host

- **Date:** 2026-12-16
- **Status:** Accepted

## Context

The panel controls Docker on a homelab that also runs other services, and friends sign in to it. Whatever can reach Docker's socket is root on the host, so the panel container is the most valuable target there. The panel must be reachable from anywhere on the tailnet over HTTPS and from nowhere else. Updates should reach the homelab without anyone logging in to it (self-update, later in step 2), so every release must be trustworthy on its own.

## Decision

- **Releases:** every push to `main` that passes CI is a release, numbered by date: `2026.12.16.1` for the first that day. The image goes to `ghcr.io/ievm/game-deck`, tagged with the version and `latest`, with a signed SLSA provenance attestation, after it has been run and scanned with Trivy (no fixable HIGH or CRITICAL vulnerability). A GitHub release lists the changes.
- **Image:** .NET's chiseled image: no shell, no package manager, a user that is not root. It runs read-only, without capabilities, with its data in one volume. It checks its own health (`--health`), as there is no curl.
- **Docker through a socket proxy:** the panel never mounts Docker's socket. `wollomatic/socket-proxy` holds it and passes on only what `deploy/socket-proxy.env` allows: listing containers, their events and logs and the host's RAM; starting, stopping and restarting a container. It refuses everything else, such as creating containers or running commands in them, and answers only the panel. Tests run the Docker adapter's contract through the proxy with that allow-list, so a request the panel needs but the proxy refuses fails CI. Each later feature that needs more of Docker widens the allow-list in the same change.
- **HTTPS with `tailscale serve`**, not Caddy: one command on the host serves `https://<machine>.<tailnet>.ts.net` with a certificate from Tailscale, renewed by Tailscale, and passes requests to the panel on `127.0.0.1`. Caddy would be one more service to update, and would need tailscaled's socket to get the certificate, which gives control over Tailscale itself.
- **Forwarded headers:** the panel takes the scheme and client address from `X-Forwarded-Proto` and `X-Forwarded-For` (`ASPNETCORE_FORWARDEDHEADERS_ENABLED`), so its redirects stay on HTTPS. It trusts them from any address, which is safe only because the port is published on `127.0.0.1` alone.

## Consequences

- The proxy allow-list is part of the panel's code: a feature such as creating servers or updating games is not done until the allow-list permits it and its tests pass through the proxy.
- Reading logs, which the panel needs, works for every container, including those that are not game servers, and starting, stopping and restarting too. The proxy cannot narrow either to the panel's servers. The panel itself leaves GameDeck's own containers alone, which `compose.yaml` labels with `gamedeck.role`: it does not add, start, stop or read them, so the owner cannot cut the panel off from itself by mistake. It does keep the panel from inspecting containers, which would show their settings and environment variables, passwords included: the panel finds containers through Docker's list instead.
- The host needs Tailscale with HTTPS certificates enabled for the tailnet. There is no way in without Tailscale, which is intended.
- Anything else on the host that can open `127.0.0.1:<port>` can reach the panel and claim to be `tailscale serve`; it can fake an address in the logs, not get past sign-in.
