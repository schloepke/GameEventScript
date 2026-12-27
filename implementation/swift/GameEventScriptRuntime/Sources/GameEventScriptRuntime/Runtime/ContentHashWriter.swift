// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The content hash of a state (specs/Schemas.md#content-hash) written straight into SHA-256: the bytes of the compact
/// product JSON that `GesSchemaValues.normalizeState`, `GesMessageJsonCodec.encode` and `GesJson.write` give, without the
/// normalized Record, the JSON value tree or the text. Fields are read by name, a lazy Record's through its source without
/// building its map, and written in the canonical key order those steps give: object keys and Record fields by Unicode
/// scalars, Map entries as stored. Whatever those steps reject or limit (a wire error, an invalid name, the codec's and the
/// writer's resource limits, an external value) makes the writer give up, and the caller takes the JSON path, which reports
/// it exactly as before; `ContentHashTests` compares both paths.
struct GesContentHashWriter {
    /// Thrown where the JSON path would fail or count differently; never escapes `tryHash`.
    private struct GiveUp: Error {}

    // The limits of `GesMessageJsonCodec.encode` and `GesJson.write`. The JSON depth limit (256) cannot be reached while the
    // codec's depth limit (64) holds: each codec level adds at most three JSON levels.
    private static let maxCodecDepth = 64
    private static let maxCodecItems = 65536
    private static let maxJsonItems = 524_288
    private static let maxJsonLength = 4_194_304

    private var sha: GesSha256.Stream
    private let declarations: [String: GesResolvedDeclaration]
    // The values the codec encodes and the JSON values the writer writes, each as they count them, and the UTF-16 length of
    // the text.
    private var codecItems = 0
    private var jsonItems = 0
    private var length = 0

    private init(sha: GesSha256.Stream, declarations: [String: GesResolvedDeclaration]) {
        self.sha = sha
        self.declarations = declarations
    }

    /// The content hash of a Record or Map of the schema, as `GesSchemaValues.jsonContentHash` computes it.
    static func hash(_ schema: GesResolvedDeclaration, _ state: GesValue, _ declarations: [String: GesResolvedDeclaration], _ names: GesSchemaSet.Names) throws -> GesHash32 {
        if let hash = tryHash(schema, state, declarations) { return hash }
        return try GesSchemaValues.jsonContentHash(schema, state, declarations, names)
    }

    /// The content hash, or nil where the writer gives up.
    static func tryHash(_ schema: GesResolvedDeclaration, _ state: GesValue, _ declarations: [String: GesResolvedDeclaration]) -> GesHash32? {
        GesSha256.withStream { stream in
            var writer = GesContentHashWriter(sha: stream, declarations: declarations)
            do { try writer.state(schema, state, 0) } catch { return nil }
            guard writer.jsonItems <= maxJsonItems && writer.length <= maxJsonLength else { return nil }
            return writer.sha.finish()
        }
    }

    // ASCII text, which is as long in UTF-16 as in UTF-8.
    private mutating func ascii(_ text: StaticString) {
        length += text.utf8CodeUnitCount
        text.withUTF8Buffer { bytes in
            for byte in bytes { sha.append(byte) }
        }
    }

    private mutating func ascii(_ text: String) {
        for byte in text.utf8 { sha.append(byte) }
        length += text.utf8.count
    }

    /// A JSON string as `GesJson.write` quotes it: `"` and `\` escaped, control characters as \u00xx, the rest as UTF-8.
    // Writes the quoted characters of a packed name (GesNameWord), which need no escape.
    private mutating func quote(name word: UInt64) {
        sha.append(34)
        GesNameWord.withBytes(word) { for byte in $0 { sha.append(byte) } }
        sha.append(34)
        length += GesNameWord.length(word) + 2
    }

    private mutating func quote(_ text: String) {
        sha.append(34)
        var count = 2
        for byte in text.utf8 {
            switch byte {
            case 34, 92:
                sha.append(92)
                sha.append(byte)
                count += 2
            case 0..<32:
                sha.append(92)
                sha.append(117)
                sha.append(48)
                sha.append(48)
                sha.append(Self.hex(byte >> 4))
                sha.append(Self.hex(byte & 15))
                count += 6
            default:
                sha.append(byte)
                // One UTF-16 unit per scalar, two for a scalar beyond the BMP, whose UTF-8 form starts with 0xF0 or more.
                if byte & 0xC0 != 0x80 { count += 1 }
                if byte >= 0xF0 { count += 1 }
            }
        }
        sha.append(34)
        length += count
    }

    private static func hex(_ digit: UInt8) -> UInt8 { digit < 10 ? 48 + digit : 87 + digit }

    /// A quoted number text: the canonical text of an integer or binary64.
    private mutating func quoted(integer value: Int64) {
        sha.append(34)
        ascii(String(value))
        sha.append(34)
        length += 2
    }

    private mutating func quoted(float value: Double) {
        sha.append(34)
        ascii(GesNumber.format(value))
        sha.append(34)
        length += 2
    }

    private mutating func enter(_ depth: Int) throws {
        codecItems += 1
        if depth > Self.maxCodecDepth || codecItems > Self.maxCodecItems { throw GiveUp() }
    }

    /// A Record or Map normalized against the schema (`GesSchemaValues.normalizeState` without derived fields): defaults
    /// applied, absent or nothing optional fields, computed fields and undeclared keys left out, written as the Record of the
    /// schema's name.
    private mutating func state(_ schema: GesResolvedDeclaration, _ value: GesValue, _ depth: Int) throws {
        let lazy = value.lazyRecord
        let map = lazy == nil ? value.asMap : nil
        if lazy == nil && map == nil { throw GiveUp() }
        try enter(depth)
        guard GesNames.type(schema.name) else { throw GiveUp() }
        jsonItems += 4
        ascii("{\"entries\":[")
        var first = true
        for index in schema.canonicalFieldOrder {
            let field = schema.fields[index]
            guard let held = Self.held(schema, field, map, lazy) else {
                if field.marker == .optional { continue }
                throw GiveUp()
            }
            if held.isNothing && field.marker == .optional && !GesSchemaValues.keepsFailure(field.alternatives, held) { continue }
            if !first { ascii(",") }
            first = false
            jsonItems += 2
            ascii("{\"key\":")
            quote(field.name)
            ascii(",\"value\":")
            try element(field.alternatives, GesSchemaValues.fillState(field, held), depth + 1)
            ascii("}")
        }
        ascii("],\"name\":")
        quote(schema.name)
        ascii(",\"type\":\"Record\"}")
    }

    /// The value of a field, or else of its default, as `GesSchemaValues.heldState` reads it. A lazy Record has no field that
    /// holds Nothing: an absent field reads as Nothing, as its full map leaves it out.
    private static func held(_ schema: GesResolvedDeclaration, _ start: GesResolvedField, _ map: GesValueMap?, _ lazy: GesLazyRecord?) -> GesValue? {
        var field = start
        for _ in 0...schema.fields.count {
            if let map {
                if let given = map.get(field.name) { return given }
            } else if let lazy, let index = lazy.shape.index(of: field.name) {
                let given = lazy.readField(index)
                if !given.isPlainNothing { return given }
            }
            guard let fallback = field.defaultValue else { return nil }
            if fallback.kind != .field { return GesSchemaValues.literal(field, fallback) }
            guard let sibling = schema.fields.first(where: { $0.name == fallback.name }) else { return nil }
            field = sibling
        }
        return nil
    }

    /// A field value, List element or Map value normalized as `GesSchemaValues.stateElement` does: a Record against the
    /// schema its name chooses among the alternatives, Lists and Maps element by element, other values as they are.
    private mutating func element(_ alternatives: [GesResolvedType], _ value: GesValue, _ depth: Int) throws {
        if !value.isNothing {
            let record = value.kind == .map || value.kind == .record
            // Which alternative takes the Map needs a check, which the JSON path makes.
            if record && GesSchemaValues.takesMapInSeveral(alternatives, value) { throw GiveUp() }
            for type in alternatives {
                switch type.kind {
                case .reference:
                    guard let reference = type.reference, record else { break }
                    var declaration = reference
                    if let name = value.customTypeName, name != reference.name, let named = declarations[name] { declaration = named }
                    if declaration.kind == .schema && !declaration.isAbstract { return try state(declaration, value, depth) }
                case .list:
                    guard let element = type.element, let items = value.listValue else { break }
                    try enter(depth)
                    jsonItems += 3
                    ascii("{\"items\":[")
                    for (index, item) in items.enumerated() {
                        if index > 0 { ascii(",") }
                        try self.element(element, item, depth + 1)
                    }
                    ascii("],\"type\":\"List\"}")
                    return
                case .map:
                    guard let element = type.element, value.kind == .map, let map = value.asMap else { break }
                    try enter(depth)
                    jsonItems += 3
                    ascii("{\"entries\":[")
                    for index in 0..<map.length {
                        if index > 0 { ascii(",") }
                        try key(map, index, depth)
                        try self.element(element, map.value(at: index), depth + 1)
                        ascii("}")
                    }
                    ascii("],\"type\":\"Map\"}")
                    return
                default:
                    break
                }
            }
            // A field that only takes Records accepts no other value.
            if !record && alternatives.allSatisfy({ $0.kind == .reference }) { throw GiveUp() }
        } else if value.isFailure, let reasons = GesSchemaRules.failureType(alternatives) {
            return try failure(reasons, value, depth)
        }
        try self.value(value, depth)
    }

    /// A failure in a field that takes one; a nothing stands in place of every other.
    private mutating func failure(_ reasons: GesResolvedType, _ value: GesValue, _ depth: Int) throws {
        try enter(depth)
        jsonItems += 3
        ascii("{")
        let details = value.failureDetails
        if !details.isNothing {
            ascii("\"details\":")
            if let types = reasons.details { try element(types, details, depth + 1) } else { try self.value(details, depth + 1) }
            ascii(",")
        }
        ascii("\"tag\":")
        quote(value.failureTag!)
        ascii(",\"type\":\"Failure\"}")
    }

    /// The start of a Map or Record entry up to its value: a Text key or a handle key.
    private mutating func key(_ map: GesValueMap, _ index: Int, _ depth: Int) throws {
        jsonItems += 1
        ascii("{\"key\":")
        if let handle = map.handleKey(at: index) {
            try self.handle(handle, depth + 1)
        } else {
            jsonItems += 1
            quote(map.key(at: index))
        }
        ascii(",\"value\":")
    }

    /// A value as `GesMessageJsonCodec.encode` writes it, with `GesJson.write`'s sorted object keys.
    private mutating func value(_ value: GesValue, _ depth: Int) throws {
        try enter(depth)
        switch value.kind {
        case .nothing:
            jsonItems += 2
            ascii("{\"type\":\"Nothing\"}")
        case .integer, .float:
            jsonItems += 4
            ascii("{\"type\":\"Number\",\"unit\":")
            quote(value.unit.suffix)
            ascii(",\"value\":")
            if let integer = value.integerValue { quoted(integer: integer) } else { quoted(float: value.asNumber) }
            ascii("}")
        case .percentage:
            jsonItems += 3
            ascii("{\"type\":\"Percentage\",\"value\":")
            quoted(float: value.asNumber)
            ascii("}")
        case .boolean:
            jsonItems += 3
            if value.asBoolean { ascii("{\"type\":\"Boolean\",\"value\":true}") } else { ascii("{\"type\":\"Boolean\",\"value\":false}") }
        case .text:
            jsonItems += 3
            ascii("{\"type\":\"Text\",\"value\":")
            quote(value.textValue!)
            ascii("}")
        case .tag:
            jsonItems += 3
            ascii("{\"type\":\"Tag\",\"value\":")
            if value.isPayloadFree { quote(name: value.tagWord) } else { quote(value.textValue!) }
            ascii("}")
        case .list:
            jsonItems += 3
            ascii("{\"items\":[")
            for (index, item) in value.asList.enumerated() {
                if index > 0 { ascii(",") }
                try self.value(item, depth + 1)
            }
            ascii("],\"type\":\"List\"}")
        case .map, .record:
            try entries(value, depth)
        case .vector, .point:
            let spatial = value.spatialValue!
            jsonItems += 6
            if value.kind == .vector { ascii("{\"type\":\"Vector\",\"unit\":") } else { ascii("{\"type\":\"Point\",\"unit\":") }
            quote(value.unit.suffix)
            ascii(",\"x\":")
            quoted(float: spatial.x)
            ascii(",\"y\":")
            quoted(float: spatial.y)
            ascii(",\"z\":")
            quoted(float: spatial.z)
            ascii("}")
        case .bytes:
            jsonItems += 3
            ascii("{\"base64\":")
            quote(GesMessageJsonCodec.base64(value.bytesValue!))
            ascii(",\"type\":\"Bytes\"}")
        case .dice:
            let rolls = value.diceRolls!
            guard rolls.allSatisfy({ $0 > 0 }) else { throw GiveUp() }
            jsonItems += 3 + rolls.count
            ascii("{\"rolls\":[")
            for (index, roll) in rolls.enumerated() {
                if index > 0 { ascii(",") }
                quoted(integer: Int64(roll))
            }
            ascii("],\"type\":\"Dice\"}")
        case .integerRange:
            let range = value.integerRangeValue!
            jsonItems += 5
            ascii("{\"from\":")
            quoted(integer: range.from)
            ascii(",\"step\":")
            quoted(integer: range.step)
            ascii(",\"to\":")
            quoted(integer: range.to)
            ascii(",\"type\":\"Range\"}")
        case .floatRange:
            let range = value.floatRangeValue!
            jsonItems += 5
            ascii("{\"from\":")
            quoted(float: range.from)
            ascii(",\"step\":")
            quoted(float: range.step)
            ascii(",\"to\":")
            quoted(float: range.to)
            ascii(",\"type\":\"Range\"}")
        case .series:
            let series = value.seriesValue!
            guard series.signatureID == "fibonacci" || series.signatureID == "factorial", series.offset >= 0 else { throw GiveUp() }
            jsonItems += 4
            ascii("{\"kind\":")
            quote(series.signatureID)
            ascii(",\"offset\":")
            quoted(integer: series.offset)
            ascii(",\"type\":\"Series\"}")
        case .handler:
            jsonItems += 2
            ascii("{")
            try signature(value.signatureValue!)
            ascii(",\"type\":\"Handler\"}")
        case .handlerSet:
            jsonItems += 3
            ascii("{\"handlers\":[")
            for (index, signature) in value.handlerSetValue!.enumerated() {
                if index > 0 { ascii(",") }
                jsonItems += 1
                ascii("{")
                try self.signature(signature)
                ascii("}")
            }
            ascii("],\"type\":\"HandlerSet\"}")
        case .type:
            jsonItems += 3
            ascii("{\"type\":\"Type\",\"value\":")
            quote(value.typeReference!.text)
            ascii("}")
        case .message:
            jsonItems += 2
            ascii("{\"type\":\"Message\",\"value\":")
            try message(value.messageValue!, depth + 1)
            ascii("}")
        case .handle:
            try handle(value.handleValue!, depth)
        case .external:
            // The JSON path runs its getters.
            throw GiveUp()
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration:
            jsonItems += 3
            ascii("{\"type\":")
            quote(GesValue.temporalTypeName(value.kind))
            ascii(",\"value\":")
            quote(value.temporalIso)
            ascii("}")
        }
    }

    /// The entries of a Map or Record as they are stored, a lazy Record's present fields in canonical order.
    private mutating func entries(_ value: GesValue, _ depth: Int) throws {
        var name: String?
        if value.kind == .record {
            guard let typeName = value.customTypeName, GesNames.type(typeName) else { throw GiveUp() }
            name = typeName
        }
        jsonItems += name == nil ? 3 : 4
        ascii("{\"entries\":[")
        if let lazy = value.lazyRecord {
            let shape = lazy.shape
            var first = true
            for (position, index) in shape.canonicalOrder.enumerated() {
                let field = lazy.readField(index)
                if field.isNothing { continue }
                if !first { ascii(",") }
                first = false
                jsonItems += 2
                ascii("{\"key\":")
                quote(shape.canonicalNames[position])
                ascii(",\"value\":")
                try self.value(field, depth + 1)
                ascii("}")
            }
        } else {
            let map = value.asMap!
            for index in 0..<map.length {
                if index > 0 { ascii(",") }
                try key(map, index, depth)
                try self.value(map.value(at: index), depth + 1)
                ascii("}")
            }
        }
        if let name {
            ascii("],\"name\":")
            quote(name)
            ascii(",\"type\":\"Record\"}")
        } else {
            ascii("],\"type\":\"Map\"}")
        }
    }

    /// The `labels` and `name` of a Handler or of one handler of a handler set.
    private mutating func signature(_ signature: GesMessageSignature) throws {
        guard GesNames.type(signature.name) else { throw GiveUp() }
        jsonItems += 2 + signature.parameters.count
        ascii("\"labels\":[")
        for (index, label) in signature.parameters.enumerated() {
            if index > 0 { ascii(",") }
            quote(label)
        }
        ascii("],\"name\":")
        quote(signature.name)
    }

    private mutating func message(_ message: GameEventScriptMessage, _ depth: Int) throws {
        try enter(depth)
        guard GesNames.type(message.name) else { throw GiveUp() }
        jsonItems += 4 + message.tags.count
        ascii("{\"args\":[")
        for index in 0..<message.arguments.count {
            if index > 0 { ascii(",") }
            jsonItems += 2
            ascii("{\"name\":")
            quote(message.arguments.nameAt(index))
            ascii(",\"value\":")
            try value(message.arguments[index], depth + 1)
            ascii("}")
        }
        ascii("],\"name\":")
        quote(message.name)
        ascii(",\"tags\":[")
        for (index, tag) in message.tags.enumerated() {
            if index > 0 { ascii(",") }
            quote(tag)
        }
        ascii("]}")
    }

    /// A handle object; a handle with a ref has none.
    private mutating func handle(_ handle: GesHandle, _ depth: Int) throws {
        guard handle.ref.isNothing else { throw GiveUp() }
        jsonItems += 3
        ascii("{\"id\":")
        try value(handle.id, depth + 1)
        if handle.isKeyed {
            jsonItems += 1
            ascii(",\"keyed\":true")
        }
        ascii(",\"name\":")
        quote(handle.typeName)
        if handle.hasPart {
            ascii(",\"part\":")
            try value(handle.part, depth + 1)
        }
        ascii(",\"type\":\"Handle\"")
        if handle.hasVersion {
            ascii(",\"version\":")
            try value(handle.version, depth + 1)
        }
        ascii("}")
    }
}
