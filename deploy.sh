#!/usr/bin/env bash
# Linux counterpart of deploy.ps1: build the solution and copy the plugin DLLs into the game.
# The lstwoMODS_Overlay is a separate win-x64 process and is NOT deployed here.
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$SCRIPT_DIR/paths.sh"
export DOTNET_ROOT="$(dirname "$DOTNET")"
LIB_DIR="$SCRIPT_DIR/lstwoMODS WobblyLife/lib"
BUILD_OUT="$SCRIPT_DIR/lstwoMODS WobblyLife/bin/Release/net472"

"$SCRIPT_DIR/build-core.sh"

echo "Building the WobblyLife solution (Release)..."
"$DOTNET" build "$SCRIPT_DIR/lstwoMODS WobblyLife.sln" -c Release --nologo -v q

mkdir -p "$GAME_PLUGINS"

echo "Deploying to $GAME_PLUGINS ..."
for f in lstwoMODS_Core.dll lstwoMODS.ImGui.Shared.dll DynamicExpresso.Core.dll CustomItems.dll; do
    [[ -f "$LIB_DIR/$f" ]] && cp -v "$LIB_DIR/$f" "$GAME_PLUGINS/$f" || echo "WARNING: $LIB_DIR/$f missing" >&2
done
for f in lstwoMODS_WobblyLife.dll lstwoMODS.WobblyLife.SharedObjects.dll; do
    [[ -f "$BUILD_OUT/$f" ]] && cp -v "$BUILD_OUT/$f" "$GAME_PLUGINS/$f" || echo "WARNING: $BUILD_OUT/$f missing" >&2
done
echo "Done."
