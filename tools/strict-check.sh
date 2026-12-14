#!/usr/bin/env bash
# Builds a toolkit source tree against the REAL (non-publicized) game DLLs. Every error is a member the
# release build (GameLibs, publicized, no IgnoresAccessChecksTo) would compile but crash on at JIT time in game.
# Usage: strict-check.sh <repo dir>   (e.g. . for this repo)
set -euo pipefail
tk=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$tk/local.env" ] || { echo "Copy $tk/local.env.example to $tk/local.env and fill it in." >&2; exit 1; }
. "$tk/local.env"
repo=$(realpath "$1")
managed="$GAME_REF_COPY/Wobbly Life_Data/Managed"
[ -d "$managed" ] || managed="$GAME_REF_COPY/Wobbly Life_EOS_Data/Managed"
tmp=$(mktemp -d /tmp/strict-check.XXXXXX)
trap 'rm -rf "$tmp"' EXIT
cp "$repo/Directory.Build.props" "$repo/NuGet.Config" "$tmp/"
rsync -a --exclude bin --exclude obj "$repo/src/ModdingToolkit/" "$tmp/src/"
python3 -I - "$tmp/src/ModdingToolkit.csproj" "$managed" <<'PY'
import sys, re, pathlib
p = pathlib.Path(sys.argv[1]); s = p.read_text()
# Drop the GameLibs / publicizer package refs and both reference groups, then add plain references to the real DLLs.
s = re.sub(r'\s*<ItemGroup Condition="\'\$\(WobblyLifeDir\)\' [!=]= \'\'">.*?</ItemGroup>', '', s, flags=re.S)
s = re.sub(r'\s*<PropertyGroup Condition="\'\$\(WobblyLifeDir\)\' [!=]= \'\'">.*?</PropertyGroup>', '', s, flags=re.S)
s = re.sub(r'\s*<Target Name="DeployToGame".*?</Target>', '', s, flags=re.S)
s = re.sub(r'\s*<None Include="\.\./\.\./README.md".*?/>', '', s)
libs = ["Game","Assembly-CSharp","HawkNetworking","HawkNetworkingPlugins","ModWobblyLife","Sandbox","Space","Utils","IngameDebugConsole.Runtime","Rewired_Core","UnityEngine.UI","Unity.TextMeshPro","Unity.Addressables","Unity.ResourceManager","Unity.Localization","Unity.Postprocessing.Runtime"]
refs = "".join(f'    <Reference Include="{l}" HintPath="{sys.argv[2]}/{l}.dll" Private="false" />\n' for l in libs)
s = s.replace("</Project>", f"  <ItemGroup>\n{refs}  </ItemGroup>\n</Project>")
p.write_text(s)
PY
cd "$tmp" && out=$(dotnet build src/ModdingToolkit.csproj -c Release 2>&1 || true)
errs=$(printf '%s\n' "$out" | grep -E 'error CS' | sed "s|$tmp/src/||" | sort -u || true)
# Roslyn doesn't import private members from a non-publicized DLL, so private access shows as CS1061/CS0117/CS0246
# ("does not contain a definition", "type not found") as well as CS0122/CS1540. The GameLibs build of the same tree is
# clean, so every error here is something the release build compiles but crashes on in game.
n=$(printf '%s' "$errs" | grep -c . || true)
echo "non-public game members used: $n"
printf '%s\n' "$errs" | sed 's/ \[.*//' | head -100

# The self-test kit, if this tree has it: its csproj builds against the real DLLs as they are with StrictGameDir.
kn=0
if [ -f "$repo/src/ModdingToolkit.Testing/ModdingToolkit.Testing.csproj" ]; then
  kout=$(cd "$repo" && dotnet build src/ModdingToolkit.Testing/ModdingToolkit.Testing.csproj -c Release -o "$tmp/kit-out" -p:StrictGameDir="$GAME_REF_COPY" 2>&1 || true)
  kerrs=$(printf '%s\n' "$kout" | grep -E 'error CS|error MSB|error NU' | sed "s|$repo/||" | sort -u || true)
  kn=$(printf '%s' "$kerrs" | grep -c . || true)
  echo "self-test kit, non-public game members used: $kn"
  printf '%s\n' "$kerrs" | sed 's/ \[.*//' | head -100
fi
[ "$n" -eq 0 ] && [ "$kn" -eq 0 ]
