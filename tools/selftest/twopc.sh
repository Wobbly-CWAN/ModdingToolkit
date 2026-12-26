#!/bin/bash
# A network self-test between two machines: the host on this desktop (tools/selftest/run.sh), the client on the laptop
# (a runner reached over SSH). It starts the host, waits until the host logs the kit's ready line ("TWOPC READY", see
# SelfTestPlugin.ReadyLine; tests/NetPartner logs it too), then starts the client, then waits for the host to finish.
# Exit 0 only when both runs end on RESULT PASS. It never kills a run: each runner has its own timeout.
#
# Usage: tools/selftest/twopc.sh <tag>
#
# Each side gets its own plugin set. The test plugin (GUID + DLL) is the one the runner writes [SelfTest] config for and
# reads the RESULT of: a mod's self-test, or tests/NetPartner when that side doesn't run the test.
#   HOST_DLL, HOST_GUID      the host's test plugin (GUID defaults to cwan.netpartner for NetPartner.dll)
#   HOST_TK, HOST_KIT        toolkit and kit DLLs, as run.sh's TK and KIT ("none": no toolkit, no kit)
#   HOST_PLUGINS             mod DLLs, as run.sh's PLUGINS ('<folder>=<dll>;...')
#   HOST_CFG                 more cfg lines after the network ones (printf %b), e.g. '[TwoPc]\nOrdered = on\n'
#   HOST_EXE                 default "Wobbly Life.exe"; HOST_COPY overrides COPY from local.env
#   HOST_GUEST_CFG           cfg files for the host's other plugins (guest self-tests), as run.sh's GUEST_CFG:
#                            '<guid>|<lines>' entries separated by newlines or ';;'
#   CLIENT_DLL, CLIENT_GUID, CLIENT_TK, CLIENT_KIT, CLIENT_PLUGINS, CLIENT_CFG, CLIENT_EXE, CLIENT_GUEST_CFG: the same for
#                            the laptop (CLIENT_TK is required: a DLL, or none for a run without the toolkit; CLIENT_KIT
#                            defaults to this repo's kit build, or none when the client is NetPartner)
#   PORT (27015), WAIT (seconds the host waits for the client, 600), TIMEOUT (each run's limit, 2400),
#   READY_WAIT (seconds to wait for the host's ready line, 900)
#   LOCK_WAIT (seconds to wait for both PCs' locks, 0: a busy PC is refused at once)
# Both locks are taken before either game starts (lib/pairlock.sh). A caller that holds them passes CWAN_WIN_LOCK_HELD=1
# (laptop) and LOCK=<own inner lock> (desktop).
# Machine settings, from local.env (they stay out of git):
#   TWOPC_HOST_IP            this desktop's address as the laptop sees it
#   TWOPC_WIN_HOST           the laptop's address for SSH (WINHOST, when set, comes first)
#   TWOPC_WIN_RUNNER         the laptop runner script on this machine (args: <out name> <dll> <guid> <timeout>; env TK,
#                            KIT, PLUGINS, CFG, EXE, WINHOST), e.g. scratch/toolkit-work/win/run-win-tk.sh. It must take
#                            no laptop lock when CWAN_WIN_LOCK_HELD is set.
# Output: $WORK/selftest-runs/twopc-<tag>-host.out (the host runner's output; its own run folder holds the log) and
# whatever the laptop runner writes for "twopc-<tag>".
set -u
die() { echo "twopc: $*" >&2; exit 2; }
tag=${1:-}; [[ "$tag" =~ ^[A-Za-z0-9_.-]+$ ]] || die "usage: twopc.sh <tag> (letters, digits, _ . -)"
here=$(cd "$(dirname "$0")" && pwd); repo=$(cd "$here/../.." && pwd)
[ -f "$repo/local.env" ] || die "copy local.env.example to local.env and fill it in"
. "$repo/local.env"
. "$here/lib/pairlock.sh"
: "${TWOPC_HOST_IP:?set TWOPC_HOST_IP in local.env}" "${TWOPC_WIN_HOST:?set TWOPC_WIN_HOST in local.env}" "${TWOPC_WIN_RUNNER:?set TWOPC_WIN_RUNNER in local.env}"
[ -x "$TWOPC_WIN_RUNNER" ] || [ -f "$TWOPC_WIN_RUNNER" ] || die "TWOPC_WIN_RUNNER not found: $TWOPC_WIN_RUNNER"

guid_for() { [ -n "$2" ] && { echo "$2"; return; }; [ "$(basename "$1")" = NetPartner.dll ] && echo cwan.netpartner; }
host_dll=${HOST_DLL:?set HOST_DLL}; client_dll=${CLIENT_DLL:?set CLIENT_DLL}
host_guid=$(guid_for "$host_dll" "${HOST_GUID:-}"); client_guid=$(guid_for "$client_dll" "${CLIENT_GUID:-}")
[ -n "$host_guid" ] || die "set HOST_GUID"; [ -n "$client_guid" ] || die "set CLIENT_GUID"
[ -f "$host_dll" ] || die "HOST_DLL not found: $host_dll"; [ -f "$client_dll" ] || die "CLIENT_DLL not found: $client_dll"
# The laptop runner needs the kit named; default: this repo's build, none for NetPartner.
kit_build="$repo/src/ModdingToolkit.Testing/bin/Release/net472/ModdingToolkit.Testing.dll"
if [ "$client_guid" = cwan.netpartner ]; then client_kit=${CLIENT_KIT:-none}; else client_kit=${CLIENT_KIT:-$kit_build}; fi
[ -n "${CLIENT_TK:-}" ] || die "set CLIENT_TK (a ModdingToolkit.dll, or none)"
port=${PORT:-27015}; wait_client=${WAIT:-600}; timeout=${TIMEOUT:-2400}; ready_wait=${READY_WAIT:-900}
copy=${HOST_COPY:-${COPY:?set COPY in local.env}}; copy=${copy%/}
log="$copy/BepInEx/LogOutput.log"
ready="TWOPC READY"
out_dir="${WORK:-/tmp}/selftest-runs"; mkdir -p "$out_dir" || exit 2
host_out="$out_dir/twopc-$tag-host.out"
win_host=${WINHOST:-$TWOPC_WIN_HOST}

grep -q CWAN_WIN_LOCK_HELD "$TWOPC_WIN_RUNNER" || die "the laptop runner ignores CWAN_WIN_LOCK_HELD and would wait for our own lock"
# a laptop that doesn't answer would be found only by its runner, after the host is up (CWAN_TWOPC_NO_REACH: offline tests)
if [ -z "${CWAN_TWOPC_NO_REACH:-}" ]; then
  nc -z -w 5 "$win_host" 22 2>/dev/null || { (exec 3<>"/dev/tcp/$win_host/22") 2>/dev/null; } \
    || die "the laptop doesn't answer on $win_host; DHCP moves it, set WIN_HOST"
fi

echo "twopc $tag: host $host_guid ($(basename "$host_dll")) on $(basename "$copy"), client $client_guid ($(basename "$client_dll")) on $win_host, UDP $port"
pair_lock "${LOCK_WAIT:-0}" "$out_dir/twopc-$tag-desktop-inner.lock" || exit 2
start=$(date +%s)
host_env=(COPY="$copy" TIMEOUT="$timeout"
  CFG="NetRole = host\nNetPort = $port\nNetWaitSeconds = $wait_client\n${HOST_CFG:-}")
[ -n "${HOST_TK:-}" ] && host_env+=(TK="$HOST_TK")
[ -n "${HOST_KIT:-}" ] && host_env+=(KIT="$HOST_KIT")
[ -n "${HOST_PLUGINS:-}" ] && host_env+=(PLUGINS="$HOST_PLUGINS")
[ -n "${HOST_GUEST_CFG:-}" ] && host_env+=(GUEST_CFG="$HOST_GUEST_CFG")
( pair_child desktop env "${host_env[@]}" "$here/run.sh" "$host_guid" "$host_dll" "${HOST_EXE:-Wobbly Life.exe}" ) > "$host_out" 2>&1 &
hp=$!

# The ready line, in a log the host's game wrote after we started (BepInEx starts a new log per launch).
fresh() { [ -f "$log" ] && [ "$(stat -c %Y "$log")" -ge "$start" ]; }
got=0
for _ in $(seq 1 $((ready_wait / 5))); do
  sleep 5
  fresh && grep -a -q "$ready" "$log" && { got=1; break; }
  kill -0 $hp 2>/dev/null || break
done
# a host that is over already: the client would join nothing
gone=0
if [ $got = 1 ] && { ! kill -0 $hp 2>/dev/null || grep -a -qE "^(RESULT after|ABORTED|the game (closed|quit)|ran [0-9]+s|interrupted)" "$host_out" || grep -a -q '\] RESULT' "$log"; }; then
  got=0; gone=1; echo "the host ended before the client could start; not starting the client"
fi
crc=""
if [ $got = 1 ]; then
  echo "host ready at $(date +%T); starting the client"
  client_env=(WINHOST="$win_host" TK="${CLIENT_TK:-}" KIT="$client_kit" EXE="${CLIENT_EXE:-Wobbly Life.exe}"
    CFG="NetRole = client\nNetHostIp = $TWOPC_HOST_IP\nNetPort = $port\n${CLIENT_CFG:-}")
  [ -n "${CLIENT_PLUGINS:-}" ] && client_env+=(PLUGINS="$CLIENT_PLUGINS")
  [ -n "${CLIENT_GUEST_CFG:-}" ] && client_env+=(GUEST_CFG="$CLIENT_GUEST_CFG")
  ( pair_child laptop env "${client_env[@]}" "$TWOPC_WIN_RUNNER" "twopc-$tag" "$client_dll" "$client_guid" "$timeout" )
  crc=$?
  echo "client exit $crc"
elif [ $gone = 0 ]; then
  echo "the host never logged '$ready' (see $host_out); not starting the client"
fi
wait $hp; hrc=$?
echo "host exit $hrc"
tail -15 "$host_out"
[ $got = 1 ] && [ "$hrc" = 0 ] && [ "$crc" = 0 ]
