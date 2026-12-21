// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The namespace a type reference names.
@_spi(Syntax) public enum GesTypeReferenceCategory: UInt8, Sendable {
    case builtIn
    case custom
    case handle
    /// A List type of a type value's element, `:List(:Actor) max 3` (specs/Schemas.md#dependent-fields).
    case list
}

/// One type reference as a type value writes it: `:Number`, `:Quantity(m)`, `:Unit`, `@Drone`, `@Drone(:View)` or a List
/// type such as `:List(:Actor) max 3`.
@_spi(Syntax) public struct GesTypeReferenceParts: Sendable, Hashable {
    @_spi(Syntax) public let category: GesTypeReferenceCategory
    /// The type name without `:` or `@`, such as `Number`, `Quantity`, `Unit` or `Drone`.
    @_spi(Syntax) public let name: String
    /// The unit of `:Quantity(unit)`, never none: `:Quantity(none)` reads as `:Number`.
    @_spi(Syntax) public let unit: GesQuantityUnit
    /// The projection of a handle type, such as `View` for `@Drone(:View)`.
    @_spi(Syntax) public let projection: String?
    /// The bound of a List type, `max n` or with `exact` `exactly n`; nil without one.
    @_spi(Syntax) public let max: Int64?
    /// Whether a List type's bound is written `exactly n`.
    @_spi(Syntax) public let exact: Bool
    // The element of a List type, boxed in an array because a struct cannot hold itself.
    private let elements: [GesTypeReferenceParts]

    init(category: GesTypeReferenceCategory, name: String, unit: GesQuantityUnit, projection: String?) {
        self.category = category
        self.name = name
        self.unit = unit
        self.projection = projection
        max = nil
        exact = false
        elements = []
    }

    /// A List type of `element`, with at most or, `exact`, exactly `max` elements when a bound is written.
    init(element: GesTypeReferenceParts, max: Int64?, exact: Bool) {
        category = .list
        name = "List"
        unit = .none
        projection = nil
        self.max = max
        self.exact = exact
        elements = [element]
    }

    /// The element of a List type, otherwise nil.
    @_spi(Syntax) public var element: GesTypeReferenceParts? { elements.first }

    /// The canonical text: built-in units use their canonical symbol, as in `:Quantity(m/s)`; a List type writes its element
    /// without spaces inside the parentheses and its bound after one space each, as in `:List(:Actor) max 3`.
    @_spi(Syntax) public var text: String {
        switch category {
        case .handle: projection.map { "@" + name + "(:" + $0 + ")" } ?? "@" + name
        case .list: ":List(" + elements[0].text + ")" + (max.map { (exact ? " exactly " : " max ") + String($0) } ?? "")
        default: name == "Quantity" ? ":Quantity(" + unit.suffix + ")" : ":" + name
        }
    }
}

/// Reads the text of a type reference, shared by `parse`, documents and the Runtime's type values.
@_spi(Syntax) public enum GesTypeReferenceText {
    /// List types nest at most as deep as a schema's List types (specs/Schemas.md#source-errors, schema.cycle).
    @_spi(Syntax) public static let maximumListNesting = 32
    // A List type's bound is a positive whole number below 10^12, as a schema's maximum.
    private static let maximumBound: Int64 = 1_000_000_000_000
    private static let builtInNames: Set<String> = [
        "Boolean", "Number", "Percentage", "Quantity", "Vector", "Point", "Series", "Range", "Message", "Handler", "HandlerSet", "Tag", "Text", "List", "Map", "Dice", "Bytes", "Type", "Instant", "DateTime", "Date", "Time", "YearWeek", "YearMonth",
        "Duration",
    ]

    /// The built-in types a type value names; `:Quantity(unit)` takes its unit separately.
    @_spi(Syntax) public static func isBuiltInName(_ name: String) -> Bool { builtInNames.contains(name) }

    /// A custom type name: a record, schema or external type, never a built-in or form name such as `Nothing` or `Record`.
    @_spi(Syntax) public static func isCustomName(_ name: String) -> Bool { GesNames.type(name) && !isBuiltInName(name) && !GesLiteralForms.isBuiltinName(name) }

    /// Reads one complete reference.
    @_spi(Syntax) public static func parse(_ text: String) -> GesTypeReferenceParts? {
        let bytes = Array(text.utf8)
        var position = 0
        guard let parts = read(bytes, &position), position == bytes.count else { return nil }
        return parts
    }

    /// Reads a reference of UTF-8 `bytes` starting at `position` without surrounding whitespace and moves past it; nil
    /// when none starts there. A List type may hold spaces and tabs inside its parentheses and before and after `max` or
    /// `exactly`, never a line break.
    @_spi(Syntax) public static func read(_ bytes: [UInt8], _ position: inout Int) -> GesTypeReferenceParts? { read(bytes, &position, nesting: 0) }

    private static func read(_ bytes: [UInt8], _ position: inout Int, nesting: Int) -> GesTypeReferenceParts? {
        guard position < bytes.count else { return nil }
        let sigil = bytes[position]
        guard sigil == 58 || sigil == 64 else { return nil }
        var cursor = position + 1
        guard let name = readName(bytes, &cursor) else { return nil }
        if sigil == 64 {
            guard GesNames.type(name) else { return nil }
            var projection: String?
            if cursor < bytes.count && bytes[cursor] == 40 {
                var inner = cursor + 1
                guard inner < bytes.count, bytes[inner] == 58 else { return nil }
                inner += 1
                projection = readName(bytes, &inner)
                guard let projection, isCustomName(projection), inner < bytes.count, bytes[inner] == 41 else { return nil }
                cursor = inner + 1
            }
            position = cursor
            return GesTypeReferenceParts(category: .handle, name: name, unit: .none, projection: projection)
        }
        if name == "Quantity" { return quantity(bytes, &position, cursor) }
        if name == "List", cursor < bytes.count, bytes[cursor] == 40 {
            guard let list = list(bytes, &cursor, nesting) else { return nil }
            position = cursor
            return list
        }
        guard isBuiltInName(name) || isCustomName(name) else { return nil }
        position = cursor
        return GesTypeReferenceParts(category: isBuiltInName(name) ? .builtIn : .custom, name: name, unit: .none, projection: nil)
    }

    // The unit of `:Quantity(unit)` from its parenthesis at `cursor`; parentheses inside the unit nest.
    private static func quantity(_ bytes: [UInt8], _ position: inout Int, _ cursor: Int) -> GesTypeReferenceParts? {
        guard cursor < bytes.count, bytes[cursor] == 40 else { return nil }
        let unitStart = cursor + 1
        var depth = 0
        var end = unitStart
        while end < bytes.count {
            if bytes[end] == 40 {
                depth += 1
            } else if bytes[end] == 41 {
                if depth == 0 { break }
                depth -= 1
            }
            end += 1
        }
        guard end < bytes.count, let unit = GesQuantityUnit(quantityName: String(decoding: bytes[unitStart..<end], as: UTF8.self)) else { return nil }
        position = end + 1
        return unit == .none
            ? GesTypeReferenceParts(category: .builtIn, name: "Number", unit: .none, projection: nil)
            : GesTypeReferenceParts(category: .builtIn, name: "Quantity", unit: unit, projection: nil)
    }

    // A List type from its parenthesis at `cursor`: `(element)`, then optionally `max n` or `exactly n`; moves `cursor` past it.
    private static func list(_ bytes: [UInt8], _ cursor: inout Int, _ nesting: Int) -> GesTypeReferenceParts? {
        guard nesting < maximumListNesting else { return nil }
        var inner = skipInline(bytes, cursor + 1)
        guard let element = read(bytes, &inner, nesting: nesting + 1) else { return nil }
        inner = skipInline(bytes, inner)
        guard inner < bytes.count, bytes[inner] == 41 else { return nil }
        let end = inner + 1
        let keyword = skipInline(bytes, end)
        var word = keyword
        while word < bytes.count && (GesNames.lower(bytes[word]) || GesNames.upper(bytes[word])) { word += 1 }
        let bound = String(decoding: bytes[keyword..<word], as: UTF8.self)
        if keyword == end || (bound != "max" && bound != "exactly") || word < bytes.count && isNameByte(bytes[word]) {
            cursor = end
            return GesTypeReferenceParts(element: element, max: nil, exact: false)
        }
        let digits = skipInline(bytes, word)
        guard digits > word else { return nil }
        var last = digits
        var max: Int64 = 0
        while last < bytes.count && GesNames.digit(bytes[last]) {
            max = max * 10 + Int64(bytes[last] - 48)
            guard max < maximumBound else { return nil }
            last += 1
        }
        // A positive decimal integer without a leading zero that ends the reference.
        guard last > digits, bytes[digits] != 48, last == bytes.count || !isNameByte(bytes[last]) && bytes[last] != 46 else { return nil }
        cursor = last
        return GesTypeReferenceParts(element: element, max: max, exact: bound == "exactly")
    }

    private static func skipInline(_ bytes: [UInt8], _ position: Int) -> Int {
        var position = position
        while position < bytes.count && (bytes[position] == 32 || bytes[position] == 9) { position += 1 }
        return position
    }

    private static func isNameByte(_ byte: UInt8) -> Bool { GesNames.alnum(byte) || byte == 95 }

    private static func readName(_ bytes: [UInt8], _ position: inout Int) -> String? {
        let start = position
        while position < bytes.count && (GesNames.alnum(bytes[position]) || bytes[position] == 95) { position += 1 }
        return position == start ? nil : String(decoding: bytes[start..<position], as: UTF8.self)
    }
}
