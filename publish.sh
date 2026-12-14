#!/usr/bin/env bash
# Build PuckControl.dll, stage it in workshop/content, and upload workshop/item.json to the Steam Workshop.
#   ./publish.sh --dry-run   sign in through Steam and check every file; upload nothing
#   ./publish.sh             create the item (first run) or update it
#   ./publish.sh --replace-gallery   also swap the gallery images for workshop/images/*
set -euo pipefail
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
DOTNET="$(command -v dotnet || echo "$HOME/.dotnet/dotnet")"
"$DOTNET" build src/PuckControl.csproj -c Release -nologo -v q
. tools/game-copy.sh
rm -rf ./workshop/content
mkdir -p "workshop/content/$B"   # Puck only loads a mod from the folder named after its build
cp "$DLL" "workshop/content/$B/"
cp LICENSE PUCK-EXCEPTION.txt licenses/Apache-2.0.txt workshop/content/
"$DOTNET" run --project tools/WorkshopUpload -c Release -- workshop/item.json "$@"
