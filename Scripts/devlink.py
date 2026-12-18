#!/usr/bin/env python3
"""Talk to the ported game on the phone over Wi-Fi.

The app cannot expose its container (installation lookup fails over USB on this iOS,
house_arrest drops over Wi-Fi) and Unity's log never reaches the system log, so the
game dials the Mac instead and streams its log, one-second status and self-made
screenshots. Run this first, then start the game:

    python3 Scripts/devlink.py

Type commands on stdin to drive the game: shot, esc, resume, state, dump, cams,
key <code> <ms>. Screenshots land in /tmp/devlink-shots/.
"""

import argparse
import datetime
import socket
import sys
import threading
import time
from pathlib import Path

SHOTS = Path("/tmp/devlink-shots")


def read_exactly(stream, size):
    chunks = []
    remaining = size
    while remaining > 0:
        chunk = stream.read(min(remaining, 1 << 20))
        if not chunk:
            raise ConnectionError("connection closed mid-payload")
        chunks.append(chunk)
        remaining -= len(chunk)
    return b"".join(chunks)


def pump(stream, quiet):
    SHOTS.mkdir(parents=True, exist_ok=True)
    while True:
        line = stream.readline()
        if not line:
            print("[devlink] game disconnected", flush=True)
            return
        text = line.decode("utf-8", "replace").rstrip("\n")
        if text.startswith("SHOTBODY "):
            size = int(text.split(" ", 1)[1])
            payload = read_exactly(stream, size)
            name = SHOTS / ("shot-" + datetime.datetime.now().strftime("%H%M%S") + ".png")
            name.write_bytes(payload)
            print(f"[devlink] screenshot {name} ({size} bytes)", flush=True)
            continue
        if quiet and (text.startswith("DIAG t=") or text.startswith("LOG ")):
            continue
        print(text, flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=9997)
    parser.add_argument("--quiet", action="store_true", help="Hide LOG and per-second DIAG lines")
    parser.add_argument("--send", action="append", default=[],
                        help="Command to send right after connecting (repeatable)")
    parser.add_argument("--seconds", type=float, default=0,
                        help="With --send: stay connected this long, then exit")
    args = parser.parse_args()

    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server.bind(("", args.port))
    server.listen(1)
    print(f"[devlink] listening on tcp/{args.port}; start the game on the phone", flush=True)

    conn, addr = server.accept()
    conn.settimeout(None)
    print(f"[devlink] game connected from {addr[0]}", flush=True)
    stream = conn.makefile("rwb")

    threading.Thread(target=pump, args=(stream, args.quiet), daemon=True).start()

    for command in args.send:
        stream.write((command + "\n").encode("utf-8"))
        stream.flush()
    if args.send:
        time.sleep(args.seconds or 6)
        conn.close()
        return 0

    for line in sys.stdin:
        command = line.strip()
        if not command:
            continue
        stream.write((command + "\n").encode("utf-8"))
        stream.flush()
    return 0


if __name__ == "__main__":
    sys.exit(main())
