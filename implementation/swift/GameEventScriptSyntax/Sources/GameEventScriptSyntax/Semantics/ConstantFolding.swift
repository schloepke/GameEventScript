// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The values of constant expressions, for the checks of the validator and the optimizer of the compiler. It folds only what gives the same
// value at run time on every platform; every other expression stays one.
@_spi(Syntax) public enum GesConstantFolding {
    /// The value of an expression of constants; nil for one that depends on the run or that does not fold.
    @_spi(Syntax) public static func evaluate(_ e: GesExpression) -> GesConstant? {
        switch e.kind {
        case .literal(let value): return value
        case .list(let items):
            var values: [GesConstant] = []
            for item in items {
                guard let value = evaluate(item) else { return nil }
                values.append(value)
            }
            return .list(values)
        case .map(let entries):
            var values: [GesConstant.Entry] = []
            for entry in entries {
                guard let value = evaluate(entry.1) else { return nil }
                values.append((entry.0, value))
            }
            return .map(values)
        case .cast(let source, let type):
            guard type == "number" || type == "numeric", let value = evaluate(source) else { return nil }
            return withResult(cast(value), value.isNothing)
        case .unary(let op, let operand):
            guard let value = evaluate(operand) else { return nil }
            return op == .not ? unary(op, value) : withResult(unary(op, value), value.isNothing)
        case .binary(let op, let left, let right):
            guard let a = evaluate(left), let b = evaluate(right) else { return nil }
            switch op {
            case .default, .or, .and, .xor, .implies: return binary(op, a, b)
            default: return withResult(binary(op, a, b), a.isNothing || b.isNothing)
            }
        default: return nil
        }
    }

    // An operation without a result although its operands are present has a reason the runtime gives, so it never folds to
    // `nothing` (specs/Language.md#reasons-of-ges). Logic over values without a truth and `default` give no reason.
    private static func withResult(_ value: GesConstant?, _ isOperandNothing: Bool) -> GesConstant? { value?.isNothing == true && !isOperandNothing ? nil : value }

    private static func indeterminate(_ value: GesConstant) -> Bool { [.nothing, .list, .map].contains(value.kind) }

    // Only a power of integers with an exactly representable result folds: the platform math library returns exactly
    // that value, so folding cannot differ from run-time evaluation. Every other power is an approximation.
    private static func power(_ value: GesConstant, _ exponent: GesConstant) -> GesConstant? {
        guard let base = value.integerValue, let count = exponent.integerValue, count >= 0 else { return nil }
        var result: Int64 = 1
        if (-1...1).contains(base) {
            result = base == -1 && count % 2 == 0 || count == 0 ? 1 : base
        } else {
            for _ in 0..<count {
                let (product, overflow) = result.multipliedReportingOverflow(by: base)
                if overflow || product.magnitude > 1 << 53 { return nil }
                result = product
            }
        }
        guard !exponent.hasUnit, let unit = GesQuantityUnit.power(value.unit, Double(count)) else { return .nothing }
        return .integer(result, unit: unit)
    }

    // `value as :Number` (specs/Semantics/Numbers.md).
    private static func cast(_ value: GesConstant) -> GesConstant {
        switch value.kind {
        case .integer: value
        case .text: number(GesNumberLiteral.read(value.textValue!)) ?? .nothing
        default: .float(value.number, unit: value.unit)
        }
    }

    // The value of a number in the source or a text; nil when it is none.
    static func number(_ literal: GesNumberLiteral) -> GesConstant? {
        switch literal.kind {
        case .integer: .integer(literal.integerValue, unit: literal.unit)
        case .float: .float(literal.floatValue, unit: literal.unit)
        case .percentage: .percentage(literal.floatValue)
        case .nothing: .nothing
        case .invalid: nil
        }
    }

    private static func roundable(_ value: GesConstant) -> Bool { [.integer, .float, .percentage, .boolean].contains(value.kind) }

    private static func unary(_ op: GesUnaryOperator, _ operand: GesConstant) -> GesConstant? {
        let kind = operand.kind
        switch op {
        case .not: return indeterminate(operand) ? .nothing : .boolean(!operand.isTrue)
        case .hasValue: return .boolean(operand.hasValue)
        case .empty: return .boolean(!operand.hasValue)
        case .negate:
            guard kind == .integer, let integer = operand.integerValue, integer != .min else { return nil }
            return .integer(-integer, unit: operand.unit)
        case .abs:
            if kind == .integer, let integer = operand.integerValue {
                return integer == .min ? .float(-Double(integer), unit: operand.unit) : .integer(Swift.abs(integer), unit: operand.unit)
            }
            if kind == .percentage { return .percentage(Swift.abs(operand.number)) }
            if kind == .float { return .float(Swift.abs(operand.number), unit: operand.unit) }
            return nil
        // Approximation functions run on the target platform's math library, never at compile time, so a folded value
        // can never differ from the same computation at run time (specs/Semantics/Numbers.md).
        case .naturalLog, .exp: return nil
        case .floor, .ceil, .truncate, .roundHalfEven, .roundHalfUp, .roundHalfDown:
            guard roundable(operand) else { return .nothing }
            let number = operand.number
            let rounded: Double
            switch op {
            case .floor: rounded = number.rounded(.down)
            case .ceil: rounded = number.rounded(.up)
            case .truncate: rounded = number.rounded(.towardZero)
            case .roundHalfEven: rounded = number.rounded(.toNearestOrEven)
            case .roundHalfUp: rounded = number.rounded(.toNearestOrAwayFromZero)
            default: rounded = roundHalfTowardZero(number)
            }
            // Rounding keeps the quantity unit, as in the VM.
            return .integer(GesNumber.saturatedInteger(rounded), unit: operand.unit)
        case .degreeToRadians:
            guard !(operand.hasUnit && operand.unit != .degree), roundable(operand), operand.number.isFinite else { return .nothing }
            return .float(operand.number / 180 * Double.pi)
        case .degreeFromRadians:
            guard !operand.hasUnit, roundable(operand), operand.number.isFinite else { return .nothing }
            return .float(operand.number / Double.pi * 180, unit: .degree)
        case .wrapDegree:
            guard !(operand.hasUnit && operand.unit != .degree), roundable(operand), operand.number.isFinite else { return .nothing }
            var wrapped = operand.number.truncatingRemainder(dividingBy: 360)
            if wrapped < 0 { wrapped += 360 }
            return .float(wrapped == 360 ? 0 : wrapped, unit: .degree)
        default: return nil
        }
    }

    private static func binary(_ op: GesBinaryOperator, _ left: GesConstant, _ right: GesConstant) -> GesConstant? {
        switch op {
        case .default: return left.hasValue ? left : right
        case .or:
            if !indeterminate(left) && left.isTrue || !indeterminate(right) && right.isTrue { return .boolean(true) }
            return indeterminate(left) || indeterminate(right) ? .nothing : .boolean(false)
        case .and:
            if !indeterminate(left) && !left.isTrue || !indeterminate(right) && !right.isTrue { return .boolean(false) }
            return indeterminate(left) || indeterminate(right) ? .nothing : .boolean(true)
        case .xor:
            if indeterminate(left) || indeterminate(right) { return .nothing }
            return .boolean(left.isTrue != right.isTrue)
        case .implies:
            if !indeterminate(left) && !left.isTrue || !indeterminate(right) && right.isTrue { return .boolean(true) }
            return indeterminate(left) || indeterminate(right) ? .nothing : .boolean(false)
        // Membership and text boundaries compare a `nothing` like any other value (specs/Language.md#lookup-and-membership).
        case .contains, .containsValue, .startsWith, .endsWith: return nil
        case .power: return power(left, right)
        default: break
        }
        if left.isNothing || right.isNothing {
            // List subtraction treats Nothing as an element to remove, not scalar propagation.
            if op == .subtract && left.kind == .list { return nil }
            return .nothing
        }
        let sameUnit = left.unit == right.unit
        let bothIntegers = left.kind == .integer && right.kind == .integer
        if bothIntegers && sameUnit, let a = left.integerValue, let b = right.integerValue {
            switch op {
            case .integerDivide:
                if let quotient = floorDivideExact(a, b) { return .integer(quotient, unit: divideUnit(left.unit)) }
                return .float((Double(a) / Double(b)).rounded(.down), unit: divideUnit(left.unit))
            case .modulo: return b == 0 ? .nothing : .integer(modulo(a, b), unit: left.unit)
            case .remainder: return b == 0 ? .nothing : .integer(remainder(a, b), unit: left.unit)
            default: break
            }
        }
        guard let l = finite(left), let r = finite(right) else { return nil }
        switch op {
        case .equal, .notEqual, .less, .greater, .lessOrEqual, .greaterOrEqual:
            guard bothIntegers && sameUnit, let a = left.integerValue, let b = right.integerValue else { return nil }
            switch op {
            case .equal: return .boolean(a == b)
            case .notEqual: return .boolean(a != b)
            case .less: return .boolean(a < b)
            case .greater: return .boolean(a > b)
            case .lessOrEqual: return .boolean(a <= b)
            default: return .boolean(a >= b)
            }
        case .add: return add(left, right, l, r, subtract: false)
        case .subtract: return add(left, right, l, r, subtract: true)
        case .multiply: return multiply(left, right, l, r)
        // Quotients of differing units follow the derivation table, as in the VM; percentages keep their own rules.
        case .divide where r != 0 && (sameUnit || left.kind != .percentage && right.kind != .percentage):
            guard let quotientUnit = GesQuantityUnit.quotient(left.unit, right.unit) else { return nil }
            // As the VM, a percentage divided by a number or a Boolean stays a percentage.
            if left.kind == .percentage && [.integer, .float, .boolean].contains(right.kind) { return .percentage(l / r) }
            return number(l / r, quotientUnit, preferInteger: false)
        case .integerDivide where r != 0 && sameUnit:
            return number((l / r).rounded(.down), divideUnit(left.unit), preferInteger: true)
        case .modulo where r != 0 && sameUnit:
            var rest = l.truncatingRemainder(dividingBy: r)
            if rest != 0 && (rest < 0 && r > 0 || rest > 0 && r < 0) { rest += r }
            return number(rest, left.unit, preferInteger: bothIntegers)
        case .remainder where r != 0 && sameUnit:
            return number(l.truncatingRemainder(dividingBy: r), left.unit, preferInteger: bothIntegers)
        default: return nil
        }
    }

    private static func add(_ left: GesConstant, _ right: GesConstant, _ l: Double, _ r: Double, subtract: Bool) -> GesConstant? {
        if left.kind == .integer && right.kind == .integer && left.unit == right.unit, let a = left.integerValue, let b = right.integerValue {
            let (result, overflow) = subtract ? a.subtractingReportingOverflow(b) : a.addingReportingOverflow(b)
            return overflow ? .float(subtract ? Double(a) - Double(b) : Double(a) + Double(b), unit: left.unit) : .integer(result, unit: left.unit)
        }
        if left.unit == right.unit && left.kind != .percentage && right.kind != .percentage {
            return number(subtract ? l - r : l + r, left.unit, preferInteger: false)
        }
        if left.kind == .percentage && right.kind == .percentage { return .percentage(subtract ? l - r : l + r) }
        // A decibel level takes no percentage; the VM produces the invalid result.
        if right.kind == .percentage && left.hasUnit && left.unit.acceptsPercentage { return number(subtract ? l - l * r : l + l * r, left.unit, preferInteger: false) }
        return nil
    }

    private static func multiply(_ left: GesConstant, _ right: GesConstant, _ l: Double, _ r: Double) -> GesConstant? {
        if left.kind == .integer && right.kind == .integer, let a = left.integerValue, let b = right.integerValue {
            // As the VM computes it: an exact product stays int64 with the product unit; only an overflow becomes binary64.
            guard let unit = GesQuantityUnit.product(left.unit, right.unit) else { return nil }
            let (result, overflow) = a.multipliedReportingOverflow(by: b)
            return overflow ? .float(Double(a) * Double(b), unit: unit) : .integer(result, unit: unit)
        }
        if left.kind == .percentage && right.kind == .percentage { return .percentage(l * r) }
        if left.kind == .percentage { return right.unit.acceptsPercentage ? number(l * r, right.unit, preferInteger: false) : nil }
        if right.kind == .percentage { return left.unit.acceptsPercentage ? number(l * r, left.unit, preferInteger: false) : nil }
        guard let unit = GesQuantityUnit.product(left.unit, right.unit) else { return nil }
        return number(l * r, unit, preferInteger: false)
    }

    private static func finite(_ value: GesConstant) -> Double? {
        switch value.kind {
        case .integer, .float, .percentage: return value.number.isFinite ? value.number : nil
        case .boolean: return value.isTrue ? 1 : 0
        default: return nil
        }
    }

    private static func number(_ value: Double, _ unit: GesQuantityUnit, preferInteger: Bool) -> GesConstant {
        guard value.isFinite else { return .nothing }
        if preferInteger, value >= -9_223_372_036_854_775_808.0, value < 9_223_372_036_854_775_808.0, value == value.rounded(.towardZero) {
            return .integer(Int64(value), unit: unit)
        }
        return .float(value, unit: unit)
    }

    private static func divideUnit(_ unit: GesQuantityUnit) -> GesQuantityUnit { unit != .none ? .none : unit }

    @_spi(Syntax) public static func floorDivideExact(_ a: Int64, _ b: Int64) -> Int64? {
        if b == 0 || a == .min && b == -1 { return nil }
        let quotient = a / b
        return a % b != 0 && (a < 0) != (b < 0) ? quotient - 1 : quotient
    }

    private static func remainder(_ a: Int64, _ b: Int64) -> Int64 { a == .min && b == -1 ? 0 : a % b }

    private static func modulo(_ a: Int64, _ b: Int64) -> Int64 {
        let rest = remainder(a, b)
        return rest != 0 && (rest < 0) != (b < 0) ? rest + b : rest
    }

    private static func roundHalfTowardZero(_ value: Double) -> Double {
        let absolute = Swift.abs(value)
        let floor = absolute.rounded(.down)
        let rounded = absolute - floor > 0.5 ? floor + 1 : floor
        return value < 0 ? -rounded : rounded
    }
}
