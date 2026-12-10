// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The namespace a type reference names.
@_spi(Syntax) public enum GesTypeReferenceCategory: UInt8, Sendable {
    case builtIn
    case custom
    case handle
}

/// One type reference as a type value writes it: `:Number`, `:Quantity(m)`, `:Unit`, `@Drone` or `@Drone(:View)`.
@_spi(Syntax) public struct GesTypeReferenceParts: Sendable, Hashable {
    @_spi(Syntax) public let category: GesTypeReferenceCategory
    /// The type name without `:` or `@`, such as `Number`, `Quantity`, `Unit` or `Drone`.
    @_spi(Syntax) public let name: String
    /// The unit of `:Quantity(unit)`, never none: `:Quantity(none)` reads as `:Number`.
    @_spi(Syntax) public let unit: GesQuantityUnit
    /// The projection of a handle type, such as `View` for `@Drone(:View)`.
    @_spi(Syntax) public let projection: String?

    /// The canonical text: built-in units use their canonical symbol, as in `:Quantity(m/s)`.
    @_spi(Syntax) public var text: String {
        switch category {
        case .handle: projection.map { "@" + name + "(:" + $0 + ")" } ?? "@" + name
        default: name == "Quantity" ? ":Quantity(" + unit.suffix + ")" : ":" + name
        }
    }
}

/// Reads the text of a type reference, shared by `parse`, documents and the Runtime's type values.
@_spi(Syntax) public enum GesTypeReferenceText {
    private static let builtInNames: Set<String> = ["Boolean", "Number", "Percentage", "Quantity", "Vector", "Point", "Series", "Range", "Message", "Handler", "HandlerSet", "Tag", "Text", "List", "Map", "Dice", "Bytes", "Type"]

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
    /// when none starts there.
    @_spi(Syntax) public static func read(_ bytes: [UInt8], _ position: inout Int) -> GesTypeReferenceParts? {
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

    private static func readName(_ bytes: [UInt8], _ position: inout Int) -> String? {
        let start = position
        while position < bytes.count && (GesNames.alnum(bytes[position]) || bytes[position] == 95) { position += 1 }
        return position == start ? nil : String(decoding: bytes[start..<position], as: UTF8.self)
    }
}
