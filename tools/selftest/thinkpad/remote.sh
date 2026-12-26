#!/usr/bin/env bash
# The ThinkPad's side of "selftest/run --on thinkpad": remote.sh check|init|prepare|start|job|status|stop|report|clean
# lib/thinkpad.sh runs check and init through "bash -s" (nothing is on the ThinkPad before check passes), the rest from
# ~/wobbly-testing/.cwan/stage. The owner's rules: latest game only, no file outside ~/wobbly-testing, little disk, no timing.
# Everything the runner makes is in the hidden .cwan folder: the owner's file indexer skips it, and other sessions keep
# their own files beside it.
# The Steam install, its saves and the owner's ~/wobbly-p* and ~/storm-* folders are only ever read.
set -u
: "${HOME:?}"
ROOT="$HOME/wobbly-testing/.cwan"; MARK="$ROOT/.wobbly-testing"
PAUSE="$HOME/wobbly-testing/PAUSE"   # the owner's switch, outside the hidden folder
STEAM="$HOME/.local/share/Steam"; APPID=1211020
SRC="$STEAM/steamapps/common/Wobbly Life"; SRC_SLR="$STEAM/steamapps/common/SteamLinuxRuntime_4"; PROTON="$STEAM/steamapps/common/Proton - Experimental"
STAGE="$ROOT/stage"; WORK="$ROOT/work"; OUT="$ROOT/out"
COPY="$ROOT/copies/tp-latest"          # lib/desktop.sh finds and ends "its" game by this name: keep it unlike the owner's "game"
ID=7e57ab1e-0000-4000-8000-000000000001   # the copy's CWAN id: its saves go to .../CWAN/<ID>/Save in the test prefix
COMPAT="$ROOT/library/steamapps/compatdata/$APPID"
LL="$COMPAT/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames/Wobbly Life"
OWNER_SAVES="$STEAM/steamapps/compatdata/$APPID/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames"
UNIT=${TP_UNIT:-wobbly-selftest}; GAME_NAME=${TP_GAME_NAME:-Wobbly Life}
MIN_FREE_GB=${TP_MIN_FREE_GB:-15}; MAX_OWN_MB=${TP_MAX_OWN_MB:-3000}; REFLINK=${TP_REFLINK:-always}
export XDG_RUNTIME_DIR=${XDG_RUNTIME_DIR:-/run/user/$(id -u)}

refuse() { echo "REFUSED: $*"; exit 2; }
die() { echo "FAILED: $*"; exit 1; }
vdf() { sed -n "s/^[[:space:]]*\"$2\"[[:space:]]*\"\(.*\)\"[[:space:]]*$/\1/p" "$1" 2>/dev/null | head -1; }
free_mb() { df -Pm "$HOME" | awk 'NR==2 {print $4}'; }
# what the folder really costs: the game and the runtime are reflink copies that share the Steam install's blocks
own_mb() { du -xsm --exclude="$ROOT/copies" --exclude="$ROOT/slr" "$ROOT" 2>/dev/null | cut -f1; }
active() { [ -n "$(systemctl --user show -p MainPID --value "$UNIT" 2>/dev/null | grep -v '^0$')" ]; }
# games by their first argument; $1 = "ours" or "other"
games() { local p a; for p in /proc/[0-9]*; do a=$(tr '\0' '\n' 2>/dev/null < "$p/cmdline" | head -1)
  case "$a" in *UnityCrashHandler*) ;; *"$GAME_NAME"*.exe)
    case "$a" in *tp-latest*) [ "$1" = ours ] && echo "${p#/proc/}";; *) [ "$1" = other ] && echo "${p#/proc/}";; esac;; esac; done; }
steam_running() { local p a; for p in /proc/[0-9]*; do a=$(tr '\0' '\n' 2>/dev/null < "$p/cmdline" | head -1)
  [[ "$a" =~ /(ubuntu12_32|steamrt64)/steam$ ]] && return 0; done; return 1; }
owner_hashes() { (cd "$OWNER_SAVES" 2>/dev/null && find . -type f -print0 | sort -z | xargs -0 -r sha256sum); }

case "${1:-}" in
check)   # check <desktop buildid> <desktop version.txt line>: changes nothing
  mf="$STEAM/steamapps/appmanifest_$APPID.acf"
  [ "$(vdf "$mf" buildid)" = "$2" ] || refuse "the ThinkPad's Steam game is build $(vdf "$mf" buildid), the desktop's is $2; only the latest version runs there"
  [ "$(vdf "$mf" StateFlags)" = 4 ] || refuse "Steam is updating the game on the ThinkPad"
  [ "$(head -1 "$SRC/version.txt" | tr -d '\r')" = "$3" ] || refuse "version.txt differs from the desktop's"
  [ -f "$PROTON/proton" ] && [ -x "$SRC_SLR/_v2-entry-point" ] || refuse "Proton Experimental or SteamLinuxRuntime_4 is missing"
  [ ! -e "$ROOT" ] || [ -f "$MARK" ] || [ -z "$(ls -A "$ROOT")" ] || refuse "$ROOT exists and isn't the runner's (no $MARK)"
  [ ! -e "$PAUSE" ] || refuse "the owner paused tests there ($PAUSE)"
  ! active || refuse "a test is still running there (unit $UNIT)"
  [ -z "$(games other)" ] || refuse "the owner is playing Wobbly Life there; try again later"
  steam_running || refuse "Steam isn't running there; the PM asks the owner to start it (never start it ourselves)"
  # Offline mode is what makes runs here safe beside the other PCs (one Steam account)
  [ "$(vdf "$STEAM/config/loginusers.vdf" WantsOfflineMode)" = 1 ] || refuse "Steam there isn't in offline mode; a game there could log the other PCs out"
  case "$(grep -a -oE '\] \[(Logged On|Logged Off|Connecting|Logging On)[^]]*\]' "$STEAM/logs/connection_log.txt" | tail -1)" in
    "] [Logged Off"*) ;; *) refuse "Steam there is logged on (offline mode wanted)";; esac
  if [ "${TP_SKIP_SESSION:-0}" != 1 ]; then
    s=$(loginctl show-seat seat0 -p ActiveSession --value)
    [ -n "$s" ] && [ "$(loginctl show-session "$s" -p Name --value)" = "$(id -un)" ] || refuse "nobody is logged in to the desktop there"
    [ "$(loginctl show-session "$s" -p LockedHint --value)" = no ] || refuse "the ThinkPad's screen is locked"
    ! grep -q closed /proc/acpi/button/lid/*/state 2>/dev/null || refuse "the ThinkPad's lid is closed"
    grep -qx 1 /sys/class/power_supply/ADP1/online || refuse "the ThinkPad is on battery"
  fi
  f=$(free_mb); [ "$f" -ge $((MIN_FREE_GB * 1024)) ] || refuse "only $((f / 1024)) GB free there (the floor is $MIN_FREE_GB)"
  [ "$(awk '/^MemAvailable/ {print int($2/1024)}' /proc/meminfo)" -ge 4000 ] || refuse "under 4 GB of memory available there"
  echo "ThinkPad ready: build $2, $f MB free, $([ -d "$ROOT" ] && own_mb || echo 0) MB of our own in $ROOT";;

init) mkdir -p "$ROOT" && touch "$MARK" && rm -rf "${ROOT:?}/stage" && mkdir -p "$STAGE";;

prepare)   # after the stage was copied over
  [ -f "$MARK" ] || die "no $MARK"
  m=$(own_mb); [ "$m" -le "$MAX_OWN_MB" ] || refuse "$ROOT holds $m MB of its own (the cap is $MAX_OWN_MB)"
  rm -rf "${ROOT:?}/work" "${ROOT:?}/out" "${ROOT:?}/tmp"
  mkdir -p "$ROOT"/{copies,tmp,cache,config,data,state} "$WORK" "$OUT" "$COMPAT"; : >> "$ROOT/dist.lock"
  build=$(vdf "$STEAM/steamapps/appmanifest_$APPID.acf" buildid)
  if [ "$(cat "$ROOT/copies/build" 2>/dev/null)" != "$build" ] || [ ! -d "$COPY" ]; then
    rm -rf "${ROOT:?}/copies"; mkdir -p "$COPY.partial"
    find "$SRC" -mindepth 1 -maxdepth 1 ! -name BepInEx ! -name winhttp.dll ! -name doorstop_config.ini ! -name .doorstop_version ! -name CWAN ! -name CKAN \
      -exec cp -a --reflink="$REFLINK" -t "$COPY.partial" {} + || die "the reflink copy of the game failed"
    mv "$COPY.partial" "$COPY" && echo "$build" > "$ROOT/copies/build"; echo "made the game copy (build $build)"
  fi
  v=$(sha256sum "$SRC_SLR/VERSIONS.txt" | cut -c1-16)
  if [ "$(cat "$ROOT/slr/.source" 2>/dev/null)" != "$v" ]; then
    rm -rf "${ROOT:?}/slr"; mkdir "$ROOT/slr"
    find "$SRC_SLR" -mindepth 1 -maxdepth 1 ! -name var -exec cp -a --reflink="$REFLINK" -t "$ROOT/slr" {} + || die "the copy of the Steam runtime failed"
    echo "$v" > "$ROOT/slr/.source"; echo "made the Steam runtime copy"
  fi
  # the loader, plugins, settings and saves are new for every run
  rm -rf "${COPY:?}/BepInEx" "${COPY:?}/CWAN" "${LL:?}/CWAN" "${LL:?}/Save"
  cp -a "$STAGE/loader/." "$COPY/" && mkdir -p "$COPY/BepInEx/plugins" "$COPY/BepInEx/config" "$COPY/CWAN" "$LL/CWAN/$ID/Save" "$LL/Save" || die "couldn't prepare the copy"
  printf '{ "id": "%s" }\n' "$ID" > "$COPY/CWAN/instance.json"
  owner_hashes > "$WORK/owner-saves.before"; ls -A /dev/shm /tmp > "$WORK/tmp.before"; free_mb > "$WORK/free.before"; touch "$WORK/started"
  echo "prepared";;

start)   # start <longest run in seconds>
  systemd-run --user --quiet --collect --unit="$UNIT" -p KillMode=mixed -p TimeoutStopSec=240 -p RuntimeMaxSec="$2" \
    -p StandardOutput="file:$WORK/run.out" -p StandardError="file:$WORK/run.out" \
    -E HOME="$HOME" -E TP_GAME_NAME="$GAME_NAME" -E TP_UNIT="$UNIT" bash "$STAGE/tp/remote.sh" job;;

job)     # the unit's main process: sandbox, runner, watcher
  RUN=$XDG_RUNTIME_DIR
  b=(--ro-bind / / --dev-bind /dev /dev --proc /proc --bind "$ROOT" "$ROOT" --bind "$ROOT/tmp" /tmp --bind "$ROOT/tmp" /var/tmp
     --bind "$ROOT/dist.lock" "$PROTON/dist.lock")                         # Proton opens it for writing
  [ -d /tmp/.X11-unix ] && b+=(--ro-bind /tmp/.X11-unix /tmp/.X11-unix)
  # no sound: the owner may be using the laptop, and the sound server saves an entry for every program that plays
  [ -e "$RUN/pulse/native" ] && b+=(--bind /dev/null "$RUN/pulse/native")
  [ -e "$RUN/pipewire-0" ] && b+=(--bind /dev/null "$RUN/pipewire-0")
  [ -d /dev/snd ] && b+=(--tmpfs /dev/snd)
  stop() { local i; i=$(cat "$WORK/backend.pid" 2>/dev/null); [ -n "$i" ] && kill -TERM "$i" 2>/dev/null; }
  trap 'echo "asked to stop"; stop' INT TERM HUP
  command -v kde-inhibit >/dev/null && { kde-inhibit --power --screenSaver sleep infinity & }    # no sleep, no screen lock
  set -a; . "$STAGE/run.env"; set +a
  export TP_ROOT="$ROOT" STEAM_ROOT="$STEAM" TMPDIR=/tmp XDG_CACHE_HOME="$ROOT/cache" XDG_CONFIG_HOME="$ROOT/config" XDG_DATA_HOME="$ROOT/data" XDG_STATE_HOME="$ROOT/state"
  export MESA_SHADER_CACHE_DIR="$ROOT/cache" MESA_SHADER_CACHE_MAX_SIZE=300M PROTON_LOG_DIR="$ROOT/tmp" PROTON_CRASH_REPORT_DIR="$ROOT/tmp" PYTHONDONTWRITEBYTECODE=1
  export R_COPY="$COPY" R_OUT="$OUT" R_LOCK="$WORK/inner.lock" R_LAUNCH="$STAGE/tp/launch.sh"
  bwrap "${b[@]}" bash -c 'if touch "$HOME/.wobbly-escape" 2>/dev/null; then echo "REFUSED: the sandbox leaks: $HOME/.wobbly-escape could be written (remove it)"; exit 2; fi
    echo "sandbox: the disk is read-only outside $TP_ROOT"; echo $$ > "$1/backend.pid"; exec bash "$2/repo/tools/selftest/lib/desktop.sh"' _ "$WORK" "$STAGE" &
  bp=$!
  while kill -0 $bp 2>/dev/null; do
    sleep 5 & wait $! 2>/dev/null
    [ -z "$(games other)" ] || { echo "the owner started Wobbly Life; ending the test"; stop; wait $bp; echo 3 > "$WORK/rc"; exit 0; }
  done
  wait $bp; echo $? > "$WORK/rc";;

status) active && echo running || echo "ended $(cat "$WORK/rc" 2>/dev/null || echo none)";;
stop) systemctl --user stop "$UNIT" 2>/dev/null; echo stopped;;

report)  # after the run, before clean
  rc=0
  [ -z "$(games ours)" ] || { echo "!!! the test's game is still running: $(games ours)"; rc=1; }
  if owner_hashes | cmp -s - "$WORK/owner-saves.before"; then echo "the owner's Steam saves there: unchanged ($(wc -l < "$WORK/owner-saves.before") files)"
  else echo "!!! THE OWNER'S STEAM SAVES CHANGED on the ThinkPad"; rc=1; fi
  # the sandbox keeps our processes in; this lists what other programs (Steam, the browser) wrote meanwhile
  find "$HOME" /var/tmp /tmp -xdev -path "$ROOT" -prune -o -type f -newer "$WORK/started" -print 2>/dev/null > "$OUT/outside.txt"
  echo "files other programs changed during the run: $(wc -l < "$OUT/outside.txt"), Steam's own $(grep -c '/share/Steam/' "$OUT/outside.txt") (list: outside.txt)"
  grep -iE 'wobbly|RubberBand|/compatdata/|Proton - Exp|SteamLinuxRuntime|mesa_shader|\.wine-|BepInEx' "$OUT/outside.txt" | grep -vE '/\.claude|/Dev/|/(wobbly|storm)-p' | sed 's/^/  look at: /' | head -20
  ls -A /dev/shm /tmp | sort | comm -13 <(sort "$WORK/tmp.before") - | sed 's/^/  new in \/dev\/shm or \/tmp (memory, not disk): /' | head -20
  exit $rc;;

clean)
  active && die "the unit still runs"
  [ -f "$MARK" ] || die "no $MARK"
  b=$(cat "$WORK/free.before" 2>/dev/null || echo '?')
  rm -rf "${ROOT:?}/stage" "${ROOT:?}/work" "${ROOT:?}/out" "${ROOT:?}/tmp" "${ROOT:?}/slr/var" "${COPY:?}/BepInEx" "${LL:?}/CWAN" "${LL:?}/Save"
  c=$(du -sm "$ROOT/cache" 2>/dev/null | cut -f1); [ "${c:-0}" -le 400 ] || rm -rf "${ROOT:?}/cache"
  sync -f "$ROOT"; echo "disk: $b MB free before, $(free_mb) after; $ROOT keeps $(own_mb) MB of its own (cap $MAX_OWN_MB)";;
*) echo "usage: remote.sh check|init|prepare|start|job|status|stop|report|clean"; exit 2;;
esac
