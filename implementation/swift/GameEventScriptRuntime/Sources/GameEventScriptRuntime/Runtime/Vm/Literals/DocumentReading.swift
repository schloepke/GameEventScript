// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Builds the value of a document that the Syntax reader has read; explicit forms construct here.
struct GesDocumentReading {
    private var nodes: [GesLiteralNode] = []
    // The value a schema check gave each bare name, and the record it gave each block, by its offset
    // (specs/Documents.md#type-directed-names).
    private var names: [Int: GesDocumentNode] = [:]

    /// Throws GesDocumentError for invalid text or an exceeded literal parsing limit.
    static func read(_ text: String) throws -> (GesValue, GesDocumentSchema?) { try read(GesDocumentReader.read(text)) }

    /// Builds the value of a document whose text the Syntax reader has already read; throws as `read(_:)`. A bare name has
    /// the value `names` gives it at its offset, the one a schema check gave it, and is Nothing without one.
    static func read(_ syntax: GesDocumentSyntax, names: [Int: GesDocumentNode] = [:]) throws -> (GesValue, GesDocumentSchema?) {
        if let diagnostic = syntax.diagnostic {
            throw error(syntax, diagnostic.code, diagnostic.start, limitName: diagnostic.limitName, limit: diagnostic.limitName == nil ? nil : diagnostic.limitValue)
        }
        let schema: GesDocumentSchema?
        switch syntax.schema {
        case .none: schema = nil
        case .type(let name): schema = try GesDocumentSchema(kind: .type, name: name)
        case .file(let path): schema = try GesDocumentSchema(kind: .file, name: path)
        }
        return (try entries(syntax, syntax.root!, recordType: schema?.kind == .type ? schema?.name : nil, names: names), schema)
    }

    /// Builds the value of a Map node of document entries: a Map, or a Record of the named type. Throws GesDocumentError
    /// for an invalid literal or an exceeded literal parsing limit, located in `syntax`'s text.
    static func entries(_ syntax: GesDocumentSyntax, _ node: GesDocumentNode, recordType: String?, names: [Int: GesDocumentNode] = [:]) throws -> GesValue {
        var reading = Self()
        reading.names = names
        let root = reading.value(node)
        let map: GesValue
        do {
            let evaluated = try GesLiteralEvaluation.evaluateDocument(root, nodes: reading.nodes)
            guard let value = evaluated.value else { throw error(syntax, GesDocumentDiagnostic.invalidLiteral, evaluated.invalidOffset) }
            map = value
        } catch let limit as GesLiteralLimitError {
            throw error(syntax, GesDocumentDiagnostic.limitExceeded, limit.offset, limitName: limit.limitName, limit: limit.limit)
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
        let root = reading.value(.map(keys: ["v"], values: [form], keyOffsets: [0], valueOffsets: [0], handleKeys: []))
        guard let evaluated = try? GesLiteralEvaluation.evaluateDocument(root, nodes: reading.nodes), let fields = evaluated.value?.asMap else { return form }
        return fields.length == 0 ? .nothing : node(fields.value(at: 0), start)
    }

    private static func node(_ value: GesValue, _ start: Int) -> GesDocumentNode {
        switch value.valueKind {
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
        let handleKeys = fields.handleStorage.isEmpty ? [] : (0..<fields.length).map { $0 >= fields.textCount }
        return .map(keys: keys, values: values, keyOffsets: offsets, valueOffsets: offsets, handleKeys: handleKeys)
    }

    // Scalars become values; Maps, forms and messages become literal nodes for document evaluation.
    private mutating func value(_ node: GesDocumentNode) -> GesValue {
        switch node {
        case .text(let text): return .text(text)
        case .boolean(let value): return .boolean(value)
        case .nothing: return .nothing
        case .tag(let name): return (try? .tag(name)) ?? .nothing
        case .number(let number): return GesTextNumberCast.value(number, sink: GesValueFactory())!
        case .spatial(let point, let x, let y, let z, let unit): return point ? .point(x: x, y: y, z: z, unit: unit) : .vector(x: x, y: y, z: z, unit: unit)
        case .dice(let rolls): return .dice(rolls)
        case .bytes(let values): return .bytes(values)
        case .list(let items, _): return .list(items.map { value($0) })
        case .map(let keys, let values, _, _, let handleKeys): return literal("@map", keys, values, offset: 0, keys: Self.mapKeys(keys, handleKeys))
        case .handle(let text, _, _): return (try? GesHandle(parsing: text)).map { .handle($0) } ?? .nothing
        case .form(let type, let labels, let arguments, let offset): return literal(type, labels, arguments, offset: offset)
        case .message(let name, let labels, let arguments, let offset): return literal("@message:" + name, labels, arguments, offset: offset)
        case .handler(let name, let labels): return (try? .handler(GesMessageSignature(name: name, parameters: labels))) ?? .nothing
        case .typeValue(let reference): return (try? GesTypeReference(parsing: reference)).map { .type($0) } ?? .nothing
        case .handlerSet(let handlers):
            // The reader rejects a repeated signature, so only an invalid name or label makes this nothing.
            var signatures: [GesMessageSignature] = []
            for case .handler(let name, let labels) in handlers {
                guard let signature = try? GesMessageSignature(name: name, parameters: labels) else { return .nothing }
                signatures.append(signature)
            }
            return GesHandlerSetValue.make(signatures).map { .handlerSet($0) } ?? .nothing
        // A bare name has the value a schema check gave it; until then it stands for nothing.
        case .name(_, _, _, _, let offset): return names[offset].map { value($0) } ?? .nothing
        // A store replaces every reference by its handle before a value is built.
        case .reference: preconditionFailure("A reference node has no value.")
        // A block has the value of the record the check gave it; until then its parts are read, so that their forms construct,
        // and stand for a List of them (specs/Documents.md#blocks).
        case .block(let block):
            if let record = names[block.offset] { return value(record) }
            var parts: [GesValue] = []
            if let positional = block.positional { parts.append(value(positional)) }
            for part in block.values { parts.append(value(part)) }
            if let body = block.body { parts.append(value(body)) }
            return .list(parts)
        }
    }

    // A Map with handle keys carries every key as a value: a handle for a handle key, a Text otherwise.
    private static func mapKeys(_ keys: [String], _ handleKeys: [Bool]) -> [GesValue]? {
        if handleKeys.isEmpty { return nil }
        return keys.indices.map { index in handleKeys[index] ? (try? GesHandle(parsing: keys[index])).map { .handle($0) } ?? .nothing : .text(keys[index]) }
    }

    private mutating func literal(_ type: String, _ labels: [String], _ arguments: [GesDocumentNode], offset: Int, keys: [GesValue]? = nil) -> GesValue {
        let values = arguments.map { value($0) }
        let index = nodes.count
        nodes.append(.init(type: type, labels: labels, arguments: values, constructor: nil, offset: offset, keys: keys))
        return .record(typeName: "@literal", entries: [.init(key: "id", value: .integer(Int64(index)))])
    }
}
