#!/bin/bash
# Standalone LAN discovery test: compiles Port/runtime/LanDiscovery.cs with the test
# harness using mcs (no Unity, no game assembly) and runs it. The host responder and
# the unicast subnet scanner live in one process, so this exercises the real sockets.
set -euo pipefail

HERE=$(cd "$(dirname "$0")" && pwd)
. "$HERE/common.sh"
[ -x "$MCS" ] || die "mcs not found"

OUT="$HERE/build"
mkdir -p "$OUT"

"$MCS" -target:exe -out:"$OUT/LanDiscoveryTest.exe" \
    "$ROOT/Port/runtime/LanDiscovery.cs" "$HERE/LanDiscoveryTest.cs"
"$MONO" "$OUT/LanDiscoveryTest.exe" | tee "$OUT/lan_discovery.log"
