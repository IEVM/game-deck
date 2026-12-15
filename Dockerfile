# syntax=docker/dockerfile:1

# The panel's release image: the production host only, never the playground or the
# simulation. Both base images are pinned by digest; Dependabot proposes new ones.

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:c1d04c8abb2a222dbf822f04d7bdf9d7a5149d28ca58f3be4309d101b3b3ce65 AS build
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
RUN dotnet publish src/GameDeck.Web/GameDeck.Web.csproj --configuration Release --no-restore --output /app \
    && mkdir /data

# Chiseled: no shell and no package manager, and it runs as a user without rights. The
# "extra" variant brings time zones and culture data, for schedules in local time.
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled-extra@sha256:62902a8f21a98ade71a906ba685357939da9c385528ca7b36a3708f04e676e7f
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
