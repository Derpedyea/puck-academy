#!/usr/bin/env bash
# Goalie check: one headless game per level, in parallel, each firing the same shot battery at a goalie bot.
# "none" is the control: the same shots on an empty net, which should all go in.
#   tools/check-goalie.sh [levels="none easy normal hard"]     PROBE=1 also measures the goalie body, PROBE=2 = the puck-playing check instead of the shots, PROBE=3 = the behind-the-net check, SPOTS="left angle,one-timer" fires only those, REPS=3 repeats the battery, TICK=400 sets the physics tick rate (game default 100), TRACE=1 logs where the goalie stood at each shot, TRACE=2 every tick of the first passes
# Mute it like the other checks (see AGENTS.md).
set -uo pipefail
. "$(dirname "$0")/game-copy.sh"
WORK="${WORK:-/var/tmp/puck-goalie}"
LEVELS="${1:-none easy normal hard}"
rm -rf "$WORK"; mkdir -p "$WORK"
port="${PORT:-30880}"
for l in $LEVELS; do
  copy_game "$WORK/$l"
  ( cd "$WORK/$l" && T=$((900 * ${REPS:-1})) run_game "$WORK/$l.log" PUCKCONTROL_GOALIETEST=$l PUCKCONTROL_GOALIEPROBE="${PROBE:-0}" PUCKCONTROL_GOALIESPOTS="${SPOTS:-}" PUCKCONTROL_GOALIETRACE="${TRACE:-0}" PUCKCONTROL_GOALIEREPS="${REPS:-1}" PUCKCONTROL_GOALIETICK="${TICK:-}" PUCK_SERVER_CONFIG="{\"port\":$port,\"name\":\"pc-goalie-$l\",\"maxPlayers\":1,\"isPublic\":false}" -- -nographics ) &
  port=$((port + 1))
done
wait
for l in $LEVELS; do
  echo "== $l"
  sed -n '/\[PuckControl\]\[Goalie\]/,/\[PuckControl\]\[Goalie\] /p' "$WORK/$l.log" | grep -v '^\[PuckControl\]\[Goalie\]$' || echo "  no result"
done
