#!/usr/bin/env python3
"""Prepare the exported original game for the unmodified gameplay DLL patch pipeline."""

import argparse
import filecmp
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
PRUNE = {
    "Accessibility", "CommonForms", "GifComponents", "Mono.Posix", "Mono.WebBrowser",
    "System.Configuration", "System.Drawing", "System.EnterpriseServices",
    "System.Runtime.CompilerServices.Unsafe", "System.Runtime.InteropServices",
    "System.Security", "System.Windows.Forms", "Unity.ZombieObjectDetector.Runtime", "UnityEtx",
    "PowerInspector.Runtime", "Sisus.Attributes", "Sisus.FastReflection", "Sisus.OdinSerializer",
    "ConsoleUtilsImport", "DataPlatformImport", "FriendsImport", "GameDVRImport", "GamepadImport",
    "MarketplaceImport", "MultiplayerImport", "SmartGlassImport", "StorageImport",
    "StreamingInstallImport", "TextSystemsImport", "UnityPluginLogImport", "UsersImport", "XIMImport",
    "SonyNP", "SonyPS4CommonDialog", "SonyPS4SavedGames",
}
EXPECTED_BUNDLES = {
    "scenesintroshared", "scenesintro", "scenesshared", "scenesmenus", "sharedtextures",
    "sharedsounds", "sharedassets", "networkobjects", "expendabros", "themeholders",
    "scenesmain", "scenesmissions", "levels", "cutscenes", "scenesother", "chunks",
}


def ResolveDotnet(explicit):
    if explicit is not None:
        path = explicit.expanduser().resolve()
        if not path.is_file():
            raise SystemExit(f"dotnet not found: {path}")
        return path
    candidates = [ROOT / "Tools" / "dotnet" / "dotnet"]
    env = os.environ.get("BROFORCE_DOTNET")
    if env:
        candidates.insert(0, Path(env).expanduser())
    found = shutil.which("dotnet")
    if found:
        candidates.append(Path(found))
    for candidate in candidates:
        if candidate.is_file():
            return candidate
    raise SystemExit("dotnet (SDK 8+) not found: put it at Tools/dotnet/dotnet, pass --dotnet, or set BROFORCE_DOTNET")


def move_overwrite(source, destination):
    destination.parent.mkdir(parents=True, exist_ok=True)
    if destination.exists():
        destination.unlink()
    shutil.move(str(source), str(destination))


def shader_name(path):
    match = re.search(r'^\s*Shader\s+"([^"]+)"', path.read_text(encoding="utf-8", errors="ignore"), re.M)
    return match.group(1) if match else None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game", type=Path, default=ROOT / "OriginalGame" / "Broforce")
    parser.add_argument("--name", default="unity-dll")
    parser.add_argument("--dotnet", type=Path, default=None,
                        help="dotnet executable (default: Tools/dotnet/dotnet, then $BROFORCE_DOTNET, then PATH)")
    args = parser.parse_args()

    export = ROOT / "export" / args.name
    project = export / "ExportedProject"
    plugins = project / "Assets" / "Plugins"
    managed = args.game.expanduser().resolve() / "Broforce_beta_Data" / "Managed"
    if not plugins.is_dir() or not (managed / "Assembly-CSharp.dll").is_file():
        parser.error("Run export_original.py first and pass the original Broforce folder")

    streaming = project / "Assets" / "StreamingAssets"
    missing = [name for name in sorted(EXPECTED_BUNDLES) if not (streaming / (name + ".assetbundle")).is_file()]
    if missing:
        parser.error("Original bundles missing: " + ", ".join(missing))
    print(f"[verified] {len(EXPECTED_BUNDLES)} original AssetBundles", flush=True)

    removed = export / "removed-plugins"
    removed.mkdir(exist_ok=True)
    moved = 0
    for assembly in sorted(PRUNE):
        for suffix in (".dll", ".dll.meta"):
            source = plugins / (assembly + suffix)
            if source.exists():
                move_overwrite(source, removed / source.name)
                moved += 1
    print(f"[prune] moved {moved} files ({len(PRUNE)} unused platform assemblies)", flush=True)

    restored = 0
    backup = export / "original-dlls"
    for directory in (plugins, backup):
        if not directory.is_dir():
            continue
        for dll in directory.glob("*.dll"):
            original = managed / dll.name
            if original.is_file() and not filecmp.cmp(original, dll, shallow=False):
                shutil.copyfile(original, dll)
                restored += 1
    print(f"[originals] restored {restored} AssetRipper-rewritten DLL(s)", flush=True)

    fixed_wavs = 0
    for wav in (project / "Assets").rglob("*.wav"):
        with wav.open("r+b") as stream:
            header = stream.read(44)
            if len(header) != 44 or header[:4] != b"RIFF" or header[8:12] != b"WAVE":
                continue
            if struct.unpack_from("<I", header, 16)[0] != 16 or header[36:40] != b"data":
                continue
            if struct.unpack_from("<I", header, 4)[0] and struct.unpack_from("<I", header, 40)[0]:
                continue
            stream.seek(0, 2)
            length = stream.tell()
            stream.seek(4)
            stream.write(struct.pack("<I", length - 8))
            stream.seek(40)
            stream.write(struct.pack("<I", length - 44))
            fixed_wavs += 1
    print(f"[audio] fixed {fixed_wavs} WAV header(s)", flush=True)

    exported = {}
    for shader in (project / "Assets").rglob("*.shader"):
        name = shader_name(shader)
        if name:
            exported.setdefault(name, []).append(shader)
    replaced = 0
    for source in (ROOT / "Port" / "shaders").glob("*.shader"):
        name = shader_name(source)
        if name not in exported:
            raise RuntimeError(f"No exported shader named {name!r} for {source.name}")
        for target in exported[name]:
            shutil.copyfile(source, target)
            replaced += 1
    print(f"[shaders] replaced {replaced} placeholder file(s)", flush=True)

    # New runtime shaders that do not exist in the original project: ship them under
    # Resources so the injected runtime can load them with Resources.Load<Shader>.
    newShaderSource = ROOT / "Port" / "shaders_new"
    if newShaderSource.is_dir():
        newShaderTarget = project / "Assets" / "Resources" / "Shaders"
        newShaderTarget.mkdir(parents=True, exist_ok=True)
        for shader in newShaderSource.glob("*.shader"):
            shutil.copyfile(shader, newShaderTarget / shader.name)

    # Bundled CJK font for the mod panel / HUD: IMGUI OS dynamic fonts dropped glyphs
    # (PingFang via CreateDynamicFontFromOSFont), so ship a full-coverage TTF in Resources.
    fontSource = ROOT / "Port" / "fonts" / "UIUnicode.ttf"
    if fontSource.is_file():
        fontTarget = project / "Assets" / "Resources" / "Fonts"
        fontTarget.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(fontSource, fontTarget / "UIUnicode.ttf")

    # Boss thumbnails for the mod panel level list (Resources so the runtime can load them).
    bossSource = ROOT / "Port" / "bosses"
    bossTarget = project / "Assets" / "Resources" / "portboss"
    bossTarget.mkdir(parents=True, exist_ok=True)
    for old in bossTarget.glob("*.png"):
        old.unlink()
    for image in bossSource.glob("*.png"):
        shutil.copyfile(image, bossTarget / image.name)

    editor = project / "Assets" / "Editor" / "BroforceAndroid"
    editor.mkdir(parents=True, exist_ok=True)
    for source in (ROOT / "Port" / "unity" / "Editor").glob("*.cs"):
        shutil.copyfile(source, editor / source.name)

    dotnet = ResolveDotnet(args.dotnet)
    subprocess.run([
        str(dotnet), "build", str(ROOT / "Port" / "runtime" / "BroforceAndroid.Runtime.csproj"),
        "-c", "Release", "-nologo", f"-p:GameManagedDir={managed}",
    ], check=True)
    patcher = ROOT / "Port" / "patcher" / "BroforceAndroid.Patcher.csproj"
    subprocess.run([str(dotnet), "build", str(patcher), "-c", "Release", "-nologo"], check=True)
    runtime = ROOT / "Port" / "runtime" / "bin" / "Release" / "net35" / "BroforceAndroid.Runtime.dll"
    subprocess.run([
        str(dotnet), "run", "--project", str(patcher), "-c", "Release", "--no-build", "--",
        str(project), str(runtime), str(managed),
    ], check=True)
    print(f"Original patched project ready: {project}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, subprocess.CalledProcessError) as error:
        print(f"error: {error}", file=sys.stderr)
        sys.exit(1)
