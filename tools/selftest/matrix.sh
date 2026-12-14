#!/usr/bin/env bash
# The same self-test on several game copies and exes, one after the other, with a summary table.
# Usage: [env...] tools/selftest/matrix.sh <guid> <test.dll> [<copy dir>|<exe> ...]
# Without copy|exe pairs it uses MATRIX from local.env: one "<copy dir>|<exe>" per line. Every other env setting
# (TK, PLUGINS, EXPECT, REJECT, CFG, ...) goes to each run.sh unchanged; OUT is set per run under one matrix folder.
# PAUSE (default /tmp/wobbly-life-selftest.pause): while that file exists, the matrix waits before its next run.
# Stops at the first run that refuses (exit 2: a game running, an earlier run's leftovers), since the next would too.
# Exit 0 when every run passed.
set -u
tk_repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
[ -f "$tk_repo/local.env" ] || { echo "Copy $tk_repo/local.env.example to $tk_repo/local.env and fill it in." >&2; exit 2; }
. "$tk_repo/local.env"
[ $# -ge 2 ] || { echo "usage: tools/selftest/matrix.sh <guid> <test.dll> [<copy dir>|<exe> ...]" >&2; exit 2; }
guid=$1; test_dll=$2; shift 2
declare -a pairs=()
if [ $# -gt 0 ]; then pairs=("$@")
else while IFS= read -r l; do l=${l%%#*}; l=$(echo "$l" | sed 's/^ *//; s/ *$//'); [ -n "$l" ] && pairs+=("$l"); done <<< "${MATRIX:-}"; fi
[ ${#pairs[@]} -gt 0 ] || { echo "no copies: pass <copy dir>|<exe> pairs or set MATRIX in local.env" >&2; exit 2; }
m="$WORK/selftest-runs/$guid/matrix-$(date +%Y%m%d-%H%M%S)"; mkdir -p "$m"
pause=${PAUSE:-/tmp/wobbly-life-selftest.pause}
declare -a rows=(); all=0
for pr in "${pairs[@]}"; do
  c=${pr%%|*}; e=${pr#*|}; [ "$e" = "$pr" ] && e="Wobbly Life_EOS.exe"
  name="$(basename "$c") $( [ "$e" = "Wobbly Life.exe" ] && echo Steam || echo Crossplay )"
  o="$m/$(basename "$c")-$( [ "$e" = "Wobbly Life.exe" ] && echo steam || echo eos )"
  # Pausing: touch the pause file; the matrix waits here, between runs, until it's gone. Never stop or kill the
  # script itself: a run killed mid-way can't put its copy back.
  if [ -e "$pause" ]; then echo "paused before $name: remove $pause to go on"; while [ -e "$pause" ]; do sleep 10; done; echo "resumed"; fi
  echo "=== $name"
  COPY="$c" OUT="$o" "$tk_repo/tools/selftest/run.sh" "$guid" "$test_dll" "$e" 2>&1 | tee "$m/$(basename "$o").txt"
  rc=${PIPESTATUS[0]}
  res=$(grep -h '\[selftest\] RESULT' "$o/LogOutput.log" 2>/dev/null | sed 's/.*RESULT //' | head -1)
  rows+=("$(printf '%-28s exit %s  %s' "$name" "$rc" "${res:-no RESULT}")")
  [ "$rc" = 0 ] || all=1
  [ "$rc" = 2 ] && { echo "run refused; stopping the matrix"; break; }
done
echo; echo "=== matrix: $m"; printf '%s\n' "${rows[@]}" | tee "$m/summary.txt"
exit $all
