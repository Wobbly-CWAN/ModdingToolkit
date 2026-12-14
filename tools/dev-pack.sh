#!/usr/bin/env bash
# Packs a dev build of the toolkit for mods to build and test against, into the local feed ($WORK/local-feed).
# Usage: tools/dev-pack.sh <version>     e.g. tools/dev-pack.sh 0.4.2
# Writes:
#   WobblyCWAN.ModdingToolkit.<version>-dev.<stamp>.nupkg   the package carries the -dev suffix
#   ModdingToolkit-<commit>-game.dll (+ .xml)              the same DLL, to install in a game copy
#   ModdingToolkit.Testing-<commit>.dll                     the self-test kit built against it
# The DLL's own version (and so its [BepInPlugin] version) stays plain <version>: BepInEx 5 skips a plugin whose
# version has a suffix ("Skipping type ... because its version is invalid"), so never pass a -dev version as Version.
set -euo pipefail
tk=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$tk/local.env" ] || { echo "Copy $tk/local.env.example to $tk/local.env and fill it in." >&2; exit 1; }
. "$tk/local.env"
[ $# -eq 1 ] && [[ "$1" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "usage: tools/dev-pack.sh <major.minor.patch>" >&2; exit 2; }
ver=$1; feed="$WORK/local-feed"; mkdir -p "$feed"
commit=$(git -C "$tk" rev-parse --short HEAD)
[ -z "$(git -C "$tk" status --porcelain -- src)" ] || echo "warning: src/ has uncommitted changes; the files are named after $commit" >&2
stamp=$(date +%Y%m%d%H%M%S)
out=$(mktemp -d /tmp/dev-pack.XXXXXX)
dotnet pack "$tk/src/ModdingToolkit" -c Release -p:Version="$ver" -p:PackageVersion="$ver-dev.$stamp" -o "$feed" | grep -E 'Successfully|error' || true
dotnet build "$tk/src/ModdingToolkit.Testing" -c Release -p:Version="$ver" -o "$out" | grep -E ' error |Error\(s\)' || true
for f in ModdingToolkit.dll ModdingToolkit.Testing.dll; do [ -f "$out/$f" ] || { echo "missing $out/$f" >&2; exit 1; }; done
if grep -a -q IgnoresAccessChecksTo "$out/ModdingToolkit.dll"; then echo "ModdingToolkit.dll carries IgnoresAccessChecksTo (a WobblyLifeDir build); not staging it" >&2; exit 1; fi
cp "$out/ModdingToolkit.dll" "$feed/ModdingToolkit-$commit-game.dll"
[ -f "$out/ModdingToolkit.xml" ] && cp "$out/ModdingToolkit.xml" "$feed/ModdingToolkit-$commit-game.xml"
cp "$out/ModdingToolkit.Testing.dll" "$feed/ModdingToolkit.Testing-$commit.dll"
echo "packed $ver-dev.$stamp from $commit into $feed"
