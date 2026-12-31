#!/usr/bin/env bash
# Offline test of tools/selftest/run and its desktop backend: no game, no Proton, nothing outside a temp folder. One
# scenario per guard (and per option that changes what a run deploys). A fake copy, a fake prefix, a fake Steam client
# and a fake launcher that starts a process whose argv[0] looks like the copy's game exe, then writes the log lines a
# scenario needs. The fake processes are named "Wobbly Fake-<pid>-" (FAKE_GAME), so other sessions' runners never see them and
# a real game running elsewhere doesn't get in the way. After each scenario it checks the exit code and that plugins,
# config, the copy's saves and the real saves are exactly as before. Run it after any change to run or lib/.
# The laptop side has its own check: tools/selftest/test-laptop.sh (needs the laptop, no game).
# The two-machine lock files are in the temp folder too, and ssh, scp and nc are stubs: it never touches the shared
# /tmp/wobbly-life-selftest*.lock files or the laptop.
# Usage: tools/selftest/test-run.sh [scenario ...]   (VERBOSE=1 prints each run's output)
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
T=$(mktemp -d /tmp/selftest-run-test.XXXX) || exit 1
export FAKE_GAME="Wobbly Fake-$$-"   # this run's own: another session's suite never sees or ends our fake game
cleanup() { pkill -f "$FAKE_GAME" 2>/dev/null; pkill -f "$T/fs/steamrt64/steam" 2>/dev/null; pkill -f "orphan-$T" 2>/dev/null; rm -rf "$T"; }
trap cleanup EXIT
mkdir -p "$T/repo/tools/selftest" "$T/work"
cp -r "$here/run" "$here/lib" "$T/repo/tools/selftest/"
LL="$T/steam/steamapps/compatdata/1211020/pfx/drive_c/users/steamuser/AppData/LocalLow/RubberBandGames/Wobbly Life"
C="$T/fakecopy"
mkdir -p "$T/bin"
for c in ssh scp nc; do printf '#!/bin/sh\necho "%s $*" >> "%s/net.calls"\nexit 1\n' "$c" "$T" > "$T/bin/$c"; chmod +x "$T/bin/$c"; done
export PATH="$T/bin:$PATH"
unset CWAN_WIN_LOCK_HELD
export CWAN_DESK_LOCK="$T/desk.lock" R_WIN_LOCK="$T/win.lock"; : > "$T/desk.lock"; : > "$T/win.lock"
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
# The fake launcher. MODE: pass | fail | noredirect | loadfail | hang | dirty | crash | notloaded | ready | readyeos | gone | probe | orphan
# ORPHAN=1: leaves a process behind, as MODE=orphan does, with any mode.
# KIT_CHECK=1: fails unless the Testing kit went in as ModdingToolkit.Testing.dll.
# NO_TK_CHECK=1: fails unless no toolkit and no kit are installed (--tk none --kit none).
# GUEST_CHECK=1: fails unless the guest cfg wrote cwan.guest.cfg with "Mode = b" on its own line.
# CFG_CHECK='<line>;<line>': fails unless each line is in the test's cfg (cwan.mytest.cfg).
# SEED_CHECK=1: fails unless the seed's file is in the copy's saves.  ARGS_CHECK=<arg>: fails unless the exe got it.
cat > "$T/launch" <<'EOF'
#!/bin/bash
copy=$1; exe=$2; shift 2; log="$copy/BepInEx/LogOutput.log"
date +%s > "$T_DIR/launched"
( exec -a "Z:${copy//\//\\}\\${FAKE_GAME}_EOS.exe" sleep 313 ) &
g=$!
{ [ "$MODE" = orphan ] || [ "${ORPHAN:-}" = 1 ]; } && { setsid bash -c "exec -a orphan-$T_DIR sleep 300" < /dev/null > /dev/null 2>&1 & }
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
# gone: the ready line, then the RESULT 3 s later: the host is over before the client could start
[ "$MODE" = gone ] && { echo "[Info: MyTest] [selftest] TWOPC READY host" >> "$log"; sleep 2; }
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
[ -n "${T_DIR:-}" ] && : > "$T_DIR/laptop.ran"
# SINGLE=1: a one-machine laptop run, judged by the WANT_ values alone
if [ "${SINGLE:-}" = 1 ]; then [ $ok = 1 ] && { echo "RUNNER RESULT: PASS"; exit 0; } || { echo "RUNNER RESULT: FAIL"; exit 1; }; fi
[ "${CWAN_WIN_LOCK_HELD:-}" = 1 ] || { echo "CWAN_WIN_LOCK_HELD isn't 1"; ok=0; }
# DIE=1: the client is killed mid-run
[ "${DIE:-}" = 1 ] && [ -z "${R_READY_FILE:-}" ] && kill -9 $$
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
  rm -f "$T/launched" "$T/laptop.ran" "$T/net.calls"
  local -a envs=() opts=()
  while [ $# -gt 0 ] && [ "$1" != -- ]; do envs+=("$1"); shift; done; [ $# -gt 0 ] && shift; opts=("$@")
  local o; o=$(cd "$T" && env GAME_NAME="$FAKE_GAME" LOCK="$T/lock" LAUNCH="$T/launch" FAKE_LL="$LL" T_DIR="$T" REDIRECT_WAIT=6 TIMEOUT=12 \
    R_STEAM_ARGV0_RE="^$T/fs/steamrt64/steam\$" R_STEAM_CONN_LOG="$T/conn.log" R_NVRM_CMD="$T/nvrm" "${envs[@]}" \
    bash "$T/repo/tools/selftest/run" "$T/MyTest.dll" "${opts[@]}" 2>&1); local rc=$?
  local ok=1 why=""
  case "$name" in pair-*) flock -n "$T/desk.lock" true && flock -n "$T/win.lock" true || { [[ "$name" == pair-caller-* || "$name" == pair-*-busy ]] || { ok=0; why="a PC lock is still held after the run"; }; };; esac
  case "$name" in
    pair-laptop-busy|pair-desktop-busy)
      local side=${name#pair-}; side=${side%-busy}
      echo "$o" | grep -q "REFUSED: another run holds the $side" || { ok=0; why="no refusal"; }
      echo "$o" | grep -q 'host ready' && { ok=0; why="$why; the host came up"; }
      [ -e "$T/launched" ] || [ -e "$T/laptop.ran" ] && { ok=0; why="$why; something was started"; };;
    pair-wait) [ "$(cat "$T/launched" 2>/dev/null || echo 0)" -ge "$free_at" ] || { ok=0; why="the host didn't wait for the lock"; };;
    pair-host-gone|pair-host-crashed*) echo "$o" | grep -q 'not starting the client' || { ok=0; why="no stop line"; }
      [ -e "$T/laptop.ran" ] && { ok=0; why="$why; the client ran"; };;
    pair-host-fails) [ -e "$T/laptop.ran" ] && { ok=0; why="the client ran"; };;
    pair-client-dies) echo "$o" | grep -q 'client exit 137' || { ok=0; why="no client exit 137"; };;
    pair-not-inherited) pgrep -f "orphan-$T" >/dev/null || { ok=0; why="$why; the orphan isn't running"; }; pkill -f "orphan-$T";;
    pair-unreachable) echo "$o" | grep -q "doesn't answer on nowhere.invalid" || { ok=0; why="no reason"; }
      [ -e "$T/launched" ] && { ok=0; why="$why; the host was started"; }; grep -q '^ssh\|^scp' "$T/net.calls" 2>/dev/null && { ok=0; why="$why; ssh was called"; };;
    dirty)   # the runner reports a changed real save but leaves it (the backup is the remedy)
      grep -q hacked "$LL/Save/SaveSlot_1/a.sav" || { ok=0; why="the fake game didn't write the real save"; }
      echo "$o" | grep -q 'THE REAL STEAM SAVES CHANGED' || { ok=0; why="$why; no warning"; }
      echo real > "$LL/Save/SaveSlot_1/a.sav";;
    pause-caller|pair-caller-paused|pause-at-lock) echo "$o" | grep -q 'REFUSED: paused' || { ok=0; why="no pause refusal"; }
      [ -e "$T/launched" ] || [ -e "$T/laptop.ran" ] && { ok=0; why="$why; something was started"; };;
    pause-waits) echo "$o" | grep -q '^resumed' || { ok=0; why="it didn't wait"; }; [ ! -e "$T/pause" ] || { ok=0; why="$why; it ran while paused"; };;
    notloaded) echo "$o" | grep -q "didn't load" || { ok=0; why="no 'didn't load' abort"; };;
    nvrm) echo "$o" | grep -q 'NVRM line' || { ok=0; why="no NVRM abort"; }; rm -f "$T/nvrm.on";;
    steam-missing) echo "$o" | grep -q "Steam client isn't running" || { ok=0; why="no Steam refusal"; };;
    logged-off) echo "$o" | grep -q 'needs Steam logged on' || { ok=0; why="no logged-on refusal"; };;
    lock-held) echo "$o" | grep -q 'holds' || { ok=0; why="no lock refusal"; };;
    lock-not-inherited)
      pgrep -f "orphan-$T" >/dev/null || { ok=0; why="the orphan isn't running"; }
      flock -n "$T/lock" true || { ok=0; why="the lock is still held after the run (an orphaned game process inherited it)"; }
      pkill -f "orphan-$T";;
    prune|prune-dirty)   # 12 older snapshots of each kind and 12 real-saves backups were put there first
      local k want_old=9 n; [ "$name" = prune ] || want_old=12
      for k in saves config ModdingToolkit; do
        n=$(ls "$T/work/backups/$k-fakecopy.bak-20200101-"* 2>/dev/null | wc -l)
        [ "$k" != ModdingToolkit ] || [ "$name" != prune ] || [ "$n" = 9 ] || { ok=0; why="$why; $n old $k snapshots left"; }
        [ "$k" = ModdingToolkit ] || [ "$n" = "$want_old" ] || { ok=0; why="$why; $n old $k snapshots left, wanted $want_old"; }
      done
      [ "$(ls "$T/work/backups/real-steam-saves.bak-20200101-"* | wc -l)" = 12 ] || { ok=0; why="$why; a real-saves backup was deleted"; }
      if [ "$name" = prune ]; then echo "$o" | grep -q 'old snapshots of fakecopy (kept 10)' || { ok=0; why="$why; no prune line"; }
      else echo "$o" | grep -q '^pruned ' && { ok=0; why="$why; pruned after changed real saves"; }; echo real > "$LL/Save/SaveSlot_1/a.sav"; fi;;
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
old_snaps() {   # a clean backups folder with 12 old files of each kind
  local k i; rm -rf "$T/work/backups"; mkdir -p "$T/work/backups"
  for k in saves config ModdingToolkit; do for i in $(seq -w 1 12); do : > "$T/work/backups/$k-fakecopy.bak-20200101-0000$i.tar.gz"; done; done
  for i in $(seq -w 1 12); do : > "$T/work/backups/real-steam-saves.bak-20200101-0000$i.tar.gz"; done
}
old_snaps; run prune 0 MODE=pass -- --tk "$T/tk.dll"
old_snaps; run prune-dirty 1 MODE=dirty -- --tk "$T/tk.dll"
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
( exec -a "Z:\\other\\copy\\$FAKE_GAME.exe" sleep 317 ) & other=$!; sleep 0.3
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
# both PCs' locks before a two-machine run (lib/pairlock.sh); LOCK= : the caller holds neither
F="$T/fakelaptop.sh"
exec 6>>"$T/win.lock"; flock 6
run pair-laptop-busy 2 MODE=ready LOCK= CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30 6>&-
exec 6>&-
exec 6>>"$T/desk.lock"; flock 6
run pair-desktop-busy 2 MODE=ready LOCK= CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30 6>&-
exec 6>&-
flock -o "$T/win.lock" sleep 6 & lk=$!; free_at=$(($(date +%s) + 5)); sleep 0.5
run pair-wait 0 MODE=ready LOCK= CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30 --wait 30
wait $lk 2>/dev/null
# a caller that holds both itself, with scratch/multiplayer/ht-gamepass/nettest-gate.sh's own lock lines
exec 8>"$T/win.lock" 9>"$T/desk.lock"
while :; do flock 8; flock -n 9 && break; flock -u 8; flock 9; flock -n 8 && break; flock -u 9; done
run pair-caller-holds-both 0 MODE=ready CWAN_WIN_LOCK_HELD=1 LOCK="$T/inner.lock" CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30 8>&- 9>&-
exec 8>&- 9>&-
run pair-host-gone 1 MODE=gone LOCK= CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30
run pair-host-fails 1 MODE=loadfail LOCK= CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30
run pair-client-dies 1 MODE=ready DIE=1 LOCK= CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30
run pair-not-inherited 0 MODE=ready ORPHAN=1 LOCK= CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30
run pair-unreachable 2 MODE=ready LOCK= WINHOST=nowhere.invalid -- --partner laptop --ready-wait 30

# A host that crashed after its ready line, its runner still cleaning up: the client must not start
cat > "$T/crashhost.sh" <<'EOF'
#!/bin/bash
[ -n "${R_READY_FILE:-}" ] || { : > "$T_DIR/laptop.ran"; echo "RUNNER RESULT: PASS"; exit 0; }
date +%s > "$R_READY_FILE"; echo "the game closed without a RESULT line"; sleep 9; exit 1
EOF
chmod +x "$T/crashhost.sh"
run pair-host-crashed 1 LOCK= CWAN_RUN_DESKTOP_BACKEND="$T/crashhost.sh" CWAN_RUN_LAPTOP_BACKEND="$T/crashhost.sh" -- --partner laptop --ready-wait 30
run pair-host-crashed-laptop 1 LOCK= CWAN_RUN_DESKTOP_BACKEND="$T/crashhost.sh" CWAN_RUN_LAPTOP_BACKEND="$T/crashhost.sh" -- --on laptop --partner desktop --ready-wait 30

# the pause file: no run starts while it exists. A caller's lock can't be given back, so then it refuses; else it waits
: > "$T/pause"
run pause-caller 2 MODE=pass PAUSE="$T/pause"
run pair-caller-paused 2 MODE=ready PAUSE="$T/pause" CWAN_WIN_LOCK_HELD=1 LOCK= CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop
( sleep 3; rm -f "$T/pause" ) & pz=$!
run pause-waits 0 MODE=pass PAUSE="$T/pause" LOCK= CWAN_RUN_DESKTOP_BACKEND="$T/crashhost.sh"
wait $pz
( exec 8> "$T/lock"; flock 8; sleep 2; : > "$T/pause"; sleep 3 ) & pz=$!; sleep 0.5
run pause-at-lock 2 MODE=pass PAUSE="$T/pause" -- --wait 30
wait $pz; rm -f "$T/pause"

# pair_env [VAR=value ...] -- [run options]: a run started in the background by the scenarios below (ex=exec: its pid is
# the run's own, or its process group's with setsid)
pair_env() {
  local -a envs=(); while [ "$1" != -- ]; do envs+=("$1"); shift; done; shift
  cd "$T" && ${ex:-} env GAME_NAME="$FAKE_GAME" LOCK= LAUNCH="$T/launch" FAKE_LL="$LL" T_DIR="$T" REDIRECT_WAIT=6 TIMEOUT=12 \
    R_STEAM_ARGV0_RE="^$T/fs/steamrt64/steam\$" R_STEAM_CONN_LOG="$T/conn.log" R_NVRM_CMD="$T/nvrm" "${envs[@]}" \
    ${group:-} bash "$T/repo/tools/selftest/run" "$T/MyTest.dll" "$@"
}
busy() { ! flock -n "$1" true; }
judge() { if [ -z "$2" ]; then pass=$((pass+1)); echo "ok   $1"; else fail=$((fail+1)); echo "FAIL $1:$2"; sed 's/^/     | /' "${@:3}" | tail -30; fi; rm -rf "$T"/work/selftest-runs; }
wants() { [ "$only" = "  " ] || [[ "$only" == *" $1 "* ]]; }

for w in 0 90; do
  name=pair-two-sessions$([ $w = 0 ] || echo -wait); wants $name || continue
  opts=(--partner laptop --ready-wait 30); [ $w = 0 ] || opts+=(--wait $w)
  pair_env MODE=ready CWAN_RUN_LAPTOP_BACKEND="$F" -- "${opts[@]}" --out "$T/work/selftest-runs/a" > "$T/a.out" 2>&1 & a=$!
  pair_env MODE=ready CWAN_RUN_LAPTOP_BACKEND="$F" -- "${opts[@]}" --out "$T/work/selftest-runs/b" > "$T/b.out" 2>&1 & b=$!
  wait $a; ra=$?; wait $b; rb=$?; got=$(printf '%s\n' $ra $rb | sort | tr '\n' ' ')
  exp="0 2 "; [ $w = 0 ] || exp="0 0 "
  why=""; [ "$got" = "$exp" ] || why=" exits $got, wanted $exp;"
  busy "$T/desk.lock" || busy "$T/win.lock" && why="$why a lock is still held;"
  [ "$(state)" = "$before" ] || why="$why the tree changed;"
  judge $name "$why" "$T/a.out" "$T/b.out"
done

if wants pair-parent-killed; then
  rm -f "$T/launched"; why=""
  ex=exec pair_env MODE=hang REDIRECT_WAIT=20 TIMEOUT=20 CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 60 > "$T/killed.out" 2>&1 & p=$!
  for _ in $(seq 1 100); do [ -e "$T/launched" ] && break; sleep 0.2; done
  [ -e "$T/launched" ] || why=" the host never started;"
  sleep 1; kill -9 $p; wait $p 2>/dev/null; sleep 6   # the dead parent's own `sleep 5` holds both until it ends
  busy "$T/desk.lock" || why="$why desktop lock free while the host is up;"
  busy "$T/win.lock" && why="$why laptop lock held with no client;"
  for _ in $(seq 1 60); do busy "$T/desk.lock" || break; sleep 1; done
  busy "$T/desk.lock" && why="$why desktop lock still held after the host ended;"
  [ "$(state)" = "$before" ] || why="$why the copy wasn't put back;"
  judge pair-parent-killed "$why" "$T/killed.out"
fi

# TERM to the whole process group (timeout, a stopped background task): both locks stay held until each PC is put back.
# Stand-ins with slow cleanups; the laptop's has one nested level, as run-win-tk.sh does.
if wants pair-group-term || wants stop-pair; then
  cat > "$T/slowdesk.sh" <<'EOF'
#!/bin/bash
trap 'exit 130' INT TERM
trap 'trap "" INT TERM; sleep 3; : > "$T_DIR/host.done"' EXIT
date +%s > "$R_READY_FILE"; while :; do sleep 0.5; done   # short sleeps, as the real backends: a trap waits for the command in progress
EOF
  cat > "$T/slowlaptop.sh" <<'EOF'
#!/bin/bash
trap 'exit 130' INT TERM
trap 'trap "" INT TERM; sleep 8; : > "$T_DIR/client.done"' EXIT
: > "$T_DIR/client.started"; while :; do sleep 0.5; done   # short sleeps, as the real backends: a trap waits for the command in progress
EOF
  rm -f "$T"/host.done "$T"/client.done "$T"/client.started "$C/BepInEx/LogOutput.log"; why=""
  ex=exec group=setsid pair_env CWAN_RUN_DESKTOP_BACKEND="$T/slowdesk.sh" CWAN_RUN_LAPTOP_BACKEND="$T/slowlaptop.sh" \
    -- --partner laptop --ready-wait 30 > "$T/group.out" 2>&1 & p=$!
  for _ in $(seq 1 100); do [ -e "$T/client.started" ] && break; sleep 0.2; done
  [ -e "$T/client.started" ] || why=" the client never started;"
  if [ "$(ps -o pgid= "$p" | tr -d ' ')" = "$p" ]; then kill -TERM -- "-$p"; else why="$why not its own process group;"; kill "$p"; fi
  sleep 1; busy "$T/desk.lock" || why="$why desktop free during its cleanup;"; busy "$T/win.lock" || why="$why laptop free during the cleanups;"
  for _ in $(seq 1 50); do [ -e "$T/host.done" ] && break; sleep 0.2; done; sleep 1
  [ -e "$T/client.done" ] && why="$why the client's cleanup ended too early to tell;"
  busy "$T/desk.lock" && why="$why desktop still held after its cleanup;"; busy "$T/win.lock" || why="$why laptop free before its cleanup ended;"
  for _ in $(seq 1 60); do [ -e "$T/client.done" ] && break; sleep 0.2; done; sleep 1
  [ -e "$T/host.done" ] && [ -e "$T/client.done" ] || why="$why a cleanup never ran;"
  busy "$T/desk.lock" || busy "$T/win.lock" && why="$why a lock is still held after both cleanups;"
  wait $p 2>/dev/null
  judge pair-group-term "$why" "$T/group.out"
fi

# A signal to the script alone while it waits for a PC lock ends it and its flock (which would otherwise stay in line)
# waiting_signal <name> <lock another holds> <fd the script waits on> <command...> (the command execs the script)
waiting_signal() {
  local name=$1 held=$2 fd=$3 sig p f h why; shift 3
  wants $name || return 0
  for sig in TERM INT HUP; do
    why=""; rm -f "$T/launched" "$T/laptop.ran"
    ( exec 6>>"$held"; flock 6; exec sleep 60 ) & h=$!
    until busy "$held"; do sleep 0.1; done
    "$@" > "$T/sig.out" 2>&1 & p=$!
    f=""; for _ in $(seq 1 100); do f=$(pgrep -P $p -f "^flock -w [0-9]+ $fd\$") && break; sleep 0.1; done
    [ -n "$f" ] || why=" it never waited;"
    kill -$sig $p
    for _ in $(seq 1 30); do kill -0 $p 2>/dev/null || break; sleep 0.1; done
    kill -0 $p 2>/dev/null && why="$why the script didn't end;"
    [ -n "$f" ] && kill -0 $f 2>/dev/null && why="$why its flock is still waiting;"
    [ -e "$T/launched" ] || [ -e "$T/laptop.ran" ] && why="$why something was started;"
    kill $p $f 2>/dev/null; wait $p 2>/dev/null; kill $h; wait $h 2>/dev/null
    busy "$held" && why="$why the lock is still held;"
    [ "$(state)" = "$before" ] || why="$why the tree changed;"
    judge $name-$sig "$why" "$T/sig.out"
  done
}
# env --default-signal: a background job of a script starts with INT ignored, which no trap can undo
desk_wait() {
  cd "$T" && exec env --default-signal=INT R_GAME_NAME="$FAKE_GAME" R_GUID=cwan.mytest R_TEST="$T/MyTest.dll" R_COPY="$C" \
    R_OUT="$T/work/selftest-runs/w" R_LOCK="$T/lock" R_LOCK_WAIT=60 bash "$T/repo/tools/selftest/lib/desktop.sh"
}
run_wait() { ex="exec env --default-signal=INT" pair_env CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 30 --wait 60; }
waiting_signal lock-wait-signal "$T/lock" 9 desk_wait
waiting_signal pair-wait-signal-laptop "$T/win.lock" 8 run_wait
waiting_signal pair-wait-signal-desktop "$T/desk.lock" 7 run_wait

# A signal to run alone stops its backend too: nothing starts while it waits; a running one puts its PC back before its
# lock is free, and run ends after that, by the same signal. A second signal (to run, and to the backend) cuts nothing short.
stop_env() { ex="exec env --default-signal=INT" pair_env "$@"; }      # LOCK= is overridden per scenario
ends_in() { local i; for i in $(seq 1 $(($2 * 10))); do kill -0 $1 2>/dev/null || return 0; sleep 0.1; done; return 1; }
sig_rc() { case $1 in TERM) echo 143;; INT) echo 130;; HUP) echo 129;; esac; }
stop_waiting() {   # stop_waiting <name> <lock> <lock's flock pattern> [run options]
  local name=$1 held=$2 pat=$3 sig h p f rc why; shift 3; wants $name || return 0
  for sig in TERM INT HUP; do
    why=""; rm -f "$T/launched" "$T/lap.calls"
    ( exec 6>>"$held"; flock 6; exec sleep 60 ) & h=$!; until busy "$held"; do sleep 0.1; done
    stop_env LOCK="$T/lock" WINHOST=nowhere.invalid -- "$@" > "$T/sig.out" 2>&1 & p=$!
    f=""; for _ in $(seq 1 100); do f=$(pgrep -f "$pat") && break; sleep 0.1; done
    [ -n "$f" ] || why=" it never waited;"
    kill -$sig $p; ends_in $p 5 || why="$why run didn't end;"
    [ -n "$f" ] && kill -0 $f 2>/dev/null && why="$why its flock is still in line;"
    kill $h; wait $h 2>/dev/null; wait $p 2>/dev/null; rc=$?; [ $rc = $(sig_rc $sig) ] || why="$why exit $rc;"
    sleep 1; [ -e "$T/launched" ] || [ -e "$T/lap.calls" ] && why="$why something was started;"
    busy "$held" && why="$why the lock is held;"; [ "$(state)" = "$before" ] || why="$why the tree changed;"
    judge $name-$sig "$why" "$T/sig.out"
  done
}
stop_waiting stop-waiting "$T/lock" "^flock -w 61 9\$" --wait 61
# the laptop backend with stand-ins for its ssh helpers: each call is logged, post takes 6 s
cat > "$T/repo/tools/selftest/lib/winssh.sh" <<'EOS'
wl_push() { :; }; wl_stage() { :; }; wl_get() { :; }; wl_psc() { :; }
wl_check() { printf 'BEGIN\nseat=1\nlocked=0\nEND\n'; }
wl_lim() { echo "$1" >> "$T_DIR/lap.calls"; case $1 in pre) sleep ${PRE_SECS:-1}; WL_RC=${PRE_RC:-0};; post) sleep 6; echo "real saves unchanged"; echo "post done"; WL_RC=0; echo post-done >> "$T_DIR/lap.calls";; *) WL_RC=0;; esac; }
wl_ro() { echo "running=1 saves=1 chain=1 loaded=1 task=Running ready=0"; }
EOS
printf '#!/bin/sh\nexit 0\n' > "$T/bin/nc"
stop_waiting stop-waiting-laptop "$T/win.lock" "^flock -F $T/win.lock " --on laptop --tk "$T/tk.dll"
for sig in TERM INT HUP; do
  if wants stop-running; then
    why=""; rm -f "$T/launched"
    stop_env LOCK="$T/lock" MODE=hang REDIRECT_WAIT=40 TIMEOUT=40 -- > "$T/sig.out" 2>&1 & p=$!
    for _ in $(seq 1 100); do [ -e "$T/launched" ] && break; sleep 0.1; done; sleep 2
    kill -$sig $p; b=$(pgrep -P $p -f 'lib/desktop.sh$'); for i in 1 2 3 4 5 6; do sleep 0.4; kill -TERM $b $p 2>/dev/null; done
    freed=""; for _ in $(seq 1 300); do busy "$T/lock" || { freed=1; break; }; sleep 0.1; done
    [ -n "$freed" ] || why="$why the lock was never freed;"
    [ "$(state)" = "$before" ] || why="$why the lock was free before the copy was back;"
    pgrep -f "$FAKE_GAME" > /dev/null && why="$why the game still runs;"
    ends_in $p 5 || why="$why run didn't end;"; wait $p 2>/dev/null; rc=$?; [ $rc = $(sig_rc $sig) ] || why="$why exit $rc;"
    grep -q 'RUNNER RESULT: FAIL' "$T/sig.out" || why="$why no result line;"; rm -rf "$C"/*-shots
    judge stop-running-$sig "$why" "$T/sig.out"
  fi
done
for at in pre watch refused; do
  if wants stop-laptop-$at; then
    why=""; rm -f "$T/lap.calls"; ps_=1; prc=0; [ $at = watch ] || ps_=4; [ $at != refused ] || prc=2
    stop_env WINHOST=nowhere.invalid PRE_SECS=$ps_ PRE_RC=$prc -- --on laptop --tk "$T/tk.dll" > "$T/sig.out" 2>&1 & p=$!
    want=pre; [ $at = watch ] && want=launch
    for _ in $(seq 1 100); do grep -qx $want "$T/lap.calls" 2>/dev/null && break; sleep 0.1; done; sleep 0.5; kill -TERM $p; sleep 6; kill -TERM $p 2>/dev/null
    for _ in $(seq 1 300); do busy "$T/win.lock" || break; kill -0 $p 2>/dev/null || { why="$why run ended before its backend;"; break; }; sleep 0.1; done
    if [ $at = refused ]; then grep -q post "$T/lap.calls" && why="$why another run's state was undone;"
    else grep -q interrupted "$T/sig.out" || why="$why the backend never got the signal;"; grep -qx post-done "$T/lap.calls" || why="$why the lock was free before the laptop was back;"; fi
    ends_in $p 5 || why="$why run didn't end;"; wait $p 2>/dev/null
    judge stop-laptop-$at "$why" "$T/sig.out"
  fi
done
# two PCs, both busy (slowdesk.sh cleans up for 3 s, slowlaptop.sh for 8 s), then a host alone: no client may start
if wants stop-pair; then
  rm -f "$T"/host.done "$T"/client.done "$T"/client.started; why=""
  stop_env CWAN_RUN_DESKTOP_BACKEND="$T/slowdesk.sh" CWAN_RUN_LAPTOP_BACKEND="$T/slowlaptop.sh" -- --partner laptop --ready-wait 30 > "$T/sig.out" 2>&1 & p=$!
  for _ in $(seq 1 100); do [ -e "$T/client.started" ] && break; sleep 0.2; done; [ -e "$T/client.started" ] || why=" the client never started;"
  kill -TERM $p; sleep 1.5; kill -TERM $p
  busy "$T/desk.lock" && busy "$T/win.lock" || why="$why a lock was free during the cleanups;"
  for _ in $(seq 1 100); do busy "$T/desk.lock" || break; sleep 0.1; done; [ -e "$T/host.done" ] || why="$why desktop free before its cleanup ended;"
  [ -e "$T/client.done" ] && why="$why the desktop waited for the laptop;"; busy "$T/win.lock" || why="$why laptop free too early;"
  kill -0 $p 2>/dev/null || why="$why run didn't wait;"
  ends_in $p 15 || why="$why run didn't end;"; wait $p 2>/dev/null; rc=$?; [ $rc = 143 ] || why="$why exit $rc;"
  [ -e "$T/client.done" ] || why="$why the client's cleanup never ended;"; busy "$T/desk.lock" || busy "$T/win.lock" && why="$why a lock is held;"
  judge stop-pair "$why" "$T/sig.out"
fi
if wants stop-pair-host; then
  rm -f "$T/launched" "$T/laptop.ran"; why=""
  stop_env MODE=hang REDIRECT_WAIT=40 TIMEOUT=40 CWAN_RUN_LAPTOP_BACKEND="$F" -- --partner laptop --ready-wait 60 > "$T/sig.out" 2>&1 & p=$!
  for _ in $(seq 1 100); do [ -e "$T/launched" ] && break; sleep 0.1; done; sleep 2; kill -TERM $p; sleep 1
  busy "$T/win.lock" && why="$why the laptop is held with nothing on it;"; busy "$T/desk.lock" || why="$why desktop free during its cleanup;"
  for _ in $(seq 1 300); do busy "$T/desk.lock" || break; sleep 0.1; done; [ "$(state)" = "$before" ] || why="$why the copy wasn't back;"
  ends_in $p 5 || why="$why run didn't end;"; wait $p 2>/dev/null; [ -e "$T/laptop.ran" ] && why="$why the client started;"
  judge stop-pair-host "$why" "$T/sig.out"
fi

# the --tk run installs the toolkit during the run: check the output of a run that prints the hashes
if [ "$only" = "  " ] || [[ "$only" == *" deploy-and-park "* ]]; then
  o=$(cd "$T" && env GAME_NAME="$FAKE_GAME" LOCK="$T/lock" LAUNCH="$T/launch" FAKE_LL="$LL" MODE=pass R_STEAM_ARGV0_RE="^$T/fs/steamrt64/steam\$" R_NVRM_CMD="$T/nvrm" \
    bash "$T/repo/tools/selftest/run" "$T/MyTest.dll" --tk "$T/tk.dll" --plugin "MyMod=$T/MyMod.dll" 2>&1)
  tkh=$(sha256sum "$T/tk.dll" | cut -c1-16); modh=$(sha256sum "$T/MyMod.dll" | cut -c1-16)
  if echo "$o" | grep -q "toolkit: $tkh (--tk)" && echo "$o" | grep -q "deployed MyMod: $modh" && echo "$o" | grep -q "parked: Loose.dll SomeMod"; then pass=$((pass+1)); echo "ok   deploy-and-park"; else fail=$((fail+1)); echo "FAIL deploy-and-park"; echo "$o" | sed 's/^/     | /'; fi
fi
kill $steam_pid 2>/dev/null
echo "-- $pass passed, $fail failed"
[ $fail = 0 ]
