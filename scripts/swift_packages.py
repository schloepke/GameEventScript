#!/usr/bin/env python3
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

"""Facts about the local SwiftPM packages that the verification scripts share.

`remote DIR` exits 0 when the package in DIR or one of the local packages it reaches through `.package(path:)` declares
a remote dependency (`.package(url:)`), else 1. A shared scratch path builds with `--disable-automatic-resolution`, so
such a package must resolve once while its Package.resolved is missing (scripts/test-swift.sh, scripts/build-swift.sh,
scripts/verify.sh, scripts/verify-swift-api.py).
"""

from pathlib import Path
import re
import sys


def remote_dependencies(package):
    """Whether a package or one of its local dependencies, transitively, declares a remote dependency."""
    seen, pending = set(), [Path(package).resolve()]
    while pending:
        current = pending.pop()
        if current in seen:
            continue
        seen.add(current)
        manifest = (current / "Package.swift").read_text(encoding="utf-8")
        if ".package(url:" in manifest:
            return True
        pending += [(current / path).resolve() for path in re.findall(r'\.package\(path:\s*"([^"]+)"', manifest)]
    return False


def main(arguments):
    if len(arguments) != 2 or arguments[0] != "remote":
        print("usage: swift_packages.py remote PACKAGE_DIRECTORY", file=sys.stderr)
        return 2
    return 0 if remote_dependencies(arguments[1]) else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
