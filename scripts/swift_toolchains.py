# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Find an installed Swift.org toolchain with its matching Swift SDK.

Swift SDKs installed with `swift sdk install` live in SwiftPM's per-user directory; Swift.org toolchains come from
swiftly or the Swift.org installer. An SDK only works with the toolchain of exactly its version, so an SDK counts
only together with that toolchain. Xcode's compiler supports none of the Wasm, Android and Static Linux SDKs.
"""

from dataclasses import dataclass
import os
from pathlib import Path
import json
import re
import shutil
import subprocess
import sys

_BUNDLE = re.compile(r"^swift-(\d+\.\d+(?:\.\d+)?)-RELEASE_(wasm|android|static-linux-[0-9.]+)\.artifactbundle$")


@dataclass(frozen=True)
class SwiftSdk:
    """An installed Swift SDK bundle and the swift executable of its toolchain."""

    version: str
    swift: Path
    directory: Path
    bundle: Path

    @property
    def wasm_id(self):
        return f"swift-{self.version}-RELEASE_wasm"

    @property
    def android_id(self):
        return f"swift-{self.version}-RELEASE_android"


def _version_key(version):
    return tuple(int(part) for part in version.split("."))


def _homes():
    """`HOME` and the home directory of the user database.

    SwiftPM takes the home directory from the user database, not from `HOME`; GitHub container jobs set `HOME` to
    another directory, so both count for SDKs and toolchains.
    """
    homes = [Path.home()]
    if sys.platform != "win32":
        import pwd
        user_home = Path(pwd.getpwuid(os.getuid()).pw_dir)
        if user_home not in homes:
            homes.append(user_home)
    return homes


def sdk_directories():
    """The per-user Swift SDK directories SwiftPM uses by default, for every home directory of `_homes()`."""
    homes = _homes()
    if sys.platform == "darwin":
        candidates = [home / "Library/org.swift.swiftpm/swift-sdks" for home in homes]
    else:
        candidates = [home / ".swiftpm/swift-sdks" for home in homes]
        if os.environ.get("XDG_CONFIG_HOME"):
            candidates.append(Path(os.environ["XDG_CONFIG_HOME"]) / "swiftpm/swift-sdks")
    return [directory for directory in candidates if directory.is_dir()]


def toolchain_swift(version):
    """The swift executable of the installed Swift.org toolchain of exactly this version, or None."""
    homes = _homes()
    roots = [home / "Library/Developer/Toolchains" for home in homes] + [Path("/Library/Developer/Toolchains")]
    candidates = [root / f"swift-{version}-RELEASE.xctoolchain/usr/bin/swift" for root in roots]
    swiftly = os.environ.get("SWIFTLY_TOOLCHAINS_DIR")
    for root in ([Path(swiftly)] if swiftly else []) + [home / ".local/share/swiftly/toolchains" for home in homes]:
        candidates.append(root / version / "usr/bin/swift")
    return next((path for path in candidates if path.is_file() and os.access(path, os.X_OK)), None)


def toolchain_tool(swift, name, probe=None):
    """The executable `name` of the toolchain that `swift` runs, or None.

    swiftly and Swift.org toolchains are not Xcode's selected toolchain, so `xcrun --find` would return Xcode's tool,
    whose compiler version may differ from the modules `swift build` wrote. The resource directory that
    `swift -print-target-info` reports is `<toolchain>/usr/lib/swift`; the toolchain's tools are in `usr/bin` beside it.
    PATH and, on macOS, `xcrun` remain fallbacks. With `probe` (arguments such as `["--help"]`), only a candidate that
    runs with them counts: a Swift.org toolchain may ship a tool, such as docc, built only for another architecture.
    """
    candidates = []
    try:
        info = json.loads(subprocess.check_output([str(swift), "-print-target-info"], text=True))
        candidates.append(Path(info["paths"]["runtimeResourcePath"]).parent.parent / "bin" / name)
    except (OSError, subprocess.CalledProcessError, ValueError, KeyError):
        pass
    if shutil.which(name):
        candidates.append(Path(shutil.which(name)))
    if sys.platform == "darwin" and shutil.which("xcrun"):
        completed = subprocess.run(["xcrun", "--find", name], capture_output=True, text=True, check=False)
        if completed.returncode == 0 and completed.stdout.strip():
            candidates.append(Path(completed.stdout.strip()))
    for candidate in candidates:
        if not (candidate.is_file() and os.access(candidate, os.X_OK)):
            continue
        if probe is not None:
            try:
                runs = subprocess.run([str(candidate), *probe], capture_output=True, check=False).returncode == 0
            except OSError:
                runs = False
            if not runs:
                continue
        return str(candidate)
    return None


def installed_sdk(kind):
    """The newest installed SDK of `kind` ("wasm", "android" or "static-linux") whose toolchain is installed, or None."""
    found = []
    for directory in sdk_directories():
        for bundle in directory.iterdir():
            match = _BUNDLE.match(bundle.name)
            if not match or not bundle.is_dir() or not match.group(2).startswith(kind):
                continue
            swift = toolchain_swift(match.group(1))
            if swift:
                found.append(SwiftSdk(match.group(1), swift, directory, bundle))
    return max(found, key=lambda sdk: _version_key(sdk.version), default=None)
