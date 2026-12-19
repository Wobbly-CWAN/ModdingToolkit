#!/usr/bin/env bash
# Builds a toolkit source tree against the REAL (non-publicized) game DLLs. Every error is a member the
# release build (GameLibs, publicized, no IgnoresAccessChecksTo) would compile but crash on at JIT time in game.
# Usage: strict-check.sh <repo dir>   (e.g. . for this repo)
set -euo pipefail
tk=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$tk/local.env" ] || { echo "Copy $tk/local.env.example to $tk/local.env and fill it in." >&2; exit 1; }
. "$tk/local.env"
repo=$(realpath "$1")
[ -d "$GAME_REF_COPY/Wobbly Life_Data/Managed" ] || [ -d "$GAME_REF_COPY/Wobbly Life_EOS_Data/Managed" ] || { echo "no Managed folder in GAME_REF_COPY=$GAME_REF_COPY" >&2; exit 1; }
tmp=$(mktemp -d /tmp/strict-check.XXXXXX)
trap 'rm -rf "$tmp"' EXIT
cp "$repo/Directory.Build.props" "$repo/NuGet.Config" "$tmp/"
rsync -a --exclude bin --exclude obj "$repo/src/ModdingToolkit/" "$tmp/src/"
# StrictGameDir: WobblyCWAN.Sdk references the real DLLs in that copy as they are, instead of GameLibs.
cd "$tmp" && out=$(dotnet build src/ModdingToolkit.csproj -c Release -p:StrictGameDir="$GAME_REF_COPY" 2>&1 || true)
errs=$(printf '%s\n' "$out" | grep -E 'error CS|: error ' | sed "s|$tmp/src/||" | sort -u || true)
# Roslyn doesn't import private members from a non-publicized DLL, so private access shows as CS1061/CS0117/CS0246
# ("does not contain a definition", "type not found") as well as CS0122/CS1540. The GameLibs build of the same tree is
# clean, so every error here is something the release build compiles but crashes on in game.
n=$(printf '%s' "$errs" | grep -c . || true)
echo "non-public game members used: $n"
printf '%s\n' "$errs" | sed 's/ \[.*//' | head -100

# The self-test kit, if this tree has it: its csproj builds against the real DLLs as they are with StrictGameDir.
kn=0
if [ -f "$repo/src/ModdingToolkit.Testing/ModdingToolkit.Testing.csproj" ]; then
  # One framework per build and output folder: with a shared -o, the two frameworks' toolkit DLLs overwrite each other
  # and the kit compiles against the wrong one (CS0012 BasePlugin, ~200 errors on some runs).
  kout=""
  for f in net472 net6.0; do
    kout+=$(cd "$repo" && dotnet build src/ModdingToolkit.Testing/ModdingToolkit.Testing.csproj -c Release -f $f -o "$tmp/kit-out/$f" -p:StrictGameDir="$GAME_REF_COPY" 2>&1 || true)$'\n'
  done
  kerrs=$(printf '%s\n' "$kout" | grep -E 'error CS|error MSB|error NU' | sed "s|$repo/||" | sort -u || true)
  kn=$(printf '%s' "$kerrs" | grep -c . || true)
  echo "self-test kit, non-public game members used: $kn"
  printf '%s\n' "$kerrs" | sed 's/ \[.*//' | head -100
fi
[ "$n" -eq 0 ] && [ "$kn" -eq 0 ]
