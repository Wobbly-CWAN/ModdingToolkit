#!/bin/bash
# Starts a game copy the way CWAN does on Linux: Steam Linux Runtime + Proton, the shared prefix compatdata/1211020,
# and the winhttp override for this launch only. Usage: launch-proton.sh <copy dir> <exe name> [game args...]
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$repo/local.env" ] || { echo "Copy $repo/local.env.example to $repo/local.env and fill it in." >&2; exit 1; }
. "$repo/local.env"
COPY="$1"; EXE="$2"; shift 2
STEAM="$STEAM_ROOT"
SLR="$STEAM/steamapps/common/SteamLinuxRuntime_4"
PROTON="$STEAM/steamapps/common/Proton - Experimental"
LIB="$STEAM_LIBRARY"
cd "$COPY" || exit 1
exec env \
  STEAM_COMPAT_DATA_PATH="$LIB/steamapps/compatdata/1211020" \
  STEAM_COMPAT_CLIENT_INSTALL_PATH="$STEAM" \
  STEAM_COMPAT_APP_ID=1211020 SteamAppId=1211020 SteamGameId=1211020 \
  STEAM_COMPAT_INSTALL_PATH="$COPY" \
  STEAM_COMPAT_LIBRARY_PATHS="$STEAM/steamapps:$LIB/steamapps" \
  STEAM_COMPAT_TOOL_PATHS="$PROTON:$SLR" \
  STEAM_COMPAT_MOUNTS="$COPY" \
  WINEDLLOVERRIDES="winhttp=n,b" \
  "$SLR/_v2-entry-point" --verb=waitforexitandrun -- "$PROTON/proton" waitforexitandrun "$COPY/$EXE" "$@"
