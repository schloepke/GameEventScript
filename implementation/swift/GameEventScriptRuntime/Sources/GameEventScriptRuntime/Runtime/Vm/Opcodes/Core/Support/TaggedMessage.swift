// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

extension GesVirtualMachine {
    static func tagged(_ message: GameEventScriptMessage, _ values: [GesValue]) throws -> GameEventScriptMessage {
        var tags = GesMessageTags.Builder(capacity: values.count)

        func append(_ value: GesValue) throws {
            if value.kind == .tag {
                tags.append(value.textValue!, word: value.tagWord)
            } else if let list = value.listValue {
                for item in list { try append(item) }
            } else {
                // `_` is no tag name, so `nothing` makes the tag clause invalid.
                try tags.append(checking: value.isNothing ? "_" : value.asText)
            }
        }

        for value in values { try append(value) }
        return GameEventScriptMessage(normalizedName: message.name, arguments: message.arguments, signatureId: message.signatureId, tags: tags.build())
    }
}
