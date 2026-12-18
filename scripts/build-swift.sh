#!/usr/bin/env bash
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
set -euo pipefail

usage() {
    echo "Usage: $0 [--configuration release|debug]"
    echo "Build each SwiftPM package in one shared scratch path per configuration; default configuration: release."
}

ges_configuration=release
case "$#" in
    0) ;;
    1) case "$1" in -h|--help) usage; exit 0 ;; *) usage >&2; exit 2 ;; esac ;;
    2)
        if [[ "$1" != "--configuration" || ( "$2" != release && "$2" != debug ) ]]; then
            usage >&2
            exit 2
        fi
        ges_configuration="$2"
        ;;
    *) usage >&2; exit 2 ;;
esac

ges_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# All packages of a configuration share one scratch path, so Syntax, Runtime, Compiler and the remote dependencies compile
# once: Release in artifacts/swift/release; Debug in test-swift.sh's shared artifacts/swift/packages, Conformance in its
# Debug path artifacts/swift/conformance-debug. A shared path resolves only from each Package.resolved (automatic
# resolution would remove the other packages' checkouts and rebuild them on every switch), so a package that reaches a
# remote dependency resolves once while its file is missing. Use the toolchain default build system and replan local
# package sources; compiled objects remain cached, and source discovery is checked by the incremental test.
case "$ges_configuration" in
    release) ges_shared="$ges_root/artifacts/swift/release" ;;
    debug) ges_shared="$ges_root/artifacts/swift/packages" ;;
esac

# Exit 0 when the package or one of its local dependencies declares a remote dependency.
remote_dependencies() {
    python3 - "$1" <<'EOF_PYTHON'
import re
import sys
from pathlib import Path

seen, pending = set(), [Path(sys.argv[1]).resolve()]
while pending:
    package = pending.pop()
    if package in seen:
        continue
    seen.add(package)
    manifest = (package / "Package.swift").read_text(encoding="utf-8")
    if ".package(url:" in manifest:
        sys.exit(0)
    pending += [(package / path).resolve() for path in re.findall(r'\.package\(path:\s*"([^"]+)"', manifest)]
sys.exit(1)
EOF_PYTHON
}

ges_count=0
for ges_manifest in "$ges_root"/implementation/swift/*/Package.swift; do
    [[ -f "$ges_manifest" ]] || continue
    ges_package="${ges_manifest%/Package.swift}"
    ges_name="${ges_package##*/}"
    ges_scratch="$ges_shared"
    if [[ "$ges_configuration" == debug && "$ges_name" == GameEventScriptConformance ]]; then
        ges_scratch="$ges_root/artifacts/swift/conformance-debug"
    fi
    if [[ ! -f "$ges_package/Package.resolved" ]] && remote_dependencies "$ges_package"; then
        swift package resolve --package-path "$ges_package" --scratch-path "$ges_scratch"
    fi
    echo "Building $ges_name ($ges_configuration)"
    swift build --package-path "$ges_package" --scratch-path "$ges_scratch" \
        --disable-build-manifest-caching --disable-automatic-resolution --configuration "$ges_configuration"
    ges_count=$((ges_count + 1))
done
if [[ "$ges_count" -eq 0 ]]; then
    echo "No SwiftPM packages found." >&2
    exit 1
fi
