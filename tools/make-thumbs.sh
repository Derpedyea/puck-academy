#!/usr/bin/env bash
# Renders the F6 menu tile images headless (GPU batchmode, no window) into assets/thumbs/<id>.jpg (960x540).
# They're embedded in the DLL. Rerun after changing a drill or shot layout. Runs the last build: build first, and again after.
set -euo pipefail
cd "$(dirname "$0")/.."
. tools/game-copy.sh
W=/var/tmp/puck-thumbs
rm -rf "$W"; mkdir -p "$W/out"
copy_game "$W/game"
( cd "$W/game" && T=600 run_game "$W/log.txt" PUCKCONTROL_CAPTURE="$W/out" PUCKCONTROL_CAPTURE_ONLY=thumbs \
    PUCK_SERVER_CONFIG='{"port":30798,"name":"pc-thumbs","maxPlayers":1,"isPublic":false}' -- )
mkdir -p assets/thumbs
python3 - "$W/out" assets/thumbs <<'PY'
import sys, glob, os
from PIL import Image
src, dst = sys.argv[1], sys.argv[2]
W, H = 960, 540
shots = []
for f in sorted(glob.glob(os.path.join(src, "thumb-*.png"))):
    name = os.path.basename(f)[6:-4]
    im = Image.open(f).convert("RGB").resize((W, H), Image.LANCZOS)
    im.save(os.path.join(dst, name + ".jpg"), quality=80, optimize=True)
    if name.startswith("shot_"): shots.append(im)
# Mixed: a 2x2 of four spots
pick = [shots[i] for i in (6, 2, 5, 7) if i < len(shots)]
if len(pick) == 4:
    m = Image.new("RGB", (W, H))
    for i, im in enumerate(pick): m.paste(im.resize((W // 2, H // 2), Image.LANCZOS), ((i % 2) * W // 2, (i // 2) * H // 2))
    m.save(os.path.join(dst, "shot_mixed.jpg"), quality=80, optimize=True)
print("wrote", len(glob.glob(os.path.join(dst, "*.jpg"))), "thumbs")
PY
rm -rf "$W"
