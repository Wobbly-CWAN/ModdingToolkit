#!/usr/bin/env bash
# Builds a stripped, publicized set of the game's own assemblies from a local install.
# Fallback for when the WobblyLife.GameLibs NuGet package is missing or outdated.
#
#   tools/make-gamelibs.sh "<game install dir>" <output dir> [version]
#
# Produces:
#   <output dir>/lib/*.dll                              publicized, method bodies stripped
#   <output dir>/WobblyLife.GameLibs.Local.<ver>.nupkg  local-feed package (never publish it)
# Use the nupkg through a local folder feed, or point -p:WobblyLifeDir at the install instead.
# Needs: dotnet SDK, zip. Reads the install, never writes to it.
set -euo pipefail

install_dir="${1:?usage: $0 <game install dir> <output dir> [version]}"
out="${2:?usage: $0 <game install dir> <output dir> [version]}"
ver="${3:-}"
managed="$install_dir/Wobbly Life_Data/Managed"
[ -d "$managed" ] || { echo "not found: $managed" >&2; exit 1; }

if [ -z "$ver" ]; then
  # STANDALONEWINDOWS64_1.2.0.0-e212af2372d -> 1.2.0
  ver="$(sed -E 's/^[A-Za-z0-9]+_([0-9]+(\.[0-9]+){1,3})-.*/\1/' "$install_dir/version.txt" | tr -d '\r\n')"
fi

work="$(mktemp -d /tmp/cwan-gamelibs-XXXXXX)"
trap 'rm -rf "$work"' EXIT
mkdir -p "$out/lib"

cat > "$work/NuGet.Config" <<'CFG'
<configuration><packageSources><clear /><add key="nuget.org" value="https://api.nuget.org/v3/index.json" /></packageSources></configuration>
CFG
dotnet tool install BepInEx.AssemblyPublicizer.Cli --version 0.4.3 --tool-path "$work/tool" --configfile "$work/NuGet.Config" >/dev/null
pub="$work/tool/assembly-publicizer"

# Game assemblies only. mscorlib, System.*, netstandard, UnityEngine*, Mono.* clash with the reference assemblies.
for dll in "$managed"/*.dll; do
  n="$(basename "$dll")"
  case "$n" in
    mscorlib.dll|netstandard.dll|System.*.dll|System.dll|Mono.*.dll|UnityEngine*.dll|Unity.*.dll|Accessibility.dll) continue ;;
  esac
  "$pub" "$dll" --output "$out/lib/$n" --strip --overwrite >/dev/null 2>&1 || { echo "skip (publicize failed): $n" >&2; rm -f "$out/lib/$n"; }
done

pkg="$work/pkg"
mkdir -p "$pkg"
cp -r "$out/lib" "$pkg/lib"
cat > "$pkg/WobblyLife.GameLibs.Local.nuspec" <<NUSPEC
<?xml version="1.0" encoding="utf-8"?>
<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
  <metadata>
    <id>WobblyLife.GameLibs.Local</id>
    <version>$ver</version>
    <authors>local</authors>
    <description>Locally generated stripped, publicized Wobbly Life assemblies. Not redistributable.</description>
  </metadata>
</package>
NUSPEC
(cd "$pkg" && zip -qr "$out/WobblyLife.GameLibs.Local.$ver.nupkg" .)
echo "done: $(ls "$out/lib" | wc -l) assemblies, version $ver, package $out/WobblyLife.GameLibs.Local.$ver.nupkg"
