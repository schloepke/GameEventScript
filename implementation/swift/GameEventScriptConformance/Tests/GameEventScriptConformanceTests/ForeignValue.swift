// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptRuntime

/// A value of a type that only an application knows, for tests of what takes no external value.
final class ForeignValue: GesExternalValue {
    nonisolated(unsafe) private static let declaration = try! GesExternalTypeDefinition(name: "Foreign", fields: [], constructors: [])

    var definition: GesExternalTypeDefinition { Self.declaration }

    func field(_ name: String) -> GesValue? { nil }
}
