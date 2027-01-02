// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The records that blocks and lone words spell where a schema with a block form is expected (specs/Schemas.md#block-forms): the
// document check checks the Map a block becomes, and a store's reference walk finds the field types of a block's parts.
enum GesSchemaBlocks {
    static let invalidBlock = "document.invalidBlock"

    // Why a block spells no record: a code with its offset and detail.
    struct Failure: Error {
        let code: String
        let offset: Int
        let detail: String
    }

    // The place of the field of a schema's block form that holds the part, or nil.
    static func field(_ fields: [GesResolvedField], _ part: GesSchemaBlockPart) -> Int? {
        for index in fields.indices where fields[index].block == part { return index }
        return nil
    }

    static func field(_ schema: GesResolvedDeclaration, _ part: GesSchemaBlockPart) -> GesResolvedField? { field(schema.fields, part).map { schema.fields[$0] } }

    // The block-form alternative a block with the head stands for: the one whose head words hold the head, else the only
    // block-form alternative; nil when no alternative or several others have a block form. `forms` counts them.
    static func alternative(_ alternatives: [GesResolvedType], _ head: String) -> (alternative: GesResolvedType?, forms: Int) {
        var only: GesResolvedType?
        var forms = 0
        for alternative in alternatives {
            guard alternative.kind == .reference, let words = alternative.reference?.headWords else { continue }
            if words.contains(head) { return (alternative, forms) }
            only = alternative
            forms += 1
        }
        return (forms == 1 ? only : nil, forms)
    }

    // The record Map a block, or a lone word at `offset`, spells for a schema with a block form: the word field holds the head
    // as a tag, the value field the positional value, the body field the body's List; labels name the other fields. Keys
    // keep the offsets of their parts: the word at the head, the value at the positional value, the body at its `{`.
    static func record(_ head: String, _ block: GesDocumentNode.Block?, offset: Int, _ schema: GesResolvedDeclaration) throws(Failure) -> GesDocumentNode {
        var problems: [Failure]?
        return try record(head, block, offset: offset, schema, &problems)
    }

    // The first part the schema cannot hold ends it, except with `problems`, which takes them all and the record the others.
    static func record(_ head: String, _ block: GesDocumentNode.Block?, offset: Int, _ schema: GesResolvedDeclaration, _ problems: inout [Failure]?) throws(Failure) -> GesDocumentNode {
        func goes(_ failure: Failure) throws(Failure) {
            if problems == nil { throw failure }
            problems!.append(failure)
        }

        let fields = schema.fields
        let word = fields[field(fields, .word)!].name
        guard schema.headWords!.contains(head) else { throw Failure(code: GesSchemaRules.unknownName, offset: offset, detail: ":\(schema.name) has no block '\(head)'") }
        var keys = [word]
        var values: [GesDocumentNode] = [.tag(head)]
        var keyOffsets = [offset]
        var valueOffsets = [offset]
        if let block {
            let valueField = field(fields, .value).map { fields[$0].name }
            let bodyField = field(fields, .body).map { fields[$0].name }
            if let positional = block.positional {
                if let valueField {
                    keys.append(valueField)
                    values.append(positional)
                    keyOffsets.append(block.positionalOffset)
                    valueOffsets.append(block.positionalOffset)
                } else if !positional.isError {
                    try goes(Failure(code: invalidBlock, offset: block.positionalOffset, detail: ":\(schema.name) has no field marked 'block value', so a block '\(head)' takes no positional value"))
                }
            }
            for (index, label) in block.labels.enumerated() {
                if label == word {
                    try goes(Failure(code: GesDocumentDiagnostic.duplicateKey, offset: block.labelOffsets[index], detail: "the head word '\(head)' gives '\(label)' already"))
                    continue
                }
                if block.positional != nil && label == valueField {
                    try goes(Failure(code: GesDocumentDiagnostic.duplicateKey, offset: block.labelOffsets[index], detail: "the positional value gives '\(label)' already"))
                    continue
                }
                keys.append(label)
                values.append(block.values[index])
                keyOffsets.append(block.labelOffsets[index])
                valueOffsets.append(block.valueOffsets[index])
            }
            if let body = block.body {
                if let bodyField, !block.labels.contains(bodyField) {
                    keys.append(bodyField)
                    values.append(body)
                    keyOffsets.append(block.open)
                    valueOffsets.append(block.open)
                } else if let bodyField {
                    try goes(Failure(code: GesDocumentDiagnostic.duplicateKey, offset: block.open, detail: "the label '\(bodyField)' gives the body already"))
                } else {
                    try goes(Failure(code: invalidBlock, offset: block.open, detail: ":\(schema.name) has no field marked 'block body', so a block '\(head)' takes no body"))
                }
            }
        }
        return .map(keys: keys, values: values, keyOffsets: keyOffsets, valueOffsets: valueOffsets, handleKeys: [])
    }

    // The schema types a part of a block may have among the types of its place: the alternatives of the field the part fills,
    // `part` for the positional value or the body, `label` for a labelled value, in each block-form schema whose head words
    // hold the head. A block no such schema takes gives none.
    static func partTypes(_ types: [GesResolvedType], _ head: String, _ part: GesSchemaBlockPart, _ label: String = "") -> [GesResolvedType] {
        var result: [GesResolvedType] = []
        for type in types {
            guard type.kind == .reference, let schema = type.reference, let words = schema.headWords, words.contains(head) else { continue }
            let fields = schema.fields
            if let field = part == .none ? GesSchemaRules.index(of: label, in: fields) : field(fields, part) { result.append(contentsOf: fields[field].alternatives) }
        }
        return result
    }
}
