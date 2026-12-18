#!/bin/bash
# Shared environment discovery for the Broforce matchmaking server.
# Sourced by build.sh / run.sh / test.sh.

HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
ROOT=$(cd "$HERE/../.." && pwd)

# The game's own Managed folder (original, unpatched Assemblies). Override with
# BROFORCE_MANAGED when the game is installed elsewhere.
MANAGED=${BROFORCE_MANAGED:-"$ROOT/OriginalGame/Broforce/Broforce_beta_Data/Managed"}

# Find a Mono with mcs. Preference order:
#   1) BROFORCE_MONO_DIR (directory that contains mono + mcs)
#   2) this repo's UnityPortable Mono
#   3) a mono in PATH
MONOMCS_DIR=${BROFORCE_MONO_DIR:-}
if [ -z "$MONOMCS_DIR" ]; then
    if [ -x "$ROOT/Tools/UnityPortable/Unity.app/Contents/MonoBleedingEdge/bin/mono" ]; then
        MONOMCS_DIR="$ROOT/Tools/UnityPortable/Unity.app/Contents/MonoBleedingEdge/bin"
    else
        MONO_PATH_BIN=$(command -v mono 2>/dev/null || true)
        if [ -n "$MONO_PATH_BIN" ]; then
            MONOMCS_DIR=$(dirname "$MONO_PATH_BIN")
        fi
    fi
fi
MONO="$MONOMCS_DIR/mono"
MCS="$MONOMCS_DIR/mcs"

die() { echo "mp-server: $*" >&2; exit 1; }

check_tools() {
    [ -d "$MANAGED" ] || die "game Managed folder not found: $MANAGED (set BROFORCE_MANAGED)"
    [ -f "$MANAGED/Assembly-CSharp.dll" ] || die "Assembly-CSharp.dll not found under $MANAGED"
    [ -x "$MONO" ] || die "mono not found (looked in $MONOMCS_DIR; set BROFORCE_MONO_DIR)"
    [ -x "$MCS" ] || die "mcs not found (looked in $MONOMCS_DIR; set BROFORCE_MONO_DIR)"
}
