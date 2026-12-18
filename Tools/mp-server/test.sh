#!/bin/bash
# End-to-end protocol test for the standalone matchmaking/relay server.
#
#   1. builds the server + test client
#   2. starts the server on a scratch port (default 10017)
#   3. runs the two-client protocol script (create / list / join / relay)
#   4. checks both the client assertions and the server log
#
# Exit code 0 = PASS, 1 = FAIL. Logs are left in ./build/server.log.
set -uo pipefail

HERE=$(cd "$(dirname "$0")" && pwd)
. "$HERE/common.sh"
check_tools

"$HERE/build.sh" || { echo "RESULT: FAIL (build)"; exit 1; }

PORT=${MP_TEST_PORT:-10017}
HOST=${MP_TEST_HOST:-127.0.0.1}
LOG="$HERE/build/server.log"
CLIENT_OUT="$HERE/build/testclient.log"
: > "$LOG"
: > "$CLIENT_OUT"

"$HERE/run.sh" --port "$PORT" --address "$HOST" >>"$LOG" 2>&1 &
SERVER_PID=$!
CLIENT_PID=""

cleanup() {
    if [ -n "$CLIENT_PID" ]; then kill "$CLIENT_PID" 2>/dev/null || true; fi
    if [ -n "$SERVER_PID" ]; then kill "$SERVER_PID" 2>/dev/null || true; wait "$SERVER_PID" 2>/dev/null || true; fi
}
trap cleanup EXIT

# Wait for the UDP socket. mono may take a moment to load the game assembly.
for ((i=0;i<100;i++)); do
    if grep -q "listening on udp/" "$LOG" 2>/dev/null; then break; fi
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
        echo "RESULT: FAIL (server exited during startup)"
        cat "$LOG"
        exit 1
    fi
    sleep 0.1
done
if ! grep -q "listening on udp/" "$LOG" 2>/dev/null; then
    echo "RESULT: FAIL (server did not start listening)"
    cat "$LOG"
    exit 1
fi
echo "[test] server log: $LOG"

env MONO_PATH="$HERE/lib" "$MONO" "$HERE/build/TestClient.exe" \
    --host "$HOST" --port "$PORT" >"$CLIENT_OUT" 2>&1 &
CLIENT_PID=$!

# The client has bounded waits inside; this is just a safety net.
CLIENT_RC=1
for ((i=0;i<400;i++)); do
    if ! kill -0 "$CLIENT_PID" 2>/dev/null; then
        wait "$CLIENT_PID"
        CLIENT_RC=$?
        break
    fi
    sleep 0.1
done
if kill -0 "$CLIENT_PID" 2>/dev/null; then
    echo "[test] client timed out"
    kill "$CLIENT_PID" 2>/dev/null || true
    CLIENT_RC=1
fi

echo "----- test client -----"
cat "$CLIENT_OUT"
echo "----- server log -----"
cat "$LOG"

CLIENT_OK=0
if [ "$CLIENT_RC" -eq 0 ] && grep -q "^RESULT: PASS" "$CLIENT_OUT"; then
    CLIENT_OK=1
fi

# Server-side evidence: the control-plane messages and the forwarded relay payload.
LOG_OK=1
for pattern in \
    "LobbyCreateRequest" \
    "LobbylistRequest" \
    "RequestLobbyJoin" \
    "ReceiveRelayMessageFromClient" \
    "name='MPTEST'"
do
    if ! grep -q "$pattern" "$LOG"; then
        echo "[test] missing server log evidence: $pattern"
        LOG_OK=0
    fi
done

if [ "$CLIENT_OK" -eq 1 ] && [ "$LOG_OK" -eq 1 ]; then
    echo "RESULT: PASS"
    exit 0
fi

echo "RESULT: FAIL (client=$CLIENT_OK server-log=$LOG_OK)"
exit 1
