#!/usr/bin/env python3
"""Build the patched original game for a personally signed iPhone installation."""

import argparse
import os
from pathlib import Path
import platform
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
TEAM = os.environ.get("BROFORCE_TEAM_ID", "")
BUNDLE_ID = os.environ.get("BROFORCE_BUNDLE_ID", "com.example.broforce")
DEFAULT_DEVICE = os.environ.get("BROFORCE_UDID", "")


def show_failure(log):
    if log.is_file():
        lines = log.read_text(encoding="utf-8", errors="replace").splitlines()
        print("\n".join(lines[-80:]), file=sys.stderr)


def run_logged(command, log):
    print(f"[run] {' '.join(str(part) for part in command)}", flush=True)
    with log.open("w", encoding="utf-8") as stream:
        result = subprocess.run([str(part) for part in command], cwd=ROOT, stdout=stream, stderr=subprocess.STDOUT)
    if result.returncode:
        show_failure(log)
        raise RuntimeError(f"Command failed ({result.returncode}); see {log}")


def allow_local_network(plist):
    """Add the iOS 14 local-network permission the DevLink socket needs."""
    key = "NSLocalNetworkUsageDescription"
    if not plist.is_file():
        print(f"[plist] missing {plist}", file=sys.stderr)
        return
    probe = subprocess.run(["/usr/libexec/PlistBuddy", "-c", f"Print :{key}", str(plist)],
                           capture_output=True, text=True)
    if probe.returncode == 0:
        return
    subprocess.run([
        "/usr/libexec/PlistBuddy", "-c",
        f"Add :{key} string 'Streams debug logs and screenshots to the Mac on this network.'",
        str(plist),
    ], check=True)
    print("[plist] NSLocalNetworkUsageDescription added", flush=True)


def enable_promotion(plist):
    """Allow 120 Hz ProMotion (and 60 Hz on other devices) by disabling the system frame-duration floor."""
    key = "CADisableMinimumFrameDurationOnPhone"
    if not plist.is_file():
        return
    probe = subprocess.run(["/usr/libexec/PlistBuddy", "-c", f"Print :{key}", str(plist)],
                           capture_output=True, text=True)
    if probe.returncode == 0:
        return
    subprocess.run(["/usr/libexec/PlistBuddy", "-c", f"Add :{key} bool true", str(plist)], check=True)
    print("[plist] CADisableMinimumFrameDurationOnPhone added", flush=True)
    legacy = "CADisableMinimumFrameDuration"
    probe2 = subprocess.run(["/usr/libexec/PlistBuddy", "-c", f"Print :{legacy}", str(plist)],
                            capture_output=True, text=True)
    if probe2.returncode != 0:
        subprocess.run(["/usr/libexec/PlistBuddy", "-c", f"Add :{legacy} bool true", str(plist)], check=True)


def force_promotion_rendering(xcode):
    """Unity 2017.4's iOS display link stays at 60 fps unless the generated ObjC source is
    told to request the display's maximum refresh rate (120 Hz ProMotion). Patch the
    generated UnityAppController+Rendering.mm after the Unity export, before xcodebuild."""
    src = xcode / "Classes" / "UnityAppController+Rendering.mm"
    if not src.is_file():
        print(f"[promotion] missing {src}", file=sys.stderr)
        return
    text = src.read_text()
    if "BROFORCE_FORCE_PROMOTION" in text:
        return
    old_cb = """    if (targetFPS > maxFPS)
        targetFPS = maxFPS;
"""
    new_cb = """    if (targetFPS > maxFPS)
        targetFPS = maxFPS;
    // BROFORCE_FORCE_PROMOTION: request the full ProMotion refresh rate (120 Hz) on capable displays.
    if (maxFPS > 60)
        targetFPS = maxFPS;
"""
    if old_cb not in text:
        print("[promotion] callback pattern not found", file=sys.stderr)
        return
    text = text.replace(old_cb, new_cb, 1)
    old_create = """    _displayLink = [CADisplayLink displayLinkWithTarget: self selector: @selector(repaintDisplayLink)];
    [self callbackFramerateChange: -1];
"""
    new_create = """    _displayLink = [CADisplayLink displayLinkWithTarget: self selector: @selector(repaintDisplayLink)];
    // BROFORCE_FORCE_PROMOTION: start at the display's native refresh rate.
    [self callbackFramerateChange: -1];
    if ([UIScreen mainScreen].maximumFramesPerSecond > 60)
        _displayLink.preferredFramesPerSecond = [UIScreen mainScreen].maximumFramesPerSecond;
"""
    if old_create not in text:
        print("[promotion] create pattern not found", file=sys.stderr)
        return
    text = text.replace(old_create, new_create, 1)
    src.write_text(text)
    print("[promotion] UnityAppController+Rendering.mm patched for 120 Hz", flush=True)


def unity_step(unity, project, method, log, marker):
    executable = unity / "Contents" / "MacOS" / "Unity"
    command = [executable]
    if platform.machine() == "arm64":
        command = ["arch", "-x86_64", executable]
    command += [
        # -projectPath (not -createProject) so Unity reuses Library/ and only imports
        # assets that actually changed. With -createProject every run re-imported all
        # 2600+ textures and sounds, which was most of the build time.
        "-batchmode", "-quit", "-nographics", "-projectPath", project,
        "-executeMethod", method, "-logFile", log,
    ]
    run_logged(command, log)
    text = log.read_text(encoding="utf-8", errors="replace")
    if marker not in text:
        show_failure(log)
        raise RuntimeError(f"Unity did not report {marker!r}; see {log}")
    print(f"[unity] {marker}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--name", default="unity-dll")
    parser.add_argument("--unity", type=Path,
                        default=Path(os.environ.get("BROFORCE_UNITY", str(ROOT / "Tools" / "UnityPortable" / "Unity.app"))),
                        help="Unity 2017.4.7f1 editor with iOS Build Support (default: $BROFORCE_UNITY or Tools/UnityPortable/Unity.app)")
    parser.add_argument("--skip-configure", action="store_true")
    parser.add_argument("--xcode-only", action="store_true", help="Stop after generating the Xcode project")
    parser.add_argument("--install", action="store_true", help="Install and launch on the selected device")
    parser.add_argument("--device", default=DEFAULT_DEVICE)
    args = parser.parse_args()

    export = ROOT / "export" / args.name
    project = export / "ExportedProject"
    unity = args.unity.expanduser().resolve()
    if not (project / "Assets" / "Editor" / "BroforceAndroid" / "BroforceAndroidBuild.cs").is_file():
        parser.error("Run prepare_original.py first")
    if not (unity / "Contents" / "MacOS" / "Unity").is_file():
        parser.error(f"Unity not found: {unity}")

    if not args.skip_configure:
        unity_step(unity, project, "BroforceAndroid.Build.ConfigureIOS",
                   export / "configure-ios.log", "iOS configured:")
    xcode = ROOT / "build" / "Broforce-iOS"
    unity_step(unity, project, "BroforceAndroid.Build.BuildXcode",
               export / "build-ios.log", "Xcode project:")
    pbx = xcode / "Unity-iPhone.xcodeproj" / "project.pbxproj"
    if not pbx.is_file():
        raise RuntimeError(f"Missing generated project: {pbx}")
    allow_local_network(xcode / "Info.plist")
    enable_promotion(xcode / "Info.plist")
    force_promotion_rendering(xcode)
    if args.xcode_only:
        print(f"Xcode project ready: {xcode}")
        return

    derived = ROOT / "build" / "DerivedData"
    # A generic destination: the phone is only reachable over Wi-Fi, where Xcode cannot
    # mount its developer disk image, and asking for that device by id made xcodebuild
    # fail before it compiled anything. Signing is by team, and the .app is installed
    # separately (pymobiledevice3 apps install), so no device is needed here.
    destination = "generic/platform=iOS"
    command = [
        "xcodebuild", "-project", xcode / "Unity-iPhone.xcodeproj",
        "-scheme", "Unity-iPhone", "-configuration", "Release", "-sdk", "iphoneos",
        "-destination", destination, "-derivedDataPath", derived,
        "-allowProvisioningUpdates", f"DEVELOPMENT_TEAM={TEAM}",
        f"PRODUCT_BUNDLE_IDENTIFIER={BUNDLE_ID}", "CODE_SIGN_STYLE=Automatic",
        "ENABLE_BITCODE=NO", "ARCHS=arm64", "ONLY_ACTIVE_ARCH=YES", "build",
    ]
    run_logged(command, ROOT / "build" / "xcodebuild.log")
    products = derived / "Build" / "Products" / "Release-iphoneos"
    apps = sorted(products.glob("*.app"))
    if len(apps) != 1:
        raise RuntimeError(f"Expected one app in {products}, found {apps}")
    print(f"iOS app built: {apps[0]}", flush=True)

    if args.install:
        run_logged([
            "xcrun", "devicectl", "device", "install", "app",
            "--device", args.device, apps[0],
        ], ROOT / "build" / "install.log")
        run_logged([
            "xcrun", "devicectl", "device", "process", "launch",
            "--device", args.device, BUNDLE_ID,
        ], ROOT / "build" / "launch.log")
        print(f"Installed and launched {BUNDLE_ID}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, subprocess.CalledProcessError) as error:
        print(f"error: {error}", file=sys.stderr)
        sys.exit(1)
