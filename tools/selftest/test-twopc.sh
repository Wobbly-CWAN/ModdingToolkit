#!/usr/bin/env bash
# Offline test of tools/selftest/twopc.sh's locks: no game, no laptop, nothing outside a temp folder. A stand-in run.sh
# (the host) and a stand-in laptop runner with one nested level, as run-win-tk.sh has; lock files in the temp folder;
# ssh, scp and nc are stubs. It never touches the shared /tmp/wobbly-life-selftest*.lock files.
# Usage: tools/selftest/test-twopc.sh [scenario ...]   (VERBOSE=1 prints each run's output)
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
T=$(mktemp -d /tmp/selftest-twopc-test.XXXX)
trap 'rm -rf "$T"' EXIT
mkdir -p "$T/repo/tools/selftest/lib" "$T/work" "$T/copy/BepInEx" "$T/bin"
cp "$here/twopc.sh" "$T/repo/tools/selftest/"; cp "$here"/lib/{pairlock.sh,common.sh} "$T/repo/tools/selftest/lib/"
for c in ssh scp nc; do printf '#!/bin/sh\necho "%s $*" >> "%s/net.calls"\nexit 1\n' "$c" "$T" > "$T/bin/$c"; chmod +x "$T/bin/$c"; done
echo x > "$T/Test.dll"
cat > "$T/repo/local.env" <<EOT
WORK="$T/work"
COPY="$T/copy"
TWOPC_HOST_IP=10.9.9.9
TWOPC_WIN_HOST=10.9.9.8
TWOPC_WIN_RUNNER="\${TWOPC_WIN_RUNNER:-$T/runner.sh}"
EOT
# the host. HOST=ok | fail (ends without a ready line) | gone (ready, RESULT, over at once) | crashed (ready, the game gone
# without a RESULT, the runner still cleaning up) | slow (cleans up for 3 s)
cat > "$T/repo/tools/selftest/run.sh" <<'EOF2'
#!/bin/bash
exec 9> "${LOCK:-$CWAN_DESK_LOCK}"; flock -n 9 || { echo "REFUSED: desktop held"; exit 2; }
echo "${CWAN_WIN_LOCK_HELD:-}" > "$T_DIR/host.started"
log="$T_DIR/copy/BepInEx/LogOutput.log"; : > "$log"
[ "${HOST:-ok}" = fail ] && exit 1
trap 'exit 130' INT TERM
[ "${HOST:-ok}" = slow ] && trap 'sleep 3 9>&-; : > "$T_DIR/host.done"' EXIT
echo "[selftest] TWOPC READY host" >> "$log"
case "${HOST:-ok}" in
  gone) echo "[selftest] RESULT PASS" >> "$log"; exit 0;;
  crashed) echo "the game closed without a RESULT line"; sleep 8 9>&-; exit 1;;
  slow) sleep 60 9>&-;;
  *) sleep 8 9>&-; echo "[selftest] RESULT PASS" >> "$log";;
esac
EOF2
# the laptop runner. CLIENT=ok | die (killed mid-run) | slow (cleans up for 8 s)
cat > "$T/runner.sh" <<'EOF2'
#!/bin/bash
if [ -z "${INNER:-}" ]; then
  if [ -n "${CWAN_WIN_LOCK_HELD:-}" ]; then lock=(); else lock=(flock "$R_WIN_LOCK"); fi
  "${lock[@]}" env INNER=1 "$0" "$@"
  exit $?
fi
echo "$WINHOST ${CWAN_WIN_LOCK_HELD:-}" > "$T_DIR/client.started"
trap 'exit 130' INT TERM
[ "${CLIENT:-ok}" = slow ] && trap 'sleep 8; : > "$T_DIR/client.done"' EXIT
case "${CLIENT:-ok}" in die) kill -9 $$;; slow) sleep 60;; *) sleep 1;; esac
exit 0
EOF2
chmod +x "$T/repo/tools/selftest/run.sh" "$T/runner.sh"
desk="$T/desk.lock"; win="$T/win.lock"; : > "$desk"; : > "$win"
pass=0; fail=0; only=" $* "
want_only() { [ "$only" = "  " ] || [[ "$only" == *" $1 "* ]]; }
clean() { rm -rf "$T"/{host,client}.{started,done} "$T/net.calls" "$T/copy/BepInEx/LogOutput.log" "$T/work/selftest-runs"; }
busy() { ! flock -n "$1" true; }
report() {   # report <name> <why, empty when it passed> <output>
  if [ -z "$2" ]; then pass=$((pass+1)); echo "ok   $1"; else fail=$((fail+1)); echo "FAIL $1:$2"; echo "$3" | sed 's/^/     | /' | tail -25; fi
  [ -n "${VERBOSE:-}" ] && echo "$3" | sed 's/^/     | /'
}
# base [VAR=value ...]: the environment of one twopc.sh run
base() {
  ${ex:-} env -u CWAN_WIN_LOCK_HELD -u LOCK -u TWOPC_WIN_RUNNER -u WINHOST -u LOCK_WAIT PATH="$T/bin:$PATH" T_DIR="$T" \
    CWAN_DESK_LOCK="$desk" R_WIN_LOCK="$win" CWAN_TWOPC_NO_REACH=1 HOST_DLL="$T/Test.dll" HOST_GUID=cwan.host \
    CLIENT_DLL="$T/Test.dll" CLIENT_GUID=cwan.client CLIENT_TK=none "$@"
}
twopc() { base "$@" timeout 90 bash "$T/repo/tools/selftest/twopc.sh" t 2>&1; }
# check <name> <want exit> <rc> <output>: the common checks; fills $why
check() { why=""; [ "$3" = "$2" ] || why=" exit $3, wanted $2;"; busy "$desk" && why="$why desktop lock still held;"; busy "$win" && why="$why laptop lock still held;"; }

if want_only free; then clean; o=$(twopc); check free 0 $? "$o"
  [ "$(cat "$T/host.started" 2>/dev/null)" = 1 ] || why="$why the host didn't run with the lock flag;"
  [ "$(cat "$T/client.started" 2>/dev/null)" = "10.9.9.8 1" ] || why="$why the client didn't run;"
  report free "$why" "$o"; fi
for side in laptop desktop; do
  want_only $side-busy || continue; clean
  f=$win; [ $side = desktop ] && f=$desk
  exec 6>>"$f"; flock 6; o=$(twopc); rc=$?; exec 6>&-
  check $side-busy 2 $rc "$o"
  echo "$o" | grep -q "REFUSED: another run holds the $side" || why="$why no refusal;"
  [ -e "$T/host.started" ] || [ -e "$T/client.started" ] && why="$why something started;"
  report $side-busy "$why" "$o"
done
if want_only wait; then clean; flock -o "$win" sleep 6 & lk=$!; sleep 0.5; s=$SECONDS; o=$(twopc LOCK_WAIT=30); check wait 0 $? "$o"
  [ $((SECONDS - s)) -ge 5 ] || why="$why it didn't wait;"; wait $lk; report wait "$why" "$o"; fi
if want_only host-gone; then clean; o=$(twopc HOST=gone); check host-gone 1 $? "$o"
  echo "$o" | grep -q 'not starting the client' || why="$why no stop line;"
  echo "$o" | grep -q "never logged" && why="$why wrong 'never logged' line;"
  [ -e "$T/client.started" ] && why="$why the client started;"; report host-gone "$why" "$o"; fi
if want_only host-crashed; then clean; o=$(twopc HOST=crashed); check host-crashed 1 $? "$o"
  echo "$o" | grep -q 'not starting the client' || why="$why no stop line;"
  [ -e "$T/client.started" ] && why="$why the client started;"; report host-crashed "$why" "$o"; fi
if want_only host-fails; then clean; o=$(twopc HOST=fail); check host-fails 1 $? "$o"
  [ -e "$T/client.started" ] && why="$why the client started;"; report host-fails "$why" "$o"; fi
if want_only client-dies; then clean; o=$(twopc CLIENT=die); check client-dies 1 $? "$o"
  echo "$o" | grep -q 'client exit 137' || why="$why no client exit 137;"; report client-dies "$why" "$o"; fi
# a caller that holds both locks itself, with scratch/scripting/conceal-probe/run.sh's own lock lines
if want_only caller-holds-both; then clean
  o=$( (
    exec 8>"$win" 9>"$desk"
    while :; do flock 8; flock -n 9 && break; flock -u 8; flock 9; flock -n 8 && break; flock -u 9; done
    twopc CWAN_WIN_LOCK_HELD=1 LOCK="$T/multiplayer-inner.lock" 8>&- 9>&-
  ) 2>&1 ); check caller-holds-both 0 $? "$o"
  [ -e "$T/client.started" ] || why="$why the client didn't run;"; report caller-holds-both "$why" "$o"; fi
if want_only caller-holds-one; then clean
  exec 6>>"$win"; flock 6; flock -o "$desk" sleep 20 6>&- & lk=$!; sleep 0.5; s=$SECONDS
  o=$(twopc CWAN_WIN_LOCK_HELD=1 LOCK_WAIT=60); rc=$?; el=$((SECONDS - s)); kill $lk; wait $lk 2>/dev/null; exec 6>&-
  check caller-holds-one 2 $rc "$o"; [ $el -lt 5 ] || why="$why it waited while holding a lock;"; report caller-holds-one "$why" "$o"; fi
if want_only group-term; then clean
  ex=exec base HOST=slow CLIENT=slow setsid bash "$T/repo/tools/selftest/twopc.sh" t > "$T/group.out" 2>&1 & p=$!
  why=""
  for _ in $(seq 1 100); do [ -e "$T/client.started" ] && break; sleep 0.2; done
  [ -e "$T/client.started" ] || why=" the client never started;"
  if [ "$(ps -o pgid= "$p" | tr -d ' ')" = "$p" ]; then kill -TERM -- "-$p"; else why="$why not its own process group;"; kill "$p"; fi
  sleep 1; busy "$desk" || why="$why desktop free during the host's cleanup;"; busy "$win" || why="$why laptop free during the cleanups;"
  for _ in $(seq 1 50); do [ -e "$T/host.done" ] && break; sleep 0.2; done; sleep 1
  [ -e "$T/client.done" ] && why="$why the client's cleanup ended too early to tell;"
  busy "$desk" && why="$why desktop still held after the host's cleanup;"; busy "$win" || why="$why laptop free before the client's cleanup ended;"
  for _ in $(seq 1 60); do [ -e "$T/client.done" ] && break; sleep 0.2; done; sleep 1
  [ -e "$T/host.done" ] && [ -e "$T/client.done" ] || why="$why a cleanup never ran;"
  busy "$desk" || busy "$win" && why="$why a lock is still held after both cleanups;"
  wait "$p" 2>/dev/null; report group-term "$why" "$(cat "$T/group.out")"; fi
for w in 0 60; do
  name=two-sessions$([ $w = 0 ] || echo -wait); want_only $name || continue; clean
  twopc LOCK_WAIT=$w > "$T/a.out" & a=$!
  twopc LOCK_WAIT=$w > "$T/b.out" & b=$!
  wait $a; ra=$?; wait $b; rb=$?; got=$(printf '%s\n' $ra $rb | sort | tr '\n' ' ')
  exp="0 2 "; [ $w = 0 ] || exp="0 0 "
  why=""; [ "$got" = "$exp" ] || why=" exits $got, wanted $exp;"; busy "$desk" || busy "$win" && why="$why a lock is still held;"
  report $name "$why" "$(cat "$T/a.out" "$T/b.out")"
done
# A signal to twopc.sh alone while it waits for a lock ends it and its flock (which would otherwise stay in line)
for side in laptop desktop; do
  want_only wait-signal-$side || continue
  held=$win; fd=8; [ $side = desktop ] && { held=$desk; fd=7; }
  for sig in TERM INT HUP; do
    clean; why=""
    ( exec 6>>"$held"; flock 6; exec sleep 60 ) & h=$!
    until busy "$held"; do sleep 0.1; done
    # env --default-signal: a background job starts with INT ignored, which no trap can undo
    ex="exec env --default-signal=INT" base LOCK_WAIT=60 bash "$T/repo/tools/selftest/twopc.sh" t > "$T/sig.out" 2>&1 & p=$!
    f=""; for _ in $(seq 1 100); do f=$(pgrep -P $p -f "^flock -w [0-9]+ $fd\$") && break; sleep 0.1; done
    [ -n "$f" ] || why=" it never waited;"
    kill -$sig $p
    for _ in $(seq 1 30); do kill -0 $p 2>/dev/null || break; sleep 0.1; done
    kill -0 $p 2>/dev/null && why="$why the script didn't end;"
    [ -n "$f" ] && kill -0 $f 2>/dev/null && why="$why its flock is still waiting;"
    [ -e "$T/host.started" ] && why="$why the host started;"
    kill $p $f 2>/dev/null; wait $p 2>/dev/null; kill $h; wait $h 2>/dev/null
    busy "$desk" || busy "$win" && why="$why a lock is still held;"
    report wait-signal-$side-$sig "$why" "$(cat "$T/sig.out")"
  done
done
if want_only runner-ignores-flag; then clean; printf '#!/bin/sh\nexit 0\n' > "$T/old-runner.sh"
  o=$(twopc TWOPC_WIN_RUNNER="$T/old-runner.sh"); check runner-ignores-flag 2 $? "$o"
  [ -e "$T/host.started" ] && why="$why the host started;"; report runner-ignores-flag "$why" "$o"; fi
if want_only unreachable; then clean; o=$(twopc CWAN_TWOPC_NO_REACH= WINHOST=nowhere.invalid); check unreachable 2 $? "$o"
  echo "$o" | grep -q "doesn't answer on nowhere.invalid" || why="$why no reason;"
  [ -e "$T/host.started" ] && why="$why the host started;"; report unreachable "$why" "$o"; fi
echo "-- $pass passed, $fail failed"
[ $fail = 0 ]
