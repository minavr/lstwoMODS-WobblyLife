#!/usr/bin/env bash
# Linux counterpart of build-core.ps1: build lstwoMODS Core and copy its output into lib/.
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$SCRIPT_DIR/paths.sh"
export DOTNET_ROOT="$(dirname "$DOTNET")"
LIB_DIR="$SCRIPT_DIR/lstwoMODS WobblyLife/lib"

echo "Building lstwoMODS_Core (Release)..."
"$DOTNET" build "$CORE_PROJECT" -c Release --nologo -v q

echo "Copying Core output into lib/..."
for f in lstwoMODS_Core.dll lstwoMODS.ImGui.Shared.dll lstwoMODS_Core.xml DynamicExpresso.Core.dll; do
    if [[ -f "$CORE_OUTPUT/$f" ]]; then
        cp -v "$CORE_OUTPUT/$f" "$LIB_DIR/$f"
    else
        echo "WARNING: $CORE_OUTPUT/$f not found, skipped." >&2
    fi
done
echo "Done."
