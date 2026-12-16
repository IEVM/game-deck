# syntax=docker/dockerfile:1

# The panel's release image: the production host only, never the playground or the
# simulation. Both base images are pinned by digest; Dependabot proposes new ones.

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:2a660309f71c98a08ed4f643fa97af262918c1ceb692121c05b08ad9b5e36e01 AS build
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

# Chiseled: no shell and no package manager, and it runs as a user without rights. The
# "extra" variant brings time zones and culture data, for schedules in local time.
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled-extra@sha256:62902a8f21a98ade71a906ba685357939da9c385528ca7b36a3708f04e676e7f

# Links the image on GitHub's registry to the repository it is built from.
LABEL org.opencontainers.image.source="https://github.com/IEVM/game-deck" \
      org.opencontainers.image.description="GameDeck: a panel for the game servers on a homelab" \
      org.opencontainers.image.licenses="AGPL-3.0-or-later"

WORKDIR /app
COPY --from=build /app ./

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
