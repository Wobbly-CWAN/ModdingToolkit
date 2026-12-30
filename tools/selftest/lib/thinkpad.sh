#!/usr/bin/env bash
# The ThinkPad backend of tools/selftest/run: one single-player Steam self-test on the owner's laptop (openSUSE, Intel
# graphics), latest game version only. Started by run with its settings in R_* variables. It stages the DLLs, then runs
# lib/desktop.sh ON the ThinkPad, so every guard at the top of that file holds there too, on a game copy and a Proton
# prefix of our own in ~/wobbly-testing/.cwan. ../thinkpad/remote.sh does the ThinkPad's side.
#
# Guards:
#   lock      /tmp/wobbly-life-selftest-thinkpad.lock on this desktop, plain flock like the other PCs, held by this script
#             until the ThinkPad is cleaned up (ssh and rsync don't get the fd)
#   refuse    remote.sh check, before anything is written there: another build than the desktop's, the owner playing, Steam
#             not running or not in offline mode, screen locked, lid closed, on battery, under 15 GB free, ~/wobbly-testing/PAUSE
#   sandbox   the whole run sees a read-only disk except ~/wobbly-testing/.cwan, and tries that before starting
#   owner     the test ends when the owner starts Wobbly Life there
#   report    the owner's Steam saves there hashed before and after; files other programs changed listed; disk before and after
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); tk_repo=$(cd "$here/../../.." && pwd)
. "$here/common.sh"; . "$tk_repo/local.env"
die() { echo "REFUSED: $*" >&2; echo "RUNNER RESULT: REFUSED"; exit 2; }
out=${R_OUT:?}; dll=${R_TEST:?}; tk=${R_TK:-}; kit=${R_KIT:-}; TO=${R_TIMEOUT:-2400}
lock=${R_TP_LOCK:-/tmp/wobbly-life-selftest-thinkpad.lock}
host=${TP_SSH:-}; [ -n "$host" ] || die "set TP_SSH (user@host) and TP_KEY (the ssh key file) in local.env"
ssh_cmd=${TP_SSH_CMD:-ssh ${TP_KEY:+-i $TP_KEY} -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=15 -o ServerAliveCountMax=4}
manifest=${TP_DESKTOP_MANIFEST:-$STEAM_LIBRARY/steamapps/appmanifest_1211020.acf}
loader=${TP_LOADER:-$COPY}; side="$here/../thinkpad"
tp() { $ssh_cmd "$host" "$@" 9>&-; }
rem() { tp "bash wobbly-testing/.cwan/stage/tp/remote.sh $*" < /dev/null; }

# ---- inputs ----
[ -n "$tk" ] || die "the ThinkPad needs --tk (a ModdingToolkit.dll)"
[ "$tk" != none ] || die "--tk none isn't allowed there: without the toolkit the saves aren't redirected"
[ "$kit" = none ] && kit=""
for f in "$dll" "$tk" ${kit:+"$kit"}; do [ -f "$f" ] || die "missing $f"; done
for f in "$tk" ${kit:+"$kit"}; do flagged "$f" && die "$f carries IgnoresAccessChecksTo (a WobblyLifeDir build)"; done
for f in BepInEx/core/BepInEx.dll winhttp.dll doorstop_config.ini BepInEx/config/BepInEx.cfg; do [ -f "$loader/$f" ] || die "no $f in $loader (TP_LOADER or COPY in local.env)"; done
declare -a pd=() pf=()
while IFS= read -r it; do
  d=${it%%=*}; f=${it#*=}
  [ "$d" != "$it" ] && [[ "$d" =~ ^[A-Za-z0-9_.-]+$ && "$(basename "$f")" =~ ^[A-Za-z0-9_.-]+\.dll$ ]] && [ -f "$f" ] || die "plugin item '$it' isn't <folder>=<existing dll>"
  pd+=("$d"); pf+=("$f")
done < <(split_list "${R_PLUGINS:-}")
build=$(sed -n 's/^[[:space:]]*"buildid"[[:space:]]*"\([0-9]*\)".*/\1/p' "$manifest" | head -1)
version=$(head -1 "$(dirname "$manifest")/common/Wobbly Life/version.txt" | tr -d '\r')
[ -n "$build" ] && [[ "$version" =~ ^[A-Za-z0-9_.-]+$ ]] || die "can't read the desktop's game build from $manifest"

# ---- lock, then the ThinkPad's own refusals ----
exec 9> "$lock"
if [ -n "${R_LOCK_WAIT:-}" ]; then lock_wait "$R_LOCK_WAIT" 9 || die "$lock still held after ${R_LOCK_WAIT}s"
else flock -n 9 || die "another run holds $lock"; fi
[ -z "${R_PAUSE:-}" ] || [ ! -e "$R_PAUSE" ] || die "paused while waiting for the lock ($R_PAUSE exists)"
tp "bash -s -- check $build $version" < "$side/remote.sh"; rc=$?
[ $rc = 0 ] || die "$([ $rc = 2 ] && echo "by the ThinkPad, see above" || echo "the ThinkPad doesn't answer (ssh $host, exit $rc)")"

# ---- stage ----
mkdir -p "$out"; stage=$(mktemp -d "${WORK:?}/tp-stage.XXXXXX") || die "no stage folder"
started=0; finished=0; refused=0; trc=1
finish() {
  local ok=1; trap '' INT TERM HUP PIPE; set +e; trap - EXIT
  if [ $started = 1 ]; then
    [ $finished = 1 ] || { echo "ending the test on the ThinkPad"; rem stop; }
    rem report || ok=0
    if rsync -a -e "$ssh_cmd" "$host:wobbly-testing/.cwan/out/" "$out/" 9>&- && rsync -a -e "$ssh_cmd" "$host:wobbly-testing/.cwan/work/run.out" "$out/thinkpad.out" 9>&-; then cat "$out/thinkpad.out"
    else echo "!!! couldn't fetch the results"; ok=0; fi
    [ $finished = 1 ] && [ "$trc" = 0 ] || ok=0
  else ok=0; fi
  rem clean || { echo "!!! the ThinkPad isn't cleaned up; the next run removes what's left in ~/wobbly-testing/.cwan"; ok=0; }
  rm -rf "${stage:?}"
  if [ $refused = 1 ]; then echo "RUNNER RESULT: REFUSED"; exit 2; fi
  echo "THINKPAD RESULT: $([ $ok = 1 ] && echo PASS || echo FAIL) (not a timing run: Intel graphics, 30 fps cap)"
  [ $ok = 1 ]; exit $?
}
mkdir -p "$stage"/{repo/tools/selftest/lib,tp,in/test,in/tk,in/kit,loader/BepInEx/config}
cp "$here"/{desktop.sh,common.sh,plugininfo.py} "$stage/repo/tools/selftest/lib/"
cp "$side/remote.sh" "$stage/tp/"; cp "${TP_LAUNCH:-$side/launch.sh}" "$stage/tp/launch.sh"; chmod +x "$stage/tp/launch.sh"   # TP_LAUNCH: the offline test's fake game
printf 'WORK="$TP_ROOT/work"\nSTEAM_LIBRARY="$TP_ROOT/library"\nSTEAM_ROOT="$HOME/.local/share/Steam"\n' > "$stage/repo/local.env"
cp -r "$loader/BepInEx/core" "$stage/loader/BepInEx/"; cp "$loader/BepInEx/config/BepInEx.cfg" "$stage/loader/BepInEx/config/"
cp "$loader"/{winhttp.dll,doorstop_config.ini} "$stage/loader/"; cp "$loader/.doorstop_version" "$stage/loader/" 2>/dev/null
in='$HOME/wobbly-testing/.cwan/stage/in'; plugs=""
cp "$dll" "$stage/in/test/"; cp "$tk" "$stage/in/tk/ModdingToolkit.dll"; [ -z "$kit" ] || cp "$kit" "$stage/in/kit/ModdingToolkit.Testing.dll"
for i in "${!pd[@]}"; do mkdir "$stage/in/p$i"; cp "${pf[$i]}" "$stage/in/p$i/"; plugs="$plugs${pd[$i]}=$in/p$i/$(basename "${pf[$i]}");"; done
{ for v in R_GUID R_EXE R_SECTION R_ONLY R_SLOT R_AUTO R_RESULT_TAG R_NO_RESULT R_SECS R_REDIRECT_WAIT R_EXPECT R_REJECT R_CFG R_GUEST_CFG R_TIMEOUT R_ARGS R_GAME_NAME; do
    printf '%s=%q\n' "$v" "${!v:-}"; done
  echo "R_TEST=\"$in/test/$(basename "$dll")\""; echo "R_TK=\"$in/tk/ModdingToolkit.dll\""; echo "R_PLUGINS=\"$plugs\""
  echo "R_KIT=\"$([ -n "$kit" ] && echo "$in/kit/ModdingToolkit.Testing.dll")\""; echo "R_ONLINE=0"; echo "R_SEED="; echo "R_LOCK_WAIT="
} > "$stage/run.env"
trap finish EXIT
trap 'echo interrupted; exit 130' INT TERM HUP
tp "bash -s -- init" < "$side/remote.sh" || exit 1
rsync -a --delete -e "$ssh_cmd" "$stage/" "$host:wobbly-testing/.cwan/stage/" 9>&- || exit 1
rem prepare; rc=$?; [ $rc = 2 ] && refused=1; [ $rc = 0 ] || exit 1

# ---- run ----
started=1
rem start $((TO + 600)) || exit 1
echo "running on the ThinkPad since $(date +%T) (its log there: ~/wobbly-testing/.cwan/work/run.out)"
end=$(( $(date +%s) + TO + 900 ))
while [ "$(date +%s)" -lt $end ]; do
  sleep "${TP_POLL:-10}" 9>&-
  st=$(rem status 2>/dev/null)                       # a dropped connection isn't the end: ask again until the deadline
  case "$st" in "ended "*) finished=1; trc=${st#ended }; break;; esac
done
[ $finished = 1 ] || echo "no end within $((TO + 900)) s"
exit 0
