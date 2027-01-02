// swift-tools-version: 6.1
// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import PackageDescription

let package = Package(
    name: "GameEventScriptEditing",
    products: [.library(name: "GameEventScriptEditing", targets: ["GameEventScriptEditing"])],
    dependencies: [.package(path: "../GameEventScriptSyntax")],
    targets: [
        .target(name: "GameEventScriptEditing", dependencies: [.product(name: "GameEventScriptSyntax", package: "GameEventScriptSyntax")]),
        .testTarget(name: "GameEventScriptEditingTests", dependencies: ["GameEventScriptEditing"]),
    ]
)
