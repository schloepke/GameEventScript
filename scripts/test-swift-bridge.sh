#!/usr/bin/env bash
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0
set -euo pipefail

ges_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
. "$ges_root/scripts/step-timing.sh"
ges_timing_start "$ges_root" swift test-swift-bridge
# SwiftBridge's Release tests build as their own root in a scratch path of their own: as a second root in the
# Conformance path, its resolution would replace the Conformance package's checkouts and pins (each package resolves
# from its own, unchecked-in Package.resolved) and the next Conformance build would start over. The integration tests
# run in the Release scratch path of test-swift.sh's Conformance tests, the same root, so they reuse that build.
ges_bridge=(--package-path "$ges_root/implementation/swift/GameEventScriptSwiftBridge"
    --scratch-path "$ges_root/artifacts/swift/swiftbridge-release" --disable-build-manifest-caching --configuration release)
ges_conformance=(--package-path "$ges_root/implementation/swift/GameEventScriptConformance"
    --scratch-path "$ges_root/artifacts/swift/conformance" --disable-build-manifest-caching --configuration release)
# Release: only `swift test` enables testable imports, so each step builds and tests together.
ges_step "swift test SwiftBridge (release, build and test)" swift test "${ges_bridge[@]}"
ges_step "swift test Conformance SwiftBridgeIntegrationTests (release, build and test)" swift test "${ges_conformance[@]}" \
    --filter SwiftBridgeIntegrationTests
