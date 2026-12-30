#!/usr/bin/env bash
# One unattended in-game self-test run on one game copy, with every guard the four old runners had between them.
# Settings (WS, WORK, COPY, STEAM_LIBRARY, ...) come from this repo's local.env.
#
# Usage: [env...] tools/selftest/run.sh <guid> <test.dll> [exe]
#   guid     the test plugin's BepInEx GUID; the runner writes BepInEx/config/<guid>.cfg with [SelfTest] Auto = true
#   test.dll the built self-test plugin
#   exe      "Wobbly Life_EOS.exe" (default) or "Wobbly Life.exe"
# Env:
#   COPY     the game copy (a CWAN instance with CWAN/instance.json); default from local.env
#   TK       a ModdingToolkit.dll to install for this run; without it the copy's own toolkit is used; "none": no toolkit
#            at all (its folder is parked with the rest; the test plugin must then redirect the saves itself, as
#            tests/NetPartner does, or the run stops at the missing "saves go to" line)
#   KIT      ModdingToolkit.Testing.dll; default this repo's build, deployed when it exists ("none": not deployed)
#   PLUGINS  more plugins for this run, ';'-separated <folder>=<dll> (the mod under test, a released mod beside it)
#   CFG      more lines for the test's cfg, printf %b escapes allowed (e.g. 'Mode = a')
#   GUEST_CFG cfg files for other plugins of this run (a network run's guest self-tests): entries '<guid>|<lines>',
#            separated by newlines or ';;'; each is written as BepInEx/config/<guid>.cfg (printf %b) and goes with the
#            config snapshot at the end
#   SLOT     the save slot the test plays (5)
#   EXPECT   ';'-separated regexes that must be in the log;  REJECT: ';'-separated regexes that must not be
#   TIMEOUT  seconds to wait for the RESULT line (1200);  REDIRECT_WAIT: seconds for "saves go to" (90)
#   OUT      output folder (default $WORK/selftest-runs/<guid>/<time>)
#   LAUNCH   the launcher (default tools/launch-proton.sh <copy> <exe>);  LOCK: the lock file (/tmp/wobbly-life-selftest.lock)
#   GAME_NAME what counts as a game process ("Wobbly Life"); only the offline test changes it
#   AUTO     "false" for a hands-on run: the test waits for its keys (F10 runs the world checks) and the run ends when
#            the player quits the game; use a long TIMEOUT. Default "true"
#
# Before changing anything it refuses when a game is running (the Proton prefix is shared), when an input is missing,
# when a toolkit DLL carries IgnoresAccessChecksTo (a WobblyLifeDir build, which hides private-access crashes), or
# when an earlier run left parked plugins behind. It then snapshots the real Steam saves (tar + hashes), this copy's
# save folder and its BepInEx/config, parks every plugin folder except ModdingToolkit (TK=none parks that too), and deploys only what this run
# needs. While the game runs it ends it when the save redirect is missing ("saves go to") or a plugin fails to load,
# because the game would then write the real Steam saves. On every exit (also Ctrl+C) the trap ends this copy's game,
# waits for it to close, and puts back plugins, toolkit, config and saves exactly as they were.
# Exit 0 only when the log has "RESULT PASS", every EXPECT, no REJECT, and the real Steam saves are unchanged.
set -u
tk_repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
[ -f "$tk_repo/local.env" ] || { echo "Copy $tk_repo/local.env.example to $tk_repo/local.env and fill it in." >&2; exit 2; }
. "$tk_repo/local.env"
[ $# -ge 2 ] || { echo "usage: tools/selftest/run.sh <guid> <test.dll> [exe]" >&2; exit 2; }
guid=$1; test_dll=$2; exe=${3:-Wobbly Life_EOS.exe}
copy=${COPY:?set COPY in local.env or the environment}
copy=${copy%/}; copy_name=$(basename "$copy")
plugins="$copy/BepInEx/plugins"; config="$copy/BepInEx/config"; log="$copy/BepInEx/LogOutput.log"
ll="$STEAM_LIBRARY/steamapps/compatdata/1211020/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames"
real_saves="$ll/Wobbly Life/Save"
kit=${KIT:-$tk_repo/src/ModdingToolkit.Testing/bin/Release/net472/ModdingToolkit.Testing.dll}
slot=${SLOT:-5}; timeout=${TIMEOUT:-1200}; redirect_wait=${REDIRECT_WAIT:-90}
game_name=${GAME_NAME:-Wobbly Life}   # what counts as a game process; the offline test uses its own name
ts=$(date +%Y%m%d-%H%M%S)
out=${OUT:-$WORK/selftest-runs/$guid/$ts}
bk="$WORK/backups"
test_name=$(basename "$test_dll" .dll)
park="$copy/BepInEx/parked-$ts"

die() { echo "REFUSED: $*" >&2; exit 2; }

# >>> game processes (the same block in run.sh, lib/desktop.sh and tests/run-selftest.sh; test-gamepids.sh checks it)
# By their first argument (Proton runs the exe as a wine process). Never pgrep -f: it can match this script's own command
# line. game_pids "" lists every game; game_pids <copy folder> only the games whose exe sits directly in that folder.
# A copy's folder name is not enough: "cwan-test/Wobbly Life" shares it with the owner's Steam install.
proc_dir=/proc   # test-gamepids.sh points it at a fake one
# in_copy <argv0> <copy folder>: argv0 is wine's Z:\... form (Z: is /) or an absolute unix path, and its folder is that
# folder, as written or with symlinks resolved. Anything that can't be mapped to a folder isn't ours.
in_copy() { local a=$1 d r
  case "$a" in [Zz]:\\*) a=${a:2}; a=${a//\\//};; /*) ;; *) return 1;; esac
  d=${a%/*}; [ -n "$2" ] || return 1
  [ "$d" = "${2%/}" ] && return 0
  r=$(realpath -e -- "$d" 2>/dev/null) && [ "$r" = "$(realpath -e -- "$2" 2>/dev/null)" ]; }
# is_game <pid> <copy folder or "">
is_game() { local a; a=$(tr '\0' '\n' 2>/dev/null < "$proc_dir/$1/cmdline" | head -1 || true)
  case "$a" in *.exe) ;; *) return 1;; esac
  case "$a" in *UnityCrashHandler*) return 1;; *"$game_name"*) ;; *) return 1;; esac
  [ -z "$2" ] || in_copy "$a" "$2"; }
game_pids() { local p; for p in "$proc_dir"/[0-9]*; do is_game "${p##*/}" "$1" && echo "${p##*/}"; done; }
# signal_copy_game <signal> <copy folder> <pid>...: looks again right before each signal (pids get reused). No folder:
# nothing is signalled.
signal_copy_game() { local sig=$1 dir=$2 p; shift 2; [ -n "$dir" ] || return 0
  for p in "$@"; do is_game "$p" "$dir" && kill -s "$sig" "$p" 2>/dev/null; done; }
# <<< game processes
flagged() { grep -a -q IgnoresAccessChecksTo "$1" 2>/dev/null; }

# ---- 0. refuse before changing anything ----
exec 9> "${LOCK:-/tmp/wobbly-life-selftest.lock}"
flock -n 9 || die "another self-test run holds ${LOCK:-/tmp/wobbly-life-selftest.lock}"
running=$(game_pids "")
[ -z "$running" ] || die "a $game_name exe is already running (pids $running); the prefix is shared"
[ -d "$plugins" ] || die "no BepInEx/plugins in $copy"
copy_id=$(python3 -I -c 'import json,sys; print(json.load(open(sys.argv[1]))["id"])' "$copy/CWAN/instance.json" 2>/dev/null || true)
[ -n "$copy_id" ] || die "$copy/CWAN/instance.json has no id: without it the toolkit can't redirect the saves"
saves_dir="$ll/Wobbly Life/CWAN/$copy_id"
[ -d "$saves_dir" ] || die "this copy's save folder doesn't exist yet: $saves_dir (start the copy once through CWAN)"
[ -d "$real_saves" ] || die "no real Steam saves folder at $real_saves"
[ -f "$test_dll" ] || die "no test DLL: $test_dll"
[ -f "$copy/$exe" ] || die "no $exe in $copy"
ls -d "$copy/BepInEx"/parked-* >/dev/null 2>&1 && die "an earlier run left parked plugins in $(ls -d "$copy/BepInEx"/parked-* | head -1); move them back into plugins/ first"
no_tk=0; [ "${TK:-}" = none ] && no_tk=1
if [ -n "${TK:-}" ] && [ $no_tk = 0 ]; then [ -f "$TK" ] || die "TK not found: $TK"; flagged "$TK" && die "$TK carries IgnoresAccessChecksTo (a WobblyLifeDir build)"; fi
own_tk="$plugins/ModdingToolkit/ModdingToolkit.dll"
[ -n "${TK:-}" ] || [ -f "$own_tk" ] || die "the copy has no ModdingToolkit and TK isn't set"
[ -n "${TK:-}" ] || ! flagged "$own_tk" || die "the copy's own ModdingToolkit.dll carries IgnoresAccessChecksTo"
declare -a plug_dirs=() plug_dlls=()
IFS=';' read -r -a items <<< "${PLUGINS:-}"
for it in "${items[@]}"; do
  [ -n "$it" ] || continue
  d=${it%%=*}; f=${it#*=}
  [ "$d" != "$it" ] && [ -n "$d" ] && [ -f "$f" ] || die "PLUGINS item '$it' isn't <folder>=<existing dll>"
  plug_dirs+=("$d"); plug_dlls+=("$f")
done
# GUEST_CFG: '<guid>|<lines>' entries, separated by newlines or ';;'
guest_entries=$(printf '%s' "${GUEST_CFG:-}" | sed 's/;;/\n/g')
while IFS= read -r entry; do
  [ -n "$entry" ] || continue
  g=${entry%%|*}
  [ "$g" != "$entry" ] && [[ "$g" =~ ^[A-Za-z0-9_.-]+$ ]] && [ "$g" != "$guid" ] || die "GUEST_CFG entry '${entry:0:60}' isn't <guid>|<lines> (another plugin's GUID)"
done <<< "$guest_entries"
launch=${LAUNCH:-$tk_repo/tools/launch-proton.sh}
[ -x "$launch" ] || die "launcher not executable: $launch"
mkdir -p "$out" "$bk" || die "can't create $out"

# ---- 1. snapshots ----
real_hashes() { (cd "$real_saves" && find . -type f -print0 | sort -z | xargs -0 -r sha256sum); }
real_bak="$bk/real-steam-saves.bak-$ts.tar.gz"
tar -czf "$real_bak" -C "$(dirname "$real_saves")" Save || die "real saves backup failed"
real_before=$(real_hashes)
saves_snap="$bk/saves-$copy_name.bak-$ts.tar.gz"
tar -czf "$saves_snap" -C "$(dirname "$saves_dir")" "$copy_id" || die "copy saves snapshot failed"
mkdir -p "$config"
cfg_snap="$bk/config-$copy_name.bak-$ts.tar.gz"
tar -czf "$cfg_snap" -C "$copy/BepInEx" config || die "config snapshot failed"
tk_snap=""
echo "snapshots: real saves $(tar -tzf "$real_bak" | grep -c -v '/$') files, $copy_name saves $(tar -tzf "$saves_snap" | grep -c -v '/$') files, config"
echo "out: $out"

# ---- the undo trap: from here on every exit puts the copy back ----
launcher=""; parked=0; deployed=(); finished=0
undo() {
  local rc=$?
  trap '' INT TERM HUP PIPE; set +e; trap - EXIT   # a second signal must not cut the restore short
  local pids; pids=$(game_pids "$copy")
  # shellcheck disable=SC2086  # $pids: one pid per word
  if [ -n "$pids" ]; then
    echo "ending this copy's game ($pids)"; signal_copy_game TERM "$copy" $pids
    for i in $(seq 1 60); do [ -z "$(game_pids "$copy")" ] && break; sleep 1; done   # a dying game can still write
    pids=$(game_pids "$copy"); [ -n "$pids" ] && { echo "still running after 60 s; kill -9 $pids"; signal_copy_game KILL "$copy" $pids; sleep 3; }
  fi
  [ -n "$launcher" ] && { case " $(jobs -pr | tr '\n' ' ') " in *" $launcher "*) kill "$launcher" 2>/dev/null;; esac; wait "$launcher" 2>/dev/null; }
  [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "${start:-9999999999}" ] && cp "$log" "$out/LogOutput.log"
  for d in "${deployed[@]}"; do rm -rf "$plugins/$d" || { echo "!!! could not remove the deployed $plugins/$d"; rc=1; }; done
  if [ -n "$tk_snap" ]; then
    if rm -rf "$plugins/ModdingToolkit" && tar -xzf "$tk_snap" -C "$plugins"; then echo "put the copy's own toolkit back"
    else echo "!!! could not put the copy's own toolkit back; unpack $tk_snap into $plugins"; rc=1; fi
  fi
  if [ $parked = 1 ]; then
    for x in "$park"/* "$park"/.[!.]*; do [ -e "$x" ] || continue; mv "$x" "$plugins/" || { echo "!!! could not move $(basename "$x") back from $park"; rc=1; }; done
    rmdir "$park" 2>/dev/null && echo "put the parked plugins back" || echo "!!! $park isn't empty; move its contents back into plugins/"
  fi
  for s in "$copy"/*-shots; do [ -d "$s" ] && mv "$s" "$out/$(basename "$s")"; done
  local t; t=$(mktemp -d "$bk/restore.XXXX")
  tar -czf "$out/config-after-run.tar.gz" -C "$copy/BepInEx" config 2>/dev/null
  local keep_t=0   # a failed restore leaves $t: it may hold the only unpacked or moved-aside copy
  if tar -xzf "$cfg_snap" -C "$t" && rm -rf "$copy/BepInEx/config" && mv "$t/config" "$copy/BepInEx/config"; then echo "put BepInEx/config back"
  else echo "!!! could not put BepInEx/config back; unpack $cfg_snap into $copy/BepInEx"; rc=1; keep_t=1; fi
  tar -czf "$out/saves-after-run.tar.gz" -C "$(dirname "$saves_dir")" "$copy_id" 2>/dev/null
  if tar -xzf "$saves_snap" -C "$t" && mv "$saves_dir" "$t/replaced" && mv "$t/$copy_id" "$saves_dir"; then
    echo "put $copy_name's saves back ($(find "$saves_dir" -type f | wc -l) files; the run's are in saves-after-run.tar.gz)"
  else echo "!!! could not put $copy_name's saves back; unpack $saves_snap into $(dirname "$saves_dir")"; rc=1; keep_t=1; fi
  [ $keep_t = 1 ] || rm -rf "$t"
  if [ "$(real_hashes)" != "$real_before" ]; then
    echo "!!! THE REAL STEAM SAVES CHANGED during this run. Backup from before: $real_bak"
    diff <(echo "$real_before") <(real_hashes) | head -20; rc=1
  else echo "real Steam saves unchanged"; fi
  [ $finished = 1 ] || { [ $rc = 0 ] && rc=1; echo "the run didn't finish"; }
  echo "exit $rc"
  exit $rc
}
trap undo EXIT
trap 'trap "" INT TERM HUP; echo "interrupted"; exit 130' INT TERM HUP

# ---- 2. plugins: park everything but the toolkit, deploy this run's ----
mkdir -p "$park" || exit 1
parked=1
for x in "$plugins"/* "$plugins"/.[!.]*; do
  [ -e "$x" ] || continue
  [ "$(basename "$x")" = ModdingToolkit ] && [ $no_tk = 0 ] && continue
  mv "$x" "$park/" || exit 1
done
echo "parked: $(ls "$park" | tr '\n' ' ')"
if [ -n "${TK:-}" ] && [ $no_tk = 0 ]; then
  tk_snap="$bk/ModdingToolkit-$copy_name.bak-$ts.tar.gz"
  if [ -d "$plugins/ModdingToolkit" ]; then tar -czf "$tk_snap" -C "$plugins" ModdingToolkit || exit 1
  else mkdir -p "$plugins/ModdingToolkit" && tar -czf "$tk_snap" -C "$plugins" ModdingToolkit || exit 1; fi
  rm -f "$plugins/ModdingToolkit"/ModdingToolkit.*
  cp "$TK" "$plugins/ModdingToolkit/ModdingToolkit.dll" || exit 1
  [ -f "${TK%.dll}.xml" ] && cp "${TK%.dll}.xml" "$plugins/ModdingToolkit/"
fi
# deploy <folder> <dll> [file name]. BepInEx's resolver finds a referenced assembly by file name, so a library goes in
# under its assembly name: the Testing kit from the local feed is ModdingToolkit.Testing-<commit>.dll, and under that
# name the self-test's base class doesn't resolve and BepInEx skips the test without a word.
deploy() { deployed+=("$1"); mkdir -p "$plugins/$1" && cp "$2" "$plugins/$1/${3:-$(basename "$2")}"; }
[ -f "$kit" ] && { deploy ModdingToolkit.Testing "$kit" ModdingToolkit.Testing.dll || exit 1; }
deploy "$test_name" "$test_dll" || exit 1
for i in "${!plug_dirs[@]}"; do deploy "${plug_dirs[$i]}" "${plug_dlls[$i]}" || exit 1; done
auto=${AUTO:-true}; case "$auto" in true|false) ;; *) echo "AUTO must be true or false"; exit 1;; esac
printf '[SelfTest]\nAuto = %s\nQuitWhenDone = %s\nSaveSlot = %s\n%b\n' "$auto" "$auto" "$slot" "${CFG:-}" > "$config/$guid.cfg" || exit 1
while IFS= read -r entry; do
  [ -n "$entry" ] || continue
  g=${entry%%|*}; lines=${entry#*|}
  printf '%b\n' "$lines" > "$config/$g.cfg" || exit 1
  echo "guest config: $g.cfg"
done <<< "$guest_entries"
for s in "$copy"/*-shots; do [ -d "$s" ] && mv "$s" "$bk/$(basename "$s").old-$ts"; done
if [ $no_tk = 1 ]; then echo "toolkit: none (parked for this run)"
else echo "toolkit: $(sha256sum "$plugins/ModdingToolkit/ModdingToolkit.dll" | cut -c1-16)$([ -n "${TK:-}" ] && echo " (TK)" || echo " (the copy's own)")"; fi
for d in "${deployed[@]}"; do echo "deployed $d: $(sha256sum "$plugins/$d"/*.dll | cut -c1-16)"; done

# ---- 3. run ----
# The test's BepInPlugin name, read from its attribute blob: 01 00, then length-prefixed UTF-8 strings guid, name, version.
# Empty when it can't be read; then the not-loaded check is off.
test_plugin=$(python3 -I - "$test_dll" "$guid" <<'PY' 2>/dev/null
import sys
data = open(sys.argv[1], "rb").read(); g = sys.argv[2].encode()
i = data.find(b"\x01\x00" + bytes([len(g)]) + g) if len(g) < 128 else -1
if i >= 0:
    j = i + 3 + len(g); n = data[j]
    if n < 128: print(data[j + 1:j + 1 + n].decode("utf-8", "replace"))
PY
)
echo "test plugin: ${test_plugin:-(name not read; the not-loaded check is off)}"
"$launch" "$copy" "$exe" > "$out/launch.log" 2>&1 &
launcher=$!; start=$(date +%s); result=""
fresh() { [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "$start" ]; }
while true; do
  sleep 3; el=$(( $(date +%s) - start ))
  if fresh; then
    if grep -qE 'Could not load \[|Skipping \[|Skipping type \[' "$log"; then
      result="ABORTED: a plugin didn't load: $(grep -E 'Could not load \[|Skipping \[|Skipping type \[' "$log" | head -1 | cut -c1-200)"; break; fi
    grep -q '\[selftest\] RESULT' "$log" && { result="RESULT after ${el}s"; break; }
    # BepInEx logs "Loading [<name> <version>]" for each plugin it loads, and nothing for one whose type didn't resolve.
    # No such line for the test once the chainloader is done: the test never loaded.
    if [ -n "$test_plugin" ] && [ -z "${loaded_seen:-}" ] && grep -q 'Chainloader startup complete' "$log"; then
      if grep -qF "Loading [$test_plugin " "$log"; then loaded_seen=1
      else result="ABORTED: the test plugin ($test_plugin) didn't load: no 'Loading [$test_plugin ...]' by the end of the chainloader (a DLL it needs deployed under a name that isn't its assembly name?)"; break; fi
    fi
  fi
  if [ $el -ge "$redirect_wait" ] && ! { fresh && grep -q 'saves go to' "$log"; }; then
    result="ABORTED: no 'saves go to' line ${redirect_wait}s after launch (the toolkit didn't load?)"; break; fi
  [ $el -ge "$timeout" ] && { result="ABORTED: no RESULT line within ${timeout}s"; break; }
  [ -z "$(game_pids "$copy")" ] && [ $el -ge 60 ] && ! kill -0 "$launcher" 2>/dev/null && { result="the game closed without a RESULT line"; break; }
done
echo "$result"
case "$result" in RESULT*)   # the self-test quits by itself a few seconds after RESULT
  for i in $(seq 1 40); do [ -z "$(game_pids "$copy")" ] && break; sleep 1; done;; esac

# ---- 4. verdict ----
fresh && cp "$log" "$out/LogOutput.log"
cp "$ll/Wobbly Life/Player.log" "$out/Player.log" 2>/dev/null
rc=0
if [ -f "$out/LogOutput.log" ]; then
  grep -oE '\[selftest\] (PASS|FAIL|SKIP)' "$out/LogOutput.log" | sort | uniq -c
  grep -E '\[selftest\] (FAIL|RESULT)' "$out/LogOutput.log" | cut -c1-400 | head -40
  grep -q '\[selftest\] RESULT PASS' "$out/LogOutput.log" || { echo "FAILED: no RESULT PASS line"; rc=1; }
  IFS=';' read -r -a pats <<< "${EXPECT:-}"
  for p in "${pats[@]}"; do [ -z "$p" ] && continue; grep -qE "$p" "$out/LogOutput.log" && echo "expected, found: $p" || { echo "FAILED: expected in the log: $p"; rc=1; }; done
  IFS=';' read -r -a pats <<< "${REJECT:-}"
  for p in "${pats[@]}"; do [ -z "$p" ] && continue; if grep -qE "$p" "$out/LogOutput.log"; then echo "FAILED: in the log: $(grep -E "$p" "$out/LogOutput.log" | head -1 | cut -c1-300)"; rc=1; fi; done
else
  echo "FAILED: no log from this run"; rc=1
fi
finished=1
exit $rc
