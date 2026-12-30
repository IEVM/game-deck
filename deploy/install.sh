#!/bin/sh
# Installs GameDeck @VERSION@ on this machine, as docs/deployment.md does by hand: the
# panel and its socket proxy with Docker Compose, served on the tailnet by tailscale serve.
# Running it again repairs an installation, or moves it to this release; the panel's data,
# any settings you added to .env and the panel's secret key are kept.
#
# usage: sh install.sh [--dir <folder>] [--games <folder>] [--backups <folder> | --no-backups]
#                       [--port <port>] [--no-tailscale] [--yes]
#   --dir <folder>     where GameDeck's files go; /opt/gamedeck if not given
#   --games <folder>   the folder that holds the game servers' data, which the panel
#                      reads and writes as its owner; guessed from the running containers
#                      if not given
#   --backups <folder> a folder on another disk for backups, which the panel writes as
#                      the game data's owner; none if not given, and backups go to B2 only
#   --no-backups       take away the backups folder an earlier run was given
#   --port <port>      the port on 127.0.0.1 the panel listens on; 5080 if not given
#   --no-tailscale     leave tailscale serve alone
#   --yes              ask nothing, take the defaults and the options given
#
# On a terminal it asks for the folders, the port and whether to set up tailscale serve.
#
# deploy/install.sh in the repository is a template: the release job fills it in with
# .github/scripts/build-install.sh.
set -eu

version='@VERSION@'
image='@IMAGE@'

dir=/opt/gamedeck
games=
backups=
port=
tailscale=yes
interactive=yes

say() { printf '%s\n' "$*"; }
fail() {
  printf 'GameDeck could not be installed: %s\n' "$*" >&2
  exit 1
}

while [ $# -gt 0 ]; do
  case "$1" in
    --dir) [ $# -ge 2 ] || fail "--dir needs a folder."; dir="$2"; shift 2 ;;
    --games) [ $# -ge 2 ] || fail "--games needs a folder."; games="$2"; shift 2 ;;
    --backups) [ $# -ge 2 ] || fail "--backups needs a folder."; backups="$2"; shift 2 ;;
    --no-backups) backups=none; shift ;;
    --port) [ $# -ge 2 ] || fail "--port needs a port."; port="$2"; shift 2 ;;
    --no-tailscale) tailscale=no; shift ;;
    --yes) interactive=no; shift ;;
    --help | -h) sed -n '2,21s/^# \{0,1\}//p' "$0" 2>/dev/null || say "See https://github.com/IEVM/game-deck/blob/main/docs/deployment.md"; exit 0 ;;
    *) fail "unknown option $1; see --help." ;;
  esac
done

case "$version" in
  @*) fail "this is the template; download install.sh from a release." ;;
esac

# Questions go to the terminal even when the script itself comes through a pipe.
if [ "$interactive" = yes ] && ! { : </dev/tty; } 2>/dev/null; then
  interactive=no
fi

ask() { # <question> <default>
  if [ "$interactive" = yes ]; then
    printf '%s [%s]: ' "$1" "$2" >/dev/tty
    read -r answer </dev/tty || answer=
    printf '%s\n' "${answer:-$2}"
  else
    printf '%s\n' "$2"
  fi
}

# Root needs no sudo; anyone else needs it for /opt and for Tailscale.
as_root() {
  if [ "$(id -u)" -eq 0 ]; then
    "$@"
  else
    command -v sudo >/dev/null || fail "run this as root, or install sudo."
    sudo "$@"
  fi
}

say "Installing GameDeck $version."

# Docker, with the Compose plugin, which this user may use.
command -v docker >/dev/null || fail "Docker is not installed; see https://docs.docker.com/engine/install/."
docker info >/dev/null 2>&1 \
  || fail "Docker is not running, or $(id -un) may not use it. Add $(id -un) to the docker group (sudo usermod -aG docker $(id -un)), sign in again, and run this again."
compose=$(docker compose version --short 2>/dev/null) || fail "Docker's Compose plugin is not installed."
case "$compose" in
  2.2[0-9]* | 2.[3-9][0-9]* | [3-9]*) ;;
  *) fail "Docker Compose $compose is too old; 2.20 or newer is needed." ;;
esac
# The group Docker's socket belongs to, which the socket proxy runs in.
docker_gid=$(stat -c %g /var/run/docker.sock 2>/dev/null) || fail "Docker's socket is not at /var/run/docker.sock."

dir=$(ask "Folder for GameDeck" "$dir")
case "$dir" in
  /*) ;;
  *) fail "the folder must be a full path, such as /opt/gamedeck." ;;
esac

# A setting an earlier run chose.
earlier() { sed -n "s/^$1=//p" "$dir/.env" 2>/dev/null | tail -n 1; }

# Why the panel may not have the folder as its game data folder, if it may not. It gets to
# write everything in it, so not a folder that holds GameDeck's installation, which the
# updater, root on the host, runs as it finds it, nor a home folder, nor the host's own.
unfit() { # <folder>
  case "$1" in
    /*) ;;
    *) echo "it must be a full path, such as /srv/games"; return ;;
  esac
  within=${1%/}
  for kept in "$dir" "${HOME:-/root}" /home /root /etc /usr /var/lib/docker /var/run; do
    case "$kept/" in
      "$within"/*) echo "it holds $kept, which the panel must not be able to change"; return ;;
    esac
  done
}

# Why the panel may not have the folder as its backups folder, if it may not. It gets to
# write everything in it too, so not a folder it may not have as its game data folder, nor
# one that is, holds or is inside the game data folder or GameDeck's folder.
unfit_backups() { # <folder>
  problem=$(unfit "$1")
  [ -z "$problem" ] || { echo "$problem"; return; }
  within=${1%/}
  for other in "${games%/}" "${dir%/}"; do
    case "$within/" in
      "$other"/*) echo "it is or is inside $other"; return ;;
    esac
    case "$other/" in
      "$within"/*) echo "it holds $other"; return ;;
    esac
  done
}

# The folders the running containers that are not GameDeck's mount from the host, but for
# the host's own and root's: where the game servers keep their data, one line each.
mounted() {
  docker ps --quiet | while read -r container; do
    docker container inspect --format \
      '{{if not (index .Config.Labels "gamedeck.role")}}{{range .Mounts}}{{if eq .Type "bind"}}{{println .Source}}{{end}}{{end}}{{end}}' \
      "$container" 2>/dev/null || true
  done | while read -r source; do
    case "$source/" in
      / | /bin/* | /boot/* | /dev/* | /etc/* | /lib/* | /proc/* | /run/* | /sbin/* | /sys/* | /usr/* | /var/lib/docker/* | /var/run/*) ;;
      *) [ ! -d "$source" ] || [ "$(stat -c %u "$source")" = 0 ] || printf '%s\n' "$source" ;;
    esac
  done
}

# The folder that holds every one of those, as a guess at the game data folder: their
# longest common parent, or the parent of the one folder there is. None if that cannot be
# the game data folder.
guess_games() {
  guess=$(mounted | sort -u | awk -F / '
    NR == 1 { n = split($0, common, "/"); next }
    { m = split($0, parts, "/"); if (m < n) n = m
      for (i = 2; i <= n; i++) if (parts[i] != common[i]) { n = i - 1; break } }
    END {
      if (NR == 0) exit
      if (NR == 1) n--
      path = ""
      for (i = 2; i <= n; i++) path = path "/" common[i]
      print path
    }')
  [ -z "$guess" ] || [ -n "$(unfit "$guess")" ] || printf '%s\n' "$guess"
}

# The game data folder: the one given, or else the one an earlier run chose, or else the
# guess. It is followed to where it really is. Its owner is who the panel runs as.
[ -n "$games" ] || games=$(earlier GAMEDECK_GAMES)
[ -n "$games" ] || games=$(guess_games)
if [ -n "$games" ]; then
  games=$(ask "Game data folder, which holds the game servers' data" "$games")
else
  games=$(ask "Game data folder, which holds the game servers' data, such as /srv/games" "")
fi
[ -n "$games" ] || fail "there is no game data folder; give the folder that holds the game servers' data with --games <folder>."
problem=$(unfit "$games")
[ -z "$problem" ] || fail "$games cannot be the game data folder: $problem."
if [ -d "$games" ]; then
  games=$(cd "$games" && pwd -P)
  problem=$(unfit "$games")
  [ -z "$problem" ] || fail "$games cannot be the game data folder: $problem."
  games_uid=$(stat -c %u "$games")
  games_gid=$(stat -c %g "$games")
elif [ "$games" = "$(earlier GAMEDECK_GAMES)" ] && [ -n "$(earlier GAMEDECK_UID)" ] && [ -n "$(earlier GAMEDECK_GID)" ]; then
  # An update cannot see the folder, which it does not mount; Compose checks it is there.
  games_uid=$(earlier GAMEDECK_UID)
  games_gid=$(earlier GAMEDECK_GID)
else
  fail "there is no folder $games."
fi
[ "$games_uid" != 0 ] && [ "$games_gid" != 0 ] \
  || fail "$games belongs to root, and the panel, which runs as its owner, never runs as root. Give it to the user the game servers run as, such as: sudo chown -R 1000:1000 $games"

# The backups folder, on another disk than the game data's, if there is one: the one
# given, or else the one an earlier run chose, or none. It is followed to where it really
# is, and must belong to the game data's owner, whom the panel writes it as.
[ -n "$backups" ] || backups=$(earlier GAMEDECK_BACKUPS)
backups=$(ask "Backups folder, on another disk than the game data, or none" "${backups:-none}")
[ "$backups" != none ] || backups=
if [ -n "$backups" ]; then
  problem=$(unfit_backups "$backups")
  [ -z "$problem" ] || fail "$backups cannot be the backups folder: $problem."
  if [ -d "$backups" ]; then
    backups=$(cd "$backups" && pwd -P)
    problem=$(unfit_backups "$backups")
    [ -z "$problem" ] || fail "$backups cannot be the backups folder: $problem."
    backups_owner=$(stat -c %u:%g "$backups")
    [ "$backups_owner" = "$games_uid:$games_gid" ] \
      || fail "$backups belongs to $backups_owner, but the panel writes it as the game data's owner. Give it to them: sudo chown $games_uid:$games_gid $backups"
    if [ -d "$games" ] && [ "$(stat -c %d "$backups")" = "$(stat -c %d "$games")" ]; then
      say "$backups is on the same disk as the game data, so its backups are lost with that disk."
      case "$(ask "Keep backups there anyway? (yes/no)" yes)" in
        y | yes | Y | Yes) ;;
        *) fail "choose a backups folder on another disk, or none." ;;
      esac
    fi
  elif [ "$backups" != "$(earlier GAMEDECK_BACKUPS)" ]; then
    # An update cannot see the folder, which it does not mount; Compose checks it is there.
    fail "there is no folder $backups."
  fi
fi

# Running it again keeps the port an earlier run chose.
if [ -z "$port" ]; then
  port=$(earlier GAMEDECK_PORT)
  port=$(ask "Port on 127.0.0.1 for the panel" "${port:-5080}")
fi
case "$port" in
  '' | *[!0-9]*) fail "the port must be a number." ;;
esac
[ "$port" -ge 1 ] && [ "$port" -le 65535 ] || fail "the port must be between 1 and 65535."

if [ ! -d "$dir" ]; then
  mkdir -p "$dir" 2>/dev/null || as_root mkdir -p "$dir"
fi
if [ ! -w "$dir" ]; then
  as_root chown "$(id -u):$(id -g)" "$dir"
fi
cd "$dir"

# The folder and its files stay with whoever the folder belongs to, also when root writes
# them, as the updater does, so its owner can still change .env without sudo. Everyone
# may read them, whatever the umask: the updater reads them as a root without the right
# to read anything, and none of them holds a secret.
owner=$(stat -c %u:%g .)
[ "$(stat -c %a .)" = 755 ] || chmod 755 . || fail "$dir must be readable by every user; run: sudo chmod 755 $dir"
settle() { # <file>
  chmod 644 "$1"
  if [ "$(id -u)" -eq 0 ]; then
    chown "$owner" "$1"
  fi
}

# The release's files, written whole, so running this again repairs them. Each is written
# beside and then moved into place: the updater may be running updater.sh meanwhile.
cat >compose.yaml.new <<'GAMEDECK_COMPOSE_YAML'
@COMPOSE_YAML@
GAMEDECK_COMPOSE_YAML
cat >socket-proxy.env.new <<'GAMEDECK_SOCKET_PROXY_ENV'
@SOCKET_PROXY_ENV@
GAMEDECK_SOCKET_PROXY_ENV
cat >updater.sh.new <<'GAMEDECK_UPDATER_SH'
@UPDATER_SH@
GAMEDECK_UPDATER_SH
for file in compose.yaml socket-proxy.env updater.sh; do
  settle "$file.new"
  mv "$file.new" "$file"
done

# The settings this script makes; any other line in .env is kept. It is written anew, so
# one that root wrote before is its owner's again.
[ ! -e .env ] || [ -r .env ] || fail "$dir/.env cannot be read; run: sudo chown $owner $dir/.env"
set_setting() { # <name> <value>
  if [ -e .env ]; then
    grep -v "^$1=" .env >.env.new || true
  else
    : >.env.new
  fi
  printf '%s=%s\n' "$1" "$2" >>.env.new
  settle .env.new
  mv .env.new .env
}
set_setting DOCKER_GID "$docker_gid"
set_setting GAMEDECK_DIR "$dir"
set_setting GAMEDECK_GAMES "$games"
set_setting GAMEDECK_UID "$games_uid"
set_setting GAMEDECK_GID "$games_gid"
set_setting GAMEDECK_BACKUPS "$backups"
set_setting GAMEDECK_IMAGE "$image"
set_setting GAMEDECK_PORT "$port"

# The panel's secret key, made once and then kept as it is: with another key, the panel
# cannot read what it encrypted with this one. Only the panel's user may read it, also a
# copy put back by hand. It is made as whoever runs this, root when the updater does, and
# then given to that user.
if [ ! -s secret-key ]; then
  (umask 077 && head -c 32 /dev/urandom | base64 >secret-key.new) || fail "the panel's secret key could not be made in $dir."
  chmod 400 secret-key.new
  [ "$(stat -c %u:%g secret-key.new)" = "$games_uid:$games_gid" ] || as_root chown "$games_uid:$games_gid" secret-key.new
  mv secret-key.new secret-key
  say "Made the panel's secret key, $dir/secret-key. Keep a copy where you keep your backups' password: without it, a new installation cannot read the backup settings this one keeps."
else
  [ "$(stat -c %u:%g secret-key)" = "$games_uid:$games_gid" ] || as_root chown "$games_uid:$games_gid" secret-key
  [ "$(stat -c %a secret-key)" = 400 ] || chmod 400 secret-key 2>/dev/null || as_root chmod 400 secret-key
fi

say "Starting GameDeck in $dir."
docker compose up --detach --wait --wait-timeout 180 --pull missing --remove-orphans --quiet-pull \
  || fail "GameDeck did not start; see: cd $dir && docker compose logs"

# The updater runs the updater.sh it read when it started, and Compose leaves a container
# whose settings did not change as it is; an older script would go on giving the folder
# for requests to the user an older panel ran as.
docker compose restart updater >/dev/null \
  || fail "the updater did not restart; see: cd $dir && docker compose logs updater"

# Healthy is not enough: the panel checks that its pages and Docker work, which an update
# goes back on if they do not.
running=$(docker compose ps --format '{{.Image}}' panel)
[ "$running" = "$image" ] || fail "the panel runs $running, not $image; see: cd $dir && docker compose ps"
problems=$(docker compose exec -T panel dotnet GameDeck.Web.dll --verify 2>&1) \
  || fail "GameDeck $version started, but does not work: $problems"

# HTTPS on the tailnet, unless tailscale serve already does something else.
address=
serve_later="sudo tailscale serve --bg $port"
if [ "$tailscale" = yes ]; then
  if ! command -v tailscale >/dev/null; then
    say "Tailscale is not installed; once it is, run: $serve_later"
  elif ! status=$(tailscale status --json 2>/dev/null) \
    || ! printf '%s' "$status" | tr -d ' \n' | grep -q '"BackendState":"Running"'; then
    say "Tailscale is not signed in; run 'sudo tailscale up', then: $serve_later"
  else
    address=$(printf '%s' "$status" | tr -d ' \n' | sed -n 's/.*"CertDomains":\["\([^"]*\)".*/\1/p')
    serving=$(tailscale serve status --json 2>/dev/null | tr -d ' \n' || true)
    if [ -z "$address" ]; then
      say "HTTPS certificates are off for your tailnet. Turn them on in the Tailscale admin console under DNS, then run: $serve_later"
    elif printf '%s' "$serving" | grep -q "127.0.0.1:$port\""; then
      say "tailscale serve already serves GameDeck."
    elif [ -n "$serving" ] && [ "$serving" != "{}" ]; then
      say "tailscale serve already serves something else, which this script leaves alone. To serve GameDeck at https://$address instead, run: $serve_later"
      address=
    else
      case "$(ask "Serve GameDeck at https://$address with tailscale serve? (y/n)" y)" in
        [yY]*)
          # Not quiet: if Serve is off for the tailnet, it shows a link to turn it on and
          # waits for that.
          as_root "$(command -v tailscale)" serve --bg "$port" \
            || fail "tailscale serve failed; run it yourself: $serve_later"
          ;;
        *)
          say "To serve it later, run: $serve_later"
          address=
          ;;
      esac
    fi
  fi
fi

url=${address:+https://$address}
url=${url:-http://127.0.0.1:$port}
code=$(docker compose logs --no-color panel 2>/dev/null | sed -n 's/.*enter this setup code: *//p' | tail -n 1)

say ""
say "GameDeck $version is running."
if [ -n "$code" ]; then
  # The code stays in the log after the owner exists, until the panel restarts.
  say "If GameDeck has no owner yet, open $url/account/setup and enter the setup code $code."
else
  say "Open $url to sign in."
fi
