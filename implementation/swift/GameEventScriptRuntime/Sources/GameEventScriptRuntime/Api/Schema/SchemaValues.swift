// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// A decoded top-level value and the bytes it occupied.
public struct GesSchemaDecoded {
    /// The Record of a schema or the Message of a message or message set.
    public let value: GesValue
    /// The bytes the encoding occupied; further records may follow them.
    public let byteCount: Int
}

/// The convenient path between GES values and the wire, for rare data. A Record or Map encodes by field name, and fields
/// without a schema entry, such as computed fields, are not transmitted. Only a Map that selects a union alternative must
/// have a field for each of its keys. Time-critical code uses `GesSchemaWriter` and
/// `GesSchemaReader`.
public enum GesSchemaValues {
    /// Returns a Text without the white space at both ends (specs/Semantics/Text.md#white-space); white space inside stays, and
    /// a Text of only white space becomes empty. A form calls it when it takes a value whose type is not untrimmed.
    /// - Parameter text: The Text.
    /// - Returns: The trimmed Text, the argument itself when there is nothing to trim.
    public static func trimText(_ text: String) -> String {
        let scalars = text.unicodeScalars
        guard let first = scalars.first, let last = scalars.last, GesTextSplit.whitespace(first) || GesTextSplit.whitespace(last) else { return text }
        var start = scalars.startIndex
        while start < scalars.endIndex, GesTextSplit.whitespace(scalars[start]) { start = scalars.index(after: start) }
        var end = scalars.endIndex
        while end > start {
            let previous = scalars.index(before: end)
            if !GesTextSplit.whitespace(scalars[previous]) { break }
            end = previous
        }
        return String(scalars[start..<end])
    }

    /// Encodes a Record or Map through a schema, or a Message through a message.
    /// - Parameters:
    ///   - schema: The bound schema.
    ///   - value: The value.
    ///   - bufferSize: The size of the buffer that receives the encoding; by default the largest encoding.
    /// - Returns: The encoded bytes.
    /// - Throws: `GesWireError` when the value does not fit the schema; `GesFatalRuntimeError` when an external field getter fails.
    public static func encode(_ schema: GesBoundSchema, _ value: GesValue, bufferSize: Int? = nil) throws -> [UInt8] {
        try withScratch(bufferSize ?? schema.maxByteCount) { bytes in
            var writer = GesSchemaWriter(schema, into: bytes)
            if schema.kind == .messages {
                guard let message = value.messageValue else { throw GesWireError(code: GesWireError.typeMismatch) }
                if !schema.nodes.isEmpty {
                    // The envelope of a set with parameters: the parameters, then the carried message.
                    let arguments = Array(message.arguments)
                    if message.name != schema.name || arguments.count != schema.labels.count + 1 { throw GesWireError(code: GesWireError.typeMismatch) }
                    // The envelope carries no tags of its own; the carried message keeps its tags.
                    if !message.tags.isEmpty { throw GesWireError(code: GesWireError.unknownTag) }
                    var argument = 0
                    var index = 0
                    while index < schema.nodes.count {
                        if arguments[argument].name != schema.labels[argument] { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
                        try encodeNode(&writer, schema, index, arguments[argument].value, strict: false)
                        argument += 1
                        index = schema.nodes[index].next
                    }
                    guard arguments[argument].name == messageLabel, let inner = arguments[argument].value.messageValue else {
                        throw GesWireError(code: GesWireError.typeMismatch, path: messageLabel)
                    }
                    // Errors of the carried message name it as the argument message, as the lenient read does.
                    do {
                        try encodeMember(&writer, schema, arguments[argument].value, inner)
                    } catch let error as GesWireError {
                        throw GesWireError(code: error.code, path: error.path.isEmpty ? messageLabel : messageLabel + "." + error.path, detail: error.detail)
                    }
                } else {
                    try encodeMember(&writer, schema, value, message)
                }
            } else if schema.kind == .message {
                try encodeMessage(&writer, schema, value)
            } else {
                if let name = value.customTypeName, name != schema.name { throw GesWireError(code: GesWireError.typeMismatch) }
                guard let fields = try value.materializedMap() else { throw GesWireError(code: GesWireError.typeMismatch) }
                try refuseAdded(schema, schema.name, "", fields)
                try encodeFields(&writer, schema, 0, schema.nodes.count, fields, strict: false)
            }
            return Array(UnsafeRawBufferPointer(rebasing: bytes[0..<(try writer.finish())]))
        }
    }

    // Selects the member of a set that a message names and encodes the message.
    private static func encodeMember(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ value: GesValue, _ message: GameEventScriptMessage) throws {
        guard let member = schema.memberIndex(message.name) else { throw GesWireError(code: GesWireError.typeMismatch) }
        try writer.selectMember(member)
        try encodeMessage(&writer, schema.members[member], value)
    }

    /// Encodes a Record or Map as a delta against a baseline value of the same schema.
    /// - Parameters:
    ///   - schema: The bound schema.
    ///   - value: The value.
    ///   - baseline: The value that the receiver holds.
    /// - Returns: The encoded delta.
    /// - Throws: `GesWireError` when a value does not fit the schema or their keys differ; `GesFatalRuntimeError` when an external field getter fails.
    public static func encode(_ schema: GesBoundSchema, _ value: GesValue, baseline: GesValue) throws -> [UInt8] {
        let record = try encode(schema, value)
        let previous = try encode(schema, baseline)
        return try withScratch(schema.maxByteCount) { target in
            let length = try record.withUnsafeBytes { first in
                try previous.withUnsafeBytes { second in
                    try GesSchemaDelta.encode(schema, record: first, baseline: second, into: target)
                }
            }
            return Array(UnsafeRawBufferPointer(rebasing: target[0..<length]))
        }
    }

    /// Decodes a delta against the baseline value it was encoded with.
    /// - Parameters:
    ///   - schema: The bound schema.
    ///   - data: The delta; it may continue after it.
    ///   - baseline: The value that this side holds.
    ///   - byteLimit: An optional limit on the bytes of this delta.
    /// - Returns: The value and the bytes the delta occupied.
    /// - Throws: `GesWireError` when the data is not a valid delta for this baseline; `GesFatalRuntimeError` when an external field getter of the baseline fails.
    public static func decode(_ schema: GesBoundSchema, _ data: [UInt8], baseline: GesValue, byteLimit: Int = .max) throws -> GesSchemaDecoded {
        let previous = try encode(schema, baseline)
        return try withScratch(schema.maxByteCount) { target in
            let decoded = try data.withUnsafeBytes { first in
                try previous.withUnsafeBytes { second in
                    try GesSchemaDelta.decode(schema, delta: first, baseline: second, into: target, byteLimit: byteLimit)
                }
            }
            let value = try decode(schema, Array(UnsafeRawBufferPointer(rebasing: target[0..<decoded.byteCount]))).value
            return GesSchemaDecoded(value: value, byteCount: decoded.deltaByteCount)
        }
    }

    // Scratch space for one record, released on return. The largest encoding may reach 64 MiB, so it is neither cleared
    // nor kept; the writer writes whole words before it reads any back.
    static func withScratch<Result>(_ count: Int, _ body: (UnsafeMutableRawBufferPointer) throws -> Result) rethrows -> Result {
        // A small buffer needs no allocation.
        if count <= 512 { return try withUnsafeTemporaryAllocation(byteCount: count, alignment: 8, body) }
        let buffer = UnsafeMutableRawBufferPointer.allocate(byteCount: count, alignment: 8)
        defer { buffer.deallocate() }
        return try body(buffer)
    }

    /// Decodes a Record or Message.
    /// - Parameters:
    ///   - schema: The bound schema.
    ///   - data: The data; it may continue after the record.
    ///   - byteLimit: An optional limit on the bytes of this record.
    /// - Returns: The value and the bytes it occupied.
    /// - Throws: `GesWireError` when the data is not a valid encoding.
    public static func decode(_ schema: GesBoundSchema, _ data: [UInt8], byteLimit: Int = .max) throws -> GesSchemaDecoded {
        try decode(schema, data, byteLimit: byteLimit, handleViews: false)
    }

    /// Decodes a Record or Message; with handle views each handle names the projection its field declares, which a decoded
    /// value otherwise leaves to its type.
    /// - Parameters:
    ///   - schema: The bound schema.
    ///   - data: The data; it may continue after the record.
    ///   - byteLimit: A limit on the bytes of this record.
    ///   - handleViews: Whether handles name their field's projection.
    @_spi(Network) public static func decode(_ schema: GesBoundSchema, _ data: [UInt8], byteLimit: Int, handleViews: Bool) throws -> GesSchemaDecoded {
        try data.withUnsafeBytes { bytes in
            var reader = GesSchemaReader(schema, data: bytes, byteLimit: byteLimit)
            reader.handleViews = handleViews
            var current = schema
            var envelope: [GesMessageArgument]?
            if schema.kind == .messages {
                if !schema.nodes.isEmpty {
                    var arguments: [GesMessageArgument] = []
                    arguments.reserveCapacity(schema.labels.count + 1)
                    var index = 0
                    while index < schema.nodes.count {
                        arguments.append(try GesMessageArgument(name: schema.labels[arguments.count], value: try decodeNode(&reader, schema, index)))
                        index = schema.nodes[index].next
                    }
                    envelope = arguments
                }
                current = schema.members[try reader.readMember()]
            }
            var value = current.kind == .message ? try decodeMessage(&reader, current) : try decodeRecord(&reader, current, current.name, 0, current.nodes.count)
            if var arguments = envelope {
                arguments.append(try GesMessageArgument(name: messageLabel, value: value))
                value = .message(try GameEventScriptMessage(name: schema.name, arguments: arguments, tags: []))
            }
            return GesSchemaDecoded(value: value, byteCount: try reader.finish())
        }
    }

    /// Reads the key of an encoded record without decoding the rest.
    /// - Returns: The key as an Int64, or the tag index of a Tag key with a set.
    /// - Throws: `GesWireError` when the schema has no key or the data is invalid, and `wire.typeMismatch` for a Text key or a
    ///   Tag key without a set, which is read like its field with `GesSchemaReader.readText(_:into:)`.
    public static func readKey(_ schema: GesBoundSchema, _ data: [UInt8]) throws -> Int64 {
        try data.withUnsafeBytes { bytes in
            var reader = GesSchemaReader(schema, data: bytes)
            return try reader.readKey()
        }
    }

    /// Completes a Message whose arguments are a subsequence of the declared labels in declared order: a missing argument
    /// takes its default, or nothing when it is optional. The result has every declared argument and encodes strictly. This
    /// lenient read belongs to in-process receivers and to the typing step before encoding, never to a decoder; it checks
    /// labels only. Encoding the result checks kinds and ranges, reading it into a generated model only kinds;
    /// ``checkMessage(_:_:parameters:)`` checks both and lists every issue.
    /// - Parameters:
    ///   - schema: The bound message or message set; a set selects its member by the message name.
    ///   - message: The message.
    /// - Returns: The completed message with the same name and tags, or the message itself when nothing is missing.
    /// - Throws: `GesWireError` `wire.missingField` with the argument path when an argument without default is missing and
    ///   not optional; `wire.typeMismatch` when the name is not a message of the schema or a label is unknown, repeated or
    ///   out of order.
    public static func completeMessage(_ schema: GesBoundSchema, _ message: GameEventScriptMessage) throws -> GameEventScriptMessage {
        try complete(schema.schema.declaration, message)
    }

    /// Completes a Message like the overload with a bound schema, but without binding the schema, since the lenient
    /// read depends on no parameter value. It also completes messages whose arguments hold free data, such as a `:Map`,
    /// which have no wire form; generated models use it.
    /// - Parameters:
    ///   - schema: The message or message set; a set selects its member by the message name.
    ///   - message: The message.
    /// - Returns: The completed message with the same name and tags, or the message itself when nothing is missing.
    /// - Throws: `GesWireError` `wire.missingField` with the argument path when an argument without default is missing and
    ///   not optional; `wire.typeMismatch` when the name is not a message of the schema or a label is unknown, repeated or
    ///   out of order.
    public static func completeMessage(_ schema: GesSchema, _ message: GameEventScriptMessage) throws -> GameEventScriptMessage {
        try complete(schema.declaration, message)
    }

    /// Checks a Message as it was sent against its declaration and lists everything that does not fit, without encoding it
    /// (specs/Schemas.md#message-check). It takes left-out arguments as the lenient read does, checks kinds, units, ranges, lengths
    /// and tags at every depth, and also takes messages whose arguments have no wire form. A host that hands a message to a
    /// generated model calls it first, since a model checks no ranges.
    /// - Parameters:
    ///   - schema: The message or message set; a set selects its member by the message name.
    ///   - message: The message.
    ///   - parameters: Parameter values; a bound whose parameter has no value is not checked.
    /// - Returns: The issues, those of the declared arguments in declared order, then the labels that fit nowhere in message
    ///   order; empty when the message fits. At most 100 are listed, so a list of 100 may be cut off.
    /// - Throws: `GesWireError` `wire.typeMismatch` when the schema is neither a message nor a message set, `GesSchemaError`
    ///   `schema.unitMismatch` when a parameter value has another kind or unit than its parameter, or the error of an external
    ///   field getter of a value. What does not fit never throws.
    public static func checkMessage(_ schema: GesSchema, _ message: GameEventScriptMessage, parameters: GesSchemaParameters? = nil) throws -> [GesSchemaIssue] {
        if schema.kind == .schema { throw GesWireError(code: GesWireError.typeMismatch, path: "", detail: "'\(schema.name)' is neither a message nor a message set") }
        if let parameters { try GesSchemaBinder.checkParameters(schema, parameters) }
        return try GesSchemaMessageCheck.check(schema.declaration, message, parameters, schema.names)
    }

    private static func complete(_ schema: GesResolvedDeclaration, _ message: GameEventScriptMessage) throws -> GameEventScriptMessage {
        if schema.kind == .messages && !schema.fields.isEmpty {
            // The envelope of a set with parameters: its own arguments, then the carried message, completed in turn.
            if message.name != schema.name { throw GesWireError(code: GesWireError.typeMismatch) }
            var arguments = Array(message.arguments)
            guard let last = arguments.last, last.name == messageLabel else {
                if arguments.contains(where: { $0.name == messageLabel }) { throw GesWireError(code: GesWireError.typeMismatch, path: messageLabel) }
                throw GesWireError(code: GesWireError.missingField, path: messageLabel)
            }
            guard let carried = last.value.messageValue else { throw GesWireError(code: GesWireError.typeMismatch, path: messageLabel) }
            let inner: GameEventScriptMessage
            do {
                inner = try complete(schema.members.isEmpty ? schema : member(of: schema, carried), carried)
            } catch let error as GesWireError {
                throw GesWireError(code: error.code, path: error.path.isEmpty ? messageLabel : messageLabel + "." + error.path, detail: error.detail)
            }
            arguments.removeLast()
            let own = try complete(schema, arguments)
            if own == nil && inner.storage === carried.storage { return message }
            var completed = own ?? arguments
            completed.append(try GesMessageArgument(name: messageLabel, value: .message(inner)))
            return try GameEventScriptMessage(name: message.name, arguments: completed, tags: message.tags)
        }
        let current = schema.kind == .messages ? try member(of: schema, message) : schema
        guard current.kind == .message, message.name == current.name else { throw GesWireError(code: GesWireError.typeMismatch) }
        guard let completed = try complete(current, Array(message.arguments)) else { return message }
        return try GameEventScriptMessage(name: message.name, arguments: completed, tags: message.tags)
    }

    /// The label of the argument that carries the message of a set with parameters.
    static let messageLabel = "message"

    private static func member(of set: GesResolvedDeclaration, _ message: GameEventScriptMessage) throws(GesWireError) -> GesResolvedDeclaration {
        guard let member = set.members.first(where: { $0.name == message.name }) else { throw GesWireError(code: GesWireError.typeMismatch) }
        return member
    }

    /// The label of an argument; an unlabeled one has the label `_`.
    static func label(_ field: GesResolvedField) -> String { field.unlabeled ? "_" : field.name }

    /// What a declared argument gets from the given ones: the next of them, its default, nothing because it is optional, or a fault.
    private enum Filling {
        case given
        case fallback(GesResolvedDefault)
        case nothing
        case missing
        case unknown
    }

    /// The label rule of the lenient read for one declared argument; `next` is the label of the next given one, nil after the last.
    /// An unknown label names its own argument (the message itself), as a label left over at the end does.
    private static func fill(_ fields: [GesResolvedField], _ argument: Int, _ next: String?) -> Filling {
        let field = fields[argument]
        if let next, next == label(field) { return .given }
        if let fallback = field.defaultValue { return .fallback(fallback) }
        if field.marker == .optional { return .nothing }
        if let next, !fields[argument...].contains(where: { label($0) == next }) { return .unknown }
        return .missing
    }

    /// Whether ``completeMessage(_:_:)`` finds no fault with these labels. The message that the envelope of a set with parameters
    /// carries is not judged.
    @_spi(Compiler)
    public static func completesLabels(_ schema: GesSchema, _ labels: [String]) -> Bool {
        let declaration = schema.declaration
        var count = labels.count
        if declaration.kind == .messages {
            guard labels.last == messageLabel else { return false }
            count -= 1
        }
        var position = 0
        for argument in declaration.fields.indices {
            switch fill(declaration.fields, argument, position < count ? labels[position] : nil) {
            case .given: position += 1
            case .fallback, .nothing: break
            case .missing, .unknown: return false
            }
        }
        return position == count
    }

    /// The arguments with every declared label, or nil when none is missing.
    private static func complete(_ current: GesResolvedDeclaration, _ given: [GesMessageArgument]) throws -> [GesMessageArgument]? {
        let fields = current.fields
        var completed: [GesMessageArgument] = []
        completed.reserveCapacity(fields.count)
        var position = 0
        for argument in fields.indices {
            let field = fields[argument]
            let name = label(field)
            switch fill(fields, argument, position < given.count ? given[position].name : nil) {
            case .given:
                completed.append(given[position])
                position += 1
            case .fallback(let fallback): completed.append(try GesMessageArgument(name: name, value: literal(field, fallback)))
            case .nothing: completed.append(try GesMessageArgument(name: name, value: .nothing))
            case .unknown: throw GesWireError(code: GesWireError.typeMismatch, path: argumentPath(current, given[position].name))
            case .missing: throw GesWireError(code: GesWireError.missingField, path: field.name)
            }
        }
        if position < given.count { throw GesWireError(code: GesWireError.typeMismatch, path: argumentPath(current, given[position].name)) }
        return given.count == completed.count ? nil : completed
    }

    /// The value of an argument's literal default; the kind, unit and integer form come from its only type, as when it
    /// binds, and an empty default is the empty Map of a Map and the empty List otherwise.
    static func literal(_ field: GesResolvedField, _ fallback: GesResolvedDefault) -> GesValue {
        guard field.alternatives.count == 1 else { return literal(fallback, integer: false, percentage: false, unit: .none) }
        let type = field.alternatives[0]
        if type.exact { return filled([], type.max!, typeLiteral(type.element![0], fallback)) }
        return typeLiteral(type, fallback)
    }

    private static func typeLiteral(_ type: GesResolvedType, _ fallback: GesResolvedDefault) -> GesValue {
        if fallback.kind == .empty { return type.kind == .map ? .map(keys: [], values: []) : .list([]) }
        let number = type.kind == .number || type.kind == .percentage || type.kind == .quantity
        return literal(fallback, integer: number && type.constraints.integer && type.constraints.step == nil, percentage: type.kind == .percentage, unit: type.unit)
    }

    /// The path of the argument a label names, or the empty path of the message for a label it does not declare.
    private static func argumentPath(_ schema: GesResolvedDeclaration, _ label: String) -> String {
        schema.fields.first { self.label($0) == label }?.name ?? ""
    }

    private static func encodeMessage(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ value: GesValue) throws {
        guard let message = value.messageValue, message.name == schema.name else { throw GesWireError(code: GesWireError.typeMismatch) }
        for tag in message.tags where !schema.infos.enumerated().contains(where: { schema.nodes[$0.offset].isTagBit && $0.element.name == tag }) {
            throw GesWireError(code: GesWireError.unknownTag)
        }
        let arguments = Array(message.arguments)
        var argument = 0
        var index = 0
        while index < schema.nodes.count {
            if schema.nodes[index].isTagBit {
                try writer.writeBoolean(GesSchemaField(owner: schema, index: index), message.tags.contains(schema.infos[index].name))
            } else {
                if argument >= arguments.count { throw GesWireError(code: GesWireError.missingField, path: schema.infos[index].path) }
                if arguments[argument].name != schema.labels[argument] { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
                try encodeNode(&writer, schema, index, arguments[argument].value, strict: false)
                argument += 1
            }
            index = schema.nodes[index].next
        }
        if argument != arguments.count { throw GesWireError(code: GesWireError.typeMismatch) }
    }

    private static func decodeMessage(_ reader: inout GesSchemaReader, _ schema: GesBoundSchema) throws -> GesValue {
        var arguments: [GesMessageArgument] = []
        var tags: [String] = []
        var index = 0
        while index < schema.nodes.count {
            if schema.nodes[index].isTagBit {
                if try reader.readBoolean(GesSchemaField(owner: schema, index: index)) { tags.append(schema.infos[index].name) }
            } else {
                arguments.append(try GesMessageArgument(name: schema.labels[arguments.count], value: try decodeNode(&reader, schema, index)))
            }
            index = schema.nodes[index].next
        }
        return .message(try GameEventScriptMessage(name: schema.name, arguments: arguments, tags: tags))
    }

    private static func encodeFields(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ start: Int, _ end: Int, _ fields: GesValueMap, strict: Bool) throws {
        var index = start
        while index < end {
            var value = GesValue.nothing
            if let last = try held(schema, start, end, fields, index, &value), !acceptsNothing(schema, last) {
                throw GesWireError(code: GesWireError.missingField, path: schema.infos[last].path)
            }
            try encodeNode(&writer, schema, index, value, strict: strict)
            index = schema.nodes[index].next
        }
    }

    /// The value of a field, or else of its default: a literal, or the value of the sibling it names, whose own default
    /// applies in turn. Returns nil, or the field at the end of the chain that has no value, which reads as nothing.
    private static func held(_ schema: GesBoundSchema, _ start: Int, _ end: Int, _ fields: GesValueMap, _ index: Int, _ value: inout GesValue) throws(GesWireError) -> Int? {
        var key = 0
        while key < fields.length {
            if GesText.scalarEqual(fields.key(at: key), schema.infos[index].name) {
                value = fields.value(at: key)
                return nil
            }
            key += 1
        }
        guard let fallback = schema.infos[index].defaultValue else { return index }
        switch fallback.kind {
        case .field:
            var sibling = start
            while sibling < end {
                if GesText.scalarEqual(schema.infos[sibling].name, fallback.name) { return try held(schema, start, end, fields, sibling, &value) }
                sibling = schema.nodes[sibling].next
            }
            return index
        default:
            if schema.nodes[index].fixed && schema.nodes[index].kind == .list {
                value = filled([], schema.nodes[index].maxCount, fillElement(schema, index, fallback))
                return nil
            }
            value = literal(fallback, integer: schema.nodes[index].kind == .integer, percentage: schema.infos[index].valueKind == .percentage, unit: schema.infos[index].unit)
        }
        return nil
    }

    /// The value of a literal default that names no sibling: a Boolean, a tag, a text, the Map of a record literal, or a number
    /// of the field's kind and unit.
    static func literal(_ fallback: GesResolvedDefault, integer: Bool, percentage: Bool, unit: GesQuantityUnit) -> GesValue {
        switch fallback.kind {
        case .boolean:
            return .boolean(fallback.boolean)
        case .tag:
            return (try? .tag(fallback.name)) ?? .nothing
        case .text where fallback.temporal != nil:
            return temporalValue(fallback.temporal!, fallback.name)
        case .text:
            return .text(fallback.name)
        case .record:
            return fallback.record?.value ?? .map(keys: [], values: [])
        case .empty:
            // Only a List binds, so an empty default that a bound schema holds is the empty List.
            return .list([])
        case .number where integer:
            var whole = fallback.value.significand
            for _ in 0..<max(fallback.value.exponent, 0) { whole *= 10 }
            return .integer(whole, unit: unit)
        default:
            let number = Double(fallback.value.canonical) ?? 0
            return percentage ? .percentage(number) : .float(number, unit: unit)
        }
    }

    private static func acceptsNothing(_ schema: GesBoundSchema, _ index: Int) -> Bool {
        let node = schema.nodes[index]
        if node.optional { return true }
        if node.kind != .union { return false }
        var alternative = index + 1
        while alternative < node.next {
            if schema.nodes[alternative].kind == .nothing { return true }
            alternative = schema.nodes[alternative].next
        }
        return false
    }

    // Strict encoding is the trial of a Map against a union alternative: a key without a field means that the alternative does not hold.
    private static func encodeNode(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ index: Int, _ value: GesValue, strict: Bool) throws {
        let node = schema.nodes[index]
        let valueType = schema.infos[index].valueKind
        let field = GesSchemaField(owner: schema, index: index)
        if value.isNothing && (node.optional || node.kind != .union) && !(value.isFailure && failureNode(schema, index) != nil) {
            if !node.optional { throw GesWireError(code: GesWireError.nothingValue, path: schema.infos[index].path) }
            try writer.writeAbsent(field)
            return
        }
        switch node.kind {
        case .boolean:
            if value.valueKind != .boolean { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            try writer.writeBoolean(field, value.asBoolean)
        case .tag:
            if value.valueKind != .tag { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            guard let tag = value.tagIndex(in: schema.infos[index].tags) else { throw GesWireError(code: GesWireError.unknownTag, path: schema.infos[index].path) }
            try writer.writeTag(field, tag)
        case .flags:
            let flags = flagMask(schema.infos[index].tags, value)
            if let rejected = flags.rejected { throw GesWireError(code: rejected, path: schema.infos[index].path) }
            try writer.writeFlags(field, flags.mask)
        case .text where node.isBytes:
            guard let bytes = value.bytesValue else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            try bytes.withUnsafeBytes { try writer.writeBytes(field, $0) }
        case .text:
            if value.valueKind != (node.isTagText ? .tag : .text) { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            try writer.writeTextValue(field, value.asText)
        case .list where valueType == .dice:
            guard value.valueKind == .dice else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            let rolls = value.asDice
            try writer.beginList(field, count: rolls.count)
            for roll in rolls { try writer.writeInteger(GesSchemaField(owner: schema, index: index + 1), Int64(roll)) }
        case .list where valueType == .poly:
            guard let poly = GesPoly(value, unit: schema.infos[index].unit) else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            try writer.beginList(field, count: poly.points.count)
            for point in poly.points { try encodePoint(&writer, schema, index + 1, point.x, point.y, point.z) }
        case .list where valueType == .map:
            try encodeHandleMap(&writer, schema, index, value, strict: strict)
        case .list:
            guard value.valueKind == .list else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            var items = Array(value.asList)
            let node = schema.nodes[index]
            if node.fixed && Int64(items.count) < node.maxCount, let fill = schema.infos[index].defaultValue, fill.kind != .field {
                items = filled(items, node.maxCount, fillElement(schema, index, fill)).asList.map { $0 }
            }
            try writer.beginList(field, count: items.count)
            for item in items { try encodeNode(&writer, schema, index + 1, item, strict: strict) }
        case .group:
            try encodeGroup(&writer, schema, index, value, strict: strict)
        case .union:
            try encodeUnion(&writer, schema, index, value, strict: strict)
        case .integer where valueType.isTemporal:
            // The count of a date and time value, an integer with the field's range.
            if value.kind != valueKind(valueType) { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            try writer.writeInteger(field, value.temporalCount)
        default:
            // Boolean and Dice are numeric in the language, but a field takes them only after an explicit conversion.
            let percent = value.valueKind == .percentage
            if !(value.valueKind == .integer || value.valueKind == .float || percent) || percent != (valueType == .percentage) || value.unit != schema.infos[index].unit {
                throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path)
            }
            if let integer = value.integerValue {
                try writer.writeInteger(field, integer)
            } else {
                try writer.writeNumber(field, value.floatValue ?? value.asNumber)
            }
        }
    }

    // The kind and type name of a value select one alternative. Only a Map can fit several schemas, and the first that holds decides.
    private static func encodeUnion(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ index: Int, _ value: GesValue, strict: Bool) throws {
        let node = schema.nodes[index]
        let field = GesSchemaField(owner: schema, index: index)
        // A failure takes its own alternative; without one it is a nothing.
        if value.isFailure, let (taken, position) = failureNode(schema, index) {
            try writer.selectAlternative(field, position)
            return try encodeFailure(&writer, schema, taken, value, strict: strict)
        }
        var position = 0
        var failure: GesWireError?
        var alternative = index + 1
        while alternative < node.next {
            let candidate = schema.nodes[alternative]
            if schema.infos[alternative].valueKind == .reference && value.valueKind == .map && value.customTypeName == nil {
                var attempt = writer
                do {
                    try attempt.selectAlternative(field, position)
                    try encodeNode(&attempt, schema, alternative, value, strict: true)
                    writer = attempt
                    return
                } catch let error as GesWireError where error.code != GesWireError.bufferTooSmall {
                    // The next schema may hold; otherwise the last one reports why not.
                    failure = error
                }
            } else if selects(schema.infos[alternative].valueKind, schema.infos[alternative].unit, schema.infos[alternative].schemaName, schema.infos[alternative].tags, value) {
                try writer.selectAlternative(field, position)
                if candidate.kind != .nothing { try encodeNode(&writer, schema, alternative, value, strict: strict) }
                return
            }
            alternative = candidate.next
            position += 1
        }
        throw failure ?? GesWireError(code: value.isNothing ? GesWireError.nothingValue : GesWireError.typeMismatch, path: schema.infos[index].path)
    }

    // The `:Failure` alternative of a union and its position; nil for another node or a union without one.
    private static func failureNode(_ schema: GesBoundSchema, _ index: Int) -> (node: Int, position: Int)? {
        guard schema.nodes[index].kind == .union else { return nil }
        var alternative = index + 1
        var position = 0
        while alternative < schema.nodes[index].next {
            if schema.infos[alternative].valueKind == .failure { return (alternative, position) }
            alternative = schema.nodes[alternative].next
            position += 1
        }
        return nil
    }

    // The tag of the closed set, then the details, which only a type that names them takes.
    private static func encodeFailure(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ index: Int, _ value: GesValue, strict: Bool) throws {
        let hasDetails = schema.nodes[index].kind == .group
        let reasons = hasDetails ? index + 1 : index
        let name = value.failureTag!
        guard let tag = schema.infos[reasons].tags.firstIndex(of: name) else { throw GesWireError(code: GesWireError.unknownTag, path: schema.infos[reasons].path) }
        if hasDetails {
            try writer.beginNested(GesSchemaField(owner: schema, index: index))
        } else if !value.failureDetails.isNothing {
            throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path)
        }
        try writer.writeTag(GesSchemaField(owner: schema, index: reasons), tag)
        if hasDetails { try encodeNode(&writer, schema, reasons + 1, value.failureDetails, strict: strict) }
    }

    // A flag Map sets a member for true and leaves it unset for false or an absent key. Returns the mask, or the wire
    // code that rejects the value; a union alternative holds exactly the Maps that encoding accepts.
    static func flagMask(_ members: [String], _ value: GesValue) -> (mask: UInt64, rejected: String?) {
        guard value.valueKind == .map, let map = value.asMap else { return (0, GesWireError.typeMismatch) }
        var mask: UInt64 = 0
        for entry in 0..<map.length {
            guard let member = members.firstIndex(where: { GesText.scalarEqual($0, map.key(at: entry)) }) else { return (0, GesWireError.unknownTag) }
            let set = map.value(at: entry)
            if set.valueKind != .boolean { return (0, GesWireError.typeMismatch) }
            if set.asBoolean { mask |= 1 << UInt64(member) }
        }
        return (mask, nil)
    }

    // The Map of the set members, each true.
    private static func flagMap(_ members: [String], _ mask: UInt64) -> GesValue {
        let keys = members.indices.filter { mask >> UInt64($0) & 1 != 0 }.map { members[$0] }
        return .map(keys: keys, values: keys.map { _ in .boolean(true) })
    }

    // Whether the kind, unit or type name of a value selects the alternative of a union, which encoding and the message check
    // (GesSchemaMessageCheck) both ask; a Map is tried against a schema instead.
    static func selects(_ candidate: GesSchemaTypeKind, _ unit: GesQuantityUnit, _ name: String, _ tags: [String], _ value: GesValue) -> Bool {
        switch candidate {
        case .nothing: value.isNothing
        case .failure: false
        case .boolean: value.valueKind == .boolean
        case .tag: value.valueKind == .tag
        case .text: value.valueKind == .text
        case .bytes: value.valueKind == .bytes
        case .flags: flagMask(tags, value).rejected == nil
        case .list: value.valueKind == .list
        case .dice: value.valueKind == .dice
        case .point: value.valueKind == .point
        case .vector: value.valueKind == .vector
        case .box: value.externalValue is GesGeometryLibrary.BoxValue
        case .poly: value.externalValue is GesGeometryLibrary.PolyValue
        case .disc: value.externalValue is GesGeometryLibrary.DiscValue
        case .percentage: value.valueKind == .percentage
        case .reference: value.customTypeName == name
        case .handle: value.handleValue?.typeName == name
        case .map: value.valueKind == .map && value.customTypeName == nil && value.asMap?.textCount == 0
        case let temporal where temporal.isTemporal: value.kind == valueKind(temporal)
        default: (value.valueKind == .integer || value.valueKind == .float) && value.unit == unit
        }
    }

    private static func encodeGroup(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ index: Int, _ value: GesValue, strict: Bool) throws {
        let node = schema.nodes[index]
        let valueType = schema.infos[index].valueKind
        let field = GesSchemaField(owner: schema, index: index)
        if valueType == .point || valueType == .vector {
            let kind: GesBytecodeTypeKind = valueType == .point ? .point : .vector
            if value.valueKind != kind || value.unit != schema.infos[index].unit { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            try encodePoint(&writer, schema, index, value.x, value.y, value.z)
            return
        }
        if valueType == .box {
            guard let box = GesBox(value, unit: schema.infos[index].unit) else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            try writer.beginNested(field)
            try encodePoint(&writer, schema, index + 1, box.min.x, box.min.y, box.min.z)
            try encodePoint(&writer, schema, schema.nodes[index + 1].next, box.max.x, box.max.y, box.max.z)
            return
        }
        if valueType == .disc {
            // The centre, then the radius, which a block can leave out: it is then zero, as an axis it leaves out is.
            guard let disc = GesDisc(value, unit: schema.infos[index].unit) else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
            try writer.beginNested(field)
            try encodePoint(&writer, schema, index + 1, disc.center.x, disc.center.y, disc.center.z)
            let radius = schema.nodes[index + 1].next
            if radius < node.next {
                try writer.writeNumber(GesSchemaField(owner: schema, index: radius), disc.radius)
            } else if disc.radius != 0 {
                throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path)
            }
            return
        }
        if valueType == .handle {
            try encodeHandle(&writer, schema, index, value)
            return
        }
        if valueType == .duration {
            try encodeDuration(&writer, schema, index, value)
            return
        }
        if let name = value.customTypeName, name != schema.infos[index].schemaName { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
        guard let fields = try value.materializedMap() else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
        if strict && value.customTypeName == nil && !hasEveryKey(schema, index, fields) { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
        if !schema.open.isEmpty { try refuseAdded(schema, schema.infos[index].schemaName, schema.infos[index].path, fields) }
        try writer.beginNested(field)
        try encodeFields(&writer, schema, index + 1, node.next, fields, strict: strict)
    }

    // A value of an open schema with a field it does not declare has no encoding, so that no added field is lost without notice
    // (specs/Schemas.md#added-fields).
    private static func refuseAdded(_ schema: GesBoundSchema, _ name: String, _ path: String, _ fields: GesValueMap) throws {
        guard !schema.open.isEmpty, let names = schema.open[name] else { return }
        for index in 0..<fields.length {
            let key = fields.key(at: index)
            if !names.contains(key) && !fields.value(at: index).isPlainNothing {
                throw GesWireError(code: GesWireError.typeMismatch, path: path.isEmpty ? key : path + "." + key, detail: "an added field has no encoding")
            }
        }
    }

    // Whether a Record of the schema, as a model gives it, holds a field that its open schemas do not declare; with `unknown`, only one
    // that no block of the set adds either. Only the fields that lead to an open schema are read, so a lazy Record stays as it is.
    static func holdsAdded(_ schema: GesResolvedDeclaration, _ value: GesValue, unknown: Bool = false) -> Bool {
        guard schema.reachesOpen, value.kind == .record else { return false }
        let lazy = value.lazyRecord
        let map = lazy == nil ? value.asMap : nil
        if let map, let names = schema.openNames {
            for index in 0..<map.length {
                let key = map.key(at: index)
                if !names.contains(key) && !(unknown && schema.added.contains { GesText.scalarEqual($0.name, key) }) { return true }
            }
        }
        for field in unknown ? schema.fields : schema.declared where field.alternatives.contains(where: \.reachesOpen) {
            if let held = lazy.map({ $0.field(named: field.name) }) ?? map?.get(field.name), holdsAdded(field.alternatives, held, unknown) { return true }
        }
        return false
    }

    private static func holdsAdded(_ alternatives: [GesResolvedType], _ value: GesValue, _ unknown: Bool) -> Bool {
        for type in alternatives where type.reachesOpen {
            if let details = type.details {
                if holdsAdded(details, value.failureDetails, unknown) { return true }
            } else if let reference = type.reference {
                if let name = value.customTypeName, GesText.scalarEqual(name, reference.name), holdsAdded(reference, value, unknown: unknown) { return true }
            } else if let element = type.element {
                if let items = value.listValue {
                    if items.contains(where: { holdsAdded(element, $0, unknown) }) { return true }
                } else if value.kind == .map, let entries = value.asMap {
                    if entries.valueStorage.contains(where: { holdsAdded(element, $0, unknown) }) { return true }
                }
            }
        }
        return false
    }

    // A Duration sends the parts its form holds; a part it does not hold is zero, and an exact Duration's milliseconds lie in
    // the range of the field.
    private static func encodeDuration(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ index: Int, _ value: GesValue) throws {
        let node = schema.nodes[index]
        guard value.kind == .duration else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
        let parts = [value.durationMonths, value.durationDays, value.temporalCount]
        var held = [false, false, false]
        var child = index + 1
        while child < node.next {
            held[GesSchemaTemporal.partNames.firstIndex(of: schema.infos[child].name)!] = true
            child = schema.nodes[child].next
        }
        for part in 0..<3 where !held[part] && parts[part] != 0 { throw GesWireError(code: GesWireError.outOfRange, path: schema.infos[index].path) }
        try writer.beginNested(GesSchemaField(owner: schema, index: index))
        child = index + 1
        while child < node.next {
            try writer.writeInteger(GesSchemaField(owner: schema, index: child), parts[GesSchemaTemporal.partNames.firstIndex(of: schema.infos[child].name)!])
            child = schema.nodes[child].next
        }
    }

    // The parts of a Duration in wire order; nonzero parts of different signs are no Duration.
    private static func decodeDuration(_ reader: inout GesSchemaReader, _ schema: GesBoundSchema, _ index: Int) throws -> GesValue {
        let node = schema.nodes[index]
        try reader.beginNested(GesSchemaField(owner: schema, index: index))
        var parts: [Int64] = [0, 0, 0]
        var child = index + 1
        while child < node.next {
            parts[GesSchemaTemporal.partNames.firstIndex(of: schema.infos[child].name)!] = try reader.readInteger(GesSchemaField(owner: schema, index: child))
            child = schema.nodes[child].next
        }
        if GesSchemaTemporal.mixedSigns(parts[0], parts[1], parts[2]) {
            throw GesWireError(code: GesWireError.outOfRange, path: schema.infos[index].path, detail: "the parts of a Duration have one sign")
        }
        return .durationOf(parts[0], parts[1], parts[2])
    }

    /// The value kind of a date and time type.
    static func valueKind(_ kind: GesSchemaTypeKind) -> GesValueKind {
        switch kind {
        case .instant: .instant
        case .dateTime: .dateTime
        case .date: .date
        case .time: .time
        case .yearWeek: .yearWeek
        case .yearMonth: .yearMonth
        default: .duration
        }
    }

    /// The value of a text in a form of the date and time type, or nothing.
    static func temporalValue(_ kind: GesSchemaTypeKind, _ text: String) -> GesValue {
        if kind != .duration { return GesSchemaTemporal.read(kind, text).map { .temporal(valueKind(kind), $0) } ?? .nothing }
        guard let parts = GesTemporalText.readDuration(text) else { return .nothing }
        return .durationOf(parts.months, parts.days, parts.milliseconds)
    }

    // A handle sends its identity: the id, the version of an `@Name~` field and the part of a type with a part; a version in an `@Name`
    // field is dropped.
    private static func encodeHandle(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ index: Int, _ value: GesValue) throws {
        let node = schema.nodes[index]
        guard let handle = value.handleValue, handle.typeName == schema.infos[index].schemaName else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
        if !handle.ref.isNothing { throw GesWireError(code: GesWireError.unresolvedRef, path: schema.infos[index].path) }
        try writer.beginNested(GesSchemaField(owner: schema, index: index))
        var child = index + 1
        try encodeNode(&writer, schema, child, handle.id, strict: false)
        child = schema.nodes[child].next
        if child < node.next && schema.infos[child].name == "version" {
            if !handle.hasVersion { throw GesWireError(code: GesWireError.missingVersion, path: schema.infos[child].path) }
            try encodeNode(&writer, schema, child, handle.version, strict: false)
            child = schema.nodes[child].next
        }
        if child < node.next { try encodeNode(&writer, schema, child, handle.part, strict: false) }
    }

    // A handle Map sends its entries in ascending key order, which is the canonical order of its handle keys.
    private static func encodeHandleMap(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ index: Int, _ value: GesValue, strict: Bool) throws {
        guard value.customTypeName == nil, let map = value.asMap, map.textCount == 0 else { throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path) }
        try writer.beginList(GesSchemaField(owner: schema, index: index), count: map.length)
        let entry = GesSchemaField(owner: schema, index: index + 1)
        let key = index + 2
        let element = schema.nodes[key].next
        for position in 0..<map.length {
            try writer.beginNested(entry)
            try encodeNode(&writer, schema, key, map.keyValue(at: position), strict: strict)
            try encodeNode(&writer, schema, element, map.value(at: position), strict: strict)
        }
    }

    private static func decodeHandle(_ reader: inout GesSchemaReader, _ schema: GesBoundSchema, _ index: Int) throws -> GesHandle {
        let node = schema.nodes[index]
        try reader.beginNested(GesSchemaField(owner: schema, index: index))
        var child = index + 1
        let id = try decodeNode(&reader, schema, child)
        child = schema.nodes[child].next
        var version = GesValue.nothing
        if child < node.next && schema.infos[child].name == "version" {
            version = try decodeNode(&reader, schema, child)
            child = schema.nodes[child].next
        }
        let part = child < node.next ? try decodeNode(&reader, schema, child) : .nothing
        let handle = GesHandle.fromWire(typeName: schema.infos[index].schemaName, id: id, version: version, part: part, isKeyed: node.keyedHandle)
        guard reader.handleViews, let view = schema.infos[index].handleView else { return handle }
        return handle.withView(version, view)
    }

    private static func decodeHandleMap(_ reader: inout GesSchemaReader, _ schema: GesBoundSchema, _ index: Int) throws -> GesValue {
        let count = try reader.beginList(GesSchemaField(owner: schema, index: index))
        let entry = GesSchemaField(owner: schema, index: index + 1)
        let key = index + 2
        let element = schema.nodes[key].next
        var keys: [GesHandle] = []
        var values: [GesValue] = []
        keys.reserveCapacity(min(count, 1024))
        values.reserveCapacity(min(count, 1024))
        for _ in 0..<count {
            try reader.beginNested(entry)
            let handle = try decodeHandle(&reader, schema, key)
            if let last = keys.last, GesHandle.compare(last, handle) >= 0 { throw GesWireError(code: GesWireError.invalidKeyOrder, path: schema.infos[key].path) }
            keys.append(handle)
            values.append(try decodeNode(&reader, schema, element))
        }
        return .map(GesValueMap(canonicalKeys: [], handles: keys, values: values))
    }

    // A checked document writes a Box as the Map of its corners, a Poly as the List of its points and a Disc as the Map of its
    // centre and radius, since documents have no geometry literal; this gives them the geometry library's values, as the
    // schema's fields and their alternatives expect. `chosen` holds the alternative that held for each union of several by the
    // exact path of its value, so that a value takes the alternative the check chose rather than the first one its shape fits;
    // a Map of a chosen schema alternative becomes a Record of that schema, which a model reads as that alternative.
    static func documentShapes(
        _ schema: GesResolvedDeclaration,
        _ value: GesValue,
        chosen: [GesSchemaDocumentCheck.Choice: GesResolvedType] = [:]
    ) -> GesValue {
        documentShapes(schema, value, "", chosen, name: value.customTypeName)
    }

    private static func documentShapes(
        _ schema: GesResolvedDeclaration,
        _ value: GesValue,
        _ position: String,
        _ chosen: [GesSchemaDocumentCheck.Choice: GesResolvedType],
        name: String?
    ) -> GesValue {
        guard let map = value.asMap else { return value }
        var keys: [String] = []
        var values: [GesValue] = []
        for index in 0..<map.length {
            let key = map.key(at: index)
            let entry = map.value(at: index)
            keys.append(key)
            // Positions only name the alternatives a check chose; without any, none is written.
            values.append(
                schema.fields.first { GesText.scalarEqual($0.name, key) }.map { documentShape($0.alternatives, entry, chosen.isEmpty ? "" : GesSchemaDocumentCheck.join(position, $0.name), chosen) } ?? entry
            )
        }
        if let name { return .record(typeName: name, keys: keys, values: values) }
        return .map(keys: keys, values: values)
    }

    static func documentShape(
        _ alternatives: [GesResolvedType],
        _ value: GesValue,
        _ position: String,
        _ chosen: [GesSchemaDocumentCheck.Choice: GesResolvedType]
    ) -> GesValue {
        let held = chosen.isEmpty ? nil : chosen[GesSchemaDocumentCheck.Choice(position, alternatives)]
        for type in held.map({ [$0] }) ?? alternatives {
            switch type.kind {
            case .box:
                if let corners = value.asMap, corners.length == 2, let lower = corners.get("lower").flatMap({ GesPoint($0, unit: type.unit) }),
                    let upper = corners.get("upper").flatMap({ GesPoint($0, unit: type.unit) })
                {
                    return GesBox(lower, upper).value(unit: type.unit)
                }
            case .disc:
                if let parts = value.asMap, parts.length == 2, let middle = parts.get("center").flatMap({ GesPoint($0, unit: type.unit) }),
                    let radius = parts.get("radius"), radius.valueKind == .integer || radius.valueKind == .float, radius.unit == type.unit
                {
                    return GesDisc(center: middle, radius: radius.asNumber).value(unit: type.unit)
                }
            case .poly:
                guard value.valueKind == .list else { continue }
                let points = value.asList.compactMap { GesPoint($0, unit: type.unit) }
                if points.count == value.asList.count { return GesPoly(points).value(unit: type.unit) }
            case .list:
                if let element = type.element, value.valueKind == .list {
                    let list = value.asList
                    return .list(list.indices.map { index in documentShape(element, list[index], chosen.isEmpty ? "" : GesSchemaDocumentCheck.element(position, index), chosen) })
                }
            case .map:
                guard type.handle != nil, let element = type.element, value.customTypeName == nil, let entries = value.asMap else { continue }
                var keys: [GesValue] = []
                var values: [GesValue] = []
                keys.reserveCapacity(entries.length)
                values.reserveCapacity(entries.length)
                for index in 0..<entries.length {
                    keys.append(entries.keyValue(at: index))
                    let entry = chosen.isEmpty ? "" : entries.handleKey(at: index).map { GesSchemaDocumentCheck.entry(position, $0) } ?? GesSchemaDocumentCheck.element(position, index)
                    values.append(documentShape(element, entries.value(at: index), chosen.isEmpty ? "" : GesSchemaDocumentCheck.join(entry, "value"), chosen))
                }
                // The keys are those of a Map, so they stay distinct.
                if let shaped = try? GesValue.map(keyValues: keys, values: values) { return shaped }
            case .failure:
                guard let details = type.details, !value.failureDetails.isNothing else { continue }
                return .makeFailure(value.failureTagName!, documentShape(details, value.failureDetails, chosen.isEmpty ? "" : GesSchemaDocumentCheck.join(position, "details"), chosen))
            case .reference:
                if value.asMap != nil, value.customTypeName == nil || value.customTypeName == type.referenceName, let reference = type.reference {
                    return documentShapes(reference, value, position, chosen, name: held == nil ? value.customTypeName : type.referenceName)
                }
            // A Text alternative before a date and time one keeps the text.
            case .text where value.valueKind == .text:
                return value
            // A date and time field reads its quoted ISO text (specs/Documents.md#type-directed-values).
            case let temporal where temporal.isTemporal && value.valueKind == .text:
                let read = temporalValue(temporal, value.asText)
                if !read.isNothing { return read }
            default:
                continue
            }
        }
        return value
    }

    // The components of a Point, Vector, Box corner, Poly point or Disc centre; an axis that the block leaves out must be zero.
    private static func encodePoint(_ writer: inout GesSchemaWriter, _ schema: GesBoundSchema, _ index: Int, _ x: Double, _ y: Double, _ z: Double) throws {
        let node = schema.nodes[index]
        var seen: Set<String> = []
        try writer.beginNested(GesSchemaField(owner: schema, index: index))
        var axis = index + 1
        while axis < node.next {
            let name = schema.infos[axis].name
            seen.insert(name)
            try writer.writeNumber(GesSchemaField(owner: schema, index: axis), name == "x" ? x : name == "y" ? y : z)
            axis += 1
        }
        if (!seen.contains("x") && x != 0) || (!seen.contains("y") && y != 0) || (!seen.contains("z") && z != 0) {
            throw GesWireError(code: GesWireError.typeMismatch, path: schema.infos[index].path)
        }
    }

    // The components of a Point, Vector, Box corner, Poly point or Disc centre; an axis that the block leaves out is zero.
    private static func decodePoint(_ reader: inout GesSchemaReader, _ schema: GesBoundSchema, _ index: Int) throws -> GesPoint {
        let node = schema.nodes[index]
        try reader.beginNested(GesSchemaField(owner: schema, index: index))
        var (x, y, z) = (0.0, 0.0, 0.0)
        var axis = index + 1
        while axis < node.next {
            let component = try reader.readNumber(GesSchemaField(owner: schema, index: axis))
            switch schema.infos[axis].name {
            case "x": x = component
            case "y": y = component
            default: z = component
            }
            axis += 1
        }
        return GesPoint(x: x, y: y, z: z)
    }

    private static func hasEveryKey(_ schema: GesBoundSchema, _ index: Int, _ fields: GesValueMap) -> Bool {
        var key = 0
        while key < fields.length {
            var found = false
            var child = index + 1
            while child < schema.nodes[index].next && !found {
                found = fields.key(at: key).unicodeScalars.elementsEqual(schema.infos[child].name.unicodeScalars)
                child = schema.nodes[child].next
            }
            if !found { return false }
            key += 1
        }
        return true
    }

    private static func decodeRecord(_ reader: inout GesSchemaReader, _ schema: GesBoundSchema, _ name: String, _ start: Int, _ end: Int) throws -> GesValue {
        var keys: [String] = []
        var values: [GesValue] = []
        var index = start
        while index < end {
            keys.append(schema.infos[index].name)
            values.append(try decodeNode(&reader, schema, index))
            index = schema.nodes[index].next
        }
        if let computed = schema.computed[name] { derive(computed, &keys, &values) }
        return .record(typeName: name, keys: keys, values: values)
    }

    /// A decoded value without the computed fields its decoding added, at every depth: the stored state a resolver answers,
    /// whose computed fields the host adds itself (specs/HostRuntime.md#handles).
    static func storedFields(_ schema: GesBoundSchema, _ value: GesValue) -> GesValue { schema.computed.isEmpty ? value : withoutComputed(schema.computed, value) }

    /// A value without the computed fields of the Records it holds, at every depth, by Record name; it applies no defaults
    /// and checks nothing else. A value that holds no such field is returned as it is, without a copy.
    static func withoutComputed(_ computedFields: [String: [GesSchemaComputedFieldInfo]], _ value: GesValue) -> GesValue {
        stripped(computedFields, value) ?? value
    }

    // The value without computed fields, or nil when it holds none.
    private static func stripped(_ computedFields: [String: [GesSchemaComputedFieldInfo]], _ value: GesValue) -> GesValue? {
        if value.externalValue != nil { return nil }
        if value.valueKind == .list {
            let items = value.asList
            var stored: [GesValue]?
            for index in items.indices {
                guard let item = stripped(computedFields, items[index]) else {
                    stored?.append(items[index])
                    continue
                }
                if stored == nil {
                    stored = []
                    stored!.reserveCapacity(items.count)
                    stored!.append(contentsOf: items[items.startIndex..<index])
                }
                stored!.append(item)
            }
            return stored.map { .list($0) }
        }
        if value.isFailure { return stripped(computedFields, value.failureDetails).map { .makeFailure(value.failureTagName!, $0) } }
        guard let map = value.asMap else { return nil }
        let name = value.customTypeName
        let computed = name.flatMap { computedFields[$0] }
        var values: [GesValue]?
        var keys: [String] = []
        var entryKeys: [GesValue] = []
        for index in 0..<map.length {
            let dropped = computed?.contains { GesText.scalarEqual($0.name, map.key(at: index)) } ?? false
            let entry = dropped ? nil : stripped(computedFields, map.value(at: index))
            if values == nil {
                if !dropped && entry == nil { continue }
                // The first change: the entries before it stay as they were.
                values = (0..<index).map { map.value(at: $0) }
                if name == nil { entryKeys = (0..<index).map { map.keyValue(at: $0) } } else { keys = (0..<index).map { map.key(at: $0) } }
            }
            if dropped { continue }
            values!.append(entry ?? map.value(at: index))
            if name == nil { entryKeys.append(map.keyValue(at: index)) } else { keys.append(map.key(at: index)) }
        }
        guard let values else { return nil }
        guard let name else {
            // The keys are those of a Map, so they stay distinct.
            return try? GesValue.map(keyValues: entryKeys, values: values)
        }
        return .record(typeName: name, keys: keys, values: values)
    }

    /// Adds the computed fields in order, each reading the fields and the computed fields before it, as a script record does.
    private static func derive(_ computed: [GesSchemaComputedFieldInfo], _ keys: inout [String], _ values: inout [GesValue]) {
        for field in computed { derive(field.name, field.kind, field.unit, field.tree, &keys, &values) }
    }

    private static func derive(_ name: String, _ kind: GesSchemaTypeKind, _ unit: GesQuantityUnit, _ expression: GesComputedNode, _ keys: inout [String], _ values: inout [GesValue]) {
        let value = computedValue(kind, unit, GesComputedEvaluation.evaluate(expression, GesRecordScope(keys: keys, values: values), nil))
        keys.append(name)
        values.append(value)
    }

    /// The value of a computed field from the fields of its Record in `scope`.
    static func computedValue(_ field: GesResolvedComputed, _ scope: any GesComputedScope) -> GesValue {
        computedValue(field.kind, field.unit, GesComputedEvaluation.evaluate(field.expression, scope, nil))
    }

    /// A stored value as a computed field reads it.
    static func computedOperand(_ value: GesValue) -> GesComputedValue { GesRecordScope.convert(value) }

    /// A List element as the expression over it reads it.
    static func elementScope(_ value: GesValue) -> any GesComputedScope { GesRecordScope(value: value) }

    /// The value of a computed field of the given type and unit from the result of its expression, cast to the type.
    fileprivate static func computedValue(_ kind: GesSchemaTypeKind, _ unit: GesQuantityUnit, _ result: GesComputedValue) -> GesValue {
        let type: GesComputedType = kind == .boolean ? .boolean : kind == .percentage ? .percentage : GesResolvedComputed.spatial(kind) ?? .number
        let value = GesComputedMath.cast(result, type)
        switch value.kind {
        case .integer: return .integer(value.integer, unit: unit)
        case .float: return .float(value.number, unit: unit)
        case .percentage: return .percentage(value.number)
        case .true, .false: return .boolean(value.kind == .true)
        // A computed field is never a tag, handle or date and time value; only its comparisons and parts read them.
        case .nothing, .tag, .handle, .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration: return .nothing
        case .vector: return value.vector.value(unit: unit)
        case .point: return value.point.value(unit: unit)
        case .box, .disc, .poly:
            switch value.shape {
            case .box(let box): return box.value(unit: unit)
            case .disc(let disc): return disc.value(unit: unit)
            case .poly(let poly): return poly.value(unit: unit)
            default: return .nothing
            }
        }
    }

    private static func decodeNode(_ reader: inout GesSchemaReader, _ schema: GesBoundSchema, _ index: Int) throws -> GesValue {
        let node = schema.nodes[index]
        let info = schema.infos[index]
        let field = GesSchemaField(owner: schema, index: index)
        if node.optional, !(try reader.readPresence(field)) { return .nothing }
        switch node.kind {
        case .boolean: return .boolean(try reader.readBoolean(field))
        case .tag where info.valueKind == .failure: return try .failure(info.tags[try reader.readTag(field)])
        case .tag: return try .tag(info.tags[try reader.readTag(field)])
        case .flags: return flagMap(info.tags, try reader.readFlags(field))
        case .text where node.isBytes: return .bytes(try reader.readBytesValue(field))
        case .text: return node.isTagText ? try .tag(try reader.readTextValue(field)) : .text(try reader.readTextValue(field))
        case .list where info.valueKind == .dice:
            let length = try reader.beginList(field)
            var rolls: [Int32] = []
            rolls.reserveCapacity(min(length, 1024))
            var roll = 0
            while roll < length {
                rolls.append(Int32(try reader.readInteger(GesSchemaField(owner: schema, index: index + 1))))
                roll += 1
            }
            return .dice(rolls)
        case .union:
            let selected = GesSchemaNumbers.alternative(schema.nodes, index, try reader.readAlternative(field))
            return schema.nodes[selected].kind == .nothing ? .nothing : try decodeNode(&reader, schema, selected)
        case .list where info.valueKind == .poly:
            let count = try reader.beginList(field)
            var points: [GesPoint] = []
            // The count is untrusted until the points are read, so the capacity grows with the data as for a List.
            points.reserveCapacity(min(count, 1024))
            for _ in 0..<count { points.append(try decodePoint(&reader, schema, index + 1)) }
            return GesPoly(points).value(unit: info.unit)
        case .list where info.valueKind == .map:
            return try decodeHandleMap(&reader, schema, index)
        case .list:
            let length = try reader.beginList(field)
            var items: [GesValue] = []
            items.reserveCapacity(min(length, 1024))
            var item = 0
            while item < length {
                items.append(try decodeNode(&reader, schema, index + 1))
                item += 1
            }
            return .list(items)
        case .group where info.valueKind == .point || info.valueKind == .vector:
            let spatial = try decodePoint(&reader, schema, index)
            return info.valueKind == .point ? .point(x: spatial.x, y: spatial.y, z: spatial.z, unit: info.unit) : .vector(x: spatial.x, y: spatial.y, z: spatial.z, unit: info.unit)
        case .group where info.valueKind == .box:
            // The corners are two Points on the wire; the box orders them.
            try reader.beginNested(field)
            let lower = try decodePoint(&reader, schema, index + 1)
            let upper = try decodePoint(&reader, schema, schema.nodes[index + 1].next)
            return GesBox(lower, upper).value(unit: info.unit)
        case .group where info.valueKind == .disc:
            try reader.beginNested(field)
            let center = try decodePoint(&reader, schema, index + 1)
            let radius = schema.nodes[index + 1].next
            return GesDisc(center: center, radius: radius < node.next ? try reader.readNumber(GesSchemaField(owner: schema, index: radius)) : 0).value(unit: info.unit)
        case .group where info.valueKind == .handle:
            return .handle(try decodeHandle(&reader, schema, index))
        case .group where info.valueKind == .duration:
            return try decodeDuration(&reader, schema, index)
        case .group where info.valueKind == .failure:
            try reader.beginNested(field)
            let reason = schema.infos[index + 1].tags[try reader.readTag(GesSchemaField(owner: schema, index: index + 1))]
            return try .failure(reason, details: try decodeNode(&reader, schema, index + 2))
        case .group:
            try reader.beginNested(field)
            return try decodeRecord(&reader, schema, info.schemaName, index + 1, node.next)
        case .integer where info.valueKind.isTemporal: return .temporal(valueKind(info.valueKind), try reader.readInteger(field))
        case .integer: return .integer(try reader.readInteger(field), unit: info.unit)
        case .quantized:
            let (value, integer) = try reader.readExactNumber(field)
            if info.valueKind == .percentage { return .percentage(value) }
            if let integer { return .integer(integer, unit: info.unit) }
            return .float(value, unit: info.unit)
        default:
            let value = try reader.readNumber(field)
            if info.valueKind == .percentage { return .percentage(value) }
            if value == value.rounded(.down), value < 9_223_372_036_854_775_808, value >= -9_223_372_036_854_775_808 { return .integer(Int64(value), unit: info.unit) }
            return .float(value, unit: info.unit)
        }
    }

    // The base of an entry's state or of a place in it (specs/HostRuntime.md#change-bases), which is the value at the path or,
    // when an index stands on the path, the element of the first one: the canonical wire bytes through the state schema
    // bound without parameters, hashed with FNV-1a 64 above 8 bytes, or the hash of the normalized state's JSON when the
    // schema needs parameters. Absent below an optional record that is absent; nil when the value cannot be encoded, the
    // state has no such place or the element is beyond the list. GesChangeBase.init(of:state:path:) is the public form.
    static func changeBase(_ type: GesHandleType, _ state: GesValue, _ path: GesChangePath) throws -> GesChangeBase? {
        do {
            if let schema = type.baseSchema { return try wireBase(schema, state, path) }
            return try jsonBase(type, state, path)
        } catch is GesWireError {
            return nil
        } catch is GesMessageFormatError {
            return nil
        }
    }

    // The value a byte base encodes, as changeBase wrote it through the state schema: the entry or the place of its
    // base. Nothing for a hashed or absent base, a type without a parameterless schema or bytes that do not decode.
    static func baseValue(_ type: GesHandleType, _ base: GesChangeBase?, _ path: GesChangePath) throws -> GesValue {
        guard let base, base.kind == .bytes, let schema = type.baseSchema else { return .nothing }
        do {
            guard let name = path.name else { return try decode(schema, base.bytes).value }
            guard var node = fieldNode(schema, 0, schema.nodes.count, name) else { return .nothing }
            let last = path.baseStep
            for step in stride(from: 1, through: last, by: 1) {
                guard isRecord(schema, node), let inner = fieldNode(schema, node + 1, schema.nodes[node].next, path.step(step).name) else { return .nothing }
                node = inner
            }
            let start = path.step(last).index > 0 ? node + 1 : node
            return try base.bytes.withUnsafeBytes { bytes in
                var reader = GesSchemaReader(schema, data: bytes, start: start)
                return try decodeNode(&reader, schema, start)
            }
        } catch is GesWireError {
            return .nothing
        } catch is GesMessageFormatError {
            return .nothing
        }
    }

    // The node of a field among the fields from start to end; nil without one.
    private static func fieldNode(_ schema: GesBoundSchema, _ start: Int, _ end: Int, _ name: String) -> Int? {
        var candidate = start
        while candidate < end {
            if schema.infos[candidate].name == name { return candidate }
            candidate = schema.nodes[candidate].next
        }
        return nil
    }

    // Whether a change path goes on through a field: a record of one schema, also an optional one.
    private static func isRecord(_ schema: GesBoundSchema, _ node: Int) -> Bool {
        schema.nodes[node].kind == .group && schema.infos[node].valueKind == .reference
    }

    private static func wireBase(_ schema: GesBoundSchema, _ state: GesValue, _ path: GesChangePath) throws -> GesChangeBase? {
        var node = -1
        var value = state
        if !path.isEntry {
            var start = 0
            var end = schema.nodes.count
            let last = path.baseStep
            var absent = false
            for step in 0...last {
                if step > 0 {
                    guard isRecord(schema, node) else { return nil }
                    if !absent && value.isNothing {
                        if !schema.nodes[node].optional { return nil }
                        absent = true
                    }
                    start = node + 1
                    end = schema.nodes[node].next
                }
                guard let found = fieldNode(schema, start, end, step == 0 ? path.name! : path.step(step).name) else { return nil }
                node = found
                if absent { continue }
                guard let fields = try value.materializedMap() else { return nil }
                if try held(schema, start, end, fields, node, &value) != nil { value = .nothing }
            }
            let index = path.step(last).index
            if index > 0 && schema.nodes[node].kind != .list { return nil }
            if absent { return .absent }
            if index > 0 {
                guard value.valueKind == .list else { return nil }
                var items = Array(value.asList)
                // A fixed List that holds fewer elements is filled with its default, as its encoding is.
                if schema.nodes[node].fixed, Int64(items.count) < schema.nodes[node].maxCount, let fallback = schema.infos[node].defaultValue, fallback.kind != .field {
                    items = Array(filled(items, schema.nodes[node].maxCount, fillElement(schema, node, fallback)).asList)
                }
                if index > items.count { return nil }
                value = items[index - 1]
                node += 1
            }
        }

        // Most places fit the first buffer and most entries theirs; a value that does not is encoded again, so the buffer
        // grows in large steps.
        var size = node < 0 ? 8192 : 512
        while true {
            let count = min(size, max(schema.maxByteCount, 1))
            do {
                return try withScratch(count) { buffer in
                    let length: Int
                    if node < 0 {
                        var writer = GesSchemaWriter(schema, into: buffer)
                        if let name = value.customTypeName, name != schema.name { throw GesWireError(code: GesWireError.typeMismatch) }
                        guard let fields = try value.materializedMap() else { throw GesWireError(code: GesWireError.typeMismatch) }
                        try refuseAdded(schema, schema.name, "", fields)
                        try encodeFields(&writer, schema, 0, schema.nodes.count, fields, strict: false)
                        length = try writer.finish()
                    } else {
                        var writer = GesSchemaWriter(schema, into: buffer, start: node)
                        try encodeNode(&writer, schema, node, value, strict: false)
                        length = try writer.finishBits()
                    }
                    let bytes = UnsafeRawBufferPointer(rebasing: buffer[0..<length])
                    return length <= GesChangeBase.maxBytes ? GesChangeBase(fitting: Array(bytes)) : GesChangeBase(hash: fnv(bytes))
                }
            } catch let error as GesWireError where error.code == GesWireError.bufferTooSmall && count < schema.maxByteCount {
                size *= 16
            }
        }
    }

    private static func jsonBase(_ type: GesHandleType, _ state: GesValue, _ path: GesChangePath) throws -> GesChangeBase? {
        guard let stateSchema = type.resolved.state else { return nil }
        var value: GesValue
        if !path.isEntry {
            // The field alone normalizes as the whole state would, so a field base also comes from a copy that holds only
            // some of the fields, such as a projection's; a computed or undeclared field has none.
            var schema = stateSchema
            var found: GesResolvedField?
            var held = state
            let last = path.baseStep
            var absent = false
            for step in 0...last {
                if let record = found {
                    guard record.alternatives.count == 1, record.alternatives[0].kind == .reference, let next = record.alternatives[0].reference, next.kind == .schema else { return nil }
                    if !absent && held.isNothing {
                        if record.marker != .optional { return nil }
                        absent = true
                    }
                    schema = next
                }
                let name = path.step(step).name
                guard let field = schema.fields.first(where: { $0.name == name }) else { return nil }
                found = field
                if absent { continue }
                guard let fields = held.asMap else { return nil }
                if let given = heldState(schema, field, fields) {
                    held = given
                } else {
                    if field.marker != .optional { return nil }
                    held = .nothing
                }
            }
            let declared = found!
            let index = path.step(last).index
            if index > 0 && !(declared.alternatives.count == 1 && declared.alternatives[0].kind == .list) { return nil }
            if absent { return .absent }
            let isAbsent = held.isNothing && declared.marker == .optional && !keepsFailure(declared.alternatives, held)
            value = isAbsent ? .nothing : try stateElement(declared.alternatives, fillState(declared, held), declared.name, "", type.declarations, [:], false, type.names)
            if index > 0 {
                guard value.valueKind == .list else { return nil }
                let items = Array(value.asList)
                if index > items.count { return nil }
                value = items[index - 1]
            }
        } else {
            value = try normalizeState(stateSchema, state, type.declarations, raw: type.names)
        }
        let json = try GesJson.write(try GesMessageJsonCodec().encode(value, 0))
        return GesChangeBase(hash: fnv(json.utf8))
    }

    private static func fnv(_ bytes: some Sequence<UInt8>) -> UInt64 {
        var hash: UInt64 = 14_695_981_039_346_656_037
        for byte in bytes { hash = (hash ^ UInt64(byte)) &* 1_099_511_628_211 }
        return hash
    }

    /// Computes the content hash of a handle's state (specs/Schemas.md#content-hash): SHA-256 over its compact product JSON,
    /// normalized against the state schema with defaults applied and absent or `nothing` optional fields, computed fields
    /// and undeclared keys left out. It is the version of a ``GesHandleVersionKind/gesHash`` type and is available for
    /// every handle type.
    /// - Parameters:
    ///   - handleType: The handle type whose state schema normalizes the state.
    ///   - state: A Record or Map of the state schema; the kinds and ranges of other values are not checked.
    /// - Returns: The content hash.
    /// - Throws: `GesWireError` `wire.typeMismatch` with the path when the state, or a value of a field that only takes
    ///   Records, is no Record or Map; `wire.missingField` with the path when a field without default is missing and not
    ///   optional; `message.invalidJson` when the state holds a value product JSON cannot write, such as a handle;
    ///   `GesApiError.invalidArgument` when `handleType` has no state.
    public static func contentHash(_ handleType: GesHandleType, state: GesValue) throws -> GesHash32 {
        guard let stateSchema = handleType.resolved.state else { throw GesApiError.invalidArgument("'@\(handleType.name)' has no state.") }
        return try GesContentHashWriter.hash(stateSchema, state, handleType.declarations, handleType.names)
    }

    /// Computes the content hash of a handle's state read through a projection (specs/Schemas.md#projections): the content
    /// hash of the projection's Record, normalized against the projection. It is the version of `@Name(:P)~` for a
    /// ``GesHandleVersionKind/gesHash`` type.
    /// - Parameters:
    ///   - handleType: The handle type whose state the projection narrows.
    ///   - projection: A projection of the handle type, one of ``GesHandleType/projections``.
    ///   - state: A Record of the state schema, of a schema the projection narrows, or of the projection itself.
    /// - Returns: The content hash of the projected state; `nil` when the state does not pass the rule of a filtered
    ///   projection, which leaves the projected handle without a version.
    /// - Throws: `GesApiError.invalidArgument` when `projection` is no projection of the handle type; otherwise as
    ///   ``project(_:state:)`` and ``contentHash(_:state:)``.
    public static func contentHash(_ handleType: GesHandleType, projection: GesSchema, state: GesValue) throws -> GesHash32? {
        guard let stateSchema = handleType.resolved.state, projection.declaration.narrows(stateSchema) else {
            throw GesApiError.invalidArgument("':\(projection.name)' is no projection of '@\(handleType.name)'.")
        }
        let projected = try project(projection.declaration, state)
        return projected.isNothing ? nil : try projectedHash(handleType, projection.declaration, projected)
    }

    /// The content hash of a Record of the projection.
    static func projectedHash(_ handleType: GesHandleType, _ projection: GesResolvedDeclaration, _ projected: GesValue) throws -> GesHash32 {
        try GesContentHashWriter.hash(projection, projected, handleType.declarations, handleType.names)
    }

    /// The content hash by its definition: the state normalized, encoded as a product JSON value object, written as text
    /// and hashed. `GesContentHashWriter` writes the same bytes directly and takes this path for every value it gives up
    /// on, so this path alone reports failures.
    static func jsonContentHash(_ schema: GesResolvedDeclaration, _ state: GesValue, _ declarations: [String: GesResolvedDeclaration], _ names: GesSchemaSet.Names) throws -> GesHash32 {
        let normalized = try normalizeState(schema, state, declarations, raw: names)
        let json = try GesJson.write(try GesMessageJsonCodec().encode(normalized, 0))
        return GesHash32(bytes: GesSha256.digest(Array(json.utf8)))!
    }

    /// Converts a value of a projection's source, or of any schema the projection narrows, to the projection
    /// (specs/Schemas.md#projections): each taken field is read along its path, and an absent or `nothing` Record on the
    /// path leaves the field absent. A Record of the projection itself is returned unchanged. A value that does not pass the
    /// rule of a filtered projection (specs/Schemas.md#filtered-projections) on the way, its own or that of a projection it
    /// selects from, gives `nothing`.
    /// - Parameters:
    ///   - projection: The projection, a schema whose ``GesSchema/source`` is set.
    ///   - state: A Record of a schema the projection narrows; a Map without name counts as a value of the schema at the
    ///     end of the projection's sources.
    /// - Returns: A Record of the projection's name with the taken fields that are present, in the projection's order;
    ///   `nothing` when a rule does not pass.
    /// - Throws: `GesApiError.invalidArgument` when `projection` is no projection; `GesWireError` `wire.typeMismatch` with
    ///   the path when the value is no Record or Map, a Record of a schema the projection does not narrow, or a Record on a
    ///   path is no Record or Map.
    public static func project(_ projection: GesSchema, state: GesValue) throws -> GesValue {
        if projection.source == nil { throw GesApiError.invalidArgument("':\(projection.name)' is no projection.") }
        return try project(projection.declaration, state)
    }

    /// With a host's plans, an unfiltered projection of a lazy Record is a lazy Record over it (specs/HostRuntime.md#lazy-records).
    static func project(_ projection: GesResolvedDeclaration, _ state: GesValue, _ plans: GesProjectedRecordPlans? = nil) throws -> GesValue {
        // A Record or Map, tested without building a lazy Record's map.
        if state.kind != .record && state.kind != .map { throw GesWireError(code: GesWireError.typeMismatch, path: "") }
        if state.customTypeName == projection.name { return state }
        let source = projection.source!
        var state = state
        // A value of the source passes as it is; one of a schema further down first converts to the source.
        if source.isProjection && state.customTypeName != source.name {
            state = try project(source, state, plans)
            if state.isNothing { return .nothing }
        } else if let name = state.customTypeName, name != source.name {
            throw GesWireError(code: GesWireError.typeMismatch, path: "")
        }
        if !passes(projection, state) { return .nothing }
        if let plans, projection.filter == nil, let lazy = state.lazyRecord, let projected = try GesProjectedRecordPlan.project(projection, lazy, plans) { return projected }
        return try select(projection, state)
    }

    /// Whether a value of a projection's immediate source passes the projection's rule
    /// (specs/Schemas.md#filtered-projections); true without a rule. The rule reads the value's fields and the source's
    /// computed fields, derived where the value lacks them.
    static func passes(_ projection: GesResolvedDeclaration, _ state: GesValue) -> Bool {
        guard let filter = projection.filter else { return true }
        let scope = StateScope()
        return scope.reset(state, projection.source!, nil, nil) && GesComputedEvaluation.evaluate(filter.expression, scope, nil).kind == .true
    }

    // Whether the checked state of an entry passes every rule of a projection that narrows its schema, as projecting it does
    // (specs/Schemas.md#restricted-handles).
    static func isWithin(_ projection: GesResolvedDeclaration, _ state: GesValue) -> Bool {
        guard let source = projection.source, source.isProjection else { return passes(projection, state) }
        guard let state = try? project(source, state) else { return false }
        return !state.isNothing && passes(projection, state)
    }

    /// Tests the visibility rule of a network store (specs/Network.md#visibility-rules) for one entry, as the store's owner
    /// tests it before it shows the entry to the other side: true without a rule, else whether the rule is true for the
    /// entry's full state, its handle and the party values; false and nothing hide the entry.
    /// - Parameters:
    ///   - store: The store whose owner tests the entry.
    ///   - state: The entry's full state, a Record or Map of the type's state schema, not of the store's view.
    ///   - handle: The entry's handle, of the store's type; its version is ignored.
    ///   - partyValues: The party values of the reading party, a Map or Record keyed by their names, or Nothing for none; a
    ///     party value it does not name, or names with `nothing`, is absent.
    /// - Returns: Whether the owner shows the entry.
    /// - Throws: `GesApiError.invalidArgument` when the handle is of another type, the state is no Record or Map, or the party
    ///   values are no Map or Record, name a value the network does not declare or hold a value that does not fit its type;
    ///   an error of an external value's getters.
    public static func isVisible(_ store: GesNetworkStore, state: GesValue, handle: GesHandle, partyValues: GesValue = .nothing) throws -> Bool {
        if handle.typeName != store.type.name { throw GesApiError.invalidArgument("'\(handle)' is no handle of '@\(store.type.name)'.") }
        if try state.materializedMap() == nil { throw GesApiError.invalidArgument("A state is a Record or Map.") }
        let party = try checkedPartyValues(store.parties, partyValues).asMap
        guard let rule = store.rule else { return true }
        return visible(rule, store.type.resolved.state!, state, handle, party, StateScope())
    }

    /// Whether the visibility rule of a store shows an entry, without checks, through a reusable scope; a network owner calls
    /// it for each entry it answers. True without a rule.
    /// - Parameters:
    ///   - store: The store.
    ///   - state: The entry's full state.
    ///   - handle: The entry's identity.
    ///   - party: The checked party values, or nil for none.
    ///   - scope: The scope the rule reads through, which the call leaves cleared.
    /// - Returns: Whether the rule is true.
    @_spi(Network) public static func shows(_ store: GesNetworkStore, state: GesValue, handle: GesHandle, party: GesValueMap?, scope: StateScope) -> Bool {
        guard let rule = store.rule else { return true }
        return visible(rule, store.type.resolved.state!, state, handle, party, scope)
    }

    /// Whether a store's rule for changes lets a party change an entry (specs/Network.md#rights-to-change); a store without one
    /// lets it change every visible entry.
    /// - Parameters:
    ///   - store: The store.
    ///   - state: The entry's full state.
    ///   - handle: The entry's identity.
    ///   - party: The checked party values, or nil for none.
    ///   - scope: The scope the rule reads through, which the call leaves cleared.
    /// - Returns: Whether the rule is true.
    @_spi(Network) public static func changes(_ store: GesNetworkStore, state: GesValue, handle: GesHandle, party: GesValueMap?, scope: StateScope) -> Bool {
        guard let rule = store.changeRule else { return true }
        return visible(rule, store.type.resolved.state!, state, handle, party, scope)
    }

    /// Checks party values against a network's declarations (specs/Network.md#party-values) and returns them as a Map from
    /// name to value, with handles reduced to their identity and `nothing` values left out.
    /// - Parameters:
    ///   - network: The network that declares the party values.
    ///   - values: A Map or Record keyed by party values of the network, or Nothing for none.
    /// - Returns: The checked Map.
    /// - Throws: `GesApiError.invalidArgument` when the values are no Map or Record, name a value the network does not declare,
    ///   or hold a value that does not fit its declared type.
    @_spi(Network) public static func checkedPartyValues(_ network: GesNetwork, _ values: GesValue) throws -> GesValue {
        try checkedPartyValues(network.parties, values)
    }

    /// Whether a visibility rule is true for an entry: the rule reads the entry's full state, the state's computed fields,
    /// derived where the value lacks them, the entry's handle and the party values; a rule that gives nothing hides the entry.
    /// The scope is reused, so a test allocates nothing beyond what a computed field of the state needs.
    static func visible(_ rule: GesResolvedComputed, _ state: GesResolvedDeclaration, _ value: GesValue, _ handle: GesHandle, _ party: GesValueMap?, _ scope: StateScope) -> Bool {
        defer { scope.clear() }
        return scope.reset(value, state, handle, party) && GesComputedEvaluation.evaluate(rule.expression, scope, nil).kind == .true
    }

    /// The checked party values of a network (specs/Network.md#party-values) as a Map from name to value, with handles reduced
    /// to their identity: Nothing or an empty Map or Record sets none. Each key names a party value and each value fits its
    /// declared type: a handle of its type, a Boolean, a tag of its closed set, or a number of its kind, unit, integer
    /// constraint and range; a nothing value leaves it absent.
    static func checkedPartyValues(_ parties: [GesResolvedParty], _ values: GesValue) throws -> GesValue {
        if values.isNothing { return .map(keys: [], values: []) }
        guard let map = try values.materializedMap() else { throw GesApiError.invalidArgument("Party values are a Map or Record.") }
        var keys: [String] = []
        var checked: [GesValue] = []
        for index in 0..<map.length {
            let key = map.key(at: index)
            guard let party = parties.first(where: { $0.name == key }) else { throw GesApiError.invalidArgument("'\(key)' is no party value of the network.") }
            let value = map.value(at: index)
            if value.isNothing { continue }
            keys.append(key)
            checked.append(try partyValue(party, value))
        }
        return .map(keys: keys, values: checked)
    }

    private static func partyValue(_ party: GesResolvedParty, _ value: GesValue) throws -> GesValue {
        let type = party.type
        let fits: Bool
        switch type.kind {
        case .boolean: fits = value.valueKind == .boolean
        case .handle:
            if let handle = value.handleValue { fits = handle.typeName == type.handle!.name && handle.ref.isNothing } else { fits = false }
        case .tag: fits = value.valueKind == .tag && value.tagIndex(in: type.tags!) != nil
        default: fits = partyNumber(type, value)
        }
        if !fits { throw GesApiError.invalidArgument("The value of the party value '\(party.name)' does not fit its type.") }
        // A handle is an identity: a version it carries is dropped, as an `@Name` field drops it.
        if let handle = value.handleValue { return .handle(handle.withView(.nothing, "")) }
        return value
    }

    /// Whether a number fits a numeric party type: its kind and unit, a whole value for `integer`, and the range, compared in
    /// binary64 as a field's encoding compares it.
    private static func partyNumber(_ type: GesResolvedType, _ value: GesValue) -> Bool {
        let kind = value.valueKind
        let percent = kind == .percentage
        guard kind == .integer || kind == .float || percent, percent == (type.kind == .percentage), value.unit == type.unit else { return false }
        let number = value.integerValue.map(Double.init) ?? value.floatValue!
        if !number.isFinite { return false }
        if type.constraints.integer && kind != .integer && number != number.rounded(.down) { return false }
        if let lower = type.constraints.lower, number < Double(lower.value.canonical)! { return false }
        if let upper = type.constraints.upper, number > Double(upper.value.canonical)! { return false }
        return true
    }

    /// The taken fields of a value of the projection's source, along their paths.
    static func select(_ projection: GesResolvedDeclaration, _ state: GesValue) throws -> GesValue {
        var keys: [String] = []
        var values: [GesValue] = []
        keys.reserveCapacity(projection.fields.count)
        values.reserveCapacity(projection.fields.count)
        for index in projection.fields.indices {
            let path = projection.paths[index]
            var current = state
            var present = true
            var segment = 0
            while segment < path.count && present {
                guard let map = current.asMap else { throw GesWireError(code: GesWireError.typeMismatch, path: path[..<segment].map(\.name).joined(separator: ".")) }
                if let next = map.get(path[segment].name), segment == path.count - 1 || !next.isNothing {
                    current = next
                } else {
                    present = false
                }
                segment += 1
            }
            if !present { continue }
            keys.append(projection.fields[index].name)
            values.append(current)
        }
        return .record(typeName: projection.name, keys: keys, values: values)
    }

    /// The names that the keyed List of a clause `h.l` holds in the checked state of the entry h names, in order, each with whether
    /// `unless b` lets it be left out, and whether they are Tags; none for an absent List
    /// (specs/Schemas.md#names-in-another-entry).
    static func declaredNames(_ state: GesValue, _ type: GesResolvedHandle, _ clause: GesSchemaEntryListSyntax) -> (names: [(name: String, optional: Bool)], tags: Bool) {
        let list = type.state!.declared.first { $0.name == clause.list }!
        let key = list.alternatives[0].element![0].reference!.fields.first { $0.marker == .key }!
        let tags = key.alternatives[0].kind == .tag
        guard let entries = state.asMap?.get(clause.list), entries.valueKind == .list else { return ([], tags) }
        var names: [(name: String, optional: Bool)] = []
        for item in entries.asList {
            guard let fields = item.asMap, let name = fields.get(key.name) else { continue }
            names.append((name.asText, !clause.unless.isEmpty && fields.get(clause.unless)?.asBoolean == true))
        }
        return (names, tags)
    }

    /// The Record of a schema with defaults applied and absent or nothing optional fields, computed fields and undeclared
    /// keys left out; `derive` then adds the computed fields of every Record in declaration order, as decoding does, for a
    /// state a script reads (specs/HostRuntime.md#handles). A required field with a `:Nothing` alternative that the value
    /// leaves out counts as nothing. `chosen` holds the alternative the check chose for each union of several, as for
    /// `documentShapes`, so that a Map of a Map or Flags alternative stays one beside a schema. A value no check has seen comes
    /// with `raw`, the names of the schema's set: it must hold every required field, also one that takes Nothing
    /// (specs/Schemas.md#content-hash). A failure stays only in a field with a `:Failure` alternative and is a nothing elsewhere
    /// (specs/Schemas.md#failures).
    static func normalizeState(
        _ schema: GesResolvedDeclaration,
        _ value: GesValue,
        _ declarations: [String: GesResolvedDeclaration],
        chosen: [GesSchemaDocumentCheck.Choice: GesResolvedType] = [:],
        derive: Bool = false,
        raw: GesSchemaSet.Names? = nil
    ) throws -> GesValue {
        try normalizeState(schema, value, "", "", declarations, chosen, derive, raw)
    }

    private static func normalizeState(
        _ schema: GesResolvedDeclaration,
        _ value: GesValue,
        _ path: String,
        _ position: String,
        _ declarations: [String: GesResolvedDeclaration],
        _ chosen: [GesSchemaDocumentCheck.Choice: GesResolvedType],
        _ derived: Bool,
        _ raw: GesSchemaSet.Names?
    ) throws -> GesValue {
        guard let fields = value.asMap else { throw GesWireError(code: GesWireError.typeMismatch, path: path) }
        var keys: [String] = []
        var values: [GesValue] = []
        keys.reserveCapacity(schema.fields.count)
        values.reserveCapacity(schema.fields.count)
        for field in schema.fields {
            let fieldPath = path.isEmpty ? field.name : path + "." + field.name
            let given = heldState(schema, field, fields)
            if given == nil && field.marker == .optional { continue }
            guard let held = given ?? (raw == nil && GesSchemaRules.keepsNothing(field) ? .nothing : nil) else {
                throw GesWireError(code: GesWireError.missingField, path: fieldPath)
            }
            if held.isNothing && field.marker == .optional && !keepsFailure(field.alternatives, held) { continue }
            keys.append(field.name)
            values.append(
                try stateElement(field.alternatives, fillState(field, held), fieldPath, chosen.isEmpty ? "" : GesSchemaDocumentCheck.join(position, field.name), declarations, chosen, derived, raw)
            )
        }
        if derived { for field in schema.computed { derive(field.name, field.kind, field.unit, field.expression, &keys, &values) } }
        return .record(typeName: schema.name, keys: keys, values: values)
    }

    /// Whether a value is a failure that the alternatives keep, rather than a nothing.
    static func keepsFailure(_ alternatives: [GesResolvedType], _ value: GesValue) -> Bool { value.isFailure && GesSchemaRules.failureType(alternatives) != nil }

    /// A Record of the schema as a model gives it, unchecked, with a nothing in place of each failure that no `:Failure` alternative
    /// takes; a Record that holds no such failure, also a lazy one, is returned as it is.
    static func keptFailures(_ schema: GesResolvedDeclaration, _ value: GesValue) -> GesValue {
        guard value.holdsFailure else { return value }
        guard schema.reachesFailure, value.isFailureDetails else { return value.withoutFailures }
        let lazy = value.lazyRecord
        var isKept = true
        for field in schema.fields {
            guard let held = lazy.map({ $0.field(named: field.name) }) ?? value.asMap?.get(field.name) else { continue }
            if !held.isIdentical(to: keptFailures(field.alternatives, held)) { isKept = false }
        }
        if isKept { return value }
        let map = value.asMap!
        let values = (0..<map.length).map { index in
            let key = map.key(at: index)
            let held = map.value(at: index)
            guard let field = schema.fields.first(where: { GesText.scalarEqual($0.name, key) }) else { return held.withoutFailures }
            return keptFailures(field.alternatives, held)
        }
        if let name = value.customTypeName { return .record(typeName: name, fields: map.withValues(values)) }
        return .map(map.withValues(values))
    }

    private static func keptFailures(_ alternatives: [GesResolvedType], _ value: GesValue) -> GesValue {
        guard value.holdsFailure else { return value }
        if value.isFailure {
            guard let reasons = GesSchemaRules.failureType(alternatives) else { return .nothing }
            let details = value.failureDetails
            guard details.holdsFailure else { return value }
            let kept = reasons.details.map { keptFailures($0, details) } ?? details.withoutFailures
            return kept.isIdentical(to: details) ? value : .makeFailure(value.failureTagName!, kept)
        }
        for type in alternatives {
            switch type.kind {
            case .reference where value.isFailureDetails && (value.customTypeName == nil || value.customTypeName == type.referenceName):
                return keptFailures(type.reference!, value)
            case .list:
                guard let element = type.element, let items = value.listValue else { continue }
                return keptFailures(element, Array(items)).map { .list($0) } ?? value
            case .map where value.kind == .map:
                guard let element = type.element, let map = value.asMap else { continue }
                return keptFailures(element, map.valueStorage).map { .map(map.withValues($0)) } ?? value
            default:
                continue
            }
        }
        return value.withoutFailures
    }

    // The items with the failures their type takes, or nil when that is all of them.
    private static func keptFailures(_ element: [GesResolvedType], _ items: [GesValue]) -> [GesValue]? {
        var result: [GesValue]?
        for (index, item) in items.enumerated() {
            let kept = keptFailures(element, item)
            if result == nil && kept.isIdentical(to: item) { continue }
            if result == nil { result = items }
            result![index] = kept
        }
        return result
    }

    /// The value of a field, or else of its default: a literal, or the value of the sibling it names, whose own default
    /// applies in turn.
    static func heldState(_ schema: GesResolvedDeclaration, _ start: GesResolvedField, _ fields: GesValueMap) -> GesValue? {
        var field = start
        for _ in 0...schema.fields.count {
            if let given = fields.get(field.name) { return given }
            guard let fallback = field.defaultValue else { return nil }
            if fallback.kind != .field { return literal(field, fallback) }
            guard let sibling = schema.fields.first(where: { $0.name == fallback.name }) else { return nil }
            field = sibling
        }
        return nil
    }

    /// The literal default of a state field as an external store fills it in (specs/HostRuntime.md#sources); Nothing for
    /// a field without one or with the default of a sibling field, which the commit's schema check completes.
    static func literalDefault(_ field: GesResolvedField) -> GesValue {
        guard let fallback = field.defaultValue, fallback.kind != .field else { return .nothing }
        return literal(field, fallback)
    }

    /// A fixed List with a literal default fills a shorter List of a field at its end (specs/Schemas.md#fixed-lists).
    static func fillState(_ field: GesResolvedField, _ value: GesValue) -> GesValue {
        guard field.alternatives.count == 1, field.alternatives[0].exact, let fallback = field.defaultValue, fallback.kind != .field else { return value }
        let type = field.alternatives[0]
        guard value.valueKind == .list, Int64(value.asList.count) < type.max! else { return value }
        return filled(Array(value.asList), type.max!, typeLiteral(type.element![0], fallback))
    }

    /// The element a fixed List's literal default fills a shorter List of the field with, as normalizing leaves it; nil when it
    /// does not fit.
    static func fillElement(_ list: GesResolvedType, _ field: GesResolvedField, _ declarations: [String: GesResolvedDeclaration], derive: Bool) -> GesValue? {
        try? stateElement(list.element!, typeLiteral(list.element![0], field.defaultValue!), "", "", declarations, [:], derive, nil)
    }

    /// The literal default of a field, or of the sibling it takes its default from, as normalizing leaves it; nil when it does
    /// not fit.
    static func defaultState(_ field: GesResolvedField, _ literal: GesValue, _ declarations: [String: GesResolvedDeclaration], derive: Bool) -> GesValue? {
        try? stateElement(field.alternatives, fillState(field, literal), "", "", declarations, [:], derive, nil)
    }

    /// The elements followed by copies of the fill element up to the count.
    private static func filled(_ items: [GesValue], _ count: Int64, _ element: GesValue) -> GesValue {
        var filled = items
        filled.reserveCapacity(Int(count))
        while filled.count < Int(count) { filled.append(element) }
        return .list(filled)
    }

    /// The fill element of a fixed List node with a literal default, from its element node.
    private static func fillElement(_ schema: GesBoundSchema, _ index: Int, _ fallback: GesResolvedDefault) -> GesValue {
        let info = schema.infos[index + 1]
        return literal(fallback, integer: schema.nodes[index + 1].kind == .integer, percentage: info.valueKind == .percentage, unit: info.unit)
    }

    /// Nested Records normalize against their schema, chosen by the Record's name among the alternatives; Lists and Map
    /// values normalize element by element. A value takes the alternative a check chose for it, and an unchecked Map the first
    /// that holds it.
    private static func stateElement(
        _ alternatives: [GesResolvedType],
        _ value: GesValue,
        _ path: String,
        _ position: String,
        _ declarations: [String: GesResolvedDeclaration],
        _ chosen: [GesSchemaDocumentCheck.Choice: GesResolvedType],
        _ derived: Bool,
        _ raw: GesSchemaSet.Names?
    ) throws -> GesValue {
        if value.isNothing {
            guard value.isFailure else { return value }
            guard let reasons = GesSchemaRules.failureType(alternatives) else { return .nothing }
            let described = value.failureDetails
            if described.isNothing { return value }
            guard let details = reasons.details else { return .makeFailure(value.failureTagName!, described.withoutFailures) }
            let position = chosen.isEmpty ? "" : GesSchemaDocumentCheck.join(position, "details")
            return .makeFailure(value.failureTagName!, try stateElement(details, described, path + ".details", position, declarations, chosen, derived, raw))
        }
        var taken = chosen.isEmpty ? nil : chosen[GesSchemaDocumentCheck.Choice(position, alternatives)]
        if let raw, takesMapInSeveral(alternatives, value) { taken = alternatives.first { GesSchemaValueCheck.holds($0, value, raw) } }
        for type in taken.map({ [$0] }) ?? alternatives {
            switch type.kind {
            case .reference:
                guard let reference = type.reference, value.asMap != nil else { break }
                var declaration = reference
                if let name = value.customTypeName, name != reference.name, let named = declarations[name] { declaration = named }
                if declaration.kind == .schema && !declaration.isAbstract { return try normalizeState(declaration, value, path, position, declarations, chosen, derived, raw) }
            case .list:
                guard let element = type.element, let items = value.listValue else { break }
                return .list(
                    try items.enumerated().map { index, item in
                        try stateElement(element, item, path + "[]", chosen.isEmpty ? "" : GesSchemaDocumentCheck.element(position, index), declarations, chosen, derived, raw)
                    }
                )
            case .map:
                guard let element = type.element, value.customTypeName == nil, let map = value.asMap else { break }
                var keys: [GesValue] = []
                var values: [GesValue] = []
                keys.reserveCapacity(map.length)
                values.reserveCapacity(map.length)
                for index in 0..<map.length {
                    keys.append(map.keyValue(at: index))
                    let entry = chosen.isEmpty ? "" : map.handleKey(at: index).map { GesSchemaDocumentCheck.entry(position, $0) } ?? GesSchemaDocumentCheck.element(position, index)
                    values.append(try stateElement(element, map.value(at: index), path + "[]", chosen.isEmpty ? "" : GesSchemaDocumentCheck.join(entry, "value"), declarations, chosen, derived, raw))
                }
                return try .map(keyValues: keys, values: values)
            default:
                break
            }
        }
        // A field that only takes Records accepts no other value; other values are hashed as they are.
        if value.asMap == nil && alternatives.allSatisfy({ $0.kind == .reference }) { throw GesWireError(code: GesWireError.typeMismatch, path: path) }
        return value.withoutFailures
    }

    /// Whether several alternatives of a union take a Map, which names no schema, so that only their checks tell which one
    /// does (specs/Schemas.md#record-values).
    static func takesMapInSeveral(_ alternatives: [GesResolvedType], _ value: GesValue) -> Bool {
        alternatives.count > 1 && value.kind == .map && takesMapInSeveral(alternatives)
    }

    static func takesMapInSeveral(_ alternatives: [GesResolvedType]) -> Bool {
        var count = 0
        for type in alternatives where takesMap(type) { count += 1 }
        return count > 1
    }

    static func takesMap(_ type: GesResolvedType) -> Bool {
        switch type.kind {
        case .reference, .map, .flags, .dependent, .box, .disc: true
        default: false
        }
    }
}

/// The decoded fields of a record, or a value of a list element, as computed fields read them.
private struct GesRecordScope: GesComputedScope {
    var keys: [String]?
    var values: [GesValue]?
    var value = GesValue.nothing

    init(keys: [String], values: [GesValue]) {
        self.keys = keys
        self.values = values
    }

    init(value: GesValue) { self.value = value }

    func read(_ path: [String], percentage: Bool) -> GesComputedValue { Self.convert(walk(path)) }

    static func convert(_ found: GesValue) -> GesComputedValue {
        switch found.valueKind {
        case .integer: return .of(integer: found.integerValue!)
        case .float: return .of(float: found.floatValue!)
        case .percentage: return .of(percentage: found.floatValue!)
        case .boolean: return .of(boolean: found.asBoolean)
        case .vector: return .of(vector: found.x, found.y, found.z)
        case .point: return .of(point: found.x, found.y, found.z)
        case .tag: return .of(tag: found.textValue!)
        case .handle: return .of(handle: found.handleValue!)
        case .duration: return .of(durationMonths: found.durationMonths, days: found.durationDays, milliseconds: found.temporalCount)
        case .instant: return .of(temporal: .instant, found.temporalCount)
        case .dateTime: return .of(temporal: .dateTime, found.temporalCount)
        case .date: return .of(temporal: .date, found.temporalCount)
        case .time: return .of(temporal: .time, found.temporalCount)
        case .yearWeek: return .of(temporal: .yearWeek, found.temporalCount)
        case .yearMonth: return .of(temporal: .yearMonth, found.temporalCount)
        default:
            switch found.externalValue {
            case let box as GesGeometryLibrary.BoxValue: return .of(box: box.box)
            case let disc as GesGeometryLibrary.DiscValue: return .of(disc: disc.disc)
            case let poly as GesGeometryLibrary.PolyValue: return .of(poly: poly.poly)
            default: return .nothing
            }
        }
    }

    func has(_ path: [String]) -> Bool { !walk(path).isNothing }

    func count(_ path: [String]) -> Int { walk(path).listValue?.count ?? 0 }

    func element(_ path: [String], _ index: Int) -> any GesComputedScope { GesRecordScope(value: walk(path).listValue![index]) }

    private func walk(_ path: [String]) -> GesValue {
        var current = value
        for (segment, name) in path.enumerated() {
            if segment == 0, let keys, let values {
                current = keys.firstIndex(of: name).map { values[$0] } ?? .nothing
                continue
            }
            guard let fields = current.asMap else { return .nothing }
            current = fields.get(name) ?? .nothing
        }
        return current
    }
}

extension GesSchemaValues {
    /// The fields of a state Record as a filtered projection's rule or a visibility rule reads them, reusable from one Record to
    /// the next so that a test allocates nothing: the Record's own fields are read in place, and its computed fields are derived
    /// on first read, in order, each reading the fields and the computed fields before it, where the Record lacks them, as a
    /// stored state does at every depth. A visibility rule also reads the entry's handle and the party values. A network
    /// connection keeps one through the SPI.
    @_spi(Network) public final class StateScope: GesComputedScope {
        private var fields: GesValueMap?
        private var schema: GesResolvedDeclaration?
        private var derived: [GesValue] = []
        private var derivedCount = 0
        private var entryHandle: GesHandle?
        private var partyValues: GesValueMap?

        /// Creates an empty scope.
        @_spi(Network) public init() {}

        /// Prepares the scope for one Record; false when the value is no Record or Map.
        func reset(_ state: GesValue, _ schema: GesResolvedDeclaration, _ entry: GesHandle?, _ party: GesValueMap?) -> Bool {
            fields = (try? state.materializedMap()) ?? nil
            self.schema = schema
            derivedCount = 0
            entryHandle = entry
            partyValues = party
            return fields != nil
        }

        /// Drops the references of the last Record, so that a kept scope does not hold it.
        func clear() {
            fields = nil
            entryHandle = nil
            partyValues = nil
            for index in 0..<derivedCount { derived[index] = .nothing }
            derivedCount = 0
        }

        func entry() -> GesComputedValue { entryHandle.map { .of(handle: $0) } ?? .nothing }

        func party(_ name: String) -> GesComputedValue {
            guard let partyValues else { return .nothing }
            for index in 0..<partyValues.length where partyValues.key(at: index) == name { return GesRecordScope.convert(partyValues.value(at: index)) }
            return .nothing
        }

        func read(_ path: [String], percentage: Bool) -> GesComputedValue { GesRecordScope.convert(walk(path)) }

        func has(_ path: [String]) -> Bool { !walk(path).isNothing }

        func count(_ path: [String]) -> Int { walk(path).listValue?.count ?? 0 }

        func element(_ path: [String], _ index: Int) -> any GesComputedScope {
            let element = walk(path).listValue![index]
            if let holder = Self.schema(schema!, path, path.count - 1), let field = Self.stored(holder, path[path.count - 1]), field.alternatives.count == 1,
                let alternatives = field.alternatives[0].element, alternatives.count == 1, let record = alternatives[0].reference, !record.computed.isEmpty
            {
                let scope = StateScope()
                if scope.reset(element, record, nil, nil) { return scope }
            }
            return GesRecordScope(value: element)
        }

        private func walk(_ path: [String]) -> GesValue {
            var current = field(path[0])
            var segment = 1
            while segment < path.count {
                guard let fields = current.asMap else { return .nothing }
                current = fields.get(path[segment]) ?? lacking(current, path, segment)
                segment += 1
            }
            return current
        }

        /// A field that a Record on a path lacks: nothing, or the value of a computed field.
        private func lacking(_ record: GesValue, _ path: [String], _ segment: Int) -> GesValue {
            guard let holder = Self.schema(schema!, path, segment), !holder.computed.isEmpty else { return .nothing }
            let scope = StateScope()
            return scope.reset(record, holder, nil, nil) ? scope.field(path[segment]) : .nothing
        }

        /// The schema of the Record that the first fields of a path lead to, from a schema; nil where they lead to none.
        private static func schema(_ schema: GesResolvedDeclaration, _ path: [String], _ count: Int) -> GesResolvedDeclaration? {
            var current = schema
            for segment in 0..<count {
                guard let field = stored(current, path[segment]), field.alternatives.count == 1, field.alternatives[0].kind == .reference,
                    let next = field.alternatives[0].reference
                else { return nil }
                current = next
            }
            return current
        }

        private static func stored(_ schema: GesResolvedDeclaration, _ name: String) -> GesResolvedField? { schema.fields.first { $0.name == name } }

        /// A field of the Record, or else one of its computed fields, derived with those before it on first read.
        private func field(_ name: String) -> GesValue {
            guard let fields else { return .nothing }
            for index in 0..<fields.length where fields.key(at: index) == name { return fields.value(at: index) }
            let computed = schema!.computed
            for index in 0..<computed.count where computed[index].name == name {
                if derived.count < computed.count { derived = Array(repeating: .nothing, count: computed.count) }
                while derivedCount <= index {
                    let field = computed[derivedCount]
                    // The field reads only those before it: the count rises after its value is known.
                    derived[derivedCount] = GesSchemaValues.computedValue(field.kind, field.unit, GesComputedEvaluation.evaluate(field.expression, self, nil))
                    derivedCount += 1
                }
                return derived[index]
            }
            return .nothing
        }
    }
}

/// The named fields of a record literal in the field order of its schema, filled once every schema is composed and immutable
/// after loading. Setting them also builds the Map that a left-out field takes, once, so that reading and encoding share it;
/// encoding gives every field the Map leaves out its own default.
final class GesResolvedRecord: @unchecked Sendable {
    var entries: [GesResolvedRecordEntry] = [] {
        didSet {
            value = .map(
                keys: entries.map(\.field.name),
                values: entries.map { entry in
                    let type = entry.field.alternatives[0]
                    return GesSchemaValues.literal(entry.value, integer: type.constraints.integer, percentage: type.kind == .percentage, unit: type.unit)
                }
            )
        }
    }
    private(set) var value: GesValue = .map(keys: [], values: [])
}

/// The entry a handle of a document names while a store is read (SchemaDocumentEntries.swift): its handle, its checked state with
/// defaults, and where a file declares it; no location for an entry without a file.
struct GesSchemaNamedEntry {
    let handle: String
    let state: GesValue
    let origin: GesSourceLocation?

    func declaredNames(_ type: GesResolvedHandle, _ list: GesSchemaEntryListSyntax) -> (names: [(name: String, optional: Bool)], tags: Bool) { GesSchemaValues.declaredNames(state, type, list) }

    func isWithin(_ projection: GesResolvedDeclaration) -> Bool { GesSchemaValues.isWithin(projection, state) }
}
