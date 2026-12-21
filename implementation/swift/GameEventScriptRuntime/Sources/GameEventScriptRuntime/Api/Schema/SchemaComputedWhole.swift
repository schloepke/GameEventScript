// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

private typealias Code = GesSchemaDiagnostic

/// A closed range of whole numbers within Int64.
struct GesWholeRange {
    static let int64 = GesWholeRange(Int64.min, Int64.max)

    let lower: Int64
    let upper: Int64

    init(_ lower: Int64, _ upper: Int64) {
        self.lower = lower
        self.upper = upper
    }

    func union(_ other: GesWholeRange) -> GesWholeRange { GesWholeRange(min(lower, other.lower), max(upper, other.upper)) }
}

/// The proof behind a computed field written `integer` (specs/Schemas.md#computed-integers): every operation gives a whole
/// number within Int64 from the declared ranges of what it reads, so the virtual machine never leaves its exact Int64 values.
extension GesFileScope {
    /// The largest element count of a list without a literal max.
    private static let maximumCount = Int64(Int32.max)

    func checkWhole(_ field: GesResolvedComputed) throws { field.range = try whole(field.syntax.computed!, field.expression) }

    private func whole(_ syntax: GesSchemaExpressionSyntax, _ node: GesComputedNode) throws -> GesWholeRange {
        func child(_ index: Int) throws -> GesWholeRange { try whole(syntax.children[index], node.children[index]) }

        switch node.op {
        case .literal where node.literal.kind == .integer:
            return GesWholeRange(node.literal.integer, node.literal.integer)
        case .field where node.type == .number, .item where node.type == .number:
            return try wholeRead(syntax, node)
        case .negate:
            return try negated(syntax, try child(0))
        case .abs where node.children[0].type == .number:
            let value = try child(0)
            if value.lower >= 0 { return value }
            let opposite = try negated(syntax, value)
            return GesWholeRange(value.upper < 0 ? opposite.lower : 0, max(value.upper, opposite.upper))
        case .add where node.children[1].type == .number, .subtract where node.children[1].type == .number:
            let left = try child(0)
            let right = try child(1)
            let subtract = node.op == .subtract
            let lower = subtract ? left.lower.subtractingReportingOverflow(right.upper) : left.lower.addingReportingOverflow(right.lower)
            let upper = subtract ? left.upper.subtractingReportingOverflow(right.lower) : left.upper.addingReportingOverflow(right.upper)
            if lower.overflow || upper.overflow { throw leaves(syntax) }
            return GesWholeRange(lower.partialValue, upper.partialValue)
        case .multiply where node.children[0].type == .number && node.children[1].type == .number:
            return try product(syntax, try child(0), try child(1))
        case .choice:
            var range = try child(node.children.count - 1)
            for index in stride(from: 0, to: node.children.count - 1, by: 2) { range = range.union(try child(index)) }
            return range
        case .default:
            return try child(0).union(try child(1))
        case .min, .max:
            var range = try child(0)
            for index in 1..<node.children.count {
                let next = try child(index)
                range =
                    node.op == .min
                    ? GesWholeRange(min(range.lower, next.lower), min(range.upper, next.upper))
                    : GesWholeRange(max(range.lower, next.lower), max(range.upper, next.upper))
            }
            return range
        case .clamp:
            // The smaller bound is the lower one, so the result grows with the value and with both bounds.
            let value = try child(0)
            let first = try child(1)
            let second = try child(2)
            return GesWholeRange(
                max(min(first.lower, second.lower), min(value.lower, max(first.lower, second.lower))),
                max(min(first.upper, second.upper), min(value.upper, max(first.upper, second.upper)))
            )
        case .part where node.children[0].type.isTemporal:
            // A numeric part of a date or time value has the fixed range of its type.
            let range = GesSchemaTemporal.partRange(node.children[0].type, node.path[0])!
            return GesWholeRange(range.lower, range.upper)
        case .count, .pointCount:
            return GesWholeRange(0, node.children[0].stored?.max ?? Self.maximumCount)
        case .sum where node.type == .number:
            return try wholeSum(syntax, node)
        default:
            throw notWhole(syntax, "an integer takes whole literals, integer fields, counts, sums, parts of dates and times, + - *, abs, min, max, clamp, default and choices of them")
        }
    }

    private func wholeRead(_ syntax: GesSchemaExpressionSyntax, _ node: GesComputedNode) throws -> GesWholeRange {
        if let computed = node.computed {
            if !computed.isInteger { throw notWhole(syntax, "the computed field '\(computed.name)' is no integer") }
            return computed.range
        }
        let stored = node.stored!
        if !stored.constraints.integer { throw notWhole(syntax, node.path.last.map { "'\($0)' is no integer" } ?? "the element is no integer") }
        return Self.declaredRange(stored)
    }

    /// Every partial sum holds between no and all elements.
    private func wholeSum(_ syntax: GesSchemaExpressionSyntax, _ node: GesComputedNode) throws -> GesWholeRange {
        let list = node.children[0].stored!
        let element: GesWholeRange
        if node.children.count > 1 {
            element = try whole(syntax.children[1], node.children[1])
        } else {
            let type = list.element![0]
            if !type.constraints.integer { throw notWhole(syntax, "the elements are no integers") }
            element = Self.declaredRange(type)
        }
        return try product(syntax, GesWholeRange(0, list.max ?? Self.maximumCount), element)
    }

    /// The declared range of a stored integer: all of Int64 without one and where a bound is a parameter.
    private static func declaredRange(_ type: GesResolvedType) -> GesWholeRange {
        guard let lower = type.constraints.lower, let upper = type.constraints.upper, !lower.isParameter, !upper.isParameter,
            let from = exact(lower.value), let to = exact(upper.value)
        else { return .int64 }
        return GesWholeRange(from, to)
    }

    private func negated(_ syntax: GesSchemaExpressionSyntax, _ range: GesWholeRange) throws -> GesWholeRange {
        if range.lower == Int64.min { throw leaves(syntax) }
        return GesWholeRange(-range.upper, -range.lower)
    }

    private func product(_ syntax: GesSchemaExpressionSyntax, _ left: GesWholeRange, _ right: GesWholeRange) throws -> GesWholeRange {
        func corner(_ a: Int64, _ b: Int64) throws -> GesWholeRange {
            let (value, overflow) = a.multipliedReportingOverflow(by: b)
            if overflow { throw leaves(syntax) }
            return GesWholeRange(value, value)
        }

        let same = try corner(left.lower, right.lower).union(try corner(left.upper, right.upper))
        let crossed = try corner(left.lower, right.upper).union(try corner(left.upper, right.lower))
        return same.union(crossed)
    }

    private func leaves(_ syntax: GesSchemaExpressionSyntax) -> GesSchemaError {
        error(Code.invalidExpression, syntax.offset, "The result may leave Int64, which an integer does not; declare a range for what it reads.")
    }

    private func notWhole(_ syntax: GesSchemaExpressionSyntax, _ reason: String) -> GesSchemaError {
        error(Code.invalidExpression, syntax.offset, "The expression is not whole: \(reason).")
    }
}
