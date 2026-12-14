#!/usr/bin/env bash
# Two-process check of server support: a dedicated server and a second game that joins it as a client, both
# headless, both running the mod, over real NGO messages on localhost (see src/NetTest.cs).
#   tools/check-server.sh            WORK=/var/tmp/puck-srv PORT=30950 by default
set -uo pipefail
. "$(dirname "$0")/game-copy.sh"
WORK="${WORK:-/var/tmp/puck-srv}"
PORT="${PORT:-30950}"
mkdir -p "$WORK"
launch() {   # name, port, env...
  local name=$1 port=$2; shift 2
  copy_game "$WORK/$name"
  ( cd "$WORK/$name" && run_game "$WORK/$name.log" "$@" PUCK_SERVER_CONFIG="{\"port\":$port,\"name\":\"pc-$name\",\"maxPlayers\":4,\"isPublic\":false}" -- -nographics ) &
}
launch net-server "$PORT" PUCKCONTROL_NETTEST=server
sleep 20   # let the server load its rink before the client knocks
launch net-client "$((PORT + 1))" PUCKCONTROL_NETTEST=client PUCKCONTROL_NETTEST_PORT="$PORT"
wait
rc=0
for side in server client; do
  verdict=$(grep -o 'NetTest\] \(PASS\|FAIL.*\)' "$WORK/net-$side.log" | tail -1)
  echo "== $side: ${verdict:-no verdict}"
  grep -h '^  FAIL' "$WORK/net-$side.log" | sed 's/^/   /'
  [[ "$verdict" == *PASS ]] || rc=1
done
exit $rc
