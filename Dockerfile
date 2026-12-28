# syntax=docker/dockerfile:1

# The panel's release image: the production host only, never the playground or the
# simulation. Every image it takes from is pinned by digest; Dependabot proposes new ones.

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src

# Restore from the project files alone first, so a code change does not download the
# packages again. Locked mode: exactly the versions in packages.lock.json.
COPY .editorconfig global.json Directory.Build.props Directory.Packages.props ./
COPY src/GameDeck.Core/GameDeck.Core.csproj src/GameDeck.Core/packages.lock.json src/GameDeck.Core/
COPY src/GameDeck.Infrastructure/GameDeck.Infrastructure.csproj src/GameDeck.Infrastructure/packages.lock.json src/GameDeck.Infrastructure/
COPY src/GameDeck.Persistence/GameDeck.Persistence.csproj src/GameDeck.Persistence/packages.lock.json src/GameDeck.Persistence/
COPY src/GameDeck.Ui/GameDeck.Ui.csproj src/GameDeck.Ui/packages.lock.json src/GameDeck.Ui/
COPY src/GameDeck.Web/GameDeck.Web.csproj src/GameDeck.Web/packages.lock.json src/GameDeck.Web/
RUN dotnet restore src/GameDeck.Web/GameDeck.Web.csproj --locked-mode

COPY src/ src/

# The release, such as 2026.12.16.1, which the release job passes in. Declared after the
# restore, so a new release does not download the packages again. Not named VERSION: a
# build argument is an environment variable to RUN, which MSBuild would take as $(Version).
ARG GAMEDECK_VERSION=development
RUN dotnet publish src/GameDeck.Web/GameDeck.Web.csproj --configuration Release --no-restore --output /app \
        -p:GameDeckVersion="$GAMEDECK_VERSION" \
    && mkdir /data

# The release's install script, carried in the image: verifying the image's attestation
# verifies the script too, so self-updates take it from the image they verified.
ARG GAMEDECK_IMAGE=ghcr.io/ievm/game-deck
COPY deploy/ deploy/
COPY .github/scripts/build-install.sh .github/scripts/
RUN .github/scripts/build-install.sh "$GAMEDECK_VERSION" "$GAMEDECK_IMAGE:$GAMEDECK_VERSION" > /app/install.sh

# restic, which makes the backups, built from the source of its release. Its own binaries
# keep the Go they were built with until its next release, and the scan fails for every
# fix Go has had since; built here, it gets the Go of this image, which Dependabot moves on.
# The source is pinned by the checksum restic publishes in SHA256SUMS, signed with its
# release key CF8F18F2844575973F79D4E191A6868BD3F7A907. golang.org/x/net goes to the
# release with the fix that restic's own does not have yet.
FROM golang:1.27.5-trixie@sha256:9e90ede802d84ae4c908cea5ebd9751386bd5c925d94e51c45b38844341e4e50 AS restic
ADD --checksum=sha256:7def5bbe05e62640f7b030b865b6f304701fd876f7836f5a6a603b56e1f4e30a \
    https://github.com/restic/restic/releases/download/v0.20.0/restic-0.20.0.tar.gz /restic.tar.gz
WORKDIR /restic
ENV GOTOOLCHAIN=local CGO_ENABLED=0
RUN tar --extract --gzip --file /restic.tar.gz --strip-components=1 \
    && go get golang.org/x/net@v0.64.0 \
    && go build -trimpath -ldflags "-s -w" -o /out/restic ./cmd/restic

# Chiseled: no shell and no package manager, and it runs as a user without rights. The
# "extra" variant brings time zones and culture data, for schedules in local time.
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled-extra@sha256:62902a8f21a98ade71a906ba685357939da9c385528ca7b36a3708f04e676e7f

# Links the image on GitHub's registry to the repository it is built from.
LABEL org.opencontainers.image.source="https://github.com/IEVM/game-deck" \
      org.opencontainers.image.description="GameDeck: a panel for the game servers on a homelab" \
      org.opencontainers.image.licenses="AGPL-3.0-or-later"

WORKDIR /app
COPY --from=build /app ./

COPY --from=restic /out/restic /usr/local/bin/restic
COPY --from=restic /restic/LICENSE /usr/share/licenses/restic/LICENSE
ENV Backups__Restic=/usr/local/bin/restic

# Everything the panel keeps, in a volume. The folder belongs to the app's user, so a new
# volume does too.
COPY --from=build --chown=$APP_UID:$APP_UID /data /data
ENV DataDirectory=/data

USER $APP_UID
EXPOSE 8080

# Without a shell or curl, the panel checks itself.
HEALTHCHECK --interval=30s --timeout=10s --start-period=30s --retries=3 \
    CMD ["dotnet", "GameDeck.Web.dll", "--health"]

ENTRYPOINT ["dotnet", "GameDeck.Web.dll"]
