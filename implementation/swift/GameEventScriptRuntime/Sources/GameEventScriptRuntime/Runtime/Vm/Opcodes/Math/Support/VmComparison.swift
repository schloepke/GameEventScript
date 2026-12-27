// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

enum GesComparison {
    static func near(_ a: Double, _ b: Double) -> Bool {
        if a.isNaN || b.isNaN { return false }
        if a == b { return true }
        if !a.isFinite || !b.isFinite { return false }

        func ordered(_ x: Double) -> UInt64 {
            let bits = x.bitPattern
            return bits & (1 << 63) != 0 ? ~bits &+ 1 : bits | (1 << 63)
        }

        let left = ordered(a)
        let right = ordered(b)
        return (left > right ? left - right : right - left) <= 2
    }

    static func equal(_ a: GesValue, _ b: GesValue) -> Bool {
        if a.isNothing || b.isNothing { return false }
        if a.kind == .integer && b.kind == .integer { return a.unit == b.unit && a.integerValue == b.integerValue }
        if a.kind == .tag && b.kind == .tag { return a.equalsTag(b) }
        if a.numericOnly && b.numericOnly { return a.unit == b.unit && near(a.asNumber, b.asNumber) }
        if let av = a.spatialValue, let bv = b.spatialValue { return a.kind == b.kind && a.unit == b.unit && near(av.x, bv.x) && near(av.y, bv.y) && near(av.z, bv.z) }
        if a.kind == .dice && b.kind == .dice || a.kind == .dice && b.kind == .integer || b.kind == .dice && a.kind == .integer { return !a.hasUnit && !b.hasUnit && a.asInteger == b.asInteger }
        if a.kind == .dice && b.isNumeric || b.kind == .dice && a.isNumeric { return !a.hasUnit && !b.hasUnit && near(a.asNumber, b.asNumber) }
        if let av = a.floatRangeValue, let bv = b.floatRangeValue { return near(av.from, bv.from) && near(av.to, bv.to) && near(av.step, bv.step) }
        // Shapes of the geometry library are data; another external value equals none (specs/Semantics/Determinism.md#equality).
        if a.kind == .external || b.kind == .external { return a == b && a.externalValue.map(GesExternalStorage.isGeometry) == true }
        if a.isNumeric && b.isNumeric && a.kind != b.kind { return near(a.asNumber, b.asNumber) }
        return a == b
    }

    static func order(_ a: GesValue, _ b: GesValue) -> Int? {
        if a.isNothing || b.isNothing { return nil }
        if a.isNumeric && b.isNumeric {
            if a.unit != b.unit { return nil }
            // Two integers compare exactly, as the comparison operators do.
            if a.kind == .integer, b.kind == .integer, let av = a.integerValue, let bv = b.integerValue { return av < bv ? -1 : av > bv ? 1 : 0 }
            return a.asNumber < b.asNumber ? -1 : a.asNumber > b.asNumber ? 1 : 0
        }
        let left = rank(a.kind)
        let right = rank(b.kind)
        if left != right { return left < right ? -1 : 1 }
        // Date and time values by kind, then count; Durations by months, days, milliseconds (specs/Semantics/Determinism.md#date-and-time-values).
        if a.isTemporalValue { return GesTemporalOperations.sortCompare(a, b) }
        if a.kind == .text || a.kind == .tag { return a.compareText(b) }
        if let av = a.spatialValue, let bv = b.spatialValue {
            if a.unit != b.unit { return nil }
            for (x, y) in [(av.x, bv.x), (av.y, bv.y), (av.z, bv.z)] { if x != y { return x < y ? -1 : 1 } }
        }
        if let av = a.bytesValue, let bv = b.bytesValue { return av == bv ? 0 : av.lexicographicallyPrecedes(bv) ? -1 : 1 }
        if let av = a.handleValue, let bv = b.handleValue { return GesHandle.compare(av, bv).signum() }
        // Type values order by their canonical text, compared by Unicode scalars.
        if let av = a.typeReference, let bv = b.typeReference { return GesText.scalarEqual(av.text, bv.text) ? 0 : GesText.scalarLess(av.text, bv.text) ? -1 : 1 }
        // Handler sets order by their canonical text, compared by Unicode scalars.
        if let av = a.handlerSetPayload, let bv = b.handlerSetPayload { return GesHandlerSetValue.compare(av, bv) }
        return 0
    }

    static func extreme(_ a: GesValue, _ b: GesValue, maximum: Bool) -> GesValue {
        if a.isNothing || b.isNothing { return .nothing }
        // Date and time values take part only within one ordered type (specs/Semantics/Time.md#comparison).
        if a.isTemporalValue || b.isTemporalValue {
            guard let order = GesTemporalOperations.compare(a, b) else { return .nothing }
            return (maximum ? order < 0 : order > 0) ? b : a
        }
        let comparison: Int
        if (a.numericOnly || a.kind == .boolean) && (b.numericOnly || b.kind == .boolean) {
            if a.unit != b.unit { return .nothing }
            if let av = a.integerValue, let bv = b.integerValue { comparison = av < bv ? -1 : av > bv ? 1 : 0 } else { comparison = a.asNumber < b.asNumber ? -1 : a.asNumber > b.asNumber ? 1 : 0 }
        } else if rank(a.kind) != rank(b.kind) {
            comparison = rank(a.kind) < rank(b.kind) ? -1 : 1
        } else if a.spatialValue != nil && a.kind == b.kind && a.unit != b.unit {
            comparison = a.unit.unitID < b.unit.unitID ? -1 : 1
        } else if a.kind == .dice && b.kind == .dice {
            comparison = 0
        } else if a.kind != b.kind {
            func kindRank(_ value: GesValue) -> Int {
                switch value.kind {
                case .integerRange, .floatRange: 10
                case .type: 19
                case .handlerSet: 20
                case .series: 49
                case .record, .external: 255
                default: 0
                }
            }

            comparison = kindRank(a) < kindRank(b) ? -1 : kindRank(a) > kindRank(b) ? 1 : 0
        } else {
            comparison = order(a, b) ?? 0
        }
        return (maximum ? comparison < 0 : comparison > 0) ? b : a
    }

    static func sorted(_ values: [GesValue], keys: [GesValue]? = nil, descending: Bool = false) -> [GesValue]? {
        // Every pair is comparable and order() reduces to comparing these keys, so a stable O(n log n) sort yields
        // exactly the insertion-sort result below.
        switch numericSortKeys(keys ?? values) {
        case .binary64(let numbers):
            let positions = numbers.indices.sorted { left, right in
                if numbers[left] != numbers[right] { return descending ? numbers[left] > numbers[right] : numbers[left] < numbers[right] }
                return left < right
            }
            return positions.map { values[$0] }
        case .int64(let numbers):
            let positions = numbers.indices.sorted { left, right in
                if numbers[left] != numbers[right] { return descending ? numbers[left] > numbers[right] : numbers[left] < numbers[right] }
                return left < right
            }
            return positions.map { values[$0] }
        case nil: break
        }
        var result = values
        var keys = keys ?? values
        // Stable insertion ordering matches the portable incomparable-key rules.
        for index in result.indices.dropFirst() {
            let value = result[index]
            let key = keys[index]
            var cursor = index
            while cursor > 0 {
                guard let comparison = order(keys[cursor - 1], key) else { return nil }
                if descending ? comparison >= 0 : comparison <= 0 { break }
                result[cursor] = result[cursor - 1]
                keys[cursor] = keys[cursor - 1]
                cursor -= 1
            }
            result[cursor] = value
            keys[cursor] = key
        }
        return result
    }

    private enum NumericSortKeys {
        case binary64([Double])
        case int64([Int64])
    }

    // Sort keys when all keys are numeric with one unit and none is NaN, the case order() never rejects: Int64 keys
    // when all are integers, otherwise binary64 keys, which are exact while every integer stays within ±2^53. Mixed
    // keys with a larger integer use the insertion sort, as SortNumeric of C#.
    private static func numericSortKeys(_ keys: [GesValue]) -> NumericSortKeys? {
        guard let unit = keys.first?.unit else { return .binary64([]) }
        let exactLimit: Int64 = 1 << 53
        var numbers: [Double] = []
        numbers.reserveCapacity(keys.count)
        var integers = true
        var large = false
        for key in keys {
            guard key.isNumeric, key.unit == unit else { return nil }
            if key.kind == .integer, let value = key.integerValue {
                if value > exactLimit || value < -exactLimit { large = true }
            } else {
                integers = false
                if key.asNumber.isNaN { return nil }
            }
            numbers.append(key.asNumber)
        }
        if !large { return .binary64(numbers) }
        return integers ? .int64(keys.map { $0.integerValue! }) : nil
    }

    private static func rank(_ kind: GesValueKind) -> Int {
        switch kind {
        case .integer, .float, .percentage: 1
        case .text: 2
        case .tag: 3
        case .vector: 4
        case .point: 5
        case .boolean: 6
        case .message: 9
        case .handler: 10
        case .list: 11
        case .map: 12
        case .dice: 13
        case .bytes: 14
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration: 15
        default: 8
        }
    }
}
