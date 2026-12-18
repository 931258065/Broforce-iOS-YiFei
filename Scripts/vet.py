#!/usr/bin/env python3
"""Launch the ported game on the phone and collect a diagnosis over Wi-Fi.

One command for the whole loop: start listening, launch the app, then run the
given DevLink commands (default: cameras, nearest renderers, state, screenshot)
and print everything the game sends back.

    python3 Scripts/vet.py                    # cams + dump + state + shot
    python3 Scripts/vet.py --send esc --send shot
"""

import argparse
import os
import datetime
import socket
import subprocess
import sys
import threading
import time
from pathlib import Path

DEFAULT_DEVICE = os.environ.get("BROFORCE_UDID", "")
BUNDLE_ID = os.environ.get("BROFORCE_BUNDLE_ID", "com.example.broforce")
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


def pump(stream):
    SHOTS.mkdir(parents=True, exist_ok=True)
    while True:
        line = stream.readline()
        if not line:
            print("[vet] disconnected", flush=True)
            return
        text = line.decode("utf-8", "replace").rstrip("\n")
        if text.startswith("SHOTBODY "):
            size = int(text.split(" ", 1)[1])
            payload = read_exactly(stream, size)
            name = SHOTS / ("vet-" + datetime.datetime.now().strftime("%H%M%S") + ".png")
            name.write_bytes(payload)
            print(f"[vet] screenshot {name}", flush=True)
            continue
        if text.startswith("DIAG t=") or text.startswith("LOG "):
            continue
        print(text, flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--device", default=DEFAULT_DEVICE)
    parser.add_argument("--port", type=int, default=9997)
    parser.add_argument("--send", action="append", default=None)
    parser.add_argument("--seconds", type=float, default=8)
    parser.add_argument("--no-launch", action="store_true")
    args = parser.parse_args()
    commands = args.send or ["state", "cams", "dump", "shot"]

    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server.bind(("", args.port))
    server.listen(1)
    print(f"[vet] listening on tcp/{args.port}", flush=True)

    if not args.no_launch:
        subprocess.run([
            sys.executable, "-m", "pymobiledevice3", "developer", "dvt", "launch",
            BUNDLE_ID, "--udid", args.device, "--userspace",
        ], check=False)
        print("[vet] app launched", flush=True)

    server.settimeout(30)
    try:
        conn, addr = server.accept()
    except socket.timeout:
        print("[vet] game never connected: check Wi-Fi, and the local-network prompt", file=sys.stderr)
        return 1
    print(f"[vet] connected from {addr[0]}", flush=True)
    stream = conn.makefile("rwb")
    threading.Thread(target=pump, args=(stream,), daemon=True).start()

    for command in commands:
        stream.write((command + "\n").encode("utf-8"))
        stream.flush()
        time.sleep(0.4)
    time.sleep(args.seconds)
    conn.close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
