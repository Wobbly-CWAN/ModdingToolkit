#!/usr/bin/env bash
# Unattended ToolkitSelfTest run on a CWAN copy whose saves are redirected into the prefix. Settings: local.env.
# Usage: [COPY=<copy dir>] tests/run-selftest.sh [exe]   exe: "Wobbly Life_EOS.exe" (default) or "Wobbly Life.exe"
# COPY comes from local.env (the main test copy, called realcopy-1 below). For any other copy the whole save folder and BepInEx/config are snapshotted and put
# back, and Playable Area Expansion isn't deployed (NO_PAE=1 skips it on realcopy-1 too).
# 1. builds the toolkit with the DEFAULT build (GameLibs, no -p:WobblyLifeDir: the WobblyLifeDir build adds
#    IgnoresAccessChecksTo and would hide private-access crashes) and refuses a DLL that carries the attribute;
# 2. builds the self-test kit (ModdingToolkit.Testing, default flavour too) and the self-test; backs up the prefix saves and the
#    copy's ModdingToolkit.dll;
# 3. deploys toolkit + kit + self-test + Playable Area Expansion 1.0.0 (if the copy lacks it), parks CheatsProbe;
# 4. starts the game (route A), waits for the RESULT line, closes only the game it started;
# 5. copies log and screenshots to runs/<time>/, then (trap EXIT, also on abort) puts the copy back as it was.
set -u
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$repo/local.env" ] || { echo "Copy $repo/local.env.example to $repo/local.env and fill it in." >&2; exit 1; }
. "$repo/local.env"
ws="$WS"
here="$repo/tests"
copy="${COPY:?set COPY in local.env}"
copy_name=$(basename "$copy")
no_pae=${NO_PAE:-0}; [ "$copy_name" != realcopy-1 ] && no_pae=1
plugins="$copy/BepInEx/plugins"
exe="${1:-Wobbly Life_EOS.exe}"
ll="$STEAM_LIBRARY/steamapps/compatdata/1211020/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames"
steam_saves="$ll/Wobbly Life/Save"
tk_dll="$repo/src/ModdingToolkit/bin/Release/net472/ModdingToolkit.dll"
tk_xml="${tk_dll%.dll}.xml"
st_dll="$here/ToolkitSelfTest/bin/Release/net472/ToolkitSelfTest.dll"
kit_dll="$repo/src/ModdingToolkit.Testing/bin/Release/net472/ModdingToolkit.Testing.dll"
kit_dir="$plugins/ModdingToolkit.Testing"; kit_bak="$WORK/backups/ModdingToolkit.Testing-plugin.bak-$ts"
pae_dll="${PAE_DLL:-$WORK/downloads/pae-v1.0.0/unzipped/PlayableAreaExpansion/PlayableAreaExpansion.dll}"   # the released v1.0.0 DLL
ts=$(date +%Y%m%d-%H%M%S)
out="$WORK/toolkit-selftest/runs/$ts"; mkdir -p "$out" "$WORK/backups"
log="$copy/BepInEx/LogOutput.log"
cfg="$copy/BepInEx/config/cwan.toolkitselftest.cfg"
park="$copy/BepInEx/parked-$ts"
tk_bak="$WORK/backups/ModdingToolkit.dll.bak-$ts"
tk_xml_bak="$WORK/backups/ModdingToolkit.xml.bak-$ts"
launcher=""

# The world the tests play (slot 5 of the copy's own saves). Its Mods folder holds per-world files the tests write,
# including the toolkit's achievements mark, so it's saved before the run and put back after it.
copy_id=$(python3 -I -c 'import json,sys; print(json.load(open(sys.argv[1]))["id"])' "$copy/CWAN/instance.json" 2>/dev/null || true)
slot_mods=""
[ -n "$copy_id" ] && slot_mods=$(ls -d "$ll/Wobbly Life/CWAN/$copy_id/Save"/*/GameSaves/SaveSlot_5 2>/dev/null | head -1)
[ -n "$slot_mods" ] && slot_mods="$slot_mods/Mods"
cwan_backups=""; [ -n "$copy_id" ] && cwan_backups="$ll/Wobbly Life/CWAN/$copy_id/Save/CWAN-backups"
mods_snap="$WORK/backups/SaveSlot_5-Mods.bak-$ts"
full_restore=0; [ "$copy_name" != realcopy-1 ] && [ -n "$copy_id" ] && full_restore=1
saves_dir="$ll/Wobbly Life/CWAN/$copy_id"
saves_snap="$WORK/backups/saves-$copy_name.bak-$ts.tar.gz"
cfg_snap="$WORK/backups/config-$copy_name.bak-$ts.tar.gz"

# ---- restore: runs on every exit, so an aborted run leaves the copy as it was ----
did_tk=0; had_tk=0; parked=0; did_pae=0; did_st=0; had_cfg=0; pae_cfg_new=0; did_kit=0
restore() {
  trap - EXIT
  if [ -n "$launcher" ] && kill -0 "$launcher" 2>/dev/null; then
    # shellcheck disable=SC2046  # pids, one per word
    signal_copy_game TERM "$copy" $(game_pids "$copy")
    for i in $(seq 1 30); do kill -0 "$launcher" 2>/dev/null || break; sleep 2; done
  fi
  if [ $did_tk = 1 ]; then
    if [ $had_tk = 1 ]; then cp "$tk_bak" "$plugins/ModdingToolkit/ModdingToolkit.dll" && echo "restored the copy's original ModdingToolkit.dll"
    else rm -f "$plugins/ModdingToolkit/ModdingToolkit.dll"; fi
    if [ -f "$tk_xml_bak" ]; then cp "$tk_xml_bak" "$plugins/ModdingToolkit/ModdingToolkit.xml"; else rm -f "$plugins/ModdingToolkit/ModdingToolkit.xml"; fi
  fi
  if [ $did_st = 1 ]; then cp -r "$plugins/ToolkitSelfTest" "$WORK/backups/ToolkitSelfTest-plugin.bak-$ts" 2>/dev/null; rm -rf "$plugins/ToolkitSelfTest"; fi
  if [ $did_kit = 1 ]; then
    rm -rf "$kit_dir"
    [ -d "$kit_bak" ] && cp -r "$kit_bak" "$kit_dir" && echo "put the copy's own ModdingToolkit.Testing folder back"
  fi
  if [ $did_pae = 1 ]; then
    cp -r "$plugins/PlayableAreaExpansion" "$WORK/backups/PlayableAreaExpansion-plugin.bak-$ts" 2>/dev/null; rm -rf "$plugins/PlayableAreaExpansion"
    if [ $pae_cfg_new = 1 ] && [ -f "$copy/BepInEx/config/cwan.playableareaexpansion.cfg" ]; then
      cp "$copy/BepInEx/config/cwan.playableareaexpansion.cfg" "$WORK/backups/cwan.playableareaexpansion.cfg.bak-$ts"
      rm -f "$copy/BepInEx/config/cwan.playableareaexpansion.cfg"
    fi
    echo "removed Playable Area Expansion (deployed for this run only)"
  fi
  if [ $parked = 1 ] && [ -d "$park/CheatsProbe" ]; then
    mv "$park/CheatsProbe" "$plugins/CheatsProbe" && rmdir "$park" && echo "restored the CheatsProbe plugin folder"
  fi
  [ -f "$cfg" ] && sed -i 's/^Auto = true/Auto = false/' "$cfg"
  if [ -n "$slot_mods" ] && [ -d "$mods_snap" ]; then
    [ -d "$slot_mods" ] && mv "$slot_mods" "$out/SaveSlot_5-Mods-after-run"
    cp -r "$mods_snap/Mods" "$slot_mods" 2>/dev/null || mkdir -p "$slot_mods"
    echo "put slot 5's Mods folder back (the run's version is in $out/SaveSlot_5-Mods-after-run)"
  fi
  if [ -n "$cwan_backups" ] && [ -d "$cwan_backups" ]; then
    for b in "$cwan_backups"/*; do
      [ -e "$b" ] || continue
      grep -qxF "$(basename "$b")" "$out/cwan-backups-before.txt" 2>/dev/null && continue
      mkdir -p "$out/cwan-backups-made"; mv "$b" "$out/cwan-backups-made/" && echo "moved the run's save backup $(basename "$b") into $out/cwan-backups-made"
    done
  fi
  if [ $full_restore = 1 ] && [ -f "$saves_snap" ] && [ -f "$cfg_snap" ]; then
    tar -czf "$out/saves-after-run.tar.gz" -C "$(dirname "$saves_dir")" "$copy_id" 2>/dev/null
    tar -czf "$out/config-after-run.tar.gz" -C "$copy/BepInEx" config 2>/dev/null
    t=$(mktemp -d /dev/shm/tk-restore.XXXX)
    tar -xzf "$saves_snap" -C "$t" && mv "$saves_dir" "$t/replaced" && mv "$t/$copy_id" "$saves_dir" && rm -rf "$t" && echo "put $copy_name's save folder back ($(find "$saves_dir" -type f | wc -l) files; the run's version is in $out/saves-after-run.tar.gz)"
    t=$(mktemp -d /dev/shm/tk-restore.XXXX)
    tar -xzf "$cfg_snap" -C "$t" && mv "$copy/BepInEx/config" "$t/replaced" && mv "$t/config" "$copy/BepInEx/config" && rm -rf "$t" && echo "put $copy_name's BepInEx/config back"
  fi
  echo "out: $out"
}
trap restore EXIT

if [ $full_restore = 1 ]; then
  tar -czf "$saves_snap" -C "$(dirname "$saves_dir")" "$copy_id" || { echo "save snapshot failed" >&2; exit 1; }
  tar -czf "$cfg_snap" -C "$copy/BepInEx" config || { echo "config snapshot failed" >&2; exit 1; }
  echo "$copy_name: saves ($(tar -tzf "$saves_snap" | grep -c -v '/$') files) and config snapshotted"
fi
# Snapshot slot 5's Mods folder and list the existing CWAN-backups, so restore() can undo what the run writes.
if [ -n "$slot_mods" ]; then
  mkdir -p "$mods_snap"; [ -d "$slot_mods" ] && cp -r "$slot_mods" "$mods_snap/Mods"
  echo "slot 5's Mods folder saved: $mods_snap"
else
  echo "WARNING: slot 5 of $copy_name not found; its Mods folder won't be put back" >&2
fi
[ -n "$cwan_backups" ] && ls "$cwan_backups" 2>/dev/null > "$out/cwan-backups-before.txt"

game_name="Wobbly Life"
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
running=$(game_pids "")
if [ -n "$running" ]; then echo "A Wobbly Life exe is already running (pids $running); not starting (shared prefix)." >&2; exit 1; fi

# ---- 1. build the toolkit, default flavour only ----
(cd "$repo" && dotnet build -c Release) > "$out/build-toolkit.log" 2>&1 || { echo "Toolkit build failed, see $out/build-toolkit.log" >&2; exit 1; }
[ -f "$tk_dll" ] || { echo "Toolkit DLL missing: $tk_dll" >&2; exit 1; }
n=$(DOTNET_ROLL_FORWARD=Major ~/.dotnet/tools/ilspycmd "$tk_dll" 2>/dev/null | grep -c IgnoresAccessChecksTo)
if [ "${n:-1}" != "0" ]; then echo "ModdingToolkit.dll carries IgnoresAccessChecksTo ($n hits): not the default GameLibs build. Refusing." >&2; exit 1; fi
echo "toolkit built (default flavour, no IgnoresAccessChecksTo): $(sha256sum "$tk_dll" | cut -c1-16)"

# ---- 2. build the self-test kit (default flavour, as the toolkit) and the self-test against both ----
(cd "$repo" && dotnet build src/ModdingToolkit.Testing -c Release) > "$out/build-kit.log" 2>&1 || { echo "Kit build failed, see $out/build-kit.log" >&2; exit 1; }
[ -f "$kit_dll" ] || { echo "Kit DLL missing: $kit_dll" >&2; exit 1; }
if grep -a -q IgnoresAccessChecksTo "$kit_dll"; then echo "ModdingToolkit.Testing.dll carries IgnoresAccessChecksTo: not the default build. Refusing." >&2; exit 1; fi
(cd "$here" && dotnet build ToolkitSelfTest -c Release -p:WobblyLifeDir="$GAME_REF_COPY") > "$out/build-selftest.log" 2>&1 || { echo "Self-test build failed, see $out/build-selftest.log" >&2; exit 1; }
[ -f "$st_dll" ] || { echo "Self-test DLL missing: $st_dll" >&2; exit 1; }
[ -f "$pae_dll" ] || { echo "Playable Area Expansion DLL not found: $pae_dll" >&2; exit 1; }

hashes() { (cd "$steam_saves" && find . -type f -print0 | sort -z | xargs -0 sha256sum); }
bak="$WORK/backups/prefix-wobbly-locallow.bak-$ts.tar.gz"
tar -czf "$bak" -C "$ll" "Wobbly Life" || { echo "Backup failed" >&2; exit 1; }
echo "prefix saves backed up: $bak ($(tar -tzf "$bak" | grep -c -v '/$') files)"
hashes > "$out/steam-saves-before.sha256"

# ---- 3. deploy ----
mkdir -p "$plugins/ModdingToolkit"
if [ -f "$plugins/ModdingToolkit/ModdingToolkit.dll" ]; then
  cp "$plugins/ModdingToolkit/ModdingToolkit.dll" "$tk_bak" || { echo "Toolkit backup failed" >&2; exit 1; }
  had_tk=1; echo "copy's ModdingToolkit.dll backed up: $tk_bak"
fi
[ -f "$plugins/ModdingToolkit/ModdingToolkit.xml" ] && cp "$plugins/ModdingToolkit/ModdingToolkit.xml" "$tk_xml_bak"
did_tk=1
cp "$tk_dll" "$plugins/ModdingToolkit/ModdingToolkit.dll"
cp "$tk_xml" "$plugins/ModdingToolkit/ModdingToolkit.xml" 2>/dev/null

if [ -d "$plugins/CheatsProbe" ]; then mkdir -p "$park" && mv "$plugins/CheatsProbe" "$park/CheatsProbe" && parked=1 && echo "CheatsProbe parked in $park"; fi

# The self-test defaults to Auto = false (hands-on); turn it on for this run only.
if [ -f "$cfg" ]; then had_cfg=1; cp "$cfg" "$WORK/backups/cwan.toolkitselftest.cfg.bak-$ts"; sed -i 's/^Auto = false/Auto = true/' "$cfg"
else mkdir -p "$(dirname "$cfg")"; printf '[SelfTest]\nAuto = true\n' > "$cfg"; fi
did_st=1
mkdir -p "$plugins/ToolkitSelfTest"
cp "$st_dll" "$plugins/ToolkitSelfTest/"
# The kit goes in under its assembly name, or BepInEx can't resolve the self-test's base class and skips it silently.
if [ -d "$kit_dir" ]; then cp -r "$kit_dir" "$kit_bak" || { echo "Kit folder backup failed" >&2; exit 1; }; fi
did_kit=1
rm -rf "$kit_dir"; mkdir -p "$kit_dir"
cp "$kit_dll" "$kit_dir/ModdingToolkit.Testing.dll"

pae_present=0
[ -e "$plugins/PlayableAreaExpansion/PlayableAreaExpansion.dll" ] && pae_present=1
if [ $pae_present = 0 ] && [ $no_pae = 0 ]; then
  [ -f "$copy/BepInEx/config/cwan.playableareaexpansion.cfg" ] || pae_cfg_new=1
  mkdir -p "$plugins/PlayableAreaExpansion"; did_pae=1
  cp "$pae_dll" "$plugins/PlayableAreaExpansion/"
fi
if [ -d "$copy/ToolkitSelfTest-shots" ]; then mv "$copy/ToolkitSelfTest-shots" "$WORK/backups/ToolkitSelfTest-shots.old-$ts"; fi
echo "deployed: toolkit $(sha256sum "$tk_dll" | cut -c1-16), kit $(sha256sum "$kit_dll" | cut -c1-16), self-test $(sha256sum "$st_dll" | cut -c1-16), PAE $(sha256sum "$pae_dll" | cut -c1-16) (already in the copy: $pae_present)"

# ---- 4. run ----
"$repo/tools/launch-proton.sh" "$copy" "$exe" > "$out/launch.log" 2>&1 &
launcher=$!; start=$(date +%s); result=""
while kill -0 $launcher 2>/dev/null && [ $(( $(date +%s)-start )) -lt 1200 ]; do
  sleep 5
  # Guard: no save redirect means the toolkit didn't load, and the game would write the real Steam saves.
  if [ $(( $(date +%s)-start )) -ge 90 ] && ! { [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "$start" ] && grep -q 'saves go to' "$log"; }; then
    echo "ABORT: no 'saves go to' line 90 s after launch (the toolkit didn't load?); closing the game before it saves" >&2
    # shellcheck disable=SC2046  # pids, one per word
    signal_copy_game TERM "$copy" $(game_pids "$copy")
    result="ABORTED: no save redirect"; break
  fi
  if [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "$start" ] && grep -q '\[selftest\] RESULT' "$log"; then
    result="after $(( $(date +%s)-start ))s"; break
  fi
done
echo "self-test result: ${result:-none within $(( $(date +%s)-start ))s}"
# The self-test quits the game itself; give it time, then close only the exe from this copy.
for i in $(seq 1 30); do kill -0 $launcher 2>/dev/null || break; sleep 2; done
if kill -0 $launcher 2>/dev/null; then
  echo "game still running; closing the copy's exe"
  # shellcheck disable=SC2046  # pids, one per word
  signal_copy_game TERM "$copy" $(game_pids "$copy")
  for i in $(seq 1 30); do kill -0 $launcher 2>/dev/null || break; sleep 2; done
fi
wait $launcher 2>/dev/null; launcher=""

# ---- 5. collect ----
cp "$log" "$out/LogOutput.log" 2>/dev/null
cp -r "$copy/ToolkitSelfTest-shots" "$out/shots" 2>/dev/null
cp "$ll/Wobbly Life/Player.log" "$out/Player.log" 2>/dev/null
hashes > "$out/steam-saves-after.sha256"
saves_ok=1
diff -q "$out/steam-saves-before.sha256" "$out/steam-saves-after.sha256" >/dev/null && echo "Steam saves: unchanged" || { echo "Steam saves: CHANGED"; saves_ok=0; }
grep -oE '\[selftest\] (PASS|FAIL|SKIP)' "$out/LogOutput.log" | sort | uniq -c
grep -E '\[selftest\] (FAIL|RESULT)' "$out/LogOutput.log" | head -40
echo "--- Playable Area Expansion (a released build) beside the toolkit ---"
banner=$(grep -E "Loading \[Playable Area Expansion [0-9.]+\]" "$out/LogOutput.log" | head -1)
echo "banner: ${banner:-NOT FOUND}"
pae_off=$(grep -E ":Playable Area Expansion\].*border stays vanilla" "$out/LogOutput.log" | head -1)   # PAE's own logger, not the self-test's check names
echo "PAE switched itself off: ${pae_off:-no}"
pae_bad=$(grep -E "MissingMethodException|TypeLoadException|MissingFieldException|MethodAccessException|FieldAccessException" "$out/LogOutput.log" | grep -iE "PlayableAreaExpansion|Playable Area" )
echo "PAE load exceptions: ${pae_bad:-none}"
any_bad=$(grep -cE "MissingMethodException|TypeLoadException|MissingFieldException|MethodAccessException|FieldAccessException" "$out/LogOutput.log")
echo "same exceptions anywhere in the log: $any_bad"
echo "PAE RESULT SUMMARY: banner=$([ -n "$banner" ] && echo yes || echo NO) load-exceptions=$([ -z "$pae_bad" ] && echo none || echo PRESENT) switched-off=$([ -z "$pae_off" ] && echo no || echo YES)" | tee "$out/pae-summary.txt"

# Exit 1 unless the self-test passed, the real Steam saves are unchanged and (when PAE ran) PAE loaded and stayed on.
rc=0
grep -q '\[selftest\] RESULT PASS' "$out/LogOutput.log" 2>/dev/null || { echo "FAILED: no RESULT PASS line"; rc=1; }
[ $saves_ok = 1 ] || { echo "FAILED: the real Steam saves changed (backup: $out)"; rc=1; }
if [ $no_pae = 0 ]; then
  { [ -n "$banner" ] && [ -z "$pae_bad" ] && [ -z "$pae_off" ]; } || { echo "FAILED: Playable Area Expansion didn't load cleanly beside the toolkit"; rc=1; }
fi
exit $rc
