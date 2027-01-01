#!/usr/bin/env bash
# Builds a mod's shaders into shaders.<major.minor>.bundle, the file ModAssets.LoadShader picks by the game's Unity
# version, and records the sources it was built from in sources.sha256 beside it. CI can't run Unity, so commit the
# built files and let the mod's build embed them.
# Usage: [UNITY=<path to the Unity editor binary>] build-shaders.sh <folder with shaders> <output folder> [--check]
#        (--check builds nothing: exit 1 if the shaders changed since the bundle was built)
set -eu
[ $# -ge 2 ] || { echo "usage: build-shaders.sh <folder with shaders> <output folder> [--check]" >&2; exit 2; }
tools=$(cd "$(dirname "$0")" && pwd)
src=$(cd "$1" && pwd)
out=$2
sums() { (cd "$src" && find . -maxdepth 1 -type f \( -name '*.shader' -o -name '*.compute' -o -name '*.cginc' -o -name '*.h' -o -name '*.hlsli' \) | LC_ALL=C sort | xargs sha256sum); }
if [ "${3:-}" = "--check" ]; then
  if diff <(sums) "$out/sources.sha256" >/dev/null; then echo "the built shaders match $1"; exit 0; fi
  echo "$1 changed since the bundle was built: run build-shaders.sh" >&2; diff <(sums) "$out/sources.sha256" >&2 || true; exit 1
fi
unity="${UNITY:-$HOME/Unity/Hub/Editor/2022.3.62f2/Editor/Unity}"
[ -x "$unity" ] || { echo "no Unity editor at $unity (set UNITY)" >&2; exit 2; }
name=$(basename "$src")
proj=$(mktemp -d "${TMPDIR:-/tmp}/cwan-shaders.XXXXXX")
keep=0
trap '[ "$keep" = 1 ] || rm -rf "$proj"' EXIT
mkdir -p "$proj/Assets/Editor" "$proj/Assets/$name" "$proj/Packages" "$proj/Logs"
printf '{ "dependencies": { "com.unity.modules.assetbundle": "1.0.0" } }\n' > "$proj/Packages/manifest.json"
cp "$tools/BuildBundle.cs" "$proj/Assets/Editor/"
find "$src" -maxdepth 1 -type f \( -name '*.shader' -o -name '*.compute' -o -name '*.cginc' -o -name '*.h' -o -name '*.hlsli' \) -exec cp {} "$proj/Assets/$name/" \;
log="$proj/Logs/build.log"
CWAN_SHADERS="$name" "$unity" -batchmode -nographics -quit -projectPath "$proj" -buildTarget Win64 -executeMethod CwanBuildBundle.Build -logFile "$log" || true
grep -E "CWAN: |Shader error|error CS" "$log" | grep -v LogAssemblyErrors || true
if ! grep -q "CWAN: built" "$log" || grep -q "Shader error" "$log"; then keep=1; echo "the build failed: $log" >&2; exit 1; fi
file=$(cat "$proj/built-as.txt")
mkdir -p "$out"
cp "$proj/Bundles/$(printf '%s' "$name" | tr '[:upper:]' '[:lower:]')" "$out/$file"
sums > "$out/sources.sha256"
ls -l "$out"
