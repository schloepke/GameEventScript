// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The form of an id of several values (specs/Schemas.md#ids-of-several-values): a List that is a set, or the fields of a
/// record. Such an id is a Text everywhere, the canonical JSON of its value; only its type knows the form, converts between
/// the two and refuses every other spelling.
@_spi(Syntax) public final class GesIdForm: Sendable {
    /// The longest canonical text an id may have, in UTF-8 bytes.
    @_spi(Syntax) public static let largestLength: Int64 = 4096

    // A length beyond every limit, at which sums and products stop growing.
    private static let unbounded: Int64 = 1_000_000_000_000_000

    /// The schema whose record the id is, or empty for a set.
    @_spi(Syntax) public let recordName: String
    /// `set n type` or `record { field ; field }`, as the handle's canonical form writes it.
    let canonical: String
    /// The longest canonical text in UTF-8 bytes, which takes the place of a Text id's `max`.
    @_spi(Syntax) public let maxLength: Int64

    // The bound layout of the value: the List and its element, or the fields of the record.
    @_spi(Syntax) public let nodes: [GesSchemaNode]
    @_spi(Syntax) public let infos: [GesSchemaNodeInfo]

    // The field names of a record as the text writes them, `"name":`, and the tags of each node; names are empty for a set.
    private let names: [[UInt8]]
    private let tags: [[[UInt8]]]

    init(_ recordName: String, _ nodes: [GesSchemaNode], _ infos: [GesSchemaNodeInfo], _ canonical: String) {
        self.recordName = recordName
        self.nodes = nodes
        self.infos = infos
        self.canonical = canonical
        let names = recordName.isEmpty ? [] : infos.map { Array(("\"" + $0.name + "\":").utf8) }
        self.names = names
        tags = infos.map { info in info.tags.map { Array($0.utf8) } }
        if recordName.isEmpty {
            maxLength = Self.longest(nodes, infos, 0)
            return
        }
        var longest: Int64 = 2
        var index = 0
        while index < nodes.count {
            longest = min(Self.unbounded, longest + (index > 0 ? 1 : 0) + Int64(names[index].count) + Self.longest(nodes, infos, index))
            index = nodes[index].next
        }
        maxLength = longest
    }

    @_spi(Syntax) public var isSet: Bool { recordName.isEmpty }

    /// Why a resolved type is no id of several values, naming the field; nil when it is one.
    static func refusal(_ type: GesResolvedType) -> String? {
        if type.kind == .list { return listRefusal(type).map { "the List " + $0 } }
        guard type.kind == .reference, let record = type.reference else { return "it is neither a List nor a schema" }
        if record.isAbstract { return "':\(record.name)' is abstract" }
        if record.isProjection { return "':\(record.name)' is a projection" }
        if let computed = record.computed.first { return "':\(record.name)' has the computed field '\(computed.name)'" }
        if record.fields.isEmpty { return "':\(record.name)' has no field" }
        for field in record.fields {
            let reason: String?
            if field.marker == .key {
                reason = "is a key"
            } else if field.alternatives.count != 1 {
                reason = "is a union"
            } else {
                switch field.alternatives[0].kind {
                case .list: reason = listRefusal(field.alternatives[0])
                case .boolean: reason = nil
                default: reason = scalarRefusal(field.alternatives[0])
                }
            }
            if let reason { return "'\(field.name)' of ':\(record.name)' \(reason)" }
        }
        return nil
    }

    private static func listRefusal(_ type: GesResolvedType) -> String? {
        if type.anchor != .none { return "depends on another field" }
        if type.exact { return "has a fixed count, but a List in an id is a set" }
        if type.depth > 0 { return "has a depth" }
        if type.max == nil { return "has no max" }
        guard let element = type.element, element.count == 1 else { return "holds no single scalar type" }
        return scalarRefusal(element[0]).map { "holds an element that " + $0 }
    }

    private static func scalarRefusal(_ type: GesResolvedType) -> String? {
        if type.anchor != .none { return "depends on another field" }
        switch type.kind {
        case .text: return type.max == nil ? "has no max" : nil
        case .tag: return type.tags == nil ? "names no tags" : nil
        case .number, .percentage, .quantity:
            let constraints = type.constraints
            if constraints.wrapping { return "wraps" }
            if constraints.delta != nil { return "has delta within" }
            guard let lower = constraints.lower, let upper = constraints.upper else { return "has no range" }
            if lower.isParameter || upper.isParameter { return "has a bound that is a parameter" }
            return !constraints.integer && constraints.step == nil ? "has neither integer nor a step" : nil
        default: return "is no Text, Tag, Number, Percentage or Quantity"
        }
    }

    // The longest text of a node. It is part of the contract, since the count of a Text on the wire follows from it.
    private static func longest(_ nodes: [GesSchemaNode], _ infos: [GesSchemaNodeInfo], _ index: Int) -> Int64 {
        let node = nodes[index]
        switch node.kind {
        case .boolean: return 5
        case .text: return 2 + times(6, node.maxCount)
        case .tag: return 2 + Int64(infos[index].tags.map(\.utf8.count).max() ?? 0)
        case .list: return min(unbounded, 1 + times(node.maxCount, longest(nodes, infos, index + 1) + 1))
        case .integer:
            let upper = Int64(bitPattern: UInt64(bitPattern: node.lower) &+ node.maxIndex)
            return max(wholeLength(node.lower), wholeLength(upper))
        default:
            // The longer bound without its fraction, and `.` with the step's fractional digits.
            var digits: Int64 = 0
            var power = Int64(node.sBinary)
            while power > 1 {
                power /= 10
                digits += 1
            }
            let whole = max(stepLength(node.lowerValue), stepLength(node.upperValue))
            return whole + (digits > 0 ? 1 + digits : 0)
        }
    }

    private static func wholeLength(_ value: Int64) -> Int64 { Int64(String(value).utf8.count) }

    // The length of a value's whole part with the sign the value has.
    private static func stepLength(_ value: Double) -> Int64 { wholeLength(Int64(value.magnitude)) + (value < 0 ? 1 : 0) }

    private static func times(_ count: Int64, _ length: Int64) -> Int64 { count > unbounded / length ? unbounded : count * length }

    /// Whether a Text is the canonical text of a value of the form.
    @_spi(Syntax) public func accepts(_ text: String) -> Bool {
        var text = text
        return text.withUTF8 { accepts(UnsafeRawBufferPointer($0)) }
    }

    /// The same for UTF-8 that the caller has checked: one pass over the bytes without building the value.
    @_spi(Syntax) public func accepts(_ text: UnsafeRawBufferPointer) -> Bool {
        if Int64(text.count) > maxLength { return false }
        var at = 0
        return (isSet ? acceptsSet(0, text, &at) : acceptsRecord(text, &at)) && at == text.count
    }

    private func acceptsRecord(_ text: UnsafeRawBufferPointer, _ at: inout Int) -> Bool {
        if !Self.take(text, &at, 123) { return false }
        var first = true
        var index = 0
        while index < nodes.count {
            var start = at
            if (first || Self.take(text, &start, 44)) && Self.starts(text, start, names[index]) {
                at = start + names[index].count
                first = false
                var order: UInt64 = 0
                let accepted = nodes[index].kind == .list ? acceptsSet(index, text, &at) : acceptsScalar(index, text, &at, &order)
                if !accepted { return false }
            } else if !nodes[index].optional {
                return false
            }
            index = nodes[index].next
        }
        return Self.take(text, &at, 125)
    }

    // Each element lies above the one before it, so none repeats.
    private func acceptsSet(_ index: Int, _ text: UnsafeRawBufferPointer, _ at: inout Int) -> Bool {
        if !Self.take(text, &at, 91) { return false }
        if Self.take(text, &at, 93) { return true }
        let ordersText = nodes[index + 1].kind == .text || nodes[index + 1].kind == .tag
        var count: Int64 = 0
        var previous = 0
        var previousOrder: UInt64 = 0
        repeat {
            let start = at
            var order: UInt64 = 0
            count += 1
            if count > nodes[index].maxCount || !acceptsScalar(index + 1, text, &at, &order) { return false }
            if count > 1 && (ordersText ? !Self.ascends(text, previous, start) : order <= previousOrder) { return false }
            previous = start
            previousOrder = order
        } while Self.take(text, &at, 44)
        return Self.take(text, &at, 93)
    }

    // A scalar in its one spelling; `order` orders the numbers of a set.
    private func acceptsScalar(_ index: Int, _ text: UnsafeRawBufferPointer, _ at: inout Int, _ order: inout UInt64) -> Bool {
        let node = nodes[index]
        let start = at
        var length: Int64 = 0
        switch node.kind {
        case .boolean:
            let word = Self.starts(text, at, "true") ? 4 : Self.starts(text, at, "false") ? 5 : 0
            at += word
            return word > 0
        case .tag:
            if !Self.skipString(text, &at, &length) { return false }
            for tag in tags[index] where tag.count == at - start - 2 && Self.starts(text, start + 1, tag) { return true }
            return false
        case .text:
            return Self.skipString(text, &at, &length) && length <= node.maxCount
        default:
            while at < text.count, text[at] != 44, text[at] != 93, text[at] != 125 { at += 1 }
            if at == start || at - start > GesNumber.longestFloat { return false }
            let written = UnsafeRawBufferPointer(rebasing: text[start..<at])
            let digits = String(decoding: written, as: UTF8.self)
            if node.kind == .integer {
                guard let whole = Int64(digits), Self.inRange(node, whole) else { return false }
                order = UInt64(bitPattern: whole) &- UInt64(bitPattern: node.lower)
                return Self.same(written, String(whole))
            }
            guard let number = Double(digits), Self.inRange(node, number) else { return false }
            order = Self.index(node, number)
            return GesNumber.writesAs(Self.value(node, order), written)
        }
    }

    private static func take(_ text: UnsafeRawBufferPointer, _ at: inout Int, _ expected: UInt8) -> Bool {
        if at >= text.count || text[at] != expected { return false }
        at += 1
        return true
    }

    private static func starts(_ text: UnsafeRawBufferPointer, _ at: Int, _ prefix: [UInt8]) -> Bool {
        if text.count - at < prefix.count { return false }
        for index in 0..<prefix.count where text[at + index] != prefix[index] { return false }
        return true
    }

    private static func starts(_ text: UnsafeRawBufferPointer, _ at: Int, _ prefix: StaticString) -> Bool {
        if text.count - at < prefix.utf8CodeUnitCount { return false }
        for index in 0..<prefix.utf8CodeUnitCount where text[at + index] != prefix.utf8Start[index] { return false }
        return true
    }

    private static func same(_ text: UnsafeRawBufferPointer, _ other: String) -> Bool { text.elementsEqual(other.utf8) }

    // Passes a string that escapes exactly what GesJson does, and counts the bytes of its Text.
    private static func skipString(_ text: UnsafeRawBufferPointer, _ at: inout Int, _ length: inout Int64) -> Bool {
        length = 0
        if !take(text, &at, 34) { return false }
        while at < text.count {
            if text[at] == 34 {
                at += 1
                return true
            }
            if text[at] < 0x20 || text[at] == 92 && !isEscape(text, at) { return false }
            _ = next(text, &at)
            length += 1
        }
        return false
    }

    // `\"`, `\\`, or `\u00` with two lowercase hex digits below 20.
    private static func isEscape(_ text: UnsafeRawBufferPointer, _ at: Int) -> Bool {
        if text.count - at < 2 { return false }
        if text[at + 1] == 34 || text[at + 1] == 92 { return true }
        if text.count - at < 6 || text[at + 1] != 117 || text[at + 2] != 48 || text[at + 3] != 48 { return false }
        return (48...49).contains(text[at + 4]) && ((48...57).contains(text[at + 5]) || (97...102).contains(text[at + 5]))
    }

    // The next byte of a string's Text, an escape as the character it stands for.
    private static func next(_ text: UnsafeRawBufferPointer, _ at: inout Int) -> UInt8 {
        let value = text[at]
        at += 1
        if value != 92 { return value }
        let escaped = text[at]
        at += 1
        if escaped != 117 { return escaped }
        at += 4
        let low = text[at - 1]
        return (text[at - 2] - 48) << 4 | (low <= 57 ? low - 48 : low - 87)
    }

    // Whether the string at `second` lies above the one at `first`, both already accepted. UTF-8 bytes order like scalars, but
    // only once an escape is the character it stands for.
    private static func ascends(_ text: UnsafeRawBufferPointer, _ first: Int, _ second: Int) -> Bool {
        var first = first + 1
        var second = second + 1
        while text[second] != 34 {
            if text[first] == 34 { return true }
            let left = next(text, &first)
            let right = next(text, &second)
            if left != right { return left < right }
        }
        return false
    }

    @_spi(Syntax) public static func inRange(_ node: GesSchemaNode, _ value: Int64) -> Bool {
        value >= node.lower && UInt64(bitPattern: value) &- UInt64(bitPattern: node.lower) <= node.maxIndex
    }

    @_spi(Syntax) public static func inRange(_ node: GesSchemaNode, _ value: Double) -> Bool { value >= node.lowerValue && value <= node.upperValue }

    // The index of a number in the range, rounded to the step.
    @_spi(Syntax) public static func index(_ node: GesSchemaNode, _ value: Double) -> UInt64 {
        UInt64(bitPattern: GesQuantization.nearest(GesQuantization.quotient(value, node.sBinary, node.pBinary)) &- node.lower)
    }

    @_spi(Syntax) public static func value(_ node: GesSchemaNode, _ index: UInt64) -> Double { GesQuantization.value(index, lower: node.lower, numerator: node.p, tenPower: node.sBinary) }
}
