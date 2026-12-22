#!/usr/bin/env bash
# Offline test of tools/selftest/run and its desktop backend: no game, no Proton, nothing outside a temp folder. One
# scenario per guard (and per option that changes what a run deploys). A fake copy, a fake prefix, a fake Steam client
# and a fake launcher that starts a process whose argv[0] looks like the copy's game exe, then writes the log lines a
# scenario needs. The fake processes are named "Wobbly Fake" (GAME_NAME), so other sessions' runners never see them and
# a real game running elsewhere doesn't get in the way. After each scenario it checks the exit code and that plugins,
# config, the copy's saves and the real saves are exactly as before. Run it after any change to run or lib/.
# The laptop side has its own check: tools/selftest/test-laptop.sh (needs the laptop, no game).
# Usage: tools/selftest/test-run.sh [scenario ...]   (VERBOSE=1 prints each run's output)
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
T=$(mktemp -d /tmp/selftest-run-test.XXXX)
cleanup() { pkill -f "Wobbly Fake(_EOS)?.exe 31[0-9]" 2>/dev/null; pkill -f "$T/fs/steamrt64/steam" 2>/dev/null; pkill -f "orphan-$T" 2>/dev/null; rm -rf "$T"; }
trap cleanup EXIT
mkdir -p "$T/repo/tools/selftest" "$T/work"
cp -r "$here/run" "$here/lib" "$T/repo/tools/selftest/"
LL="$T/steam/steamapps/compatdata/1211020/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames/Wobbly Life"
C="$T/fakecopy"
mkdir -p "$LL/Save/SaveSlot_1" "$LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5" "$C/BepInEx/plugins/ModdingToolkit" "$C/BepInEx/plugins/SomeMod" "$C/BepInEx/config" "$C/CWAN"
echo real > "$LL/Save/SaveSlot_1/a.sav"
echo slot > "$LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5/b.sav"
echo own-tk > "$C/BepInEx/plugins/ModdingToolkit/ModdingToolkit.dll"
echo some > "$C/BepInEx/plugins/SomeMod/SomeMod.dll"; echo loose > "$C/BepInEx/plugins/Loose.dll"
printf '[A]\nB = 1\n' > "$C/BepInEx/config/some.cfg"
echo '{"id": "fakeid"}' > "$C/CWAN/instance.json"; touch "$C/Wobbly Life_EOS.exe" "$C/Wobbly Life.exe"
# a test DLL with a [BepInPlugin("cwan.mytest", "My Test", "1.0")] blob: the runner reads the GUID and name from it
printf 'MZ test \x01\x00\x0bcwan.mytest\x07My Test\x031.0\x00\x00 x' > "$T/MyTest.dll"
echo mod > "$T/MyMod.dll"; echo new-tk > "$T/tk.dll"; printf 'x IgnoresAccessChecksToAttribute x' > "$T/bad-tk.dll"
# a seed: a save archive of this copy with one more file
mkdir -p "$T/seed/fakeid/Save/x/GameSaves/SaveSlot_5"; echo seeded > "$T/seed/fakeid/Save/x/GameSaves/SaveSlot_5/seeded.sav"
tar -czf "$T/seed.tar.gz" -C "$T/seed" fakeid
cat > "$T/repo/local.env" <<EOF
WORK="$T/work"
STEAM_LIBRARY="$T/steam"
COPY="$C"
TWOPC_HOST_IP=10.9.9.9
WIN_HOST=10.9.9.8
EOF
# The fake Steam client and its connection log
( exec -a "$T/fs/steamrt64/steam" sleep 3000 ) & steam_pid=$!
echo '[2026-12-19 10:00:00] [Logged On] [U:1:1]' > "$T/conn.log"
# NVRM: the fake kernel log has an NVRM line while $T/nvrm.on exists
printf '#!/bin/bash\n[ -e "%s/nvrm.on" ] && echo "NVRM: Xid (PCI:0000:01:00): 79, GPU has fallen off the bus."\nexit 0\n' "$T" > "$T/nvrm"; chmod +x "$T/nvrm"
# The fake launcher. MODE: pass | fail | noredirect | loadfail | hang | dirty | crash | notloaded | ready | readyeos | probe | orphan
# KIT_CHECK=1: fails unless the Testing kit went in as ModdingToolkit.Testing.dll.
# NO_TK_CHECK=1: fails unless no toolkit and no kit are installed (--tk none --kit none).
# GUEST_CHECK=1: fails unless the guest cfg wrote cwan.guest.cfg with "Mode = b" on its own line.
# CFG_CHECK='<line>;<line>': fails unless each line is in the test's cfg (cwan.mytest.cfg).
# SEED_CHECK=1: fails unless the seed's file is in the copy's saves.  ARGS_CHECK=<arg>: fails unless the exe got it.
cat > "$T/launch" <<'EOF'
#!/bin/bash
copy=$1; exe=$2; shift 2; log="$copy/BepInEx/LogOutput.log"
( exec -a "Z:\\fake\\fakecopy\\Wobbly Fake_EOS.exe" sleep 313 ) &
g=$!
[ "$MODE" = orphan ] && { setsid bash -c "exec -a orphan-$T_DIR sleep 300" < /dev/null > /dev/null 2>&1 & }
sleep 1; : > "$log"
echo "[Info: BepInEx] Loading [Some Plugin 1.0]" >> "$log"
case "$MODE" in loadfail) echo "[Error: BepInEx] Could not load [My Mod 1.0] because it has missing dependencies" >> "$log"; wait $g; exit;; esac
[ "$MODE" != noredirect ] && echo "[Info: ModdingToolkit] saves go to X" >> "$log"
[ "$MODE" != notloaded ] && echo "[Info   :   BepInEx] Loading [My Test 1.0]" >> "$log"
[ "$MODE" != noredirect ] && echo "[Message:   BepInEx] Chainloader startup complete" >> "$log"
cfg="$copy/BepInEx/config/cwan.mytest.cfg"
[ "${KIT_CHECK:-}" = 1 ] && [ ! -f "$copy/BepInEx/plugins/ModdingToolkit.Testing/ModdingToolkit.Testing.dll" ] && MODE=fail
[ "${GUEST_CHECK:-}" = 1 ] && ! grep -qx 'Mode = b' "$copy/BepInEx/config/cwan.guest.cfg" 2>/dev/null && MODE=fail
[ "${NO_TK_CHECK:-}" = 1 ] && { [ -e "$copy/BepInEx/plugins/ModdingToolkit" ] || [ -e "$copy/BepInEx/plugins/ModdingToolkit.Testing" ]; } && MODE=fail
if [ -n "${CFG_CHECK:-}" ]; then IFS=';' read -r -a want <<< "$CFG_CHECK"; for w in "${want[@]}"; do grep -qxF "$w" "$cfg" || { MODE=fail; echo "[Info: X] missing cfg line '$w'" >> "$log"; }; done; fi
[ "${SEED_CHECK:-}" = 1 ] && [ ! -f "$FAKE_LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5/seeded.sav" ] && MODE=fail
[ -n "${ARGS_CHECK:-}" ] && [[ " $* " != *" $ARGS_CHECK "* ]] && MODE=fail
echo "x" > "$FAKE_LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5/b.sav"; echo new > "$FAKE_LL/CWAN/fakeid/Save/x/GameSaves/SaveSlot_5/new.sav"
echo "changed = 1" >> "$copy/BepInEx/config/some.cfg"; mkdir -p "$copy/MyTest-shots" "$copy/BepInEx/mhshots"; echo png > "$copy/MyTest-shots/01.png"; echo png > "$copy/BepInEx/mhshots/01.png"
[ "$MODE" = dirty ] && echo hacked > "$FAKE_LL/Save/SaveSlot_1/a.sav"
[ "$MODE" = ready ] && { echo "[Info: MyTest] [selftest] TWOPC READY host" >> "$log"; sleep 7; }
[ "$MODE" = readyeos ] && { echo "[Info: MyTest] [selftest] TWOPC READY: hosting over EOS, invite code ABC234; waiting up to 600 s for the client" >> "$log"; sleep 7; }
[ "$MODE" = probe ] && { echo "[Info: MyTest] probe line ok" >> "$log"; wait $g; exit; }
case "$MODE" in noredirect|hang|notloaded) wait $g; exit;; crash) sleep 1; kill $g; exit;; esac
sleep 1
tag=${TAG:-selftest}
[ "$MODE" = fail ] && echo "[Info: MyTest] [$tag] RESULT FAIL: 3 passed, 1 failed, 0 skipped" >> "$log" || echo "[Info: MyTest] [$tag] RESULT PASS: 4 passed, 0 failed, 0 skipped" >> "$log"
echo "[Info: X] border stays vanilla" >> "$log"
sleep 2; kill $g
EOF
chmod +x "$T/launch"
# A stand-in for the laptop backend (two-machine scenarios). As the client: passes when it got a client's cfg after the
# host's ready file (EOS_CHECK=1: an EOS client's cfg with the host's invite code). As the host (R_READY_FILE set): writes
# the ready file with an invite code, as laptop.sh does from cwan-run.ps1's status. WANT_<X>=<v>: fails unless R_<X> is v.
cat > "$T/fakelaptop.sh" <<'EOF'
#!/bin/bash
echo "fake laptop: $R_EDITION $R_GUID exe '$R_EXE' slot $R_SLOT loader '$R_GP_LOADER' signin $R_GP_SIGNIN shots '$R_SHOTS' cfg: $(echo "$R_CFG" | tr '\n' '|')"
ok=1
for v in SLOT GP_LOADER GP_SIGNIN EXE SHOTS REDIRECT_WAIT KEEP_COPY_SAVES GP_NO_INSTANCE; do w="WANT_$v"; r="R_$v"; [ -n "${!w:-}" ] && [ "${!w}" != "${!r:-}" ] && { echo "R_$v is '${!r:-}', wanted '${!w}'"; ok=0; }; done
# SINGLE=1: a one-machine laptop run, judged by the WANT_ values alone
if [ "${SINGLE:-}" = 1 ]; then [ $ok = 1 ] && { echo "RUNNER RESULT: PASS"; exit 0; } || { echo "RUNNER RESULT: FAIL"; exit 1; }; fi
if [ -n "${R_READY_FILE:-}" ]; then
  [[ "$R_CFG" == *"NetRole = host"* && "$R_CFG" == *"NetTransport = eos"* ]] || ok=0
  { date +%s; echo "invite code XYZ789"; } > "$R_READY_FILE.tmp"; mv "$R_READY_FILE.tmp" "$R_READY_FILE"; sleep 8
  [ $ok = 1 ] && { echo "RUNNER RESULT: PASS"; exit 0; } || { echo "RUNNER RESULT: FAIL"; exit 1; }
fi
if [ "${EOS_CHECK:-}" = 1 ]; then
  [[ "$R_CFG" == *"NetRole = client"* && "$R_CFG" == *"NetTransport = eos"* && "$R_CFG" == *"NetInviteCode = ABC234"* && "$R_CFG" != *"NetHostIp"* ]] || ok=0
else
  [[ "$R_CFG" == *"NetRole = client"* && "$R_CFG" == *"NetHostIp = 10.9.9.9"* && "$R_CFG" == *"NetPort = 27015"* ]] || ok=0
fi
ls "$(dirname "$R_OUT")"/host.ready >/dev/null 2>&1 || ok=0
[ "$R_ONLINE" = 1 ] || ok=0
[ $ok = 1 ] && { echo "RUNNER RESULT: PASS"; exit 0; } || { echo "RUNNER RESULT: FAIL"; exit 1; }
EOF
chmod +x "$T/fakelaptop.sh"
state() { (cd "$C" && find BepInEx/plugins BepInEx/config -type f | sort | xargs sha256sum; ls -d BepInEx/parked-* *-shots BepInEx/*shots 2>/dev/null); (cd "$LL" && find Save CWAN -type f | sort | xargs sha256sum); }
before=$(state)
pass=0; fail=0; only=" $* "
run() {   # run <name> <want exit> [VAR=value ...] -- [run options]
  local name=$1 want=$2; shift 2
  [ "$only" = "  " ] || [[ "$only" == *" $name "* ]] || return 0
  local -a envs=() opts=()
  while [ $# -gt 0 ] && [ "$1" != -- ]; do envs+=("$1"); shift; done; [ $# -gt 0 ] && shift; opts=("$@")
  local o; o=$(cd "$T" && env GAME_NAME="Wobbly Fake" LOCK="$T/lock" LAUNCH="$T/launch" FAKE_LL="$LL" T_DIR="$T" REDIRECT_WAIT=6 TIMEOUT=12 \
    R_STEAM_ARGV0_RE="^$T/fs/steamrt64/steam\$" R_STEAM_CONN_LOG="$T/conn.log" R_NVRM_CMD="$T/nvrm" "${envs[@]}" \
    bash "$T/repo/tools/selftest/run" "$T/MyTest.dll" "${opts[@]}" 2>&1); local rc=$?
  local ok=1 why=""
  case "$name" in
    dirty)   # the runner reports a changed real save but leaves it (the backup is the remedy)
      grep -q hacked "$LL/Save/SaveSlot_1/a.sav" || { ok=0; why="the fake game didn't write the real save"; }
      echo "$o" | grep -q 'THE REAL STEAM SAVES CHANGED' || { ok=0; why="$why; no warning"; }
      echo real > "$LL/Save/SaveSlot_1/a.sav";;
    notloaded) echo "$o" | grep -q "didn't load" || { ok=0; why="no 'didn't load' abort"; };;
    nvrm) echo "$o" | grep -q 'NVRM line' || { ok=0; why="no NVRM abort"; }; rm -f "$T/nvrm.on";;
    steam-missing) echo "$o" | grep -q "Steam client isn't running" || { ok=0; why="no Steam refusal"; };;
    logged-off) echo "$o" | grep -q 'needs Steam logged on' || { ok=0; why="no logged-on refusal"; };;
    lock-held) echo "$o" | grep -q 'holds' || { ok=0; why="no lock refusal"; };;
    lock-not-inherited)
      pgrep -f "orphan-$T" >/dev/null || { ok=0; why="the orphan isn't running"; }
      flock -n "$T/lock" true || { ok=0; why="the lock is still held after the run (an orphaned game process inherited it)"; }
      pkill -f "orphan-$T";;
    shots) ls "$T"/work/selftest-runs/cwan.mytest/*/MyTest-shots/01.png "$T"/work/selftest-runs/cwan.mytest/*/mhshots/01.png >/dev/null 2>&1 || { ok=0; why="shots not collected"; };;
    seed-after) ls "$T"/work/selftest-runs/cwan.mytest/*/saves-after-run.tar.gz >/dev/null 2>&1 || { ok=0; why="no saves-after-run.tar.gz"; };;
    matrix) [ "$(echo "$o" | grep -c 'exit 0  PASS')" = 2 ] || { ok=0; why="no summary with two passing rows"; };;
    twopc|twopc-eos|twopc-eos-laptop-host) echo "$o" | grep -q 'client exit 0' || { ok=0; why="the client side didn't pass"; };;&
    twopc-eos) echo "$o" | grep -q 'host invite code ABC234' || { ok=0; why="$why; the invite code wasn't read"; };;
    twopc-eos-laptop-host) echo "$o" | grep -q 'host invite code XYZ789' || { ok=0; why="$why; the invite code wasn't read"; };;
    twopc-eos-nocode) echo "$o" | grep -q 'has no invite code' || { ok=0; why="no 'no invite code' stop"; }
      echo "$o" | grep -q 'host ready at' && { ok=0; why="$why; the client started"; };;
  esac
  local now; now=$(state)
  [ "$rc" = "$want" ] || { ok=0; why="$why; exit $rc, wanted $want"; }
  [ "$now" = "$before" ] || { ok=0; why="$why; the tree changed: $(diff <(echo "$before") <(echo "$now") | head -4 | tr '\n' ' ')"; }
  if [ $ok = 1 ]; then pass=$((pass+1)); echo "ok   $name (exit $rc)"; else fail=$((fail+1)); echo "FAIL $name: $why"; echo "$o" | sed 's/^/     | /' | tail -25; fi
  [ -n "${VERBOSE:-}" ] && echo "$o" | sed 's/^/     | /'
  rm -rf "$T"/work/selftest-runs
}
run pass 0 MODE=pass -- --plugin "MyMod=$T/MyMod.dll" --tk "$T/tk.dll"
run fail 1 MODE=fail
run reject 1 MODE=pass -- --reject 'border stays vanilla'
run expect-missing 1 MODE=pass -- --expect 'Loading \[Playable Area Expansion'
run expect-found 0 MODE=pass -- --expect 'Loading \[Some Plugin'
run env-compat 1 MODE=pass "REJECT=border stays vanilla"
run noredirect 1 MODE=noredirect
run loadfail 1 MODE=loadfail
run hang 1 MODE=hang REDIRECT_WAIT=3
run crash 1 MODE=crash
run notloaded 1 MODE=notloaded
echo kit > "$T/ModdingToolkit.Testing-abc1234.dll"
run kit-name 0 MODE=pass KIT_CHECK=1 -- --kit "$T/ModdingToolkit.Testing-abc1234.dll"
run no-toolkit 0 MODE=pass NO_TK_CHECK=1 -- --tk none --kit none
run guest-cfg 0 MODE=pass GUEST_CHECK=1 -- --guest-cfg 'cwan.other|[X]\nA = 1' --guest-cfg 'cwan.guest|[SelfTest]\nMode = b'
run bad-guest-cfg 2 MODE=pass -- --guest-cfg 'no separator here'
run cfg-lines 0 MODE=pass 'CFG_CHECK=[SelfTest];Only = registration;SaveSlot = 3;Mode = a;Auto = true' -- --only registration --slot 3 --cfg 'Mode = a'
run section 0 MODE=pass TAG=mhtest 'CFG_CHECK=[Test];Mode = b' -- --section Test --cfg 'Mode = b' --result-tag mhtest
run hands-on 0 MODE=pass 'CFG_CHECK=Auto = false;QuitWhenDone = false' -- --hands-on
run args 0 MODE=pass ARGS_CHECK=-screen-width -- --args '-screen-width 1920'
run seed 0 MODE=pass SEED_CHECK=1 -- --seed "$T/seed.tar.gz"
run bad-seed 2 MODE=pass -- --seed "$T/MyMod.dll"
run seed-after 0 MODE=pass
run shots 0 MODE=pass
run probe 0 MODE=probe -- --no-result --secs 5 --expect 'probe line ok'
run probe-reject 1 MODE=probe -- --no-result --secs 5 --reject 'probe line ok'
run dirty 1 MODE=dirty
run bad-tk 2 MODE=pass -- --tk "$T/bad-tk.dll"
run bad-kit 2 MODE=pass -- --kit "$T/bad-tk.dll"
run bad-plugin-item 2 MODE=pass -- --plugin NoEquals
run steam-missing 2 MODE=pass 'R_STEAM_ARGV0_RE=^/nonexistent/steam$'
run online 0 MODE=pass -- --online
echo '[2026-12-19 11:00:00] [Logged Off] [U:1:1] (Logged In Elsewhere)' >> "$T/conn.log"
run logged-off 2 MODE=pass -- --online
echo '[2026-12-19 12:00:00] [Logged On] [U:1:1]' >> "$T/conn.log"
touch "$T/nvrm.on"; run nvrm 1 MODE=hang REDIRECT_WAIT=60 TIMEOUT=60; rm -f "$T/nvrm.on"
( exec 8> "$T/lock"; flock 8; sleep 8 ) & lk=$!; sleep 0.5
run lock-held 2 MODE=pass
wait $lk 2>/dev/null
run lock-not-inherited 0 MODE=orphan
( exec -a "Z:\\other\\copy\\Wobbly Fake.exe" sleep 317 ) & other=$!; sleep 0.3
run game-running 2 MODE=pass
kill $other 2>/dev/null; wait $other 2>/dev/null
mkdir -p "$C/BepInEx/parked-old"; before=$(state); run parked-left 2 MODE=pass; rmdir "$C/BepInEx/parked-old"; before=$(state)
run matrix 0 MODE=pass -- --copy "$C" --copy "$C|Wobbly Life.exe"
run desktop-gp 2 MODE=pass -- --edition gp
run twopc 0 MODE=ready 'CFG_CHECK=NetRole = host;NetPort = 27015' CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" -- --partner laptop --ready-wait 30
# EOS: the host's invite code goes from its ready line to the client's cfg; the client side's own slot, loader, sign-in
run twopc-eos 0 MODE=readyeos 'CFG_CHECK=NetRole = host;NetTransport = eos' EOS_CHECK=1 WANT_SLOT=1 WANT_GP_LOADER=fork794 WANT_GP_SIGNIN=1 \
  'WANT_EXE=Wobbly Life.exe' 'WANT_SHOTS=30 60' CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" -- --partner laptop:gp --transport eos \
  --partner-slot 1 --partner-gp-loader fork794 --partner-shots '30 60' --gp-signin --ready-wait 30
run twopc-eos-steam-partner 0 MODE=readyeos EOS_CHECK=1 'WANT_EXE=Wobbly Life_EOS.exe' WANT_GP_SIGNIN=0 WANT_GP_LOADER= \
  CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" -- --partner laptop --transport eos --ready-wait 30
run twopc-eos-laptop-host 0 MODE=pass 'CFG_CHECK=NetRole = client;NetTransport = eos;NetInviteCode = XYZ789' WANT_GP_LOADER=fork794 WANT_GP_SIGNIN=1 \
  CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" -- --on laptop --edition gp --tk "$T/tk.dll" --gp-loader fork794 --gp-signin --slot 1 \
  --partner desktop --transport eos --ready-wait 30
run twopc-eos-nocode 1 MODE=ready CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" NET_WAIT=1 -- --partner laptop:gp --transport eos --ready-wait 30
run eos-steam-exe 2 MODE=pass -- --partner laptop:gp --transport eos --exe steam
run eos-no-partner 2 MODE=pass -- --transport eos
run bad-transport 2 MODE=pass -- --partner laptop --transport lan
run partner-loader-steam 2 MODE=pass -- --partner laptop --partner-gp-loader fork794
run signin-no-gp 2 MODE=pass -- --partner laptop --gp-signin
# Game Pass save options and the redirect wait's default per edition (REDIRECT_WAIT= : not given)
run redirect-wait-gp 0 MODE=pass SINGLE=1 REDIRECT_WAIT= WANT_REDIRECT_WAIT=180 CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" -- --on laptop --edition gp --tk "$T/tk.dll"
run redirect-wait-steam 0 MODE=pass SINGLE=1 REDIRECT_WAIT= WANT_REDIRECT_WAIT=90 CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" -- --on laptop --tk "$T/tk.dll"
run keep-copy-saves 0 MODE=pass SINGLE=1 WANT_KEEP_COPY_SAVES=1 WANT_GP_NO_INSTANCE=0 CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" -- --on laptop --edition gp --tk "$T/tk.dll" --keep-copy-saves
run gp-no-instance 0 MODE=pass SINGLE=1 WANT_GP_NO_INSTANCE=1 WANT_KEEP_COPY_SAVES=0 CWAN_RUN_LAPTOP_BACKEND="$T/fakelaptop.sh" -- --on laptop --edition gp --tk "$T/tk.dll" --gp-no-instance
run keep-copy-saves-partner 2 MODE=pass -- --on laptop --partner desktop --keep-copy-saves
run keep-copy-saves-desktop 2 MODE=pass -- --keep-copy-saves
run gp-no-instance-steam 2 MODE=pass -- --on laptop --gp-no-instance
run gp-no-instance-keep 2 MODE=pass -- --on laptop --edition gp --gp-no-instance --keep-copy-saves
# the --tk run installs the toolkit during the run: check the output of a run that prints the hashes
if [ "$only" = "  " ] || [[ "$only" == *" deploy-and-park "* ]]; then
  o=$(cd "$T" && env GAME_NAME="Wobbly Fake" LOCK="$T/lock" LAUNCH="$T/launch" FAKE_LL="$LL" MODE=pass R_STEAM_ARGV0_RE="^$T/fs/steamrt64/steam\$" R_NVRM_CMD="$T/nvrm" \
    bash "$T/repo/tools/selftest/run" "$T/MyTest.dll" --tk "$T/tk.dll" --plugin "MyMod=$T/MyMod.dll" 2>&1)
  tkh=$(sha256sum "$T/tk.dll" | cut -c1-16); modh=$(sha256sum "$T/MyMod.dll" | cut -c1-16)
  if echo "$o" | grep -q "toolkit: $tkh (--tk)" && echo "$o" | grep -q "deployed MyMod: $modh" && echo "$o" | grep -q "parked: Loose.dll SomeMod"; then pass=$((pass+1)); echo "ok   deploy-and-park"; else fail=$((fail+1)); echo "FAIL deploy-and-park"; echo "$o" | sed 's/^/     | /'; fi
fi
kill $steam_pid 2>/dev/null
echo "-- $pass passed, $fail failed"
[ $fail = 0 ]
