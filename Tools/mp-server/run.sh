#!/bin/bash
# Run the standalone Broforce matchmaking/relay server.
#
#   ./run.sh                         # listen on UDP 10007, advertise 127.0.0.1
#   ./run.sh --address 100.64.0.1    # advertise the Mac's Tailscale/LAN address
#   ./run.sh --port 10007 --verbose
#
# The process is a plain Mono program: it loads the *original* game assembly and
# calls the game's own FuckNet/MatchMaking server code (see README.md).
set -euo pipefail

HERE=$(cd "$(dirname "$0")" && pwd)
. "$HERE/common.sh"
check_tools

if [ ! -x "$HERE/build/Matchmaker.exe" ]; then
    "$HERE/build.sh"
fi

exec env MONO_PATH="$HERE/lib" "$MONO" "$HERE/build/Matchmaker.exe" "$@"
