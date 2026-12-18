#!/usr/bin/env python3
"""Export the user's original Broforce installation without altering it."""

import argparse
import os
from pathlib import Path
import shutil
import socket
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parent.parent
UNITY_VERSION = "2017.4.7f1"


def post(base, path, fields, timeout=1800):
    request = urllib.request.Request(
        base + path,
        data=urllib.parse.urlencode(fields).encode(),
        method="POST",
    )
    opener = urllib.request.build_opener(urllib.request.HTTPHandler())

    class NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, req, fp, code, msg, headers, newurl):
            return None

    opener = urllib.request.build_opener(NoRedirect)
    try:
        with opener.open(request, timeout=timeout) as response:
            response.read()
    except urllib.error.HTTPError as error:
        if error.code != 302:
            raise


def wait_until_ready(process, port, log_path):
    for _ in range(240):
        if process.poll() is not None:
            raise RuntimeError(f"AssetRipper exited early; see {log_path}")
        try:
            with socket.create_connection(("127.0.0.1", port), timeout=0.5):
                return
        except OSError:
            time.sleep(0.5)
    raise RuntimeError(f"AssetRipper did not open port {port}; see {log_path}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, default=ROOT / "OriginalGame")
    parser.add_argument("--name", default="unity-dll")
    parser.add_argument("--port", type=int, default=5123)
    parser.add_argument("--script-mode", default="DllExportWithoutRenaming", choices=[
        "DllExportWithoutRenaming", "DllExportWithRenaming", "Decompiled", "Hybrid"
    ])
    parser.add_argument("--force", action="store_true", help="Replace only the generated export directory")
    parser.add_argument("--ripper", type=Path, default=None,
                        help="AssetRipper launcher (default: $BROFORCE_ASSETRIPPER, then Tools/AssetRipper/AssetRipper.GUI.Free)")
    args = parser.parse_args()

    game = args.game.expanduser().resolve()
    data_dir = next((game / name for name in ("Broforce_beta_Data", "Broforce_Data")
                     if (game / name / "Managed" / "Assembly-CSharp.dll").is_file()), None)
    if data_dir is None:
        parser.error(f"Original Broforce data not found under {game}; expected Broforce_beta_Data/Managed/Assembly-CSharp.dll")

    tool = args.ripper.expanduser().resolve() if args.ripper else None
    if tool is None and os.environ.get("BROFORCE_ASSETRIPPER"):
        tool = Path(os.environ["BROFORCE_ASSETRIPPER"]).expanduser().resolve()
    if tool is None:
        tool = ROOT / "Tools" / "AssetRipper" / "AssetRipper.GUI.Free"
        if not tool.is_file():
            candidates = list((ROOT / "Tools" / "AssetRipper").glob("**/AssetRipper.GUI.Free"))
            tool = candidates[0] if candidates else tool
    if not tool.is_file():
        parser.error(
            "AssetRipper not found. Download it separately (https://github.com/AssetRipper/AssetRipper) "
            "and place AssetRipper.GUI.Free under Tools/AssetRipper/, or pass --ripper /path/to/AssetRipper.GUI.Free "
            f"(looked for {tool})")

    export = ROOT / "export" / args.name
    output = export / "ExportedProject"
    if export.exists() and any(export.iterdir()):
        if not args.force:
            parser.error(f"{export} is not empty; use --force to regenerate it")
        shutil.rmtree(export)
    export.mkdir(parents=True)
    log_path = ROOT / "export" / f"{args.name}.assetripper.log"
    command = [str(tool), "--headless", "--port", str(args.port), "--log-path", str(log_path)]
    process = subprocess.Popen(command, cwd=tool.parent)
    base = f"http://127.0.0.1:{args.port}"
    try:
        wait_until_ready(process, args.port, log_path)
        time.sleep(2)
        settings = {
            "DefaultVersion": "0.0.0a0",
            "TargetVersion": "0.0.0a0",
            "BundledAssetsExportMode": "DirectExport",
            "ScriptContentLevel": "Level2",
            "AudioExportFormat": "Default",
            "ImageExportFormat": "Png",
            "LightmapTextureExportFormat": "Yaml",
            "SpriteExportMode": "Yaml",
            "ShaderExportMode": "Dummy",
            "TextExportMode": "Parse",
            "ScriptLanguageVersion": "AutoSafe",
            "ScriptExportMode": args.script_mode,
            "PreferOriginalTextureExtension": "",
        }
        post(base, "/Settings/Update", settings, timeout=30)
        print(f"[load] {game}", flush=True)
        post(base, "/LoadFolder", {"Path": str(game)})
        print(f"[export] {output}", flush=True)
        post(base, "/Export/UnityProject", {"Path": str(export)})
    finally:
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()

    assets = output / "Assets"
    if not assets.is_dir():
        raise RuntimeError(f"Export did not produce {assets}; see {log_path}")
    version = output / "ProjectSettings" / "ProjectVersion.txt"
    version.write_text(f"m_EditorVersion: {UNITY_VERSION}\n", encoding="ascii")
    print(f"Original Unity project ready: {output}")


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, urllib.error.URLError) as error:
        print(f"error: {error}", file=sys.stderr)
        sys.exit(1)
