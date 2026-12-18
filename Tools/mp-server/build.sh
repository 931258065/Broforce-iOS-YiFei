#!/bin/bash
# Build the standalone Broforce matchmaking/relay server and the protocol test client.
#
# It copies a *clean* set of DLLs into ./lib (Mono gets confused if the game's own
# mscorlib/System.dll end up on MONO_PATH) and compiles two small executables.
set -euo pipefail

HERE=$(cd "$(dirname "$0")" && pwd)
. "$HERE/common.sh"
check_tools

LIB="$HERE/lib"
OUT="$HERE/build"
rm -rf "$LIB" "$OUT"
mkdir -p "$LIB" "$OUT"

# 1) Unity engine modules: the game DLL was compiled against these exact modules.
cp "$MANAGED"/UnityEngine*.dll "$LIB"/

# 2) Game assemblies. Skip BCL / platform shims: putting the game's mscorlib on
#    MONO_PATH makes Mono abort with "Runtime critical type System.RuntimeType".
for f in "$MANAGED"/*.dll; do
    b=$(basename "$f")
    case "$b" in
        UnityEngine*|System*|mscorlib*|Mono.*|Boo.Lang*|Accessibility*|CommonForms*|*Import*)
            continue
            ;;
    esac
    cp "$f" "$LIB"/
done

# 3) Compile against the original (unpatched) game assembly. The server reuses the
#    game's FuckNet / MatchMaking / TwoWayPeer code, so there is no protocol to
#    reimplement here.
"$MCS" -target:exe -out:"$OUT/Matchmaker.exe" \
    -r:"$LIB/Assembly-CSharp.dll" "$HERE/Matchmaker.cs"
"$MCS" -target:exe -out:"$OUT/TestClient.exe" \
    -r:"$LIB/Assembly-CSharp.dll" "$HERE/TestClient.cs"

echo "[build] $OUT/Matchmaker.exe"
echo "[build] $OUT/TestClient.exe"
echo "[build] lib: $(ls "$LIB" | wc -l | tr -d ' ') assemblies from $MANAGED"
echo "[build] mono: $MONO"
