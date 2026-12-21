// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

enum GesSelectionOrder {
    static func compare(_ a: GesValue, _ b: GesValue) -> Int {
        func unit(_ value: GesQuantityUnit) -> Int { Int(value.unitID) }

        func rank(_ value: GesValue) -> Int {
            if value.isNumeric { return 1 }
            switch value.kind {
            case .nothing: return 0
            case .tag: return 1
            case .text: return 2
            case .vector: return 4
            case .point: return 5
            case .series: return 7
            case .message: return 9
            case .handler: return 10
            case .list: return 11
            case .map, .record, .external: return 12
            case .bytes: return 14
            case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration: return 15
            default: return 8
            }
        }

        if a.isNumeric && b.isNumeric {
            if a.unit != b.unit { return unit(a.unit) < unit(b.unit) ? -1 : 1 }
            // Two integers compare exactly, as the comparison operators do.
            if a.kind == .integer, b.kind == .integer, let av = a.integerValue, let bv = b.integerValue { return av < bv ? -1 : av > bv ? 1 : 0 }
            return a.asNumber < b.asNumber ? -1 : a.asNumber > b.asNumber ? 1 : 0
        }
        if rank(a) != rank(b) { return rank(a) < rank(b) ? -1 : 1 }
        // Date and time values by kind, then count; Durations by months, days, milliseconds (specs/Semantics/Determinism.md#date-and-time-values).
        if a.isTemporalValue { return GesTemporalOperations.sortCompare(a, b) }

        // Selection has its own same-rank kind order; sort's heterogeneous
        // ranks would reverse Boolean/Tag and Map/Record pairs here.
        func tieRank(_ value: GesValue) -> Int {
            switch value.kind {
            case .tag, .record, .external: 1
            case .dice: 2
            default: 0
            }
        }

        if tieRank(a) != tieRank(b) { return tieRank(a) < tieRank(b) ? -1 : 1 }
        // A type value or handler set orders against the other kinds of its rank by kind identifier, as in C#.
        if a.kind != b.kind && (a.kind == .type || a.kind == .handlerSet || b.kind == .type || b.kind == .handlerSet) { return a.valueKind.rawValue < b.valueKind.rawValue ? -1 : 1 }
        if a.spatialValue != nil && a.kind == b.kind && a.unit != b.unit { return unit(a.unit) < unit(b.unit) ? -1 : 1 }
        return GesComparison.order(a, b) ?? 0
    }
}
