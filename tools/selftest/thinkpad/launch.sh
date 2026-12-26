#!/usr/bin/env bash
# Runs ON the ThinkPad, inside the sandbox remote.sh makes: launch.sh <copy dir> <exe name> [game args...]
# lib/desktop.sh calls it as its launcher (R_LAUNCH). Starts the game with Proton on the test prefix.
set -u
ROOT=${TP_ROOT:?}; STEAM=${STEAM_ROOT:?}; COPY=$1; EXE=$2; shift 2
APPID=1211020
SLR="$ROOT/slr"; PROTON="$STEAM/steamapps/common/Proton - Experimental"; COMPAT="$ROOT/library/steamapps/compatdata/$APPID"
cd "$COPY" || exit 1
exec env \
  DISABLE_VK_LAYER_VALVE_steam_fossilize_1=1 DISABLE_VK_LAYER_VALVE_steam_overlay_1=1 DXVK_FRAME_RATE="${TP_FPS:-30}" \
  STEAM_COMPAT_DATA_PATH="$COMPAT" STEAM_COMPAT_CLIENT_INSTALL_PATH="$STEAM" \
  STEAM_COMPAT_APP_ID=$APPID SteamAppId=$APPID SteamGameId=$APPID \
  STEAM_COMPAT_INSTALL_PATH="$COPY" STEAM_COMPAT_LIBRARY_PATHS="$STEAM/steamapps:$ROOT/library/steamapps" \
  STEAM_COMPAT_TOOL_PATHS="$PROTON:$SLR" STEAM_COMPAT_MOUNTS="$COPY:$ROOT" \
  WINEDLLOVERRIDES="winhttp=n,b" \
  "$SLR/_v2-entry-point" --verb=waitforexitandrun -- "$PROTON/proton" waitforexitandrun "$COPY/$EXE" "$@"
