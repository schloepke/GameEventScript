// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Generator) import GameEventScriptRuntime
@_spi(Syntax) import GameEventScriptSyntax

// The canonical JSON form of a layout: members in a fixed order, two spaces of indentation, one value per line, integers
// as exact decimals and binary64 values as their bit patterns. Both ports write identical bytes.
enum GesSchemaLayoutJson {
    // The smallest generation layout that holds a handle type with the id, written without white space outside strings: the
    // form a TypeScript handle of an id of several values binds its handle type from.
    static func idLayout(_ name: String, _ id: GesLayoutEncoding) -> String {
        var json = Writer()
        json.beginObject()
        json.number("layout", Int64(GesSchemaLayout.version))
        json.beginArray("types")
        json.endArray()
        json.beginArray("handles")
        json.beginObject()
        json.string("name", name)
        json.key("id")
        encoding(&json, id)
        json.endObject()
        json.endArray()
        json.endObject()
        var compact = ""
        var quoted = false
        var escaped = false
        for character in json.text.unicodeScalars {
            if quoted {
                compact.unicodeScalars.append(character)
                if escaped {
                    escaped = false
                } else if character == "\\" {
                    escaped = true
                } else if character == "\"" {
                    quoted = false
                }
            } else if character == "\"" {
                compact.unicodeScalars.append(character)
                quoted = true
            } else if character != " " && character != "\n" {
                compact.unicodeScalars.append(character)
            }
        }
        return compact
    }

    static func write(_ layout: GesSchemaLayout) -> String {
        var json = Writer()
        json.handleProjections = layout.networks.contains { !$0.stores.isEmpty }
        json.beginObject()
        json.number("layout", Int64(GesSchemaLayout.version))
        json.strings("roots", layout.rootNames)
        json.beginArray("parameters")
        for parameter in layout.parameters {
            json.beginObject()
            json.string("name", parameter.name)
            json.string("type", parameter.type)
            json.string("unit", parameter.unit)
            json.string("value", parameter.value)
            json.endObject()
        }
        json.endArray()
        json.beginArray("types")
        for type in layout.types { self.type(&json, type) }
        json.endArray()
        // Layouts without a handle type keep their form.
        if !layout.handles.isEmpty {
            json.beginArray("handles")
            for handle in layout.handles {
                json.beginObject()
                json.string("name", handle.name)
                json.string("hash", hex(handle.hash))
                if !handle.state.isEmpty { json.string("state", handle.state) }
                if handle.hasPart || !handle.partlessRoot.isEmpty { json.string("form", handle.keyed ? "keyed" : "attached") }
                if handle.hasPart {
                    json.string("root", handle.root)
                    json.key("part")
                    encoding(&json, handle.part!)
                } else {
                    if !handle.partlessRoot.isEmpty { json.string("root", handle.partlessRoot) }
                    json.key("id")
                    encoding(&json, handle.id!)
                }
                if !handle.hasPart || handle.keyed {
                    json.key("version")
                    json.beginValueObject()
                    json.string("kind", GesLayoutHandle.versionName(handle.version))
                    if let revision = handle.revision {
                        json.key("encoding")
                        encoding(&json, revision)
                    }
                    json.endObject()
                }
                json.endObject()
            }
            json.endArray()
        }
        if !layout.networks.isEmpty {
            json.beginArray("networks")
            for network in layout.networks {
                json.beginObject()
                json.string("name", network.name)
                json.string("hash", hex(network.hash))
                json.beginArray("routes")
                for route in network.routes {
                    json.beginObject()
                    json.number("index", Int64(route.index))
                    json.string("side", route.side)
                    json.string("verb", route.verb)
                    json.string("root", route.rootName)
                    json.string("class", route.deliveryClass)
                    json.number("rateMicroseconds", route.rateMicroseconds)
                    json.endObject()
                }
                json.endArray()
                if !network.parties.isEmpty {
                    json.beginArray("parties")
                    for party in network.parties {
                        json.beginObject()
                        json.string("name", party.name)
                        json.string("type", party.type)
                        json.endObject()
                    }
                    json.endArray()
                }
                if network.trimsText { json.boolean("trimsText", true) }
                lines(&json, "owners", network.owners)
                lines(&json, "attached", network.attached)
                if !network.subscriptions.isEmpty {
                    json.beginArray("subscriptions")
                    for subscription in network.subscriptions {
                        json.beginObject()
                        json.string("side", subscription.side)
                        json.string("handle", subscription.handle)
                        if !subscription.view.isEmpty { json.string("projection", subscription.view) }
                        json.endObject()
                    }
                    json.endArray()
                }
                if !network.stores.isEmpty {
                    json.beginArray("stores")
                    for store in network.stores {
                        json.beginObject()
                        json.string("handle", store.handle)
                        json.string("side", store.side)
                        json.string("view", store.view)
                        if !store.readBy.isEmpty { json.strings("readBy", store.readBy) }
                        if store.sendingState { json.boolean("sendingState", true) }
                        if store.acceptingChanges { json.boolean("acceptingChanges", true) }
                        if store.subscribed { json.boolean("subscribed", true) }
                        if store.withoutVersion { json.boolean("withoutVersion", true) }
                        json.endObject()
                    }
                    json.endArray()
                }
                json.endObject()
            }
            json.endArray()
        }
        json.endObject()
        return json.text + "\n"
    }

    // The views or the attached lines of a network under a name; nothing without one.
    private static func lines(_ json: inout Writer, _ name: String, _ lines: [GesLayoutOwner]) {
        if lines.isEmpty { return }
        json.beginArray(name)
        for owner in lines {
            json.beginObject()
            json.string("side", owner.side)
            json.string("handle", owner.handle)
            if !owner.projection.isEmpty { json.string("projection", owner.projection) }
            if owner.sendingState { json.boolean("sendingState", true) }
            if owner.acceptingChanges { json.boolean("acceptingChanges", true) }
            if let rule = owner.visibility {
                json.key("visible")
                json.beginValueObject()
                json.string("canonical", rule.expression)
                json.key("rule")
                expression(&json, rule.tree, element: false)
                json.endObject()
            }
            json.endObject()
        }
        json.endArray()
    }

    private static func type(_ json: inout Writer, _ type: GesLayoutType) {
        json.beginObject()
        json.string("name", type.declared)
        json.string("kind", type.kind == .schema ? "schema" : type.kind == .message ? "message" : "messages")
        json.string("hash", hex(type.hash))
        json.string("bindingHash", hex(type.bindingHash))
        json.strings("bindingHashDepends", type.bindingHashDepends)
        json.number("maxByteCount", Int64(type.maxByteCount))
        json.strings("maxByteCountDepends", type.maxByteCountDepends)
        if type.packedWidth > 0 {
            json.number("packedWidth", Int64(type.packedWidth))
            json.number("packedBits", Int64(type.packedBits))
        }
        if type.open { json.boolean("open", true) }
        if type.kind == .messages {
            // A set's parameters, only when it has any, so that the layout of a set without stays that of 0.6.0.
            if !type.fields.isEmpty {
                json.beginArray("fields")
                for field in type.fields { self.field(&json, field, member: true) }
                json.endArray()
            }
            json.strings("members", type.memberNames)
            json.number("memberWidth", Int64(type.memberWidth))
        } else {
            json.beginArray("fields")
            for field in type.fields { self.field(&json, field, member: true) }
            json.endArray()
            constants(&json, type.constants)
            computed(&json, type.computed)
            if type.kind == .message { json.strings("tags", type.tags) }
        }
        json.endObject()
    }

    /// Only a schema with computed fields carries them: each with its type, the canonical form of its expression and its checked
    /// expression tree.
    static func computed(_ json: inout Writer, _ computed: [GesSchemaComputedFieldInfo]) {
        if computed.isEmpty { return }
        json.beginArray("computed")
        for field in computed {
            json.beginObject()
            json.string("name", field.name)
            json.string("type", field.kind.rawValue)
            json.string("unit", field.unit.rawValue)
            if field.isInteger {
                json.boolean("integer", true)
                json.number("lower", field.lower)
                json.number("upper", field.upper)
            }
            json.boolean("optional", field.isOptional)
            json.string("canonical", field.expression)
            json.key("expression")
            expression(&json, field.tree, element: false)
            json.endObject()
        }
        json.endArray()
    }

    /// The rule tests of filtered projections over a model type: the projection and its checked rule.
    static func matches(_ json: inout Writer, _ matches: [GesSchemaComputedFieldInfo]) {
        if matches.isEmpty { return }
        json.beginArray("matches")
        for match in matches {
            json.beginObject()
            json.string("projection", match.projection)
            json.key("rule")
            expression(&json, match.tree, element: false)
            json.endObject()
        }
        json.endArray()
    }

    private static func expression(_ json: inout Writer, _ node: GesComputedNode, element: Bool) {
        if element { json.beginObject() } else { json.beginValueObject() }
        json.string("op", node.op.name)
        json.string("type", node.type.rawValue)
        json.string("unit", node.unit.rawValue)
        switch node.op {
        case .literal:
            json.string("value", node.type == .boolean ? (node.literal.kind == .true ? "true" : "false") : node.type == .tag ? node.literal.tagName : node.decimal.canonical)
            json.boolean("integer", node.literal.kind == .integer)
        case .field, .item, .part, .party, .meta:
            json.strings("path", node.path)
        case .add, .subtract, .multiply, .divide:
            json.boolean("first", node.first)
            json.boolean("second", node.second)
            json.boolean("third", node.third)
        default:
            break
        }
        if !node.children.isEmpty {
            json.beginArray("children")
            for child in node.children { expression(&json, child, element: true) }
            json.endArray()
        }
        json.endObject()
    }

    /// Only a schema with lets carries them.
    static func constants(_ json: inout Writer, _ constants: [GesLayoutConstant]) {
        if constants.isEmpty { return }
        json.beginArray("constants")
        for constant in constants {
            json.beginObject()
            json.string("name", constant.name)
            json.string("type", constant.type)
            json.string("unit", constant.unit)
            json.string("value", constant.value)
            json.boolean("integer", constant.integer)
            json.endObject()
        }
        json.endArray()
    }

    private static func field(_ json: inout Writer, _ field: GesLayoutField, member: Bool, value: Bool = false) {
        if value { json.beginValueObject() } else { json.beginObject() }
        json.string("name", field.name)
        json.string("path", field.path)
        if member {
            json.boolean("optional", field.optional)
            json.boolean("key", field.key)
            json.boolean("unlabeled", field.unlabeled)
            field.defaultValue?.write(&json)
        }
        json.key("encoding")
        encoding(&json, field.encoding)
        json.endObject()
    }

    private static func encoding(_ json: inout Writer, _ encoding: GesLayoutEncoding) {
        json.beginValueObject()
        json.string("kind", encoding.poly ? "poly" : encoding.kind == .temporal ? temporalName(encoding.temporalKind) : kind(encoding.kind))
        if !encoding.named.isEmpty { json.string("named", encoding.named) }
        switch encoding.kind {
        case .integer, .quantized, .float:
            json.string("type", encoding.type)
            json.string("unit", encoding.unit)
            json.boolean("range", encoding.range)
            if encoding.kind != .float {
                json.boolean("wrapping", encoding.wrapping)
                json.number("lower", encoding.lower)
                json.unsigned("maxIndex", encoding.maxIndex)
            }
            json.number("width", Int64(encoding.width))
            if encoding.kind == .quantized {
                json.number("numerator", encoding.numerator)
                json.number("tenPower", encoding.tenPower)
            }
            if encoding.kind == .quantized || (encoding.kind == .float && encoding.range) {
                json.string("lowerValue", bits(encoding.lowerValue))
                json.string("upperValue", bits(encoding.upperValue))
            }
            json.unsigned("deltaRange", encoding.deltaRange)
            json.number("deltaWidth", Int64(encoding.deltaWidth))
            json.strings("depends", encoding.depends)
        case .tag, .flags,
            .failure where encoding.corners.isEmpty:
            json.strings("tags", encoding.tags)
            if !encoding.tagSet.isEmpty { json.string("tagSet", encoding.tagSet) }
            json.number("width", Int64(encoding.width))
        case .text:
            json.boolean("tagName", encoding.tagName)
            json.number("maxCount", encoding.maxCount)
            json.number("width", Int64(encoding.width))
            if encoding.untrimmed { json.boolean("untrimmed", true) }
            if let set = encoding.idSet {
                json.key("set")
                self.encoding(&json, set)
            } else if !encoding.idRecord.isEmpty {
                json.string("record", encoding.idRecord)
                json.beginArray("fields")
                for field in encoding.idFields { self.field(&json, field, member: true) }
                json.endArray()
            }
        case .bytes:
            json.number("maxCount", encoding.maxCount)
            json.number("width", Int64(encoding.width))
        case .list where encoding.poly:
            json.string("unit", encoding.unit)
            json.number("maxCount", encoding.maxCount)
            json.number("width", Int64(encoding.width))
            json.key("element")
            field(&json, encoding.element!, member: false, value: true)
        case .box:
            json.string("unit", encoding.unit)
            json.beginArray("corners")
            for corner in encoding.corners { field(&json, corner, member: false) }
            json.endArray()
        case .disc:
            json.string("unit", encoding.unit)
            json.key("center")
            field(&json, encoding.corners[0], member: false, value: true)
            if encoding.corners.count > 1 {
                json.key("radius")
                field(&json, encoding.corners[1], member: false, value: true)
            }
        case .list:
            json.boolean("dice", encoding.dice)
            json.number("maxCount", encoding.maxCount)
            if encoding.fixed { json.boolean("fixed", true) }
            json.number("width", Int64(encoding.width))
            json.boolean("keyed", encoding.keyed)
            json.number("positionWidth", Int64(encoding.positionWidth))
            if encoding.depth > 0 { json.number("depth", Int64(encoding.depth)) }
            json.key("element")
            field(&json, encoding.element!, member: false, value: true)
        case .point, .vector:
            json.string("unit", encoding.unit)
            json.beginArray("axes")
            for axis in encoding.axes { field(&json, axis, member: false) }
            json.endArray()
        case .schema:
            json.string("name", encoding.schema)
        case .handle:
            json.string("name", encoding.handle)
            if json.handleProjections && !encoding.projection.isEmpty { json.string("projection", encoding.projection) }
            json.boolean("versioned", encoding.versioned)
        case .handleMap:
            json.string("key", encoding.handle)
            json.number("maxCount", encoding.maxCount)
            json.number("width", Int64(encoding.width))
            json.key("value")
            field(&json, encoding.element!, member: false, value: true)
        case .temporal where encoding.temporalKind == .duration:
            json.string("form", durationFormName(encoding.durationForm))
            json.beginArray("parts")
            for part in encoding.corners { field(&json, part, member: false) }
            json.endArray()
        case .temporal:
            json.number("lower", encoding.lower)
            json.number("upper", encoding.upper)
            json.number("width", Int64(encoding.width))
        case .failure:
            json.beginArray("fields")
            for part in encoding.corners { field(&json, part, member: true) }
            json.endArray()
        case .union:
            json.number("width", Int64(encoding.width))
            json.beginArray("alternatives")
            for alternative in encoding.alternatives { field(&json, alternative, member: false) }
            json.endArray()
        case .boolean, .nothing:
            break
        }
        json.endObject()
    }

    // The encoding kind of a date and time type: its name with a lowercase first letter, such as `dateTime`.
    static func temporalName(_ kind: GesSchemaTypeKind) -> String { kind.rawValue.prefix(1).lowercased() + kind.rawValue.dropFirst() }

    static func durationFormName(_ form: GesSchemaDurationForm) -> String {
        switch form {
        case .exact: "exact"
        case .calendar: "calendar"
        case .full: "full"
        }
    }

    private static func kind(_ kind: GesLayoutKind) -> String {
        switch kind {
        case .boolean: "boolean"
        case .integer: "integer"
        case .quantized: "quantized"
        case .float: "float"
        case .tag: "tag"
        case .flags: "flags"
        case .text: "text"
        case .bytes: "bytes"
        case .list: "list"
        case .point: "point"
        case .vector: "vector"
        case .box: "box"
        case .disc: "disc"
        case .schema: "schema"
        case .union: "union"
        case .handle: "handle"
        case .handleMap: "handleMap"
        case .nothing: "nothing"
        case .temporal: "temporal"
        case .failure: "failure"
        }
    }

    static func hex(_ value: UInt64) -> String {
        let digits = String(value, radix: 16)
        return String(repeating: "0", count: 16 - digits.count) + digits
    }

    private static func bits(_ value: Double) -> String { "0x" + hex(value.bitPattern) }

    // Writes members in call order: every member or element on its own line, a container closing on its own line.
    struct Writer {
        var text = ""
        private var filled: [Bool] = []

        // Whether handles name the projection they read through, as they do where a network lists its stores.
        var handleProjections = false

        // An object as the whole document or as an array element.
        mutating func beginObject() {
            if !filled.isEmpty { item() }
            open("{")
        }

        // An object as the value of the member just started with key.
        mutating func beginValueObject() { open("{") }

        mutating func endObject() { close("}") }

        mutating func beginArray(_ key: String) {
            self.key(key)
            open("[")
        }

        mutating func endArray() { close("]") }

        // A member whose value is the object that follows.
        mutating func key(_ key: String) {
            item()
            quote(key)
            text += ": "
        }

        mutating func string(_ key: String, _ value: String) {
            self.key(key)
            quote(value)
        }

        mutating func number(_ key: String, _ value: Int64) {
            self.key(key)
            text += String(value)
        }

        mutating func unsigned(_ key: String, _ value: UInt64) {
            self.key(key)
            text += String(value)
        }

        mutating func null(_ key: String) {
            self.key(key)
            text += "null"
        }

        mutating func boolean(_ key: String, _ value: Bool) {
            self.key(key)
            text += value ? "true" : "false"
        }

        mutating func strings(_ key: String, _ values: [String]) {
            self.key(key)
            open("[")
            for value in values {
                item()
                quote(value)
            }
            close("]")
        }

        // Starts a member or element on its own line, after a comma unless it is the first.
        private mutating func item() {
            if filled[filled.count - 1] { text += "," }
            filled[filled.count - 1] = true
            text += "\n" + String(repeating: " ", count: filled.count * 2)
        }

        private mutating func open(_ bracket: String) {
            text += bracket
            filled.append(false)
        }

        private mutating func close(_ bracket: String) {
            if filled.removeLast() { text += "\n" + String(repeating: " ", count: filled.count * 2) }
            text += bracket
        }

        // Escapes like the C# port, which works on UTF-16 code units: only quotes, backslashes and control characters.
        private mutating func quote(_ value: String) {
            text += "\""
            for scalar in value.unicodeScalars {
                switch scalar {
                case "\"": text += "\\\""
                case "\\": text += "\\\\"
                case _ where scalar.value < 0x20:
                    let digits = String(scalar.value, radix: 16)
                    text += "\\u" + String(repeating: "0", count: 4 - digits.count) + digits
                default: text.unicodeScalars.append(scalar)
                }
            }
            text += "\""
        }
    }
}
