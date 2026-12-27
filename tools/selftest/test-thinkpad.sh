#!/usr/bin/env bash
# Offline test of the ThinkPad backend: no ThinkPad, no game, no Proton. A fake ssh runs the remote commands on this PC with
# a fake home, and a fake launcher plays the game. Needs bwrap, systemd --user and a running Steam client (as the real one).
# Usage: test-thinkpad.sh [scenario ...]   (VERBOSE=1 prints each run)
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
B=${TP_TEST_DIR:-$HOME/.cache}; T=$(mktemp -d "$B/tp-test.XXXXXX")     # not /tmp: the sandbox swaps /tmp
unit="wobbly-selftest-fake-$$"
trap 'systemctl --user stop "$unit" 2>/dev/null; rm -rf "${T:?}"' EXIT
H="$T/home"; S="$H/.local/share/Steam"; A=1211020
mkdir -p "$T/repo/tools/selftest/lib" "$T/repo/tools/selftest/thinkpad" "$T/work" "$T/desk/common/Wobbly Life" "$T/loader/BepInEx/core" "$T/loader/BepInEx/config"
cp "$here"/lib/* "$T/repo/tools/selftest/lib/"; cp "$here"/thinkpad/* "$T/repo/tools/selftest/thinkpad/"
printf 'WORK="%s/work"\nSTEAM_LIBRARY="%s/none"\nCOPY="%s/loader"\n' "$T" "$T" "$T" > "$T/repo/local.env"
touch "$T/loader"/{winhttp.dll,doorstop_config.ini} "$T/loader/BepInEx/core/BepInEx.dll" "$T/loader/BepInEx/config/BepInEx.cfg"
mkdir -p "$S/steamapps/common/Wobbly Life" "$S/steamapps/common/SteamLinuxRuntime_4/var" "$S/steamapps/common/Proton - Experimental" "$S/config" "$S/logs" \
  "$S/steamapps/compatdata/$A/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames/Wobbly Life/Save/1" "$H/wobbly-playtest"
echo owner > "$S/steamapps/compatdata/$A/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames/Wobbly Life/Save/1/a.sav"; echo keep > "$H/wobbly-playtest/x"
printf '\t"StateFlags"\t\t"4"\n\t"buildid"\t\t"111"\n' | tee "$S/steamapps/appmanifest_$A.acf" > "$T/desk/appmanifest_$A.acf"
echo V_1.2 | tee "$S/steamapps/common/Wobbly Life/version.txt" > "$T/desk/common/Wobbly Life/version.txt"
touch "$S/steamapps/common/Wobbly Life/Wobbly Life.exe" "$S/steamapps/common/Proton - Experimental"/{proton,dist.lock} "$S/steamapps/common/SteamLinuxRuntime_4"/{VERSIONS.txt,_v2-entry-point}
chmod +x "$S/steamapps/common/SteamLinuxRuntime_4/_v2-entry-point"
printf 'MZ test \x01\x00\x0bcwan.mytest\x07My Test\x031.0\x00\x00 x' > "$T/MyTest.dll"; echo tk > "$T/tk.dll"; echo mod > "$T/MyMod.dll"
printf '#!/bin/bash\nshift; export HOME="%s"; cd "$HOME"; exec bash -c "$*"\n' "$H" > "$T/ssh"; chmod +x "$T/ssh"
cat > "$T/launch" <<'L'
#!/bin/bash
copy=$1; log="$copy/BepInEx/LogOutput.log"; mode=$(cat "$HOME/mode")
( exec -a "Z:\\x\\tp-latest\\Wobbly TpFake.exe" sleep 60 ) & g=$!
echo x > /tmp/scratch-file; echo x 2>/dev/null > "$HOME/leak.txt" && echo LEAKED
{ echo "saves go to X"; echo "Loading [My Test 1.0]"; echo "Chainloader startup complete"; } > "$log"
[ -f "$copy/BepInEx/plugins/MyMod/MyMod.dll" ] || echo "[selftest] FAIL no MyMod" >> "$log"
: > "$TP_ROOT/work/fake-up"   # the run is up (work/ is new for every run): what owner-starts and group-term wait for
case $mode in pass) echo "[selftest] PASS a" >> "$log"; echo "[selftest] RESULT PASS: 1 passed" >> "$log"; sleep 4; kill $g;; hang) wait $g;; esac
L
# other sessions' files beside the runner's folder, under names it uses itself too: none may change
for d in cache work out tmp stage; do mkdir -p "$H/wobbly-testing/$d"; echo theirs > "$H/wobbly-testing/$d/x"; done; echo theirs > "$H/wobbly-testing/go.sh"
state() { (cd "$H" && find . -path ./wobbly-testing/.cwan -prune -o -type f -print | grep -vE '^\./(mode|wobbly-testing/PAUSE)$' | sort | xargs -d '\n' sha256sum); }
fails=0
case_() {   # case_ <name> <expected exit> <regex in the output> [ENV=...]
  local n=$1 want=$2 re=$3 rc o; shift 3; [ ${#only[@]} = 0 ] || [[ " ${only[*]} " == *" $n "* ]] || return 0
  o=$(env "$@" TP_SSH_CMD="$T/ssh" TP_SSH=fake TP_DESKTOP_MANIFEST="$T/desk/appmanifest_$A.acf" TP_LAUNCH="$T/launch" TP_REFLINK=auto TP_SKIP_SESSION=1 TP_MIN_FREE_GB=${MINF:-1} \
    TP_UNIT="$unit" TP_GAME_NAME="Wobbly TpFake" R_GAME_NAME="Wobbly TpFake" R_TP_LOCK="$T/lock" TP_POLL=2 R_OUT="$T/out-$n" R_TEST="$T/MyTest.dll" R_TK="$T/tk.dll" R_KIT=none R_GUID=cwan.mytest \
    R_EXE="Wobbly Life.exe" R_PLUGINS="MyMod=$T/MyMod.dll" R_TIMEOUT=${TMO:-60} R_CFG=$'Mode = a\nB = "q"' R_REDIRECT_WAIT=30 bash "$T/repo/tools/selftest/lib/thinkpad.sh" 2>&1); rc=$?
  [ "${VERBOSE:-0}" = 1 ] && echo "$o"
  local why=""; [ $rc = "$want" ] || why="exit $rc, not $want"; grep -qE -- "$re" <<<"$o" || why="$why; no '$re'"
  [ "$(state)" = "$base" ] || why="$why; files outside wobbly-testing/.cwan changed"
  grep -q LEAKED "$T/out-$n/launch.log" 2>/dev/null && why="$why; leaked"
  [ ! -e "$H/wobbly-testing/.cwan/stage" ] && [ ! -e "$H/wobbly-testing/.cwan/work" ] || why="$why; not cleaned"
  flock -n "$T/lock" true || why="$why; the lock is still held"
  [ -z "$why" ] && echo "ok   $n" || { echo "FAIL $n: $why"; [ "${VERBOSE:-0}" = 1 ] || tail -25 <<<"$o"; fails=1; }
}
only=("$@")
echo '    "WantsOfflineMode"		"1"' > "$S/config/loginusers.vdf"; echo '[t] [Logged Off, 0, 0] x' > "$S/logs/connection_log.txt"; echo pass > "$H/mode"
base=$(state)
case_ pass 0 'THINKPAD RESULT: PASS'
case_ pass-again 0 'unchanged \(1 files\)'
echo hang > "$H/mode"; TMO=12 case_ hang 1 'no RESULT line within 12s'
echo pass > "$H/mode"
MINF=99999 case_ disk-floor 2 'the floor is'
mkdir -p "$H/wobbly-testing"; touch "$H/wobbly-testing/PAUSE"; case_ pause 2 'paused'; rm -f "$H/wobbly-testing/PAUSE"
echo '[t] [Logged On, 4, 3] x' > "$S/logs/connection_log.txt"; base=$(state); case_ online 2 'logged on'
echo '[t] [Logged Off, 0, 0] x' > "$S/logs/connection_log.txt"; base=$(state)
sed -i s/111/110/ "$S/steamapps/appmanifest_$A.acf"; base=$(state); case_ old-build 2 'only the latest'
sed -i s/110/111/ "$S/steamapps/appmanifest_$A.acf"; base=$(state)
( exec -a 'Z:\owner\game\Wobbly TpFake.exe' sleep 40 ) & op=$!; sleep 0.3; case_ owner-playing 2 'owner is playing'; kill $op; wait $op 2>/dev/null
( exec 8> "$T/lock"; flock 8; exec sleep 5 ) & sleep 0.3; o=$(TP_SSH=fake R_OUT="$T/o" R_TEST="$T/MyTest.dll" R_TK="$T/tk.dll" R_TP_LOCK="$T/lock" TP_DESKTOP_MANIFEST="$T/desk/appmanifest_$A.acf" bash "$T/repo/tools/selftest/lib/thinkpad.sh" 2>&1); grep -q 'another run holds' <<<"$o" && echo "ok   lock-held" || { echo "FAIL lock-held: $o"; fails=1; }; wait
# a signal to the backend alone while it waits for the lock ends it and its flock (which would otherwise stay in line)
if [ ${#only[@]} = 0 ] || [[ " ${only[*]} " == *" lock-wait-signal "* ]]; then
  for sig in TERM INT HUP; do
    ( exec 8> "$T/lock"; flock 8; exec sleep 60 ) & h=$!; while flock -n "$T/lock" true; do sleep 0.1; done
    # env --default-signal: a background job starts with INT ignored, which no trap can undo
    env --default-signal=INT TP_SSH=fake R_OUT="$T/o" R_TEST="$T/MyTest.dll" R_TK="$T/tk.dll" R_TP_LOCK="$T/lock" R_LOCK_WAIT=60 TP_DESKTOP_MANIFEST="$T/desk/appmanifest_$A.acf" bash "$T/repo/tools/selftest/lib/thinkpad.sh" > "$T/sig.txt" 2>&1 & p=$!
    f=""; for _ in $(seq 1 100); do f=$(pgrep -P $p -f '^flock -w [0-9]+ 9$') && break; sleep 0.1; done
    why=""; [ -n "$f" ] || why=" it never waited;"
    kill -$sig $p; for _ in $(seq 1 30); do kill -0 $p 2>/dev/null || break; sleep 0.1; done
    kill -0 $p 2>/dev/null && why="$why the script didn't end;"
    [ -n "$f" ] && kill -0 $f 2>/dev/null && why="$why its flock is still waiting;"
    kill $p $f 2>/dev/null; wait $p 2>/dev/null; kill $h; wait $h 2>/dev/null
    if [ -z "$why" ]; then echo "ok   lock-wait-signal-$sig"; else echo "FAIL lock-wait-signal-$sig:$why"; tail -20 "$T/sig.txt"; fails=1; fi
  done
fi
# the owner starts the game in the middle of a test
if [ ${#only[@]} = 0 ] || [[ " ${only[*]} " == *" owner-starts "* ]]; then
  echo hang > "$H/mode"   # their game starts once ours is up, and stays until the case is over
  ( end=$((SECONDS + 180)); until [ -e "$H/wobbly-testing/.cwan/work/fake-up" ]; do [ $SECONDS -lt $end ] || exit 0; sleep 0.2; done
    exec -a 'Z:\owner\game\Wobbly TpFake.exe' sleep 120 ) & op=$!
  case_ owner-starts 1 'the owner started Wobbly Life'; kill $op 2>/dev/null; wait $op 2>/dev/null
fi
# TERM to the whole group in the middle: the lock stays held until the ThinkPad is clean
echo hang > "$H/mode"
if [ ${#only[@]} = 0 ] || [[ " ${only[*]} " == *" group-term "* ]]; then
  setsid env TP_SSH_CMD="$T/ssh" TP_SSH=fake TP_DESKTOP_MANIFEST="$T/desk/appmanifest_$A.acf" TP_LAUNCH="$T/launch" TP_REFLINK=auto TP_SKIP_SESSION=1 TP_MIN_FREE_GB=1 TP_UNIT="$unit" TP_GAME_NAME="Wobbly TpFake" \
    R_GAME_NAME="Wobbly TpFake" R_TP_LOCK="$T/lock" TP_POLL=2 R_OUT="$T/out-term" R_TEST="$T/MyTest.dll" R_TK="$T/tk.dll" R_KIT=none R_GUID=cwan.mytest R_EXE="Wobbly Life.exe" R_PLUGINS="MyMod=$T/MyMod.dll" R_TIMEOUT=60 bash "$T/repo/tools/selftest/lib/thinkpad.sh" > "$T/term.txt" 2>&1 & p=$!
  # TERM only once the fake run is up: how long that takes depends on how busy this PC is
  end=$((SECONDS + 180)); up=0
  while [ $SECONDS -lt $end ] && kill -0 $p 2>/dev/null; do [ -e "$H/wobbly-testing/.cwan/work/fake-up" ] && { up=1; break; }; sleep 0.2; done
  kill -TERM -- -$p 2>/dev/null; early=0
  while kill -0 $p 2>/dev/null; do flock -n "$T/lock" true && [ -e "$H/wobbly-testing/.cwan/work" ] && early=1; sleep 0.3; done
  if [ $up = 1 ] && [ $early = 0 ] && [ ! -e "$H/wobbly-testing/.cwan/work" ] && flock -n "$T/lock" true && grep -q 'RESULT: FAIL' "$T/term.txt" && ! systemctl --user -q is-active "$unit"; then echo "ok   group-term"; else echo "FAIL group-term (up=$up early=$early)"; tail -20 "$T/term.txt"; fails=1; fi
fi
[ $fails = 0 ] && echo "all ok"; exit $fails
