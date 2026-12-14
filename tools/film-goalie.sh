#!/usr/bin/env bash
# Films the goalie demo: a short cut of the shot battery on one level, GPU batchmode (no window, no -nographics),
# then trims to the shots, stamps the level and save tally on each frame, and encodes an mp4.
#   tools/film-goalie.sh [level=hard] [out=goalie-<level>.mp4]     needs ffmpeg + python3-pillow. Mute it (AGENTS.md).
#   PROBE=2 films the puck-playing check instead (loose pucks the goalie goes out and shoots away).
set -uo pipefail
. "$(dirname "$0")/game-copy.sh"
LEVEL="${1:-hard}"; OUT="${2:-$PWD/goalie-$LEVEL.mp4}"
W="${WORK:-/var/tmp/puck-goalie-film}"
rm -rf "$W"; mkdir -p "$W/frames" "$W/stamped"
copy_game "$W/game"
( cd "$W/game" && T=900 run_game "$W/log.txt" PUCKCONTROL_GOALIETEST="$LEVEL" PUCKCONTROL_GOALIEFILM="$W/frames" PUCKCONTROL_GOALIEPROBE="${PROBE:-0}" \
    PUCK_SERVER_CONFIG="{\"port\":${PORT:-30960},\"name\":\"pc-goalie-film\",\"maxPlayers\":1,\"isPublic\":false}" -- )
[ -f "$W/frames/shots.csv" ] || { echo "no shots.csv; see $W/log.txt"; grep -h "Goalie\]" "$W/log.txt" | tail -5; exit 1; }
python3 - "$W" "$LEVEL" <<'PY'
import csv, os, sys
from PIL import Image, ImageDraw, ImageFont
w, level = sys.argv[1], sys.argv[2]
font = ImageFont.truetype("/usr/share/fonts/TTF/DejaVuSans-Bold.ttf", 34)
big = ImageFont.truetype("/usr/share/fonts/TTF/DejaVuSans-Bold.ttf", 64)
shots = list(csv.DictReader(open(f"{w}/frames/shots.csv")))
n = saves = 0
for i, s in enumerate(shots):
    a, b = int(s["fired"]) - 20, int(s["decided"]) + 45
    for f in range(a, b):
        src = f"{w}/frames/f{f:05d}.jpg"
        if not os.path.exists(src): continue
        im = Image.open(src).convert("RGB"); d = ImageDraw.Draw(im)
        done = f >= int(s["decided"])
        sv = saves + (done and s["result"] == "save")
        d.rectangle((24, 24, 520, 112), fill=(0, 0, 0))
        d.text((40, 30), f"AI goalie: {level}", font=font, fill=(255, 255, 255))
        play = s["result"] not in ("save", "goal")
        d.text((40, 70), f"loose puck, {s['spot']}" if play else f"shot {i+1}/{len(shots)}  saves {sv}/{i + done}", font=font, fill=(200, 200, 200))
        if done:
            txt, col = {"save": ("SAVE", (90, 220, 120)), "clear": ("CLEARED", (90, 220, 120)), "stay": ("STAYS HOME", (90, 220, 120)), "left": ("NOT CLEARED", (240, 80, 70))}.get(s["result"], ("GOAL", (240, 80, 70)))
            tw = d.textlength(txt, font=big); d.text(((im.width - tw) / 2, 140), txt, font=big, fill=col, stroke_width=3, stroke_fill=(0, 0, 0))
        im.save(f"{w}/stamped/s{n:05d}.jpg", quality=90); n += 1
    saves += s["result"] == "save"
print(f"{len(shots)} shots, {saves} saved, {n} frames")
PY
ffmpeg -y -loglevel error -framerate 50 -i "$W/stamped/s%05d.jpg" -c:v libx264 -pix_fmt yuv420p -crf 22 -movflags +faststart "$OUT"
echo "wrote $OUT"
