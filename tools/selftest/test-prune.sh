#!/usr/bin/env bash
# Offline test of the snapshot pruning (old_snapshots and prune_snapshots in lib/common.sh): fake files in a temp folder,
# no game. That a run prunes after a restore is checked by the prune scenarios of tools/selftest/test-run.sh.
# Usage: tools/selftest/test-prune.sh
set -u
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
. "$here/lib/common.sh"
T=$(mktemp -d /tmp/selftest-prune-test.XXXX) || exit 1
trap 'rm -rf "$T"' EXIT
pass=0; fail=0
check() { if [ "$2" = "$3" ]; then pass=$((pass+1)); echo "ok   $1"; else fail=$((fail+1)); echo "FAIL $1: got '$2', wanted '$3'"; fi; }
make() {   # make <folder> <kind-copy> <count>: <count> snapshots, seconds 01.. ; mtimes run the other way round
  local i s; mkdir -p "$1"
  for i in $(seq 1 "$3"); do s=$(printf '%02d' "$i"); : > "$1/$2.bak-20260101-1200$s.tar.gz"; touch -d "2026-02-01 12:00:00 $i seconds ago" "$1/$2.bak-20260101-1200$s.tar.gz"; done
}
count() { find "$1" -maxdepth 1 -type f -name "$2.bak-*" | wc -l; }
names() { (cd "$1" && ls | LC_ALL=C sort); }

D="$T/d 1"
make "$D" saves-realcopy-1 12
check twelve-pruned "$(prune_snapshots "$D" saves realcopy-1 10)" 2
check twelve-left "$(count "$D" saves-realcopy-1)" 10
check oldest-by-name-went "$(names "$D" | head -1)" saves-realcopy-1.bak-20260101-120003.tar.gz
check again-nothing "$(prune_snapshots "$D" saves realcopy-1 10)" 0

D="$T/prefix"
for c in old-1.1.0.0 old-1.1.0.0-after-run1 "Wobbly Life" "Wobbly" old-1x1x0x0; do make "$D" "saves-$c" 12; done
before=$(names "$D" | grep -v '^saves-old-1\.1\.0\.0\.bak-')
check prefix-pruned "$(prune_snapshots "$D" saves old-1.1.0.0 10)" 2
check prefix-others-untouched "$(names "$D" | grep -v '^saves-old-1\.1\.0\.0\.bak-')" "$before"
check space-pruned "$(prune_snapshots "$D" saves "Wobbly Life" 10)" 2
check space-left "$(count "$D" "saves-Wobbly Life")" 10
check shorter-name-untouched "$(count "$D" saves-Wobbly)" 12
make "$D" 'saves-a*b' 3; make "$D" saves-axxb 12
check glob-chars-literal "$(prune_snapshots "$D" saves 'a*b' 1)" 2
check glob-chars-others "$(count "$D" saves-axxb)" 12
make "$D" config-old-1.1.0.0 12
prune_snapshots "$D" saves old-1.1.0.0 1 > /dev/null
check other-kind-untouched "$(count "$D" config-old-1.1.0.0)" 12

D="$T/real"
make "$D" real-steam-saves 30; make "$D" saves-realcopy-1 12
prune_snapshots "$D" saves realcopy-1 10 > /dev/null
check real-untouched "$(count "$D" real-steam-saves)" 30
check real-kind-refused "$(prune_snapshots "$D" real-steam saves 10)/$(count "$D" real-steam-saves)" 0/30

D="$T/hand"
make "$D" saves-realcopy-1 11
hand=(saves-realcopy-1.bak-before-fix.tar.gz saves-realcopy-1.bak-20250101-000000-keep.tar.gz saves-realcopy-1.bak-20250101-000000.tar.gz.old
      saves-realcopy-1.bak-20250101-000000.zip saves-realcopy-1.bak-2025010-000000.tar.gz saves-realcopy-1.bak-20250101.tar.gz
      "saves-realcopy-1.bak-20250101-000000 (copy).tar.gz" keep-saves-realcopy-1.bak-20250101-000000.tar.gz saves-realcopy-1-20250101-000000.tar.gz)
for h in "${hand[@]}"; do : > "$D/$h"; done
mkdir "$D/saves-realcopy-1.bak-20240101-000000.tar.gz"
: > "$T/target"; ln -s "$T/target" "$D/saves-realcopy-1.bak-20240101-000001.tar.gz"
check hand-pruned "$(prune_snapshots "$D" saves realcopy-1 10)" 1
missing=""; for h in "${hand[@]}"; do [ -f "$D/$h" ] || missing="$missing $h"; done
check hand-untouched "$missing" ""
check link-untouched "$([ -L "$D/saves-realcopy-1.bak-20240101-000001.tar.gz" ] && [ -f "$T/target" ] && echo yes)" yes
check folder-untouched "$([ -d "$D/saves-realcopy-1.bak-20240101-000000.tar.gz" ] && echo yes)" yes

D="$T/current"
make "$D" saves-c 12; cur="$D/saves-c.bak-20260101-120001.tar.gz"
check current-pruned "$(prune_snapshots "$D" saves c 10 "$cur")" 1
check current-kept "$([ -f "$cur" ] && echo yes)" yes

D="$T/few"
make "$D" saves-c 9
check fewer "$(prune_snapshots "$D" saves c 10)/$(count "$D" saves-c)" 0/9
check no-match "$(prune_snapshots "$D" saves nobody 10)" 0
check keep-zero "$(prune_snapshots "$D" saves c 0)/$(count "$D" saves-c)" 0/9
check keep-empty "$(prune_snapshots "$D" saves c "")/$(count "$D" saves-c)" 0/9
check missing-folder "$(prune_snapshots "$T/nothing here" saves c 10 2>&1)" 0

echo "-- $pass passed, $fail failed"
[ $fail = 0 ]
