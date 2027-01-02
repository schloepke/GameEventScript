// swift-tools-version: 6.1
// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import PackageDescription

let package = Package(
    name: "GameEventScriptTool",
    // macOS 13: the SDK's Swift runtime libraries are built for macOS 13, so a lower target makes the linker warn.
    platforms: [.macOS(.v13)],
    products: [.executable(name: "ges", targets: ["GameEventScriptTool"])],
    dependencies: [
        .package(path: "../GameEventScriptRuntime"), .package(path: "../GameEventScriptCompiler"), .package(path: "../GameEventScriptSyntax"), .package(path: "../GameEventScriptGenerator"),
        .package(path: "../GameEventScriptEditing"),
    ],
    targets: [
        .target(name: "TerminalSupport"),
        .executableTarget(
            name: "GameEventScriptTool",
            dependencies: [
                .product(name: "GameEventScriptSyntax", package: "GameEventScriptSyntax"), .product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime"),
                .product(name: "GameEventScriptCompiler", package: "GameEventScriptCompiler"), .product(name: "GameEventScriptGenerator", package: "GameEventScriptGenerator"),
                .product(name: "GameEventScriptEditing", package: "GameEventScriptEditing"), "TerminalSupport",
            ]
        ),
        .testTarget(
            name: "GameEventScriptToolTests",
            dependencies: [
                "GameEventScriptTool", "TerminalSupport", .product(name: "GameEventScriptRuntime", package: "GameEventScriptRuntime"),
                .product(name: "GameEventScriptCompiler", package: "GameEventScriptCompiler"), .product(name: "GameEventScriptGenerator", package: "GameEventScriptGenerator"),
            ]
        ),
    ]
)
