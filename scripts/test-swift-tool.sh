#!/usr/bin/env bash
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
set -euo pipefail

ges_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# Times each step; inside test-swift.sh the steps join its table.
. "$ges_root/scripts/step-timing.sh"
ges_timing_start "$ges_root" swift test-swift-tool
# The Debug scratch path test-swift.sh shares between the packages; resolution only from Package.resolved keeps the
# other packages' checkouts there.
ges_tool=(--package-path "$ges_root/implementation/swift/GameEventScriptTool"
    --scratch-path "$ges_root/artifacts/swift/packages" --disable-build-manifest-caching --disable-automatic-resolution --configuration debug)

ges_step "python3 generate-terminal-widths.py --check" python3 "$ges_root/scripts/generate-terminal-widths.py" --check
# Building the tests first separates compilation from testing in the timing; `swift test` builds the same products.
ges_step "swift build Tool (debug, tests)" swift build "${ges_tool[@]}" --build-tests
ges_step "swift test Tool (debug)" swift test "${ges_tool[@]}" --skip-build
ges_step "python3 test-swift-tool.py" python3 "$ges_root/scripts/test-swift-tool.py" "$ges_root/artifacts/swift/packages/debug/ges"
ges_step "python3 test-cli-delayed.py" python3 "$ges_root/scripts/test-cli-delayed.py" "$ges_root/artifacts/swift/packages/debug/ges"

ges_step "python3 test-cli-editor.py" python3 "$ges_root/scripts/test-cli-editor.py" "$ges_root/artifacts/swift/packages/debug/ges"
