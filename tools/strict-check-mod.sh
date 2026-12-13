#!/usr/bin/env bash
# Builds a mod project against the REAL (non-publicized) game DLLs. Every error is a member the release build
# (GameLibs, publicized, no IgnoresAccessChecksTo) would compile but crash on at JIT time in game.
# Usage: strict-check-mod.sh <repo dir> <project name>   (e.g. ../CheatsMenu CheatsMenu)
set -euo pipefail
tk=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$tk/local.env" ] || { echo "Copy $tk/local.env.example to $tk/local.env and fill it in." >&2; exit 1; }
. "$tk/local.env"
repo=$(realpath "$1"); proj="$2"
managed="$GAME_REF_COPY/Wobbly Life_Data/Managed"
[ -d "$managed" ] || managed="$GAME_REF_COPY/Wobbly Life_EOS_Data/Managed"
tmp=$(mktemp -d /tmp/strict-check-mod.XXXXXX)
trap 'rm -rf "$tmp"' EXIT
rsync -a --exclude bin --exclude obj "$repo/$proj/" "$tmp/$proj/"
# NuGet.Config: relative local feeds point back at the repo's parent.
python3 -I - "$repo/NuGet.Config" "$tmp/NuGet.Config" "$repo" <<'PY'
import sys, re, pathlib, os
s = pathlib.Path(sys.argv[1]).read_text()
s = re.sub(r'value="(\.\.?/[^"]*)"', lambda m: 'value="%s"' % os.path.normpath(os.path.join(sys.argv[3], m.group(1))), s)
pathlib.Path(sys.argv[2]).write_text(s)
PY
python3 -I - "$tmp/$proj/$proj.csproj" "$managed" <<'PY'
import sys, re, pathlib
p = pathlib.Path(sys.argv[1]); s = p.read_text()
s = re.sub(r'\s*<ItemGroup Condition="\'\$\(WobblyLifeDir\)\' != \'\'">.*?</ItemGroup>', '', s, flags=re.S)
s = re.sub(r'\s*<Target Name="DeployToGame".*?</Target>', '', s, flags=re.S)
s = re.sub(r'\s*<PackageReference Include="WobblyLife.GameLibs"[^>]*/>', '', s)
s = s.replace('$(PkgWobblyLife_GameLibs)/lib/', sys.argv[2] + '/')
p.write_text(s)
PY
cd "$tmp" && out=$(dotnet build "$proj/$proj.csproj" -c Release 2>&1 || true)
errs=$(printf '%s\n' "$out" | grep -E 'error CS|error MSB|error NU' | sed "s|$tmp/||" | sort -u || true)
n=$(printf '%s' "$errs" | grep -c . || true)
echo "non-public game members used: $n"
printf '%s\n' "$errs" | sed 's/ \[.*//' | head -100
[ "$n" -eq 0 ]
