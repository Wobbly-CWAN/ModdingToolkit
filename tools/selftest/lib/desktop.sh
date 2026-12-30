#!/usr/bin/env bash
# The desktop backend of tools/selftest/run: one unattended run on one Linux game copy (Steam edition, through Proton).
# Started by run with its settings in R_* variables; not meant to be called by hand. A port of tools/selftest/run.sh, with
# every guard it had, plus: the Steam-client check, the lock kept away from the game's processes, NVRM watching, a save
# seed, game arguments, probe runs without a RESULT line, and a ready file for two-machine runs.
#
# Guards, in order (each has a scenario in tools/selftest/test-run.sh):
#   lock       ${R_LOCK:-/tmp/wobbly-life-selftest.lock}: refuse when held (R_LOCK_WAIT=<s>: wait that long). Callers that
#              hold the shared lock pass their own inner lock, as with run.sh. The game never inherits the lock's fd.
#   game       refuse while any game exe runs (the Proton prefix and its saves are shared by every copy)
#   steam      refuse when the Steam client isn't running (the copy then hangs on "loading save data"); R_ONLINE=1 also
#              needs the client logged on (connection_log's last state "[Logged On")
#   inputs     test DLL, exe, plugins, guest cfg entries, the copy's CWAN instance id and save folder, the real saves
#   strict     refuse a toolkit or kit DLL with IgnoresAccessChecksTo (a WobblyLifeDir build hides private-access crashes)
#   leftovers  refuse when an earlier run left parked plugins
#   snapshot   the real Steam saves (tar + hashes), this copy's save folder and its BepInEx/config; all put back on exit
#   park       every plugin folder but ModdingToolkit (TK=none: that too) is parked and put back on exit
#   redirect   the game is ended when the save redirect ("saves go to") is missing after R_REDIRECT_WAIT, or a plugin
#              failed to load: the game would then write the real Steam saves
#   verify     on every exit: this copy's game ended, plugins, toolkit, config and saves put back, the real Steam saves
#              compared with their hashes from before (exit 1 if they changed; the backup is named)
#   prune      after a full restore only: this copy's saves, config and toolkit snapshots in $WORK/backups are cut to the
#              newest $keep_snapshots of each (10); the real-steam-saves backups are never pruned
#   nvrm       the game is ended when the kernel log gets an NVRM line during the run (a GPU driver fault froze the desktop)
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
tk_repo=$(cd "$here/../../.." && pwd)
. "$here/common.sh"
. "$tk_repo/local.env"   # WORK, STEAM_LIBRARY (run already checked it exists)
die() { echo "REFUSED: $*" >&2; echo "RUNNER RESULT: REFUSED"; exit 2; }

guid=${R_GUID:?}; test_dll=${R_TEST:?}; exe=${R_EXE:-Wobbly Life_EOS.exe}
copy=${R_COPY:?}; copy=${copy%/}; copy_name=$(basename "$copy")
plugins="$copy/BepInEx/plugins"; config="$copy/BepInEx/config"; log="$copy/BepInEx/LogOutput.log"
ll="$STEAM_LIBRARY/steamapps/compatdata/1211020/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames"
real_saves="$ll/Wobbly Life/Save"
kit=${R_KIT:-}
timeout=${R_TIMEOUT:-1200}; redirect_wait=${R_REDIRECT_WAIT:-90}; secs=${R_SECS:-0}
game_name=${R_GAME_NAME:-Wobbly Life}   # what counts as a game process; the offline test uses its own name
tag=${R_RESULT_TAG:-selftest}
ts=$(date +%Y%m%d-%H%M%S)
out=${R_OUT:?}
bk="$WORK/backups"
keep_snapshots=10   # per copy and per kind of snapshot; older ones go once a run has put the copy back
test_name=$(basename "$test_dll" .dll)
park="$copy/BepInEx/parked-$ts"
lock=${R_LOCK:-/tmp/wobbly-life-selftest.lock}
steam_re=${R_STEAM_ARGV0_RE:-/(ubuntu12_32|steamrt64)/steam$}
conn_log=${R_STEAM_CONN_LOG:-$HOME/.local/share/Steam/logs/connection_log.txt}
nvrm_cmd=${R_NVRM_CMD:-journalctl -k --no-pager -q}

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
# The Steam client, by its first argument as well (…/steamrt64/steam or …/ubuntu12_32/steam).
steam_running() { local p a; for p in /proc/[0-9]*; do a=$(tr '\0' '\n' 2>/dev/null < "$p/cmdline" | head -1 || true)
  [[ "$a" =~ $steam_re ]] && return 0; done; return 1; }

# ---- 0. refuse before changing anything ----
exec 9> "$lock"
if [ -n "${R_LOCK_WAIT:-}" ]; then
  echo "waiting up to ${R_LOCK_WAIT}s for $lock"
  lock_wait "$R_LOCK_WAIT" 9 || die "$lock still held after ${R_LOCK_WAIT}s"
else flock -n 9 || die "another self-test run holds $lock"; fi
[ -z "${R_PAUSE:-}" ] || [ ! -e "$R_PAUSE" ] || die "paused while waiting for the lock ($R_PAUSE exists)"
running=$(game_pids "")
[ -z "$running" ] || die "a $game_name exe is already running (pids $running); the prefix is shared"
steam_running || die "the Steam client isn't running (a copy would hang on \"loading save data\"); start Steam first"
if [ "${R_ONLINE:-0}" = 1 ]; then
  last=$(grep -a -o -E '\[(Logged On|Logged Off|Connecting|Logging On)[^]]*\]' "$conn_log" 2>/dev/null | tail -1)
  case "$last" in "[Logged On"*) ;; *) die "an online run needs Steam logged on; connection_log says '${last:-nothing}' (log back in; never while the laptop uses the account)";; esac
fi
[ -d "$plugins" ] || die "no BepInEx/plugins in $copy"
copy_id=$(python3 -I -c 'import json,sys; print(json.load(open(sys.argv[1]))["id"])' "$copy/CWAN/instance.json" 2>/dev/null || true)
[ -n "$copy_id" ] || die "$copy/CWAN/instance.json has no id: without it the toolkit can't redirect the saves"
saves_dir="$ll/Wobbly Life/CWAN/$copy_id"
[ -d "$saves_dir" ] || die "this copy's save folder doesn't exist yet: $saves_dir (start the copy once through CWAN)"
[ -d "$real_saves" ] || die "no real Steam saves folder at $real_saves"
[ -f "$test_dll" ] || die "no test DLL: $test_dll"
[ -f "$copy/$exe" ] || die "no $exe in $copy"
ls -d "$copy/BepInEx"/parked-* >/dev/null 2>&1 && die "an earlier run left parked plugins in $(ls -d "$copy/BepInEx"/parked-* | head -1); move them back into plugins/ first"
tk=${R_TK:-}
no_tk=0; [ "$tk" = none ] && no_tk=1
[ "$kit" = none ] && kit=""
if [ -n "$tk" ] && [ $no_tk = 0 ]; then [ -f "$tk" ] || die "TK not found: $tk"; flagged "$tk" && die "$tk carries IgnoresAccessChecksTo (a WobblyLifeDir build)"; fi
[ -z "$kit" ] || [ -f "$kit" ] || die "KIT not found: $kit"
[ -n "$kit" ] && flagged "$kit" && die "$kit carries IgnoresAccessChecksTo (a WobblyLifeDir build)"
own_tk="$plugins/ModdingToolkit/ModdingToolkit.dll"
[ -n "$tk" ] || [ -f "$own_tk" ] || die "the copy has no ModdingToolkit and no --tk was given"
[ -n "$tk" ] || ! flagged "$own_tk" || die "the copy's own ModdingToolkit.dll carries IgnoresAccessChecksTo"
declare -a plug_dirs=() plug_dlls=()
while IFS= read -r it; do
  d=${it%%=*}; f=${it#*=}
  [ "$d" != "$it" ] && [ -n "$d" ] && [ -f "$f" ] || die "plugin item '$it' isn't <folder>=<existing dll>"
  plug_dirs+=("$d"); plug_dlls+=("$f")
done < <(split_list "${R_PLUGINS:-}")
guests=$(guest_entries "${R_GUEST_CFG:-}")
while IFS= read -r entry; do
  [ -n "$entry" ] || continue
  g=${entry%%|*}
  [ "$g" != "$entry" ] && [[ "$g" =~ ^[A-Za-z0-9_.-]+$ ]] && [ "$g" != "$guid" ] || die "guest cfg entry '${entry:0:60}' isn't <guid>|<lines> (another plugin's GUID)"
done <<< "$guests"
[ -z "${R_SEED:-}" ] || { [ -f "$R_SEED" ] && tar -tzf "$R_SEED" 2>/dev/null | grep -q "^$copy_id/"; } || die "seed '${R_SEED:-}' isn't a save archive of this copy ($copy_id/...)"
launch=${R_LAUNCH:-$tk_repo/tools/launch-proton.sh}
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
launcher=""; parked=0; deployed=(); finished=0; start=""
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
  local restored=1   # 0 once a restore from a snapshot (or the real saves check) fails: then nothing is pruned
  for d in "${deployed[@]}"; do rm -rf "$plugins/$d" || { echo "!!! could not remove the deployed $plugins/$d"; rc=1; restored=0; }; done
  if [ -n "$tk_snap" ]; then
    if rm -rf "$plugins/ModdingToolkit" && tar -xzf "$tk_snap" -C "$plugins"; then echo "put the copy's own toolkit back"
    else echo "!!! could not put the copy's own toolkit back; unpack $tk_snap into $plugins"; rc=1; restored=0; fi
  fi
  if [ $parked = 1 ]; then
    for x in "$park"/* "$park"/.[!.]*; do [ -e "$x" ] || continue; mv "$x" "$plugins/" || { echo "!!! could not move $(basename "$x") back from $park"; rc=1; restored=0; }; done
    rmdir "$park" 2>/dev/null && echo "put the parked plugins back" || echo "!!! $park isn't empty; move its contents back into plugins/"
  fi
  for s in "$copy"/*-shots "$copy"/BepInEx/*shots; do [ -d "$s" ] && mv "$s" "$out/$(basename "$s")"; done
  local t; t=$(mktemp -d "$bk/restore.XXXX")
  tar -czf "$out/config-after-run.tar.gz" -C "$copy/BepInEx" config 2>/dev/null
  local keep_t=0   # a failed restore leaves $t: it may hold the only unpacked or moved-aside copy
  if tar -xzf "$cfg_snap" -C "$t" && rm -rf "$copy/BepInEx/config" && mv "$t/config" "$copy/BepInEx/config"; then echo "put BepInEx/config back"
  else echo "!!! could not put BepInEx/config back; unpack $cfg_snap into $copy/BepInEx"; rc=1; restored=0; keep_t=1; fi
  tar -czf "$out/saves-after-run.tar.gz" -C "$(dirname "$saves_dir")" "$copy_id" 2>/dev/null
  if tar -xzf "$saves_snap" -C "$t" && mv "$saves_dir" "$t/replaced" && mv "$t/$copy_id" "$saves_dir"; then
    echo "put $copy_name's saves back ($(find "$saves_dir" -type f | wc -l) files; the run's are in saves-after-run.tar.gz, a seed for the next run)"
  else echo "!!! could not put $copy_name's saves back; unpack $saves_snap into $(dirname "$saves_dir")"; rc=1; restored=0; keep_t=1; fi
  [ $keep_t = 1 ] || rm -rf "$t"
  if [ "$(real_hashes)" != "$real_before" ]; then
    echo "!!! THE REAL STEAM SAVES CHANGED during this run. Backup from before: $real_bak"
    diff <(echo "$real_before") <(real_hashes) | head -20; rc=1; restored=0
  else echo "real Steam saves unchanged"; fi
  [ $finished = 1 ] || { [ $rc = 0 ] && rc=1; echo "the run didn't finish"; }
  if [ $restored = 1 ]; then   # never real-steam-saves.bak-*: those are the owner's own saves
    local kind n pruned=0
    for kind in saves config ModdingToolkit; do
      n=$(prune_snapshots "$bk" "$kind" "$copy_name" "$keep_snapshots" "$bk/$kind-$copy_name.bak-$ts.tar.gz")
      pruned=$((pruned + ${n:-0}))
    done
    [ $pruned = 0 ] || echo "pruned $pruned old snapshots of $copy_name (kept $keep_snapshots)"
  fi
  echo "RUNNER RESULT: $([ $rc = 0 ] && echo PASS || echo FAIL) (exit $rc)"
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
if [ -n "$tk" ] && [ $no_tk = 0 ]; then
  tk_snap="$bk/ModdingToolkit-$copy_name.bak-$ts.tar.gz"
  if [ -d "$plugins/ModdingToolkit" ]; then tar -czf "$tk_snap" -C "$plugins" ModdingToolkit || exit 1
  else mkdir -p "$plugins/ModdingToolkit" && tar -czf "$tk_snap" -C "$plugins" ModdingToolkit || exit 1; fi
  rm -f "$plugins/ModdingToolkit"/ModdingToolkit.*
  cp "$tk" "$plugins/ModdingToolkit/ModdingToolkit.dll" || exit 1
  [ -f "${tk%.dll}.xml" ] && cp "${tk%.dll}.xml" "$plugins/ModdingToolkit/"
fi
# deploy <folder> <dll> [file name]. BepInEx's resolver finds a referenced assembly by file name, so a library goes in
# under its assembly name: the Testing kit from the local feed is ModdingToolkit.Testing-<commit>.dll, and under that
# name the self-test's base class doesn't resolve and BepInEx skips the test without a word.
deploy() { deployed+=("$1"); mkdir -p "$plugins/$1" && cp "$2" "$plugins/$1/${3:-$(basename "$2")}"; }
[ -n "$kit" ] && { deploy ModdingToolkit.Testing "$kit" ModdingToolkit.Testing.dll || exit 1; }
deploy "$test_name" "$test_dll" || exit 1
for i in "${!plug_dirs[@]}"; do deploy "${plug_dirs[$i]}" "${plug_dlls[$i]}" || exit 1; done
write_cfg "$config/$guid.cfg" || exit 1
while IFS= read -r entry; do
  [ -n "$entry" ] || continue
  g=${entry%%|*}; lines=${entry#*|}
  printf '%b\n' "$lines" > "$config/$g.cfg" || exit 1
  echo "guest config: $g.cfg"
done <<< "$guests"
for s in "$copy"/*-shots "$copy"/BepInEx/*shots; do [ -d "$s" ] && mv "$s" "$bk/$(basename "$s").old-$ts"; done
if [ -n "${R_SEED:-}" ]; then
  t=$(mktemp -d "$bk/seed.XXXX")
  tar -xzf "$R_SEED" -C "$t" && mv "$saves_dir" "$t/replaced" && mv "$t/$copy_id" "$saves_dir" && rm -rf "$t" || { echo "seeding the saves failed"; exit 1; }
  echo "saves seeded from $(basename "$R_SEED") ($(find "$saves_dir" -type f | wc -l) files; the copy's own go back after the run)"
fi
if [ $no_tk = 1 ]; then echo "toolkit: none (parked for this run)"
else echo "toolkit: $(sha256sum "$plugins/ModdingToolkit/ModdingToolkit.dll" | cut -c1-16)$([ -n "$tk" ] && echo " (--tk)" || echo " (the copy's own)")"; fi
for d in "${deployed[@]}"; do echo "deployed $d: $(sha256sum "$plugins/$d"/*.dll | cut -c1-16)"; done

# ---- 3. run ----
test_plugin=$(plugin_name "$test_dll" "$guid")
echo "test plugin: ${test_plugin:-(name not read; the not-loaded check is off)}"
"$launch" "$copy" "$exe" ${R_ARGS:-} > "$out/launch.log" 2>&1 9>&- &
launcher=$!; start=$(date +%s); result=""; ready_done=0; nvrm_next=$((start + 15))
since=$(date '+%Y-%m-%d %H:%M:%S')
fresh() { [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "$start" ]; }
while true; do
  sleep 3; el=$(( $(date +%s) - start ))
  if fresh; then
    if grep -a -qE 'Could not load \[|Skipping \[|Skipping type \[' "$log"; then
      result="ABORTED: a plugin didn't load: $(grep -a -E 'Could not load \[|Skipping \[|Skipping type \[' "$log" | head -1 | cut -c1-200)"; break; fi
    [ "${R_NO_RESULT:-0}" != 1 ] && grep -a -q "\[$tag\] RESULT" "$log" && { result="RESULT after ${el}s"; break; }
    if [ $ready_done = 0 ] && [ -n "${R_READY_RE:-}" ] && grep -a -qE "$R_READY_RE" "$log"; then
      ready_done=1
      # the ready file: the time, then the ready line (an EOS host's carries its invite code); written whole, then moved in
      [ -n "${R_READY_FILE:-}" ] && { { date +%s; grep -a -m1 -E "$R_READY_RE" "$log"; } > "$R_READY_FILE.tmp"; mv "$R_READY_FILE.tmp" "$R_READY_FILE"; }
      echo "ready line at ${el}s"; fi
    # BepInEx logs "Loading [<name> <version>]" for each plugin it loads, and nothing for one whose type didn't resolve.
    # No such line for the test once the chainloader is done: the test never loaded.
    if [ -n "$test_plugin" ] && [ -z "${loaded_seen:-}" ] && grep -a -q 'Chainloader startup complete' "$log"; then
      if grep -a -qF "Loading [$test_plugin " "$log"; then loaded_seen=1
      else result="ABORTED: the test plugin ($test_plugin) didn't load: no 'Loading [$test_plugin ...]' by the end of the chainloader (a DLL it needs deployed under a name that isn't its assembly name?)"; break; fi
    fi
  fi
  if [ $el -ge "$redirect_wait" ] && ! { fresh && grep -a -q 'saves go to' "$log"; }; then
    result="ABORTED: no 'saves go to' line ${redirect_wait}s after launch (the toolkit didn't load?)"; break; fi
  if [ "$(date +%s)" -ge $nvrm_next ]; then
    nvrm_next=$(( $(date +%s) + 15 ))
    n=$($nvrm_cmd --since "$since" 2>/dev/null | grep -c NVRM)
    [ "${n:-0}" -gt 0 ] && { result="ABORTED: $n NVRM line(s) in the kernel log since the launch (GPU driver fault); ending the game"; break; }
  fi
  if [ "$secs" -gt 0 ] && [ $el -ge "$secs" ]; then result="ran ${secs}s (probe run)"; break; fi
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
case "$result" in ABORTED*) rc=1;; esac
verdict "$out/LogOutput.log" || rc=1
finished=1
exit $rc
