#!/usr/bin/env bash
# Sim vs a real connection, all headless. "Seen" = key press until your own skater visibly moves (src/LagTest.cs).
#   1. a host with the ping sim at 0 and RTT ms
#   2. a dedicated server + a client joining through a UDP relay that adds 0, then RTT ms round trip
# The sim is right if host-at-RTT matches client-through-RTT. Mute it like every game run (AGENTS.md):
#   ALSA_CONFIG_PATH=/dev/null PULSE_SERVER=unix:/nonexistent tools/check-lag-real.sh      RTT=100 by default
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
. "$ROOT/tools/game-copy.sh"
WORK="${WORK:-/var/tmp/puck-lagreal}"
PORT="${PORT:-30970}"
RTT="${RTT:-100}"
mkdir -p "$WORK"
launch() {   # name, port, env...
  local name=$1 port=$2; shift 2
  copy_game "$WORK/$name"
  ( cd "$WORK/$name" && run_game "$WORK/$name.log" "$@" PUCK_SERVER_CONFIG="{\"port\":$port,\"name\":\"pc-$name\",\"maxPlayers\":4,\"isPublic\":false}" -- -nographics )
}
seen() { grep -ho 'LagTest\] \(seen .*\|client ping .*\|PASS\|FAIL.*\)' "$@" | sed 's/^LagTest\] /  /'; }

echo "== host, ping sim"
launch host "$PORT" PUCKCONTROL_LAGTEST=seen PUCKCONTROL_LAGTEST_SIMS="0,$RTT"
seen "$WORK/host.log"

for d in 0 "$RTT"; do
  echo "== dedicated server + client, relay adds $d ms round trip"
  launch server "$PORT" PUCKCONTROL_LAGTEST=server &
  srv=$!
  sleep 20   # let the server load its rink
  python3 -I "$ROOT/tools/udp-delay.py" "$((PORT + 5))" "$PORT" "$d" &
  relay=$!
  launch client "$((PORT + 1))" PUCKCONTROL_LAGTEST=client PUCKCONTROL_LAGTEST_PORT="$((PORT + 5))" PUCKCONTROL_LAGTEST_LABEL="client, real $d ms"
  wait "$srv"; kill "$relay" 2>/dev/null
  seen "$WORK/client.log"
done
rm -rf "${WORK:?}"/host "${WORK:?}"/server "${WORK:?}"/client
