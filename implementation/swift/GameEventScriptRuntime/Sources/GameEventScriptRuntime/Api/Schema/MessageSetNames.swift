// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

extension GesSchemaSet.Names {
    /// The name of the message set that declares exactly these handlers in their order, the first in code-point order
    /// when several do; nil when none does.
    func messageSetOf(_ handlers: [GesMessageSignature]) -> String? {
        var found: String?
        for declaration in messages.values where declaration.kind == .messages && declaration.members.count == handlers.count {
            if let current = found, !GesText.scalarLess(declaration.name, current) { continue }
            var equal = true
            for (index, member) in declaration.members.enumerated() where equal {
                let signature = try? GesMessageSignature(name: member.name, parameters: member.fields.map { $0.unlabeled ? "_" : $0.name })
                equal = signature == handlers[index]
            }
            if equal { found = declaration.name }
        }
        return found
    }
}
