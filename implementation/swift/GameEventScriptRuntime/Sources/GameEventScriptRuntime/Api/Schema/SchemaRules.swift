// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

// The rules a value of a schema type must meet, shared by the check of a read document (GesSchemaDocumentCheck) and the direct
// check of a value (GesSchemaValueCheck), so both accept exactly the same states. Each rule answers the failing code or nil.
enum GesSchemaRules {
    static let missingField = "document.missingField"
    static let unknownField = "document.unknownField"
    static let fieldType = "document.fieldType"
    static let outOfRange = "document.outOfRange"
    static let tooDeep = "document.tooDeep"
    static let unexpectedVersion = "document.unexpectedVersion"
    static let unknownName = "document.unknownName"

    // The place of the field with that name, whose parts callers read in place, because a field is large to copy.
    static func index(of name: String, in fields: [GesResolvedField]) -> Int? {
        for index in fields.indices where GesText.scalarEqual(fields[index].name, name) { return index }
        return nil
    }

    // Whether a record that leaves the field out breaks its schema: the field has no default, is not optional and takes no
    // Nothing.
    static func required(_ field: GesResolvedField) -> Bool {
        field.defaultValue == nil && field.marker != .optional && !field.alternatives.contains { $0.kind == .nothing }
    }

    // Whether a state keeps the field with `nothing` where it is left out: a required one with a `:Nothing` alternative, which
    // takes no default (specs/Schemas.md#rules).
    static func keepsNothing(_ field: GesResolvedField) -> Bool { field.marker != .optional && field.alternatives.contains { $0.kind == .nothing } }

    // The `:Failure` alternative of a union, which takes every failure; nil where a failure is a plain nothing
    // (specs/Schemas.md#failures).
    static func failureType(_ alternatives: [GesResolvedType]) -> GesResolvedType? { alternatives.first { $0.kind == .failure } }

    // A failure against its type: a tag of the closed set, and details only where the type names them.
    static func failure(_ type: GesResolvedType, _ tag: String, hasDetails: Bool) -> String? {
        if let tags = type.tags, !tags.contains(tag) { return fieldType }
        return hasDetails && type.details == nil ? fieldType : nil
    }

    // The fixed List of a field whose literal default fills a shorter List (specs/Schemas.md#fixed-lists), or nil.
    static func filled(_ field: GesResolvedField) -> GesResolvedType? {
        guard field.alternatives.count == 1, field.alternatives[0].exact, let fallback = field.defaultValue, fallback.kind != .field else { return nil }
        return field.alternatives[0]
    }

    // A count against the type's maximum.
    static func count(_ type: GesResolvedType, _ count: Int) -> String? {
        if let max = type.max, count > max { return outOfRange }
        return nil
    }

    // A text against the type's maximum length in UTF-8 bytes.
    static func utf8(_ type: GesResolvedType, _ text: String) -> String? {
        if let max = type.max, text.utf8.count > max { return outOfRange }
        return nil
    }

    // A List: the depth of a recursive List, its maximum and, for a fixed List no default fills, its exact count.
    static func list(_ type: GesResolvedType, _ count: Int, reached: Int, filled: Bool) -> String? {
        if type.recursion != nil, count > 0, reached >= type.depth { return tooDeep }
        if let failure = Self.count(type, count) { return failure }
        if type.exact, count < type.max!, !filled { return outOfRange }
        return nil
    }

    // A number of a Number, Percentage or Quantity type: its kind and unit, then its constraints.
    static func number(_ type: GesResolvedType, _ parameters: GesSchemaParameters?, percent: Bool, unit: GesQuantityUnit, isInteger: Bool, _ integer: Int64, _ number: Double) -> String? {
        if percent != (type.kind == .percentage) || unit != type.unit { return fieldType }
        return numeric(type.constraints, parameters, isInteger, integer, number)
    }

    // The count of a scalar date and time value against the range of `between`.
    static func temporal(_ type: GesResolvedType, _ count: Int64) -> String? {
        if let lower = type.constraints.lower, count < GesSchemaTemporal.count(lower.value) { return outOfRange }
        if let upper = type.constraints.upper, count > GesSchemaTemporal.count(upper.value) { return outOfRange }
        return nil
    }

    // The parts of a Duration against the form of the field and the range of an exact Duration.
    static func duration(_ type: GesResolvedType, _ months: Int64, _ days: Int64, _ milliseconds: Int64) -> String? {
        let lower = type.constraints.lower.map { GesSchemaTemporal.count($0.value) }
        let upper = type.constraints.upper.map { GesSchemaTemporal.count($0.value) }
        return GesSchemaTemporal.breaks(type.durationForm, lower, upper, months, days, milliseconds) ? outOfRange : nil
    }

    // The components of a Point, Vector, Box corner, Poly point or Disc centre of the type's unit; an axis that the block
    // leaves out must be zero. Without a block the points of a Poly and the centre of a Disc lie in the plane z = 0.
    static func spatial(_ type: GesResolvedType, _ parameters: GesSchemaParameters?, _ x: Double, _ y: Double, _ z: Double) -> String? {
        guard let axes = type.axes else { return (type.kind == .poly || type.kind == .disc) && z != 0 ? fieldType : nil }
        for (axis, component) in [("x", x), ("y", y), ("z", z)] {
            if let declared = axes.first(where: { $0.axis == axis }) {
                if let failure = numeric(declared.constraints, parameters, false, 0, component) { return failure }
            } else if component != 0 {
                return fieldType
            }
        }
        return nil
    }

    // A radius of the Disc's unit, whose magnitude lies within the block's radius, as a disc takes the magnitude, or zero when
    // the block leaves it out.
    static func radius(_ type: GesResolvedType, _ parameters: GesSchemaParameters?, percent: Bool, unit: GesQuantityUnit, isInteger: Bool, _ integer: Int64, _ number: Double) -> String? {
        if percent || unit != type.unit { return fieldType }
        guard let axes = type.axes else { return nil }
        // Int64.min has no Int64 magnitude, so it is checked as its binary64 magnitude.
        let whole = isInteger && integer != .min
        let magnitude = whole ? integer.magnitude : 0
        let fraction = (isInteger ? Double(integer) : number).magnitude
        if let declared = axes.first(where: { $0.axis == "radius" }) { return numeric(declared.constraints, parameters, whole, Int64(magnitude), fraction) }
        return (whole ? magnitude != 0 : fraction != 0) ? fieldType : nil
    }

    // A tag of the type's members within its maximum length.
    static func tag(_ type: GesResolvedType, _ name: String) -> String? {
        if !(type.tags?.contains(name) ?? true) { return fieldType }
        return utf8(type, name)
    }

    // A handle of the field's type whose id, part and version have the declared forms. An `@Name~` field requires a version or
    // a ref; an `@Name` field takes neither.
    static func handle(_ type: GesResolvedHandle, _ parameters: GesSchemaParameters?, versioned: Bool, _ handle: GesHandle) -> String? {
        guard handle.typeName == type.name, handle.hasPart == type.hasPart else { return fieldType }

        // A keyed handle writes its version after the part, an attached handle its root's before it.
        if handle.hasPart && (handle.hasVersion || !handle.ref.isNothing) && handle.isKeyed != type.isKeyed { return fieldType }
        if let failure = handleKey((type.root ?? type).id, parameters, handle, part: false) { return failure }
        if handle.hasPart, let failure = handleKey(type.id, parameters, handle, part: true) { return failure }
        let identity = type.versionOwner
        if handle.hasVersion || !handle.ref.isNothing {
            // Only an `@Name~` field holds a version or a ref; a type without versions takes neither.
            if identity.versionKind == .none { return fieldType }
            if !versioned { return unexpectedVersion }
            guard handle.hasVersion else { return nil }
            if let revision = identity.revision {
                guard let number = handle.version.integerValue else { return fieldType }
                return numeric(revision.constraints, parameters, true, number, Double(number))
            }
            return handle.version.bytesValue?.count != (identity.versionKind == .sha1 ? 20 : 32) ? fieldType : nil
        }
        return versioned ? fieldType : nil
    }

    // How the id of several values of a handle that its type refused is written, for the message; empty when that was not why.
    static func idSpelling(_ type: GesResolvedHandle, _ handle: GesHandle) -> String {
        guard let form = (type.root ?? type).id.idForm, GesText.scalarEqual(handle.typeName, type.name), handle.id.valueKind == .text else { return "" }
        let text = handle.id.asText
        if form.accepts(text) { return "" }
        guard let spelling = form.spelling(text) else { return "the text is no value of the id" }
        return "the id is written '" + spelling.split(separator: "'", omittingEmptySubsequences: false).joined(separator: "''") + "'"
    }

    // The id of a handle, or its part, against the declared key type.
    private static func handleKey(_ type: GesResolvedType, _ parameters: GesSchemaParameters?, _ handle: GesHandle, part: Bool) -> String? {
        let key = part ? handle.part : handle.id
        if let form = type.idForm { return key.valueKind == .text && form.accepts(key.asText) ? nil : fieldType }
        if type.kind == .text {
            guard let text = key.textValue else { return fieldType }
            return utf8(type, text)
        }
        guard let integer = key.integerValue else { return fieldType }
        return numeric(type.constraints, parameters, true, integer, Double(integer))
    }

    // A number against integer, wrapping and bound constraints; a bound whose parameter has no value is not checked.
    static func numeric(_ constraints: GesResolvedConstraints, _ parameters: GesSchemaParameters?, _ written: Bool, _ writtenInteger: Int64, _ number: Double) -> String? {
        var isInteger = written
        var integer = writtenInteger
        if constraints.integer {
            if !isInteger {
                guard number == number.rounded(.down), number < 9_223_372_036_854_775_808, number >= -9_223_372_036_854_775_808 else { return fieldType }
                integer = Int64(number)
            }
            isInteger = true
        }
        if constraints.wrapping { return !isInteger && !number.isFinite ? outOfRange : nil }
        return inRange(constraints, parameters, isInteger, integer, number) ? nil : outOfRange
    }

    // Whether a number lies within the bounds that have a value: an integer compares exactly, any other in binary64.
    private static func inRange(_ constraints: GesResolvedConstraints, _ parameters: GesSchemaParameters?, _ isInteger: Bool, _ integer: Int64, _ number: Double) -> Bool {
        if let lower = bound(constraints.lower, parameters) {
            if isInteger ? GesSchemaBinder.compare(GesSchemaDecimal(integer, 0), lower) < 0 : number < binary(lower) { return false }
        }
        if let upper = bound(constraints.upper, parameters) {
            if isInteger ? GesSchemaBinder.compare(GesSchemaDecimal(integer, 0), upper) > 0 : number > binary(upper) { return false }
        }
        return true
    }

    // The wire code with which encoding refuses a number, or nil (specs/Schemas.md#message-check). A number that encoding rounds,
    // to a step or to binary64, is none; only its range counts, which holds before it is rounded.
    static func wireNumber(_ constraints: GesResolvedConstraints, _ parameters: GesSchemaParameters?, _ written: Bool, _ writtenInteger: Int64, _ writtenNumber: Double) -> String? {
        var isInteger = written
        var integer = writtenInteger
        var number = writtenNumber
        if let step = constraints.step {
            if isInteger && integer.magnitude >= UInt64(1) << 53 { return GesWireError.outOfRange }
            if isInteger { number = Double(integer) }
            if !number.isFinite || !GesWireRules.isWithinSteps(number, step.value) { return GesWireError.outOfRange }
            isInteger = false
        } else if constraints.integer {
            if !isInteger {
                guard number == number.rounded(.down), number < 9_223_372_036_854_775_808, number >= -9_223_372_036_854_775_808 else { return GesWireError.notRepresentable }
                integer = Int64(number)
                isInteger = true
            }
        } else {
            if isInteger {
                guard let exact = Double(exactly: integer) else { return GesWireError.notRepresentable }
                number = exact
                isInteger = false
            }
            if number.isNaN { return GesWireError.notRepresentable }
            // Only documents have a wrapping field without a step or integer, which no infinity fits.
            if constraints.wrapping && number.isInfinite { return GesWireError.outOfRange }
        }
        return constraints.wrapping || inRange(constraints, parameters, isInteger, integer, number) ? nil : GesWireError.outOfRange
    }

    // The binary64 of an exact decimal. When the digits and the power of ten are exact in binary64, as those of nearly every bound,
    // one division or multiplication rounds correctly, so no text is read.
    static func binary(_ value: GesSchemaDecimal) -> Double {
        guard value.significand.magnitude <= UInt64(1) << 53, value.exponent.magnitude <= 22 else { return Double(value.canonical)! }
        return value.exponent < 0 ? Double(value.significand) / powersOfTen[-value.exponent] : Double(value.significand) * powersOfTen[value.exponent]
    }

    private static let powersOfTen: [Double] = [1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22]

    static func bound(_ value: GesResolvedValue?, _ parameters: GesSchemaParameters?) -> GesSchemaDecimal? {
        guard let value else { return nil }
        return value.isParameter ? parameters?.value(value.parameter)?.number : value.value
    }
}
