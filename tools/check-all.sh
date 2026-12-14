#!/usr/bin/env bash
# Runs the headless checks in parallel, one throwaway game copy and port per job:
# the pace check split one drill per instance, plus N self-tests. Prints a combined report.
#   tools/check-all.sh [selftests=2]
set -uo pipefail
. "$(dirname "$0")/game-copy.sh"
WORK="${WORK:-/var/tmp/puck-par}"   # WORK=/var/tmp/x PORT=31000 tools/check-all.sh runs beside another checkout
SELFTESTS="${1:-2}"
rm -rf "$WORK"; mkdir -p "$WORK"
port="${PORT:-30780}"; jobs=()
launch() {   # name, env...
  local name=$1; shift
  copy_game "$WORK/$name"
  ( cd "$WORK/$name" && T=1500 run_game "$WORK/$name.log" "$@" PUCK_SERVER_CONFIG="{\"port\":$port,\"name\":\"pc-$name\",\"maxPlayers\":1,\"isPublic\":false}" -- -nographics ) &
  jobs+=("$name"); port=$((port + 1))
}
for d in ${PACE_DRILLS:-push carry left right snake eight behind circuit}; do launch "pace-$d" PUCKCONTROL_PACE=1 PUCKCONTROL_PACE_DRILLS=$d; done
for i in $(seq 1 "$SELFTESTS"); do launch "selftest-$i" PUCKCONTROL_SELFTEST=1; done
launch lagtest PUCKCONTROL_LAGTEST=1   # ping simulation: restarts as a host and times its own skater's inputs
launch practice PUCKCONTROL_LAGTEST=practice   # the game's own Practice button (hosts on its fixed port, 30609)
echo "running ${#jobs[@]} instances in parallel..."
wait
echo "== pace (best of 2 driving styles per drill, real skating physics, puck carried for the bot)"
for d in ${PACE_DRILLS:-push carry left right snake eight behind circuit}; do grep -h -E "^  $d +gold" "$WORK/pace-$d.log" || echo "  $d: no result"; done
echo "== self-tests"
for i in $(seq 1 "$SELFTESTS"); do
  echo "  selftest-$i: $(grep -o 'SelfTest\] \(PASS\|FAIL.*\)' "$WORK/selftest-$i.log" || echo 'no verdict') $(grep -E '^  FAIL' "$WORK/selftest-$i.log" | tr '\n' ';')"
done
echo "== ping simulation (host's own skater, key -> server input)"
echo "  lagtest: $(grep -o 'LagTest\] \(PASS\|FAIL.*\)' "$WORK/lagtest.log" || echo 'no verdict')"
grep -h -E 'LagTest\] (ping|stick)|LagTest\] FAIL ' "$WORK/lagtest.log" | sed 's/.*LagTest\] /    /'
echo "== Practice button"
echo "  practice: $(grep -o 'LagTest\] \(PASS\|FAIL.*\)' "$WORK/practice.log" || echo 'no verdict')"
