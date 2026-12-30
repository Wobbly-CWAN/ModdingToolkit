#!/usr/bin/env bash
# Offline test of tools/selftest/run.sh: no game, no Proton, nothing outside a temp folder. A fake copy, a fake prefix
# and a fake launcher that starts a process whose argv[0] looks like the copy's game exe, then writes the log lines a
# scenario needs. The fake processes are named "Wobbly Fake-<pid>-" (FAKE_GAME), so other sessions' runners never see them and a
# real game running elsewhere doesn't get in the way. After each scenario it checks the exit code and that plugins, config, the copy's saves and the real
# saves are exactly as before. Run it after any change to run.sh.
# Usage: tools/selftest/test-runner.sh
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
T=$(mktemp -d /tmp/selftest-runner-test.XXXX) || exit 1
export FAKE_GAME="Wobbly Fake-$$-"
trap 'pkill -f "$FAKE_GAME" 2>/dev/null; rm -rf "$T"' EXIT
mkdir -p "$T/repo/tools/selftest" "$T/work"
cp "$here/run.sh" "$T/repo/tools/selftest/run.sh"
LL="$T/steam/steamapps/compatdata/1211020/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames/Wobbly Life"
C="$T/fakecopy"
mkdir -p "$LL/Save/SaveSlot_1" "$LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5" "$C/BepInEx/plugins/ModdingToolkit" "$C/BepInEx/plugins/SomeMod" "$C/BepInEx/config" "$C/CWAN"
echo real > "$LL/Save/SaveSlot_1/a.sav"
echo slot > "$LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5/b.sav"
echo own-tk > "$C/BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll"
echo some > "$C/BepInEx/plugins/SomeMod/SomeMod.dll"; echo loose > "$C/BepInEx/plugins/Loose.dll"
printf '[A]\nB = 1\n' > "$C/BepInEx/config/some.cfg"
echo '{"id": "fakeid"}' > "$C/CWAN/instance.json"; touch "$C/Wobbly Life_EOS.exe" "$C/Wobbly Life.exe"
printf 'MZ test \x01\x00\x0bcwan.mytest\x07My Test\x031.0 x' > "$T/MyTest.dll"; echo mod > "$T/MyMod.dll"; echo new-tk > "$T/tk.dll"; printf 'x IgnoresAccessChecksToAttribute x' > "$T/bad-tk.dll"
cat > "$T/repo/local.env" <<EOF
WORK="$T/work"
STEAM_LIBRARY="$T/steam"
COPY="$C"
EOF
# The fake launcher. MODE: pass | fail | noredirect | loadfail | hang | dirty | crash | notloaded
# KIT_CHECK=1: the fake game fails unless the Testing kit went in as ModdingToolkit.Testing.dll.
# NO_TK_CHECK=1: the fake game fails unless no toolkit and no kit are installed (TK=none KIT=none).
# GUEST_CHECK=1: the fake game fails unless GUEST_CFG wrote cwan.guest.cfg with "Mode = b" on its own line.
cat > "$T/launch" <<'EOF'
#!/bin/bash
copy=$1; log="$copy/BepInEx/LogOutput.log"
( exec -a "Z:\\fake\\fakecopy\\${FAKE_GAME}_EOS.exe" sleep 313 ) &
g=$!
sleep 1; : > "$log"
echo "[Info: BepInEx] Loading [Some Plugin 1.0]" >> "$log"
case "$MODE" in loadfail) echo "[Error: BepInEx] Could not load [My Mod 1.0] because it has missing dependencies" >> "$log"; wait $g; exit;; esac
[ "$MODE" != noredirect ] && echo "[Info: ModdingToolkit] saves go to X" >> "$log"
# the test plugin loading (not when its type didn't resolve), then the end of the chainloader
[ "$MODE" != notloaded ] && echo "[Info   :   BepInEx] Loading [My Test 1.0]" >> "$log"
[ "$MODE" != noredirect ] && echo "[Message:   BepInEx] Chainloader startup complete" >> "$log"
[ "${KIT_CHECK:-}" = 1 ] && [ ! -f "$copy/BepInEx/plugins/ModdingToolkit.Testing/ModdingToolkit.Testing.dll" ] && MODE=fail
[ "${GUEST_CHECK:-}" = 1 ] && ! grep -qx 'Mode = b' "$copy/BepInEx/config/cwan.guest.cfg" 2>/dev/null && MODE=fail
[ "${NO_TK_CHECK:-}" = 1 ] && { [ -e "$copy/BepInEx/plugins/ModdingToolkit" ] || [ -e "$copy/BepInEx/plugins/ModdingToolkit.Testing" ]; } && MODE=fail
echo "x" > "$FAKE_LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5/b.sav"; echo new > "$FAKE_LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5/new.sav"
echo "changed = 1" >> "$copy/BepInEx/config/some.cfg"; mkdir -p "$copy/MyTest-shots"; echo png > "$copy/MyTest-shots/01.png"
[ "$MODE" = dirty ] && echo hacked > "$FAKE_LL/Save/SaveSlot_1/a.sav"
# BREAK=config|ModdingToolkit|saves: that snapshot is spoiled, so putting it back fails
[ -n "${BREAK:-}" ] && for f in "$(dirname "$copy")"/work/backups/"$BREAK"-*; do echo junk > "$f"; done
case "$MODE" in noredirect|hang|notloaded) wait $g; exit;; crash) sleep 1; kill $g; exit;; esac
sleep 1
[ "$MODE" = fail ] && echo "[Info: MyTest] [selftest] RESULT FAIL: 3 passed, 1 failed, 0 skipped" >> "$log" || echo "[Info: MyTest] [selftest] RESULT PASS: 4 passed, 0 failed, 0 skipped" >> "$log"
echo "[Info: X] border stays vanilla" >> "$log"
sleep 2; kill $g
EOF
chmod +x "$T/launch"
state() { (cd "$C" && find BepInEx/plugins BepInEx/config -type f | sort | xargs sha256sum; ls -d BepInEx/parked-* *-shots 2>/dev/null); (cd "$LL" && find Save CWAN -type f | sort | xargs sha256sum); }
before=$(state)
pass=0; fail=0
run() {   # run <name> <want exit> <env...>
  local name=$1 want=$2; shift 2
  local o; o=$(cd "$T" && env GAME_NAME="$FAKE_GAME" LOCK="$T/lock" LAUNCH="$T/launch" FAKE_LL="$LL" REDIRECT_WAIT=6 TIMEOUT=12 "$@" bash "$T/repo/tools/selftest/run.sh" cwan.mytest "$T/MyTest.dll" 2>&1); local rc=$?
  local ok=1 why=""
  if [ "$name" = dirty ]; then   # the runner reports a changed real save but leaves it (the backup is the remedy)
    grep -q hacked "$LL/Save/SaveSlot_1/a.sav" || { ok=0; why="the fake game didn't write the real save"; }
    echo "$o" | grep -q 'THE REAL STEAM SAVES CHANGED' || { ok=0; why="$why; no warning"; }
    echo real > "$LL/Save/SaveSlot_1/a.sav"
  fi
  if [[ "$name" == broken-* ]]; then   # a restore that fails is loud and fails a run that otherwise passed
    echo "$o" | grep -q '^!!! could not put' || { ok=0; why="no '!!! could not put' line"; }
    echo "$o" | grep -q '^exit 1$' || { ok=0; why="$why; no 'exit 1' at the end"; }
    rm -rf "$C" "$LL"; cp -a "$T/keep-copy" "$C"; cp -a "$T/keep-ll" "$LL"
  fi
  [ "$name" = notloaded ] && { echo "$o" | grep -q "didn't load" || { ok=0; why="no 'didn't load' abort"; }; }
  local now; now=$(state)
  [ "$rc" = "$want" ] || { ok=0; why="$why; exit $rc, wanted $want"; }
  [ "$now" = "$before" ] || { ok=0; why="$why; the tree changed: $(diff <(echo "$before") <(echo "$now") | head -4 | tr '\n' ' ')"; }
  if [ $ok = 1 ]; then pass=$((pass+1)); echo "ok   $name (exit $rc)"; else fail=$((fail+1)); echo "FAIL $name: $why"; echo "$o" | sed 's/^/     | /' | tail -25; fi
  [ -n "${VERBOSE:-}" ] && echo "$o" | sed 's/^/     | /'
}
run pass 0 MODE=pass PLUGINS="MyMod=$T/MyMod.dll" TK="$T/tk.dll"
run fail 1 MODE=fail
run reject 1 MODE=pass REJECT='border stays vanilla'
run expect-missing 1 MODE=pass EXPECT='Loading \[Playable Area Expansion'
run expect-found 0 MODE=pass EXPECT='Loading \[Some Plugin'
run noredirect 1 MODE=noredirect
run loadfail 1 MODE=loadfail
run hang 1 MODE=hang REDIRECT_WAIT=3
run crash 1 MODE=crash
run notloaded 1 MODE=notloaded
echo kit > "$T/ModdingToolkit.Testing-abc1234.dll"
run kit-name 0 MODE=pass KIT="$T/ModdingToolkit.Testing-abc1234.dll" KIT_CHECK=1
run no-toolkit 0 MODE=pass TK=none KIT=none NO_TK_CHECK=1
run guest-cfg 0 MODE=pass GUEST_CHECK=1 GUEST_CFG='cwan.other|[X]\nA = 1;;cwan.guest|[SelfTest]\nMode = b'
run bad-guest-cfg 2 MODE=pass GUEST_CFG='no separator here'
run dirty 1 MODE=dirty
cp -a "$C" "$T/keep-copy"; cp -a "$LL" "$T/keep-ll"
run broken-config 1 MODE=pass BREAK=config
run broken-toolkit 1 MODE=pass BREAK=ModdingToolkit TK="$T/tk.dll"
run broken-saves 1 MODE=pass BREAK=saves
run bad-tk 2 MODE=pass TK="$T/bad-tk.dll"
run bad-plugin-item 2 MODE=pass PLUGINS="NoEquals"
( exec -a "Z:\\other\\copy\\$FAKE_GAME.exe" sleep 317 ) & other=$!; sleep 0.3
run game-running 2 MODE=pass
kill $other 2>/dev/null; wait $other 2>/dev/null
mkdir -p "$C/BepInEx/parked-old"; before=$(state); run parked-left 2 MODE=pass; rmdir "$C/BepInEx/parked-old"; before=$(state)
# the TK run must have installed TK during the run: check the log of a run that prints the hash
o=$(cd "$T" && env GAME_NAME="$FAKE_GAME" LOCK="$T/lock" LAUNCH="$T/launch" FAKE_LL="$LL" MODE=pass TK="$T/tk.dll" PLUGINS="MyMod=$T/MyMod.dll" bash "$T/repo/tools/selftest/run.sh" cwan.mytest "$T/MyTest.dll" 2>&1)
tkh=$(sha256sum "$T/tk.dll" | cut -c1-16); modh=$(sha256sum "$T/MyMod.dll" | cut -c1-16)
if echo "$o" | grep -q "toolkit: $tkh (TK)" && echo "$o" | grep -q "deployed MyMod: $modh" && echo "$o" | grep -q "parked: Loose.dll SomeMod"; then pass=$((pass+1)); echo "ok   deploy-and-park"; else fail=$((fail+1)); echo "FAIL deploy-and-park"; echo "$o" | sed 's/^/     | /'; fi
echo "-- $pass passed, $fail failed"
[ $fail = 0 ]
