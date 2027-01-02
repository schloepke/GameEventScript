#!/usr/bin/env bash
# Copyright 2026 Stephan Schlöpke
# SPDX-License-Identifier: Apache-2.0

# Builds the Swift libraries with the running toolchain, as a Linux consumer does: each library package in Debug and a
# throwaway package that depends on the root distribution and imports every public library product. Swift CI runs it in
# the minimum and the swift:6.2 image; locally Docker reproduces it, for example:
#   docker run --rm -v "$PWD":/ges -w /ges swift:6.2 ./scripts/build-swift-linux.sh
# Each toolchain gets its own build directories below artifacts/swift/linux-build.
set -euo pipefail

ges_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
version="$(swift --version 2>/dev/null | sed -n 's/.*Swift version \([0-9][0-9.]*\).*/\1/p' | head -n 1)"
work="$ges_root/artifacts/swift/linux-build/${version:-unknown}"
build=(--disable-build-manifest-caching)

for package in GameEventScriptSyntax GameEventScriptEditing GameEventScriptRuntime GameEventScriptCompiler GameEventScriptGenerator GameEventScriptNetwork \
    GameEventScriptNetworkSockets GameEventScriptSwiftBridge; do
    swift build --package-path "$ges_root/implementation/swift/$package" --scratch-path "$work/$package" "${build[@]}"
done

consumer="$work/consumer"
rm -rf "$consumer/Package.swift" "$consumer/Sources"
mkdir -p "$consumer/Sources/Consumer"
cat > "$consumer/Package.swift" <<EOF
// swift-tools-version: 6.1
import PackageDescription

let package = Package(
    name: "Consumer",
    platforms: [.macOS("10.15")],
    dependencies: [.package(name: "GameEventScript", path: "$ges_root")],
    targets: [
        .executableTarget(
            name: "Consumer",
            dependencies: [
                .product(name: "GameEventScriptSyntax", package: "GameEventScript"),
                .product(name: "GameEventScriptRuntime", package: "GameEventScript"),
                .product(name: "GameEventScriptCompiler", package: "GameEventScript"),
                .product(name: "GameEventScriptSwiftBridge", package: "GameEventScript"),
                .product(name: "GameEventScriptGenerator", package: "GameEventScript"),
                .product(name: "GameEventScriptNetwork", package: "GameEventScript"),
                .product(name: "GameEventScriptNetworkSockets", package: "GameEventScript"),
            ]
        )
    ]
)
EOF
cat > "$consumer/Sources/Consumer/main.swift" <<'EOF'
import GameEventScriptCompiler
import GameEventScriptGenerator
import GameEventScriptNetwork
import GameEventScriptNetworkSockets
import GameEventScriptRuntime
import GameEventScriptSwiftBridge
import GameEventScriptSyntax

let program = try GesProgramBuilder()
    .addScript("""
        module linux.consumer
        on Calculate(base, bonus) {
            emit Done(value: base + bonus)
        }
        """)
    .compile()
print("compiled \(type(of: program))")
EOF
swift build --package-path "$consumer" --scratch-path "$consumer/.build" "${build[@]}"
"$consumer/.build/debug/Consumer"
