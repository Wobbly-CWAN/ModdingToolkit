#!/usr/bin/env bash
# Offline test of the "game processes" block of run.sh, lib/desktop.sh and tests/run-selftest.sh: which processes count
# as a copy's game, and which may be signalled. Matching is tested on a fake /proc folder (fake pids, no signals, and no
# fake game that other sessions' runners would see). Signals are tested on processes this script starts itself, named
# "Wobbly Fake-<pid>-". No game, nothing outside a temp folder. Usage: tools/selftest/test-gamepids.sh
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd); repo=$(cd "$here/../.." && pwd)
T=$(mktemp -d /tmp/selftest-gamepids.XXXX) || exit 1
cleanup() { local p; for p in $(jobs -pr); do kill -9 "$p" 2>/dev/null; done;   # only our own running children
  rm -rf "$T"; }
trap cleanup EXIT
fails=0; n=0
check() { n=$((n + 1)); if [ "$2" = "$3" ]; then return; fi; fails=$((fails + 1)); echo "FAIL $src: $1: got '$2', wanted '$3'"; }
block() { sed -n '/^# >>> game processes/,/^# <<< game processes/p' "$1"; }
w() { local p=${1//\//\\}; printf 'Z:%s' "$p"; }   # a unix path in wine's form
fake() { local pid=$1; shift; mkdir -p "$proc_dir/$pid"; printf '%s\0' "$@" > "$proc_dir/$pid/cmdline"; }
list() { game_pids "$1" | sort -n | tr '\n' ' ' | sed 's/ $//'; }

ref=$(block "$here/lib/desktop.sh")
for f in "$here/run.sh" "$here/lib/desktop.sh" "$repo/tests/run-selftest.sh"; do
  src=${f#"$repo/"}
  check "has the same block as lib/desktop.sh" "$([ -n "$ref" ] && [ "$(block "$f")" = "$ref" ] && echo yes)" yes
  [ -n "$(block "$f")" ] || { check "has the block" no yes; continue; }
  eval "$(block "$f")"
  game_name="Wobbly Life"
  proc_dir=$(mktemp -d "$T/proc.XXXX") || exit 1   # the block sets /proc; this is a fake one

  # ---- the real paths (they need not exist) ----
  steam="/mnt/data_linux/SteamLibrary/steamapps/common/Wobbly Life"
  test_copy="/mnt/data_linux/cwan-test/Wobbly Life"
  real1=/mnt/data_linux/cwan-copies/realcopy-1
  old=/mnt/data_linux/cwan-copies/old-1.1.0.0
  fake 101 "$(w "$steam")\\Wobbly Life.exe" -screen-width 1920
  fake 102 "$steam/Wobbly Life_EOS.exe"
  fake 103 'S:\common\Wobbly Life\Wobbly Life.exe'
  fake 111 "$(w "$test_copy")\\Wobbly Life.exe"
  fake 112 "$test_copy/Wobbly Life_EOS.exe"
  fake 121 'Z:\mnt\data_linux\cwan-copies\realcopy-1\Wobbly Life.exe' -screen-fullscreen 0
  fake 122 'Z:\mnt\data_linux\cwan-copies\realcopy-1\Wobbly Life_EOS.exe'
  fake 123 'Z:\mnt\data_linux\cwan-copies\realcopy-1\UnityCrashHandler64.exe'
  fake 124 'c:\windows\system32\steam.exe' "$real1/Wobbly Life.exe"
  fake 125 python3 "/x/proton" waitforexitandrun "$real1/Wobbly Life.exe"
  fake 126 'Z:\mnt\data_linux\cwan-copies\realcopy-1\sub\Wobbly Life.exe'
  fake 127 'Wobbly Life.exe'
  fake 128 './Wobbly Life.exe'
  fake 129 'D:\mnt\data_linux\cwan-copies\realcopy-1\Wobbly Life.exe'
  fake 131 "$(w "$old")\\Wobbly Life.exe"
  fake 132 "$(w "$old-x")\\Wobbly Life.exe"
  check "cwan-test copy, not the Steam install" "$(list "$test_copy")" "111 112"
  check "trailing slash" "$(list "$test_copy/")" "111 112"
  check "realcopy-1, both exes; no crash handler, wrapper, subfolder, bare name, other drive" "$(list "$real1")" "121 122"
  check "old-1.1.0.0" "$(list "$old")" 131
  check "old-1.1.0.0-x" "$(list "$old-x")" 132
  check "parent folder" "$(list /mnt/data_linux/cwan-copies)" ""
  check "a bare folder name" "$(list realcopy-1)" ""
  check "every game" "$(list "")" "101 102 103 111 112 121 122 126 127 128 129 131 132"

  # ---- symlinks ----
  mkdir -p "$T/real/Copy One" "$T/other"; ln -sfn "$T/real/Copy One" "$T/link"
  proc_dir=$(mktemp -d "$T/proc.XXXX") || exit 1
  fake 201 "$(w "$T/real/Copy One")\\Wobbly Life.exe"
  fake 202 "$(w "$T/link")\\Wobbly Life.exe"
  fake 203 "$(w "$T/other")\\Wobbly Life.exe"
  check "the copy given as a link" "$(list "$T/link")" "201 202"
  check "the copy given as its target" "$(list "$T/real/Copy One")" "201 202"

  # ---- signals: our own processes, the real /proc ----
  proc_dir=/proc; game_name="Wobbly Fake-$$-"
  ( exec -a "$(w "$test_copy")\\${game_name}.exe" sleep 60 ) & ours=$!
  ( exec -a "$(w "$steam")\\${game_name}.exe" sleep 60 ) & theirs=$!
  sleep 60 & plain=$!
  sleep 0.3
  alive() { kill -0 "$1" 2>/dev/null && [ "$(ps -o state= -p "$1")" != Z ] && echo yes || echo no; }
  check "lists only our copy's" "$(list "$test_copy")" "$ours"
  signal_copy_game KILL "" "$ours" "$theirs" "$plain"; signal_copy_game KILL "$real1" "$ours" "$theirs" "$plain"; sleep 0.2
  check "no folder or another copy: nothing signalled" "$(alive $ours) $(alive $theirs) $(alive $plain)" "yes yes yes"
  # a stale list, as after a pid was reused: the other two pids are no longer (never were) this copy's game
  signal_copy_game TERM "$test_copy" "$ours" "$theirs" "$plain"; sleep 0.3
  check "TERM reaches only our copy's" "$(alive $ours) $(alive $theirs) $(alive $plain)" "no yes yes"
  wait "$ours" 2>/dev/null
  ( exec -a "$(w "$test_copy")\\${game_name}_EOS.exe" sleep 60 ) & ours=$!; sleep 0.3
  signal_copy_game KILL "$test_copy" "$theirs" "$ours"; sleep 0.3
  check "KILL reaches only our copy's" "$(alive $ours) $(alive $theirs) $(alive $plain)" "no yes yes"
  kill "$theirs" "$plain" 2>/dev/null; wait "$ours" "$theirs" "$plain" 2>/dev/null
done
echo "$((n - fails)) of $n checks passed"
[ $fails = 0 ]
