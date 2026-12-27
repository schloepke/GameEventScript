// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Invalid, unsupported or over-limit portable message/value JSON.
public struct GesMessageFormatError: Error, Equatable {
    /// Stable language-neutral message.* failure code.
    public let code: String

    /// Creates a failure with the supplied stable code.
    public init(code: String) { self.code = code }
}

/// Explicit synchronous V1 product JSON transport. Local Publish never invokes this codec.
/// Ordered arguments are preserved; external values become immutable Record snapshots.
/// Limits: 64 data levels, 65536 values and 4194304 UTF-16 code units of JSON.
/// Decoding never invokes native or script constructors.
extension GameEventScriptMessage {
    /// Reconstructs a V1 message envelope as data only. Throws a stable format error for invalid input.
    public init(json: String) throws {
        self = try GesMessageJsonCodec().decodeMessage(GesMessageJsonCodec.envelope(GesJson.read(json), "message"), 0)
    }

    /// Serializes the complete message graph as a canonical V1 envelope. Throws for unsupported or over-limit data, and
    /// `GesFatalRuntimeError` for a failed external getter.
    public func json() throws -> String {
        try GesJson.write(GesJson.object([("version", .integer(1)), ("message", try GesMessageJsonCodec().encodeMessage(self, 0))]))
    }
}

/// Explicit V1 value JSON transport with the same limits as message JSON. Decoding never invokes constructors.
extension GesValue {
    /// Reconstructs a V1 value envelope without executing constructors. External snapshots become Records.
    public init(json: String) throws {
        self = try GesMessageJsonCodec().decode(GesMessageJsonCodec.envelope(GesJson.read(json), "value"), 0)
    }

    /// Serializes a value envelope, exporting external objects as Records. Throws for unsupported or over-limit data, and
    /// `GesFatalRuntimeError` for a failed external getter.
    public func json() throws -> String {
        try GesJson.write(GesJson.object([("version", .integer(1)), ("value", try GesMessageJsonCodec().encode(self, 0))]))
    }

    /// Serializes only the value object of the V1 value JSON, the compact form `json()` writes inside its envelope, under the
    /// same limits; the store export of the CLI embeds it (specs/Documents.md#store-exports).
    @_spi(Tool)
    public func jsonValueObject() throws -> String {
        try GesJson.write(try GesMessageJsonCodec().encode(self, 0))
    }
}

/// Codable over the value object of the V1 value JSON, the form `json()` writes inside its envelope: data survives exactly,
/// external values are written as Record snapshots, and decoding never invokes constructors. Encoding throws
/// `EncodingError.invalidValue` and decoding `DecodingError.dataCorrupted` for what `json()` and `init(json:)` reject, with
/// the `GesMessageFormatError` as the underlying error.
extension GesValue: Codable {
    /// Writes the value object of the V1 value JSON through the encoder's containers.
    public func encode(to encoder: any Encoder) throws {
        let tree: GesValue
        do { tree = try GesMessageJsonCodec().encode(self, 0) } catch let error as GesMessageFormatError {
            throw EncodingError.invalidValue(self, .init(codingPath: encoder.codingPath, debugDescription: "The value has no V1 JSON form (\(error.code)).", underlyingError: error))
        }
        try GesJsonTree(value: tree).encode(to: encoder)
    }

    /// Reads the value object of the V1 value JSON as data only.
    public init(from decoder: any Decoder) throws {
        let tree = try GesJsonTree(from: decoder).value
        do { self = try GesMessageJsonCodec().decode(tree, 0) } catch let error as GesMessageFormatError {
            throw DecodingError.dataCorrupted(.init(codingPath: decoder.codingPath, debugDescription: "No V1 JSON value (\(error.code)).", underlyingError: error))
        }
    }
}

// The JSON tree of the codec (objects as Maps, arrays as Lists, strings, Booleans, integers and null) through Codable
// containers.
private struct GesJsonTree: Codable {
    struct Key: CodingKey {
        let stringValue: String
        var intValue: Int? { nil }

        init(stringValue: String) { self.stringValue = stringValue }

        init?(intValue: Int) { nil }
    }

    let value: GesValue

    init(value: GesValue) { self.value = value }

    func encode(to encoder: any Encoder) throws {
        switch value.kind {
        case .map:
            var container = encoder.container(keyedBy: Key.self)
            for (key, item) in value.asMap! { try container.encode(GesJsonTree(value: item), forKey: Key(stringValue: key)) }
        case .list:
            var container = encoder.unkeyedContainer()
            for item in value.asList { try container.encode(GesJsonTree(value: item)) }
        case .text:
            var container = encoder.singleValueContainer()
            try container.encode(value.textValue!)
        case .boolean:
            var container = encoder.singleValueContainer()
            try container.encode(value.asBoolean)
        case .integer:
            var container = encoder.singleValueContainer()
            try container.encode(value.integerValue!)
        default:
            var container = encoder.singleValueContainer()
            try container.encodeNil()
        }
    }

    init(from decoder: any Decoder) throws {
        if let container = try? decoder.container(keyedBy: Key.self) {
            value = GesJson.object(try container.allKeys.map { ($0.stringValue, try container.decode(GesJsonTree.self, forKey: $0).value) })
        } else if var container = try? decoder.unkeyedContainer() {
            var items: [GesValue] = []
            while !container.isAtEnd { items.append(try container.decode(GesJsonTree.self).value) }
            value = .list(items)
        } else {
            let container = try decoder.singleValueContainer()
            if container.decodeNil() {
                value = .nothing
            } else if let boolean = try? container.decode(Bool.self) {
                value = .boolean(boolean)
            } else if let text = try? container.decode(String.self) {
                value = .text(text)
            } else if let integer = try? container.decode(Int64.self) {
                value = .integer(integer)
            } else {
                // A fraction, an exponent or a number beyond Int64 is invalid JSON for the codec, as for init(json:).
                let error = GesJson.error("message.invalidJson")
                throw DecodingError.dataCorrupted(.init(codingPath: decoder.codingPath, debugDescription: "No V1 JSON value (\(error.code)).", underlyingError: error))
            }
        }
    }
}

final class GesMessageJsonCodec {
    var items = 0

    func enter(_ depth: Int) throws {
        items += 1
        if depth > 64 || items > 65536 { throw GesJson.error("message.resourceLimit") }
    }

    static func fields(_ value: GesValue, _ names: [String]) throws {
        guard value.kind == .map, let map = value.asMap, map.length == names.count, names.allSatisfy({ map.get($0) != nil }) else { throw GesJson.error() }
    }

    static func get(_ value: GesValue, _ name: String) throws -> GesValue {
        guard let field = value.asMap?.get(name) else { throw GesJson.error() }
        return field
    }

    static func string(_ value: GesValue) throws -> String {
        guard value.kind == .text, let text = value.textValue else { throw GesJson.error() }
        return text
    }

    static func list(_ value: GesValue) throws -> [GesValue] {
        guard let list = value.listValue else { throw GesJson.error() }
        return list
    }

    /// The padded standard Base64 text of Bytes, as product JSON writes it.
    static func base64(_ bytes: [UInt8]) -> String { Base64.encode(bytes) }

    static func signatureLabels(_ signature: GesMessageSignature) -> GesValue { .list(signature.parameters.map(GesValue.text)) }

    // The `name` and `labels` of a Handler or of one handler of a handler set.
    static func decodeSignature(_ value: GesValue) throws -> GesMessageSignature {
        let labels = try list(get(value, "labels")).map { item in
            let label = try string(item)
            if label != "_" && !GesNames.plain(label) { throw GesJson.error() }
            return label
        }
        do { return try GesMessageSignature(name: messageName(get(value, "name")), parameters: labels) } catch is GesMessageError { throw GesJson.error() }
    }

    static func typed(_ name: String, _ fields: [(String, GesValue)] = []) -> GesValue { GesJson.object([("type", .text(name))] + fields) }

    static func number(_ value: GesValue) throws -> GesValue {
        let text = try string(value)
        guard !text.contains("%"), let number = GesTextNumberCast.read(text, percentage: false, allowGrouping: false), number.numericOnly, !number.hasUnit else { throw GesJson.error() }
        return number
    }

    static func messageName(_ value: GesValue) throws -> String {
        let name = try string(value)
        guard GesNames.type(name) else { throw GesJson.error() }
        return name
    }

    // Units use their canonical symbols, for example "m/s"; the empty string is unitless.
    static func unit(_ value: GesValue) throws -> GesQuantityUnit {
        guard let unit = GesQuantityUnit(symbol: try string(value)) else { throw GesJson.error() }
        return unit
    }

    static func envelope(_ value: GesValue, _ content: String) throws -> GesValue {
        try fields(value, ["version", content])
        guard try get(value, "version").integerValue == 1 else { throw GesJson.error("message.unsupportedVersion") }
        return try get(value, content)
    }

    func encodeMessage(_ message: GameEventScriptMessage, _ depth: Int) throws -> GesValue {
        try enter(depth)
        _ = try Self.messageName(.text(message.name))
        let arguments = try (0..<message.arguments.count).map { index in
            GesJson.object([("name", .text(message.arguments.nameAt(index))), ("value", try encode(message.arguments[index], depth + 1))])
        }
        return GesJson.object([("name", .text(message.name)), ("args", .list(arguments)), ("tags", .list(message.tags.map(GesValue.text)))])
    }

    func decodeMessage(_ value: GesValue, _ depth: Int) throws -> GameEventScriptMessage {
        try enter(depth)
        try Self.fields(value, ["name", "args", "tags"])
        let args = try Self.list(Self.get(value, "args")).map { item -> GesMessageArgument in
            try Self.fields(item, ["name", "value"])
            let label = try Self.string(Self.get(item, "name"))
            if label != "_" && !GesNames.plain(label) { throw GesJson.error() }
            return try .init(name: label, value: decode(Self.get(item, "value"), depth + 1))
        }
        let tags = try Self.list(Self.get(value, "tags")).map { item in
            let name = try Self.string(item)
            if !GesNames.plain(name) { throw GesJson.error() }
            return name
        }
        do { return try .init(name: Self.messageName(Self.get(value, "name")), arguments: args, tags: tags) } catch is GesMessageError { throw GesJson.error() }
    }

    func encode(_ value: GesValue, _ depth: Int) throws -> GesValue {
        try enter(depth)
        switch value.kind {
        case .nothing:
            guard let tag = value.failureTag else { return Self.typed("Nothing") }
            let details = value.failureDetails
            return Self.typed("Failure", [("tag", .text(tag))] + (details.isNothing ? [] : [("details", try encode(details, depth + 1))]))
        case .integer, .float:
            return Self.typed("Number", [("value", .text(value.integerValue.map(String.init) ?? GesNumber.format(value.asNumber))), ("unit", .text(value.unit.suffix))])
        case .percentage: return Self.typed("Percentage", [("value", .text(GesNumber.format(value.asNumber)))])
        case .boolean: return Self.typed("Boolean", [("value", value)])
        case .text: return Self.typed("Text", [("value", value)])
        case .tag: return Self.typed("Tag", [("value", .text(value.textValue!))])
        case .list: return Self.typed("List", [("items", .list(try value.asList.map { try encode($0, depth + 1) }))])
        case .map, .record, .external:
            guard let map = try value.materializedMap() else { throw GesJson.error() }
            let entries = try (0..<map.length).map { index in
                let key = try map.handleKey(at: index).map { try encodeHandle($0, depth + 1) } ?? .text(map.key(at: index))
                return GesJson.object([("key", key), ("value", try encode(map.value(at: index), depth + 1))])
            }
            if value.kind == .map { return Self.typed("Map", [("entries", .list(entries))]) }
            guard let name = value.customTypeName, GesNames.type(name) else { throw GesJson.error() }
            return Self.typed("Record", [("name", .text(name)), ("entries", .list(entries))])
        case .vector, .point:
            let spatial = value.spatialValue!
            return Self.typed(value.kind == .vector ? "Vector" : "Point", [("x", .text(GesNumber.format(spatial.x))), ("y", .text(GesNumber.format(spatial.y))), ("z", .text(GesNumber.format(spatial.z))), ("unit", .text(value.unit.suffix))])
        case .bytes: return Self.typed("Bytes", [("base64", .text(Base64.encode(value.bytesValue!)))])
        case .dice:
            guard value.diceRolls!.allSatisfy({ $0 > 0 }) else { throw GesJson.error() }
            return Self.typed("Dice", [("rolls", .list(value.diceRolls!.map { .text(String($0)) }))])
        case .integerRange:
            let range = value.integerRangeValue!
            return Self.typed("Range", [("from", .text(String(range.from))), ("to", .text(String(range.to))), ("step", .text(String(range.step)))])
        case .floatRange:
            let range = value.floatRangeValue!
            return Self.typed("Range", [("from", .text(GesNumber.format(range.from))), ("to", .text(GesNumber.format(range.to))), ("step", .text(GesNumber.format(range.step)))])
        case .series:
            let series = value.seriesValue!
            if !["fibonacci", "factorial"].contains(series.signatureID) { throw GesJson.error("message.unsupportedSeries") }
            if series.offset < 0 { throw GesJson.error() }
            return Self.typed("Series", [("kind", .text(series.signatureID)), ("offset", .text(String(series.offset)))])
        case .handler:
            let signature = value.signatureValue!
            return Self.typed("Handler", [("name", .text(try Self.messageName(.text(signature.name)))), ("labels", Self.signatureLabels(signature))])
        case .handlerSet:
            let handlers = try value.handlerSetValue!.map { signature in
                GesJson.object([("name", .text(try Self.messageName(.text(signature.name)))), ("labels", Self.signatureLabels(signature))])
            }
            return Self.typed("HandlerSet", [("handlers", .list(handlers))])
        case .type: return Self.typed("Type", [("value", .text(value.typeReference!.text))])
        case .message: return Self.typed("Message", [("value", try encodeMessage(value.messageValue!, depth + 1))])
        case .handle: return try encodeHandle(value.handleValue!, depth)
        // Date and time values write their canonical ISO 8601 text (specs/MessageFormat.md).
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration:
            return Self.typed(GesValue.temporalTypeName(value.kind), [("value", .text(value.temporalIso))])
        }
    }

    // A handle object; a ref is never written. A handle of a type with a root carries its root's id and its part, if any; a
    // keyed handle with a part is marked, since it writes its own version after the part.
    func encodeHandle(_ handle: GesHandle, _ depth: Int) throws -> GesValue {
        guard handle.ref.isNothing else { throw GesJson.error() }
        var fields: [(String, GesValue)] = [("name", .text(handle.typeName)), ("id", try encode(handle.id, depth + 1))]
        if handle.hasPart { fields.append(("part", try encode(handle.part, depth + 1))) }
        if handle.isKeyed { fields.append(("keyed", .boolean(true))) }
        if handle.hasVersion { fields.append(("version", try encode(handle.version, depth + 1))) }
        return Self.typed("Handle", fields)
    }

    func decodeHandle(_ value: GesValue, _ depth: Int) throws -> GesHandle {
        let hasPart = value.asMap?.get("part") != nil
        let hasVersion = value.asMap?.get("version") != nil
        let keyed = hasPart && value.asMap?.get("keyed") != nil
        try Self.fields(value, ["type", "name", "id"] + (hasPart ? ["part"] : []) + (keyed ? ["keyed"] : []) + (hasVersion ? ["version"] : []))
        let name = try Self.string(Self.get(value, "name"))
        guard GesNames.type(name) else { throw GesJson.error() }
        let id = try Self.handleKey(decode(Self.get(value, "id"), depth + 1))
        let version = hasVersion ? try decode(Self.get(value, "version"), depth + 1) : .nothing
        do {
            let handle = try GesHandle(typeName: name, id: id, version: version)
            if !hasPart { return handle }
            let part = try Self.handleKey(decode(Self.get(value, "part"), depth + 1))
            if !keyed { return try GesHandle(typeName: name, attachedTo: handle, part: part) }
            let flag = try Self.get(value, "keyed")
            guard flag.kind == .boolean, flag.asBoolean else { throw GesJson.error() }
            return try GesHandle(typeName: name, keyedBy: handle, part: part, version: version)
        } catch is GesApiError {
            throw GesJson.error()
        }
    }

    // An id or part: a unitless Number with integer storage or a Text.
    static func handleKey(_ key: GesValue) throws -> GesValue {
        guard key.kind == .text || (key.kind == .integer && !key.hasUnit) else { throw GesJson.error() }
        return key
    }

    func decode(_ value: GesValue, _ depth: Int) throws -> GesValue {
        try enter(depth)
        let type = try Self.string(Self.get(value, "type"))

        func get(_ name: String) throws -> GesValue { try Self.get(value, name) }

        func fields(_ names: String...) throws { try Self.fields(value, ["type"] + names) }

        switch type {
        case "Nothing":
            try fields()
            return .nothing
        case "Failure":
            let withDetails = value.asMap?.get("details") != nil
            if withDetails { try fields("tag", "details") } else { try fields("tag") }
            let tag = try Self.string(get("tag"))
            let details = withDetails ? try decode(get("details"), depth + 1) : .nothing
            if !GesNames.plain(tag) || withDetails && !details.isFailureDetails { throw GesJson.error() }
            return try .failure(tag, details: details)
        case "Number":
            try fields("value", "unit")
            let number = try Self.number(get("value"))
            let unit = try Self.unit(get("unit"))
            return number.integerValue.map { .integer($0, unit: unit) } ?? .float(number.asNumber, unit: unit)
        case "Percentage":
            try fields("value")
            let ratio = try Self.number(get("value")).asNumber
            guard ratio.isFinite else { throw GesJson.error() }
            return .percentage(ratio)
        case "Text":
            try fields("value")
            return .text(try Self.string(get("value")))
        case "Tag":
            try fields("value")
            let tag = try Self.string(get("value"))
            if !GesNames.plain(tag) { throw GesJson.error() }
            return try .tag(tag)
        case "Boolean":
            try fields("value")
            let boolean = try get("value")
            if boolean.kind != .boolean { throw GesJson.error() }
            return boolean
        case "List":
            try fields("items")
            return .list(try Self.list(get("items")).map { try decode($0, depth + 1) })
        case "Map", "Record":
            if type == "Map" { try fields("entries") } else { try fields("entries", "name") }
            var seen = Set<GesValue>()
            var seenHandles = Set<GesHandle>()
            var keys: [GesValue] = []
            var hasHandleKeys = false
            let entries = try Self.list(get("entries")).map { item -> GesMapEntry in
                try Self.fields(item, ["key", "value"])
                let entryKey = try Self.get(item, "key")
                if type == "Map" && entryKey.kind == .map {
                    // A handle key has no version (specs/MessageFormat.md#value-objects).
                    let handle = try decodeHandle(entryKey, depth + 1)
                    if handle.hasVersion || !seenHandles.insert(handle).inserted { throw GesJson.error() }
                    keys.append(.handle(handle))
                    hasHandleKeys = true
                    return .init(key: handle.description, value: try decode(Self.get(item, "value"), depth + 1))
                }
                let key = try Self.string(entryKey)
                if !seen.insert(.text(key)).inserted { throw GesJson.error() }
                keys.append(.text(key))
                return .init(key: key, value: try decode(Self.get(item, "value"), depth + 1))
            }
            if hasHandleKeys { return try .map(keyValues: keys, values: entries.map(\.value)) }
            if type == "Map" { return .map(entries) }
            let name = try Self.string(get("name"))
            if !GesNames.type(name) { throw GesJson.error() }
            return .record(typeName: name, entries: entries)
        case "Vector", "Point":
            try fields("x", "y", "z", "unit")
            let x = try Self.number(get("x")).asNumber
            let y = try Self.number(get("y")).asNumber
            let z = try Self.number(get("z")).asNumber
            let unit = try Self.unit(get("unit"))
            return type == "Vector" ? .vector(x: x, y: y, z: z, unit: unit) : .point(x: x, y: y, z: z, unit: unit)
        case "Instant", "DateTime", "Date", "Time", "YearWeek", "YearMonth", "Duration":
            try fields("value")
            let text = try Self.string(get("value"))
            // Only the canonical text reads, as for every other value object.
            let temporal = GesTemporalOperations.fromText(GesValue.temporalKind(GesExternalTypeNames.kind(type)!)!, text)
            if temporal.isNothing || temporal.temporalIso != text { throw GesJson.error() }
            return temporal
        case "Bytes":
            try fields("base64")
            guard let bytes = Base64.decode(try Self.string(get("base64"))) else { throw GesJson.error() }
            return .bytes(bytes)
        case "Dice":
            try fields("rolls")
            return .dice(
                try Self.list(get("rolls")).map { item in
                    guard let roll = try Self.number(item).integerValue, roll > 0, roll <= Int32.max else { throw GesJson.error() }
                    return Int32(roll)
                }
            )
        case "Range":
            try fields("from", "to", "step")
            let from = try Self.number(get("from"))
            let to = try Self.number(get("to"))
            let step = try Self.number(get("step"))
            guard from.asNumber.isFinite, to.asNumber.isFinite, step.asNumber.isFinite else { throw GesJson.error() }
            if let first = from.integerValue, let last = to.integerValue, let stride = step.integerValue { return .integerRange(from: first, to: last, step: stride) }
            return .floatRange(from: from.asNumber, to: to.asNumber, step: step.asNumber)
        case "Series":
            try fields("kind", "offset")
            let kind = try Self.string(get("kind"))
            if !["fibonacci", "factorial"].contains(kind) { throw GesJson.error("message.unsupportedSeries") }
            guard let offset = try Self.number(get("offset")).integerValue, offset >= 0 else { throw GesJson.error() }
            return .series(.init(signatureID: kind, offset: offset))
        case "Handler":
            try fields("name", "labels")
            return .handler(try Self.decodeSignature(value))
        case "HandlerSet":
            try fields("handlers")
            let signatures = try Self.list(get("handlers")).map { item in
                try Self.fields(item, ["name", "labels"])
                return try Self.decodeSignature(item)
            }
            // A repeated signature is no handler set.
            guard let set = GesHandlerSetValue.make(signatures) else { throw GesJson.error() }
            return .handlerSet(set)
        case "Type":
            try fields("value")
            let text = try Self.string(get("value"))
            // Only the canonical text reads, as for every other value object.
            guard let parts = GesTypeReferenceText.parse(text), parts.text.unicodeScalars.elementsEqual(text.unicodeScalars) else { throw GesJson.error() }
            return .type(GesTypeReference.fromParts(parts))
        case "Message":
            try fields("value")
            return .message(try decodeMessage(get("value"), depth + 1))
        case "Handle": return .handle(try decodeHandle(value, depth))
        default: throw GesJson.error()
        }
    }
}

// The padded standard Base64 alphabet of Bytes in Message JSON, without Foundation.
private enum Base64 {
    private static let alphabet = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/".utf8)

    static func encode(_ bytes: [UInt8]) -> String {
        var output: [UInt8] = []
        output.reserveCapacity((bytes.count + 2) / 3 * 4)
        var index = 0
        while index < bytes.count {
            let count = min(3, bytes.count - index)
            var group = UInt32(bytes[index]) << 16
            if count > 1 { group |= UInt32(bytes[index + 1]) << 8 }
            if count > 2 { group |= UInt32(bytes[index + 2]) }
            for position in 0..<4 {
                output.append(position <= count ? alphabet[Int(group >> UInt32(18 - 6 * position) & 63)] : UInt8(ascii: "="))
            }
            index += 3
        }
        return String(decoding: output, as: UTF8.self)
    }

    // Only the canonical padded spelling without whitespace decodes, so every value has one text.
    static func decode(_ text: String) -> [UInt8]? {
        let input = Array(text.utf8)
        guard input.count % 4 == 0 else { return nil }
        var bytes: [UInt8] = []
        bytes.reserveCapacity(input.count / 4 * 3)
        var index = 0
        while index < input.count {
            var group: UInt32 = 0
            var padding = 0
            for position in 0..<4 {
                let character = input[index + position]
                if character == UInt8(ascii: "=") {
                    guard index + 4 == input.count, position >= 2 else { return nil }
                    padding += 1
                    continue
                }
                guard padding == 0, let value = alphabet.firstIndex(of: character) else { return nil }
                group |= UInt32(value) << UInt32(18 - 6 * position)
            }
            bytes.append(UInt8(group >> 16 & 255))
            if padding < 2 { bytes.append(UInt8(group >> 8 & 255)) }
            if padding < 1 { bytes.append(UInt8(group & 255)) }
            index += 4
        }
        return encode(bytes) == text ? bytes : nil
    }
}
