// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The kind of a constant; each name is the source type name that the inference gives a literal.
@_spi(Syntax) public enum GesConstantKind: Sendable {
    case nothing
    case boolean
    case integer
    case float
    case percentage
    case text
    case tag
    case list
    case map
    case instant
    case dateTime
    case date
    case time
    case yearWeek
    case yearMonth
    case duration
}

/// The value of a constant expression, which the source alone gives. Numbers are normalized as values of the runtime are: an integral number
/// that fits is an exact integer, NaN is nothing and an infinite percentage a number.
@_spi(Syntax) public struct GesConstant: Sendable {
    private enum Storage: Sendable {
        case nothing
        case boolean(Bool)
        case integer(Int64, GesQuantityUnit)
        case float(Double, GesQuantityUnit)
        case percentage(Double)
        case text(String)
        case tag(String)
        case list([GesConstant])
        case map([Entry])
        // The count of a date or time kind other than a Duration, as GesCalendar counts it.
        case temporal(GesConstantKind, Int64)
        case duration(months: Int32, days: Int32, milliseconds: Int64)
    }

    /// A key of a Map with its value.
    @_spi(Syntax) public typealias Entry = (key: String, value: GesConstant)

    private let storage: Storage

    private init(_ storage: Storage) { self.storage = storage }

    @_spi(Syntax) public static let nothing = GesConstant(.nothing)

    @_spi(Syntax) public static func boolean(_ value: Bool) -> GesConstant { .init(.boolean(value)) }

    @_spi(Syntax) public static func integer(_ value: Int64, unit: GesQuantityUnit = .none) -> GesConstant { .init(.integer(value, unit)) }

    @_spi(Syntax) public static func float(_ value: Double, unit: GesQuantityUnit = .none) -> GesConstant {
        if value.isNaN { return .nothing }
        if let integer = GesNumber.exactInteger(value) { return .integer(integer, unit: unit) }
        return .init(.float(value, unit))
    }

    @_spi(Syntax) public static func percentage(_ ratio: Double) -> GesConstant {
        if ratio.isNaN { return .nothing }
        return .init(ratio.isInfinite ? .float(ratio, .none) : .percentage(GesNumber.canonicalZero(ratio)))
    }

    @_spi(Syntax) public static func text(_ value: String) -> GesConstant { .init(.text(value)) }

    @_spi(Syntax) public static func tag(_ name: String) -> GesConstant { .init(.tag(name)) }

    @_spi(Syntax) public static func list(_ items: [GesConstant]) -> GesConstant { .init(.list(items)) }

    /// A Map in the order of its keys, with the last value of a repeated one.
    @_spi(Syntax) public static func map(_ entries: [Entry]) -> GesConstant {
        var sorted: [Entry] = []
        for index in entries.indices.sorted(by: {
            let order = GesText.scalarCompare(entries[$0].key, entries[$1].key)
            return order != 0 ? order < 0 : $0 < $1
        }) {
            if let last = sorted.last, GesText.scalarEqual(last.key, entries[index].key) { sorted.removeLast() }
            sorted.append(entries[index])
        }
        return .init(.map(sorted))
    }

    /// A value of a date or time kind other than a Duration; nothing without a count.
    @_spi(Syntax) public static func temporal(_ kind: GesConstantKind, _ count: Int64?) -> GesConstant { count.map { .init(.temporal(kind, $0)) } ?? .nothing }

    /// A Duration, whose parts lie within the bounds of GesCalendar.
    @_spi(Syntax) public static func duration(months: Int64, days: Int64, milliseconds: Int64) -> GesConstant {
        .init(.duration(months: Int32(months), days: Int32(days), milliseconds: milliseconds))
    }

    @_spi(Syntax) public var kind: GesConstantKind {
        switch storage {
        case .nothing: .nothing
        case .boolean: .boolean
        case .integer: .integer
        case .float: .float
        case .percentage: .percentage
        case .text: .text
        case .tag: .tag
        case .list: .list
        case .map: .map
        case .temporal(let kind, _): kind
        case .duration: .duration
        }
    }

    @_spi(Syntax) public var unit: GesQuantityUnit {
        switch storage {
        case .integer(_, let unit), .float(_, let unit): unit
        default: .none
        }
    }

    @_spi(Syntax) public var hasUnit: Bool { unit != .none }

    @_spi(Syntax) public var isNumeric: Bool { kind == .integer || kind == .float || kind == .percentage }

    @_spi(Syntax) public var isNothing: Bool { kind == .nothing }

    /// What `has value` says: everything but nothing and an empty text, List or Map.
    @_spi(Syntax) public var hasValue: Bool {
        switch storage {
        case .nothing: false
        case .text(let value): !value.isEmpty
        case .list(let items): !items.isEmpty
        case .map(let entries): !entries.isEmpty
        default: true
        }
    }

    @_spi(Syntax) public var isTrue: Bool {
        switch storage {
        case .boolean(let value): value
        case .integer(let value, _): value != 0
        case .float(let value, _), .percentage(let value): value != 0
        case .text(let value): value.utf8.count == 1 && value.utf8.first == UInt8(ascii: "1") || value.utf8.count == 4 && value.utf8.elementsEqual("true".utf8) { $0 | 0x20 == $1 }
        default: false
        }
    }

    /// The exact integer; nil for every other kind.
    @_spi(Syntax) public var integerValue: Int64? {
        if case .integer(let value, _) = storage { return value }
        return nil
    }

    /// The number, the ratio of a percentage or 1 and 0 of a Boolean; NaN of every other kind.
    @_spi(Syntax) public var number: Double {
        switch storage {
        case .integer(let value, _): Double(value)
        case .float(let value, _), .percentage(let value): value
        case .boolean(let value): value ? 1 : 0
        default: .nan
        }
    }

    /// The characters of a text or the name of a tag; nil for every other kind.
    @_spi(Syntax) public var textValue: String? {
        switch storage {
        case .text(let value), .tag(let value): value
        default: nil
        }
    }

    /// The elements of a List; nil for every other kind.
    @_spi(Syntax) public var items: [GesConstant]? {
        if case .list(let items) = storage { return items }
        return nil
    }

    /// The entries of a Map in the order of their keys; nil for every other kind.
    @_spi(Syntax) public var entries: [Entry]? {
        if case .map(let entries) = storage { return entries }
        return nil
    }

    /// The count of a date or time value other than a Duration; nil for every other kind.
    @_spi(Syntax) public var temporalCount: Int64? {
        if case .temporal(_, let count) = storage { return count }
        return nil
    }

    /// The parts of a Duration; nil for every other kind.
    @_spi(Syntax) public var durationParts: GesTemporalText.DurationParts? {
        if case .duration(let months, let days, let milliseconds) = storage { return (Int64(months), Int64(days), milliseconds) }
        return nil
    }
}
