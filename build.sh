#!/usr/bin/env bash
# Build PuckControl.dll and install it as a local Puck plugin.
#   ./build.sh              build + install into the Steam copy of Puck
#   ./build.sh --build-only    compile without installing
#   PUCK_DIR=/path ./build.sh
set -euo pipefail
if (( $# > 1 )) || [[ $# == 1 && $1 != --build-only ]]; then
  echo "usage: $0 [--build-only]" >&2
  exit 2
fi
PUCK_DIR="${PUCK_DIR:-$HOME/.local/share/Steam/steamapps/common/Puck}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
DOTNET="$(command -v dotnet || echo "$HOME/.dotnet/dotnet")"
[[ -x "$DOTNET" ]] || { echo "Install the .NET SDK (8 or newer) to build Puck Academy." >&2; exit 1; }
"$DOTNET" build "$(dirname "$0")/src/PuckControl.csproj" -c Release -p:PuckDir="$PUCK_DIR" -nologo -v q
[[ ${1:-} == --build-only ]] && exit 0
. "$(dirname "$0")/tools/game-copy.sh"
D="$PUCK_DIR/Plugins/PuckControl"
mkdir -p "$D/$B"
# Copy then rename: a running Puck keeps the old file mapped, so never overwrite it in place.
cp "$DLL" "$D/$B/.PuckControl.dll.new"
mv -f "$D/$B/.PuckControl.dll.new" "$D/$B/PuckControl.dll"
rm -f "${D:?}/PuckControl.dll"   # where Puck looked before B1572
echo "Installed to $D/$B - restart Puck, then enable it under Mods."
