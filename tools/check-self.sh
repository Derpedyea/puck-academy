#!/usr/bin/env bash
# One gameplay self-test on a disposable Linux install. Build first with ./build.sh --build-only.
set -euo pipefail
. "$(dirname "$0")/game-copy.sh"
[[ -f "$DLL" ]] || { echo "Missing $DLL. Run ./build.sh --build-only first." >&2; exit 1; }
work=$(mktemp -d /var/tmp/puck-self.XXXXXXXX)
trap 'rm -rf "${work:?}/game"' EXIT
echo "Testing $B. Log and layouts in $work"
copy_game "$work/game"
cd "$work/game"
rc=0
run_game "$work/server.log" PUCKCONTROL_SELFTEST=1 PUCKCONTROL_DUMP="$work/layouts.json" \
  PUCK_SERVER_CONFIG="{\"port\":${PORT:-30777},\"name\":\"pc-selftest\",\"maxPlayers\":1,\"isPublic\":false}" \
  -- -nographics || rc=$?
grep -E '^  FAIL|\[PuckControl\]\[SelfTest\] .' "$work/server.log" || echo "No self-test verdict"
(( rc == 0 )) || exit "$rc"
grep -Fq '[PuckControl][SelfTest] PASS' "$work/server.log"
