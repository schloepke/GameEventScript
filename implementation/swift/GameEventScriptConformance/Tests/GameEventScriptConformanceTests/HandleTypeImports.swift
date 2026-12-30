// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import GameEventScriptCompiler
import GameEventScriptRuntime

extension GesProgramBuilder {
    // Gives the builder a set, imports the named handle types of it, without names all, and marks what the sources may do with them.
    @discardableResult func importHandles(_ set: GesSchemaSet, access: GesHandleAccess = .unknown, _ names: String...) -> Self {
        let names = names.isEmpty ? set.handleTypes.map(\.name) : names
        return withSchemas(set).withImports(names.map { "@" + $0 }).withHandleAccess(access, for: names)
    }
}
