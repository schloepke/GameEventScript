// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Builds the value of a document that the Syntax reader has read; explicit forms construct here, after their arguments, so the
/// first error is the first one in that order.
struct GesDocumentReading {
    private static let maxRangeItems = GesRuntimeLimits().maxRangeItems

    // The Range items materialized into Lists, of which a document has one total.
    private var rangeItems: Int64 = 0
    // The value a schema check gave each bare name, and the record it gave each block, by its offset
    // (specs/Documents.md#type-directed-names).
    private var names: [Int: GesDocumentNode] = [:]
    // The values of the forms inside the one that a search for all errors constructs, by the offset of the form.
    private var forms: [Int: GesValue] = [:]

    // What keeps an explicit form from constructing, at its offset.
    private struct Failure: Error {
        let offset: Int
        var limit: Int?
    }

    /// Builds the value of a document that the Syntax reader has read; throws GesDocumentError for invalid text or an exceeded
    /// limit. A bare name has the value `names` gives it at its offset, the one a schema check gave it, and is Nothing without one.
    static func read(_ syntax: GesDocumentSyntax, names: [Int: GesDocumentNode] = [:]) throws -> (GesValue, GesDocumentSchema?) {
        try require(syntax)
        let schema: GesDocumentSchema?
        switch syntax.schema {
        case .none: schema = nil
        case .type(let name): schema = try GesDocumentSchema(kind: .type, name: name)
        case .file(let path): schema = try GesDocumentSchema(kind: .file, name: path)
        }
        return (try entries(syntax, syntax.root!, recordType: schema?.kind == .type ? schema?.name : nil, names: names), schema)
    }

    /// Finds what reading the value of a document would report, without building it, for a check alone or for a document whose value
    /// is built only after a schema check gave its bare names theirs.
    static func validate(_ syntax: GesDocumentSyntax) throws {
        try require(syntax)
        try validate(syntax, syntax.root!)
    }

    /// Finds what building the value of a Map node of document entries would report.
    static func validate(_ syntax: GesDocumentSyntax, _ node: GesDocumentNode) throws {
        try located(syntax) { reading in try reading.validate(node) }
    }

    /// Finds everything that building the value of the entries would report, in reading order. A form with an error, or with a part
    /// that could not be read, is added to `unknown` by its offset; only a Record or failure stays one that a check can look into.
    static func errors(_ syntax: GesDocumentSyntax, _ root: GesDocumentNode, unknown: inout Set<Int>) -> [GesDocumentDiagnostic] {
        var reading = Self()
        var errors: [GesDocumentDiagnostic] = []
        _ = reading.collect(root, syntax.bytes, &errors, &unknown)
        return errors
    }

    // Constructs each form of a value whose arguments hold, and returns whether the whole value does. A limit ends it.
    private mutating func collect(_ node: GesDocumentNode, _ bytes: [UInt8], _ errors: inout [GesDocumentDiagnostic], _ unknown: inout Set<Int>) -> Bool {
        let parts: [GesDocumentNode]
        switch node {
        // A reference is left where an unreadable header hides what the document is.
        case .error, .reference: return false
        case .list(let items, _): parts = items
        case .map(_, let values, _, _, _): parts = values
        case .form(_, _, let arguments, _, _), .message(_, _, let arguments, _): parts = arguments
        case .block(let block): parts = (block.positional.map { [$0] } ?? []) + block.values + (block.body.map { [$0] } ?? [])
        default: return true
        }
        var holds = true
        for part in parts where !collect(part, bytes, &errors, &unknown) { holds = false }
        let offset: Int
        var type = ""
        switch node {
        case .form(let name, _, _, let start, _): (type, offset) = (name, start)
        case .message(_, _, _, let start): offset = start
        default: return holds
        }
        if errors.last?.limitName != nil { return holds }
        if holds {
            do {
                let value = try value(node)
                if !type.isEmpty { forms[offset] = value }
                return true
            } catch {
                // Building throws nothing else for a document that could be read.
                let failure = error as! Failure
                let end = GesDocumentLines.tokenEnd(bytes, failure.offset)
                if let limit = failure.limit {
                    errors.append(GesDocumentDiagnostic(GesDocumentDiagnostic.limitExceeded, failure.offset, end, limitName: "MaxRangeItems", limitValue: limit))
                } else {
                    errors.append(GesDocumentDiagnostic(GesDocumentDiagnostic.invalidLiteral, failure.offset, end))
                }
            }
        } else if type == "record" || type == "failure" {
            return false
        }
        unknown.insert(offset)
        return false
    }

    private static func require(_ syntax: GesDocumentSyntax) throws {
        guard let diagnostic = syntax.diagnostic else { return }
        throw error(syntax, diagnostic.code, diagnostic.start, limitName: diagnostic.limitName, limit: diagnostic.limitName == nil ? nil : diagnostic.limitValue)
    }

    // Reports a form that does not construct as an error of the text.
    private static func located<Result>(_ syntax: GesDocumentSyntax, _ read: (inout Self) throws -> Result) throws -> Result {
        var reading = Self()
        do {
            return try read(&reading)
        } catch let failure as Failure {
            if let limit = failure.limit { throw error(syntax, GesDocumentDiagnostic.limitExceeded, failure.offset, limitName: "MaxRangeItems", limit: limit) }
            throw error(syntax, GesDocumentDiagnostic.invalidLiteral, failure.offset)
        }
    }

    /// Builds the value of a Map node of document entries: a Map, or a Record of the named type. Throws GesDocumentError
    /// for an invalid literal or an exceeded literal parsing limit, located in `syntax`'s text.
    static func entries(_ syntax: GesDocumentSyntax, _ node: GesDocumentNode, recordType: String?, names: [Int: GesDocumentNode] = [:]) throws -> GesValue {
        let map = try located(syntax) { reading in
            reading.names = names
            return try reading.value(node)
        }
        guard let recordType else { return map }
        return .record(typeName: recordType, fields: map.asMap!)
    }

    private static func error(_ syntax: GesDocumentSyntax, _ code: String, _ offset: Int, limitName: String? = nil, limit: Int? = nil) -> GesDocumentError {
        let (line, column) = syntax.location(offset)
        return GesDocumentError(code: code, line: line, column: column, limitName: limitName, limit: limit)
    }

    // The value an explicit form of a readable document constructs, as the node a schema check reads. Forms a check accepts
    // by their type stay forms; every position inside the result is that of the form.
    static func resolve(_ form: GesDocumentNode, start: Int) -> GesDocumentNode {
        var reading = Self()
        guard let value = try? reading.value(form) else { return form }
        return node(value, start)
    }

    private static func node(_ value: GesValue, _ start: Int) -> GesDocumentNode {
        switch value.valueKind {
        // A schema check reads a failure without its alternative as a plain nothing (specs/Schemas.md#failures).
        case .nothing: return .nothing
        case .boolean: return .boolean(value.asBoolean)
        case .integer: return .number(.integer(value.integerValue!, unit: value.unit))
        case .float: return .number(.float(value.floatValue!, unit: value.unit))
        case .percentage: return .number(.percentage(value.floatValue!))
        case .text: return .text(value.asText)
        case .tag: return .tag(value.asText)
        case .vector: return .spatial(point: false, x: value.x, y: value.y, z: value.z, unit: value.unit)
        case .point: return .spatial(point: true, x: value.x, y: value.y, z: value.z, unit: value.unit)
        case .dice: return .dice(value.asDice)
        case .bytes: return .bytes(value.asBytes)
        case .handle: return .handle(value.handleValue!.description)
        case .list:
            let items = value.asList
            return .list(items.map { node($0, start) }, offsets: [Int](repeating: start, count: items.count))
        case .map: return mapNode(value.asMap!, start)
        // A date and time value is the form of its ISO text, which a schema check reads like the quoted text.
        case _ where value.isTemporalValue:
            return .form(type: GesLiteralForms.formName(GesValue.temporalTypeName(value.kind)), labels: ["_"], arguments: [.text(value.temporalIso)], offset: start)
        case .custom where value.customTypeName != nil:
            return .form(type: "record", labels: ["_", "_"], arguments: [.text(value.customTypeName!), mapNode(value.asMap!, start)], offset: start)
        default: return .form(type: "\(value.valueKind)", labels: [], arguments: [], offset: start)
        }
    }

    private static func mapNode(_ fields: GesValueMap, _ start: Int) -> GesDocumentNode {
        var keys: [String] = []
        var values: [GesDocumentNode] = []
        for index in 0..<fields.length {
            keys.append(fields.key(at: index))
            values.append(node(fields.value(at: index), start))
        }
        let offsets = [Int](repeating: start, count: keys.count)
        let handleKeys = fields.hasHandleKeys ? (0..<fields.length).map { $0 >= fields.textCount } : []
        return .map(keys: keys, values: values, keyOffsets: offsets, valueOffsets: offsets, handleKeys: handleKeys)
    }

    private mutating func value(_ node: GesDocumentNode) throws -> GesValue {
        switch node {
        case .text(let text): return .text(text)
        case .boolean(let value): return .boolean(value)
        case .nothing: return .nothing
        case .tag(let name): return (try? .tag(name)) ?? .nothing
        case .number(let number): return GesTextNumberCast.value(number, sink: GesValueFactory())!
        case .spatial(let point, let x, let y, let z, let unit): return point ? .point(x: x, y: y, z: z, unit: unit) : .vector(x: x, y: y, z: z, unit: unit)
        case .dice(let rolls): return .dice(rolls)
        case .bytes(let values): return .bytes(values)
        case .list(let items, _): return .list(try values(items))
        case .map(let keys, let items, _, _, let handleKeys): return try map(keys, items, handleKeys)
        case .handle(let text, _, _): return (try? GesHandle(parsing: text)).map { .handle($0) } ?? .nothing
        case .form(let type, let labels, let arguments, let offset, _):
            if !forms.isEmpty, let constructed = forms[offset] { return constructed }
            return try form(type, labels, arguments, offset)
        case .message(let name, let labels, let arguments, _): return try message(name, labels, arguments)
        case .handler(let name, let labels): return (try? .handler(GesMessageSignature(name: name, parameters: labels))) ?? .nothing
        case .typeValue(let reference): return (try? GesTypeReference(parsing: reference)).map { .type($0) } ?? .nothing
        case .handlerSet(let handlers): return Self.handlerSet(handlers)
        // A bare name has the value a schema check gave it; until then it stands for nothing.
        case .name(_, _, _, _, let offset): return try names[offset].map { try value($0) } ?? .nothing
        // A store replaces every reference by its handle before a value is built.
        case .reference: preconditionFailure("A reference node has no value.")
        case .error: preconditionFailure("A part that could not be read has no value.")
        case .block(let block): return try self.block(block)
        }
    }

    private mutating func values(_ nodes: [GesDocumentNode]) throws -> [GesValue] {
        var values: [GesValue] = []
        values.reserveCapacity(nodes.count)
        for node in nodes { values.append(try value(node)) }
        return values
    }

    private mutating func map(_ keys: [String], _ items: [GesDocumentNode], _ handleKeys: [Bool]) throws -> GesValue {
        let values = try values(items)
        if handleKeys.isEmpty { return .map(keys: keys, values: values) }
        // A Map with handle keys carries every key as a value: a handle for a handle key, a Text otherwise.
        let keys = keys.indices.map { index in handleKeys[index] ? (try? GesHandle(parsing: keys[index])).map { GesValue.handle($0) } ?? .nothing : .text(keys[index]) }
        return GesValueMap.fromKeyValues(keys, values).map { .map($0) } ?? .nothing
    }

    private mutating func message(_ name: String, _ labels: [String], _ arguments: [GesDocumentNode]) throws -> GesValue {
        let values = try values(arguments)
        return .message(try .init(name: name, arguments: try zip(labels, values).map { try .init(name: $0.0, value: $0.1) }))
    }

    private static func handlerSet(_ handlers: [GesDocumentNode]) -> GesValue {
        // The reader rejects a repeated signature, so only an invalid name or label makes this nothing.
        var signatures: [GesMessageSignature] = []
        for case .handler(let name, let labels) in handlers {
            guard let signature = try? GesMessageSignature(name: name, parameters: labels) else { return .nothing }
            signatures.append(signature)
        }
        return GesHandlerSetValue.make(signatures).map { .handlerSet($0) } ?? .nothing
    }

    // A block has the value of the record the check gave it; until then its parts are read, so that their forms construct,
    // and stand for a List of them (specs/Documents.md#blocks).
    private mutating func block(_ block: GesDocumentNode.Block) throws -> GesValue {
        if let record = names[block.offset] { return try value(record) }
        var parts: [GesValue] = []
        if let positional = block.positional { parts.append(try value(positional)) }
        for part in block.values { parts.append(try value(part)) }
        if let body = block.body { parts.append(try value(body)) }
        return .list(parts)
    }

    private mutating func form(_ type: String, _ labels: [String], _ arguments: [GesDocumentNode], _ offset: Int) throws -> GesValue {
        let values = try values(arguments)
        if type == "list", values.count == 1, let count = values[0].integerRangeValue?.count ?? values[0].floatRangeValue?.count {
            // A document materializes at most maxRangeItems Range items into Lists in total, not only per Range.
            if count > Int64(Self.maxRangeItems) - rangeItems { throw Failure(offset: offset, limit: Self.maxRangeItems) }
            rangeItems += count
        }
        let result = try GesDataConstruction.create(type, labels, values, nil)
        // Only `:Nothing(...)` and `:Failure(...)` construct a nothing on purpose.
        if result.kind == .nothing && type != "nothing" && !(type == "failure" && result.isFailure) { throw Failure(offset: offset) }
        return result
    }

    // Only a form or message fails to construct.
    private mutating func validate(_ node: GesDocumentNode) throws {
        switch node {
        case .form, .message: _ = try value(node)
        case .list(let items, _): for item in items { try validate(item) }
        case .map(_, let items, _, _, _): for item in items { try validate(item) }
        case .block(let block):
            if let positional = block.positional { try validate(positional) }
            for part in block.values { try validate(part) }
            if let body = block.body { try validate(body) }
        default: return
        }
    }
}
