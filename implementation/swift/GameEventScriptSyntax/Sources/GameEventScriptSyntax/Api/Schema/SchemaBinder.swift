// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

private typealias Code = GesSchemaDiagnostic

/// The parameter values of one binding.
public final class GesSchemaParameters {
    @_spi(Syntax) public struct Value {
        @_spi(Syntax) public let number: GesSchemaDecimal
        @_spi(Syntax) public let unit: GesQuantityUnit
        let isPercent: Bool
        // A literal says whether it is a percentage; a plain number is the ratio of either kind.
        let isLiteral: Bool
    }

    private var values: [String: Value] = [:]

    /// Creates empty parameter values.
    public init() {}

    /// Sets a parameter from a literal such as `5km` or `10%`, exactly as written.
    /// - Returns: This instance.
    /// - Throws: `GesSchemaError` with `schema.syntax` when the text is no exact finite literal.
    @discardableResult public func with(_ name: String, literal: String) throws -> GesSchemaParameters {
        guard let read = GesSchemaLiterals.read(literal) else { throw GesSchemaError(code: GesSchemaDiagnostic.syntax, sourceName: "", line: 0, column: 0, message: "Expected an exact finite literal.") }
        values[name] = Value(number: read.value, unit: read.unit, isPercent: read.isPercent, isLiteral: true)
        return self
    }

    /// Sets a parameter to an integer in base units.
    /// - Returns: This instance.
    @discardableResult public func with(_ name: String, _ value: Int64, unit: GesQuantityUnit = .none) -> GesSchemaParameters {
        values[name] = Value(number: GesSchemaDecimal(value, 0), unit: unit, isPercent: false, isLiteral: false)
        return self
    }

    /// Sets a parameter to a Binary64 in base units, which converts through its shortest roundtrip text.
    /// - Returns: This instance.
    /// - Throws: `GesSchemaError` with `schema.invalidBound` when the value is not finite.
    @discardableResult public func with(_ name: String, _ value: Double, unit: GesQuantityUnit = .none) throws -> GesSchemaParameters {
        guard value.isFinite, let read = GesSchemaLiterals.read(value.description) else { throw GesSchemaError(code: GesSchemaDiagnostic.invalidBound, sourceName: "", line: 0, column: 0, message: "Expected a finite value.") }
        values[name] = Value(number: read.value, unit: unit, isPercent: false, isLiteral: false)
        return self
    }

    @_spi(Syntax) public func value(_ name: String) -> Value? { values[name] }
}

@_spi(Syntax) public enum GesSchemaNodeKind: UInt8, Sendable {
    case boolean
    case integer
    case quantized
    case float
    case tag
    case text
    case list
    case group
    case union
    case nothing
    // One bit per member of a :Flags set, in declared order, as one mask of `width` bits.
    case flags
}

// The numbers of one field of a bound layout, free of references so that the hot path never counts them. A subtree occupies
// consecutive nodes, and `next` is the first node after it. `after` is where writing goes on: the same, except that the
// end of a union alternative continues behind the union. `isTagText` marks a Text on the wire that holds a tag name, for a
// Tag with a max instead of a set.
@_spi(Syntax) public struct GesSchemaNode: Sendable {
    @_spi(Syntax) public var kind = GesSchemaNodeKind.boolean
    @_spi(Syntax) public var optional = false
    @_spi(Syntax) public var key = false
    @_spi(Syntax) public var wrapping = false
    @_spi(Syntax) public var hasRange = false
    @_spi(Syntax) public var isTagBit = false
    @_spi(Syntax) public var isTagText = false
    /// A handle group of a keyed type, whose version is its own.
    @_spi(Syntax) public var keyedHandle = false
    /// A record of a packed schema, whose delta is its whole word.
    @_spi(Syntax) public var packed = false
    /// A `:Bytes max n`: a Text on the wire whose bytes need not be UTF-8.
    @_spi(Syntax) public var isBytes = false
    // A Text whose white space at both ends a network with `trim text from client` removes: neither untrimmed nor the id or part
    // of a handle (specs/Network.md#trimmed-text).
    @_spi(Syntax) public var trimmed = false
    // A Text that is the id of several values, of which only the canonical text of its info's `idForm` is valid.
    @_spi(Syntax) public var holdsIdValues = false
    /// Bytes of exactly `maxCount` bytes without a count, such as the hash version of a handle, or a fixed List of exactly
    /// `maxCount` elements; `width` is 0.
    @_spi(Syntax) public var fixed = false
    /// The `depth` of a recursive List at its deepest level, which holds no element; 0 otherwise.
    @_spi(Syntax) public var depthLimit = 0
    @_spi(Syntax) public var width = 0
    @_spi(Syntax) public var next = 0
    @_spi(Syntax) public var after = 0
    // The direct children of a group, which its delta has one change bit each for.
    @_spi(Syntax) public var childCount = 0
    // A list whose single element type is a schema with a key has deltas by element, with positions of this width. Its
    // element is the next node and the element's key the one after that.
    @_spi(Syntax) public var keyedElements = false
    @_spi(Syntax) public var positionWidth = 0
    // Integer: its lower bound. Quantized: lowerN. The largest valid index; for a wrapping field the period is one more.
    @_spi(Syntax) public var lower: Int64 = 0
    @_spi(Syntax) public var maxIndex: UInt64 = 0
    // The largest difference in indices of a `delta within` and the width of its range form; zero without one.
    @_spi(Syntax) public var deltaRange: UInt64 = 0
    @_spi(Syntax) public var deltaWidth = 0
    @_spi(Syntax) public var p: Int64 = 0
    @_spi(Syntax) public var tenPower: Int64 = 1
    @_spi(Syntax) public var pBinary = 1.0
    @_spi(Syntax) public var sBinary = 1.0
    @_spi(Syntax) public var lowerValue = 0.0
    @_spi(Syntax) public var upperValue = 0.0
    @_spi(Syntax) public var maxCount: Int64 = 0
}

// What a node is called and what its values are, for error paths and the value path.
@_spi(Syntax) public struct GesSchemaNodeInfo: Sendable {
    @_spi(Syntax) public var name = ""
    @_spi(Syntax) public var path = ""
    @_spi(Syntax) public var tags: [String] = []
    /// The named tag set of a Tag, or empty.
    @_spi(Syntax) public var tagSet = ""
    @_spi(Syntax) public var valueKind = GesSchemaTypeKind.nothing
    @_spi(Syntax) public var unit = GesQuantityUnit.none
    @_spi(Syntax) public var schemaName = ""
    // The projection a handle group reads through; nil for the full state.
    @_spi(Syntax) public var handleView: String?
    /// The value a value or document that leaves the field out takes, for the field's first node.
    @_spi(Syntax) public var defaultValue: GesResolvedDefault?
    // The form of a Text that is the id of several values; nil for any other.
    @_spi(Syntax) public var idForm: GesIdForm?
}

/// A schema, message or message set bound to parameter values. Immutable; it can be shared between threads.
public final class GesBoundSchema: Sendable {
    /// The description this binding comes from.
    public let schema: GesSchema
    /// The declaration's name.
    public let name: String
    /// The size of the largest encoding in bytes, of a full record or of a delta.
    public let maxByteCount: Int
    /// The schema hash, independent of parameter values. A member of a bound message set carries the set's hash, since
    /// its records exist only within the set's encoding.
    public let hash: UInt64
    /// The hash over the schema hash and the parameter values; a member of a bound message set carries the set's.
    public let bindingHash: UInt64
    @_spi(Syntax) public let kind: GesSchemaKind
    @_spi(Syntax) public let nodes: [GesSchemaNode]
    @_spi(Syntax) public let infos: [GesSchemaNodeInfo]
    @_spi(Syntax) public let members: [GesBoundSchema]
    @_spi(Syntax) public let memberWidth: Int
    // The largest encoding of a schema or message in bits, which a message set adds its index to.
    let maxBitCount: Int64
    // The top-level fields with a change bit in a delta: all but the key.
    @_spi(Syntax) public let deltaFieldCount: Int
    // The labels of a message's arguments, `_` for an unlabeled one.
    @_spi(Syntax) public let labels: [String]
    // The node after the last Text a network that trims its client's Texts trims; 0 without one (specs/Network.md#trimmed-text).
    @_spi(Syntax) public let trimmedEnd: Int
    private let fields: [String: Int]
    /// The computed fields of every reached schema that has any, by schema name, which decoding derives.
    @_spi(Syntax) public let computed: [String: [GesSchemaComputedFieldInfo]]
    /// The declared names of every reached open schema, by schema name; empty without one. A value with another field has no encoding.
    @_spi(Syntax) public let open: [String: Set<String>]

    init(
        schema: GesSchema,
        name: String,
        kind: GesSchemaKind,
        nodes: [GesSchemaNode],
        infos: [GesSchemaNodeInfo],
        members: [GesBoundSchema],
        memberWidth: Int,
        maxByteCount: Int,
        maxBitCount: Int64,
        deltaFieldCount: Int = 0,
        hash: UInt64,
        bindingHash: UInt64,
        labels: [String]
    ) {
        self.schema = schema
        self.name = name
        self.kind = kind
        self.nodes = nodes
        self.infos = infos
        self.members = members
        self.memberWidth = memberWidth
        self.maxByteCount = maxByteCount
        self.maxBitCount = maxBitCount
        self.deltaFieldCount = deltaFieldCount
        self.hash = hash
        self.bindingHash = bindingHash
        self.labels = labels
        trimmedEnd = nodes.lastIndex { $0.trimmed }.map { $0 + 1 } ?? 0
        var fields: [String: Int] = [:]
        for (index, info) in infos.enumerated() { fields[info.path] = index }
        self.fields = fields
        var declarations: [GesResolvedDeclaration] = []
        var reached: [String: GesSchemaTypeSyntax] = [:]
        try? GesSchemaCanonical.reach(schema.declaration, &declarations, &reached)
        var computed: [String: [GesSchemaComputedFieldInfo]] = [:]
        for declaration in declarations where !declaration.computed.isEmpty { computed[declaration.name] = declaration.computed.map { GesSchemaComputedFieldInfo($0, schema.names) } }
        self.computed = computed
        var open: [String: Set<String>] = [:]
        for declaration in declarations where declaration.openNames != nil { open[declaration.name] = declaration.openNames }
        self.open = open
    }

    // Whether a record, a set's parameters and members included, can hold a Text that such a network trims.
    var holdsTrimmed: Bool { trimmedEnd > 0 || members.contains { $0.trimmedEnd > 0 } }

    /// Whether the first field is a key that a reader can take first.
    public var hasKey: Bool { !nodes.isEmpty && nodes[0].key }

    /// The handle of a field; resolve it once and reuse it.
    /// - Parameter path: The path, such as `x`, `position.x`, `units[]`, `units[].name`, `#critical`, or `facing:Tag` for a union alternative.
    /// - Returns: The handle, or nil when the field does not exist.
    public func field(_ path: String) -> GesSchemaField? { fields[path].map { GesSchemaField(owner: self, index: $0) } }

    /// A member of a message set, or nil when the set has no such message.
    public func member(_ name: String) -> GesBoundSchema? { members.first { $0.name == name } }

    /// A member's index, which selects it in a writer, or nil when the set has no such message.
    public func memberIndex(_ name: String) -> Int? { members.firstIndex { $0.name == name } }
}

/// The handle of a field in a bound schema. Resolving it once makes further uses free of lookups.
public struct GesSchemaField: Sendable {
    @_spi(Syntax) public let owner: GesBoundSchema
    @_spi(Syntax) public let index: Int

    @_spi(Syntax) public init(owner: GesBoundSchema, index: Int) {
        self.owner = owner
        self.index = index
    }

    /// The field's path.
    public var path: String { wirePath }

    // The path as writer and reader read it for an error: inlined, because a call on their error paths costs them registers
    // and with them up to 6 % of the time of a written field.
    @_spi(Syntax) @inlinable @inline(__always) public var wirePath: String { owner.infos[index].path }
}

/// Builds the layout of a declaration for fixed parameter values.
@_spi(Syntax) public enum GesSchemaBinder {
    static let maximumByteCount: Int64 = 67_108_864
    private static let maximumNodeCount = 1_048_576
    private static let largestSteps: Int64 = 1 << 50
    private static let largestMultiple: Int64 = 1 << 53
    private static let maximumFractionDigits = 15
    private static let maximumListNesting = 4

    // The numbers of a numeric field, from literals alone or with parameter values. Parameters without a value leave the
    // checks that need them to binding.
    private struct Numeric {
        @_spi(Syntax) public var lower: Int64 = 0
        @_spi(Syntax) public var upper: Int64 = 0
        var p: Int64 = 1
        var k = 0
        var deltaRange: UInt64 = 0
    }

    static func checkLiterals(_ scope: GesFileScope, _ constraints: GesResolvedConstraints) throws { _ = try compute(scope, constraints, nil) }

    private static func compute(_ scope: GesFileScope, _ constraints: GesResolvedConstraints, _ parameters: GesSchemaParameters?) throws -> Numeric {
        var numeric = Numeric()

        func resolved(_ value: GesResolvedValue?) -> GesSchemaDecimal? {
            guard let value else { return nil }
            return value.isParameter ? parameters?.value(value.parameter)?.number : value.value
        }

        let lower = resolved(constraints.lower)
        let upper = resolved(constraints.upper)
        if let step = constraints.step {
            if step.value.significand <= 0 { throw scope.error(Code.invalidStep, step.offset, "A step is positive.") }
            let exponent = step.value.exponent
            numeric.k = exponent < 0 ? -exponent : 0
            if numeric.k > maximumFractionDigits { throw scope.error(Code.tooWide, step.offset, "A step has at most 15 fractional digits.") }
            guard let p = scale(step.value.significand, exponent < 0 ? 0 : exponent) else { throw scope.error(Code.tooWide, step.offset, "A step is too large.") }
            numeric.p = p
            if let lower { numeric.lower = try steps(scope, lower, numeric, constraints.lower!) }
            if let upper { numeric.upper = try steps(scope, upper, numeric, constraints.upper!) }
            if lower != nil && upper != nil && numeric.lower >= numeric.upper { throw scope.error(Code.invalidRange, constraints.lower!.offset, "A lower bound is below its upper bound.") }
            if let delta = constraints.delta {
                if delta.value.significand <= 0 { throw scope.error(Code.invalidStep, delta.offset, "A delta range is positive.") }
                numeric.deltaRange = UInt64(try steps(scope, delta.value, numeric, delta))
            }
        } else if constraints.integer {
            if let lower { numeric.lower = try whole(scope, lower, constraints.lower!) }
            if let upper { numeric.upper = try whole(scope, upper, constraints.upper!) }
            if lower != nil && upper != nil && numeric.lower >= numeric.upper { throw scope.error(Code.invalidRange, constraints.lower!.offset, "A lower bound is below its upper bound.") }
            if let delta = constraints.delta {
                if delta.value.significand <= 0 { throw scope.error(Code.invalidStep, delta.offset, "A delta range is positive.") }
                numeric.deltaRange = UInt64(try whole(scope, delta.value, delta))
            }
        } else {
            if let lower { try checkBinary(scope, lower, constraints.lower!) }
            if let upper { try checkBinary(scope, upper, constraints.upper!) }
            if let lower, let upper, compare(lower, upper) >= 0 {
                throw scope.error(Code.invalidRange, constraints.lower!.offset, "A lower bound is below its upper bound.")
            }
        }
        return numeric
    }

    // A fractional field compares in binary64, so its bounds must keep their meaning there.
    // A let is an integer when it is a whole unitless number within Int64, and otherwise a binary64 in base units, which must
    // keep its meaning there as a bound does.
    static func checkLet(_ scope: GesFileScope, _ declared: GesResolvedLet) throws -> Bool {
        if declared.kind == .number && declared.value.exponent >= 0 && scale(declared.value.significand, declared.value.exponent) != nil { return true }
        guard let binary = Double(declared.value.canonical), binary.isFinite, binary != 0 || declared.value.significand == 0 else {
            throw scope.error(Code.tooWide, declared.offset, "A let lies beyond binary64.")
        }
        return false
    }

    /// A numeric default lies in the range, a wrapping one below its upper bound, on the step and, for an integer field, is
    /// whole within Int64; a fractional one keeps its meaning in binary64. Bounds that a parameter without a value decides stay
    /// unchecked.
    static func checkDefault(_ scope: GesFileScope, _ constraints: GesResolvedConstraints, _ value: GesSchemaDecimal, _ offset: Int, _ parameters: GesSchemaParameters?) throws {
        if constraints.integer {
            if value.exponent < 0 || scale(value.significand, value.exponent) == nil {
                throw scope.error(Code.invalidDefault, offset, "The default of an integer field is whole and within Int64.")
            }
        } else {
            guard let binary = Double(value.canonical), binary.isFinite, binary != 0 || value.significand == 0 else {
                throw scope.error(Code.tooWide, offset, "A default lies beyond binary64.")
            }
        }

        func resolved(_ bound: GesResolvedValue?) -> GesSchemaDecimal? {
            guard let bound else { return nil }
            return bound.isParameter ? parameters?.value(bound.parameter)?.number : bound.value
        }

        if let lower = resolved(constraints.lower), compare(value, lower) < 0 {
            throw scope.error(Code.invalidDefault, offset, "A default lies within the field's range.")
        }
        if let upper = resolved(constraints.upper) {
            let order = compare(value, upper)
            if order > 0 || (order == 0 && constraints.wrapping) { throw scope.error(Code.invalidDefault, offset, "A default lies within the field's range.") }
        }
        if let step = constraints.step, step.value.significand > 0 {
            // value / step is whole: value · 10^k is a multiple of p for the step p · 10^-k.
            let exponent = step.value.exponent
            let k = exponent < 0 ? -exponent : 0
            let shift = value.exponent + k
            guard let p = scale(step.value.significand, exponent < 0 ? 0 : exponent), shift >= 0, let scaled = scale(value.significand, shift), scaled % p == 0 else {
                throw scope.error(Code.invalidDefault, offset, "A default lies on the field's step.")
            }
        }
    }

    private static func checkBinary(_ scope: GesFileScope, _ value: GesSchemaDecimal, _ origin: GesResolvedValue) throws {
        guard let binary = Double(value.canonical), binary.isFinite, binary != 0 || value.significand == 0 else {
            throw scope.error(Code.tooWide, origin.offset, "A bound of a fractional field lies beyond binary64.")
        }
    }

    // value / step as an exact integer within the limits.
    private static func steps(_ scope: GesFileScope, _ value: GesSchemaDecimal, _ numeric: Numeric, _ origin: GesResolvedValue) throws -> Int64 {
        let shift = value.exponent + numeric.k
        if shift < 0 { throw scope.error(Code.invalidStep, origin.offset, "A bound or delta range is a multiple of the step.") }
        guard let scaled = scale(value.significand, shift) else { throw scope.error(Code.tooWide, origin.offset, "A value exceeds 2^50 steps.") }
        if scaled % numeric.p != 0 { throw scope.error(Code.invalidStep, origin.offset, "A bound or delta range is a multiple of the step.") }
        let steps = scaled / numeric.p
        if steps > largestSteps || steps < -largestSteps || scaled > largestMultiple || scaled < -largestMultiple { throw scope.error(Code.tooWide, origin.offset, "A value exceeds 2^50 steps.") }
        return steps
    }

    private static func whole(_ scope: GesFileScope, _ value: GesSchemaDecimal, _ origin: GesResolvedValue) throws -> Int64 {
        guard value.exponent >= 0, let whole = scale(value.significand, value.exponent) else { throw scope.error(Code.invalidBound, origin.offset, "An integer bound is integral and within Int64.") }
        return whole
    }

    private static func scale(_ value: Int64, _ power: Int) -> Int64? {
        var result = value
        var index = 0
        while index < power && result != 0 {
            let (next, overflow) = result.multipliedReportingOverflow(by: 10)
            if overflow { return nil }
            result = next
            index += 1
        }
        return result
    }

    @_spi(Syntax) public static func compare(_ left: GesSchemaDecimal, _ right: GesSchemaDecimal) -> Int {
        let a = left.significand
        let b = right.significand
        if a == 0 || b == 0 || (a < 0) != (b < 0) { return a < b ? -1 : a > b ? 1 : 0 }
        let magnitude = digits(a) + left.exponent
        let other = digits(b) + right.exponent
        if magnitude != other { return (a > 0) == (magnitude > other) ? 1 : -1 }
        let common = min(left.exponent, right.exponent)
        let first = scaledMagnitude(a, left.exponent - common)
        let second = scaledMagnitude(b, right.exponent - common)
        if first == second { return 0 }
        return (first < second) == (a > 0) ? -1 : 1
    }

    // Equal magnitudes have at most 19 digits when scaled, which a UInt64 holds also where an Int64 does not.
    private static func scaledMagnitude(_ value: Int64, _ power: Int) -> UInt64 {
        var result = value.magnitude
        var index = 0
        while index < power {
            result *= 10
            index += 1
        }
        return result
    }

    private static func digits(_ value: Int64) -> Int {
        var value = value
        var count = 1
        while value >= 10 || value <= -10 {
            value /= 10
            count += 1
        }
        return count
    }

    // The width of n values given n - 1: the bit length.
    static func bitLength(_ value: UInt64) -> Int { UInt64.bitWidth - value.leadingZeroBitCount }

    private struct Build {
        @_spi(Syntax) public var nodes: [GesSchemaNode] = []
        @_spi(Syntax) public var infos: [GesSchemaNodeInfo] = []
        let parameters: GesSchemaParameters
        // How many records of each schema enclose the node being added, which a recursive List counts against its depth.
        var levels: [ObjectIdentifier: Int] = [:]
    }

    // A packed schema holds only fields of a fixed width that no parameter decides: integers and quantized numbers with a range,
    // Booleans, closed Tags, Flags and packed schemas, with neither `optional`, a key nor `delta within`. Its bits, those of
    // its record on the wire, fit its word. Nested packed schemas are checked first, since their bits count here. `known` holds the
    // schemas already checked; one of them without a width has an error or is incomplete, and so has none that holds it.
    static func checkPacked(_ declaration: GesResolvedDeclaration, _ known: inout Set<ObjectIdentifier>) {
        if !known.insert(ObjectIdentifier(declaration)).inserted { return }
        do { try findPackedWidth(declaration, &known) } catch { declaration.scope.report(error) }
    }

    private static func findPackedWidth(_ declaration: GesResolvedDeclaration, _ known: inout Set<ObjectIdentifier>) throws {
        var isWhole = !declaration.isIncomplete
        let scope = declaration.scope
        if let computed = declaration.computed.first { throw scope.error(Code.packedField, computed.offset, "A packed schema holds no computed field.") }
        for field in declaration.fields {
            if field.marker != .none {
                throw scope.error(Code.packedField, field.offset, "A packed schema holds no \(field.marker == .key ? "key" : "optional field"), since its width is fixed.")
            }
            if field.alternatives.count != 1 { throw scope.error(Code.packedField, field.offset, "A packed schema holds no union, since its width is fixed.") }
            let type = field.alternatives[0]
            let constraints = type.constraints
            let fixedNumber =
                (type.kind == .number || type.kind == .percentage || type.kind == .quantity)
                && constraints.lower.map { !$0.isParameter } == true && constraints.upper.map { !$0.isParameter } == true && constraints.delta == nil
                && (constraints.integer || constraints.step.map { !$0.isParameter } == true)
            let accepted: Bool
            switch type.kind {
            case .boolean, .flags: accepted = true
            case .tag: accepted = type.tags != nil
            case .reference: accepted = type.reference!.isPacked
            default: accepted = fixedNumber
            }
            if !accepted {
                throw scope.error(
                    Code.packedField,
                    type.offset,
                    "A packed field is an integer or quantized number with a range and no delta range, a Boolean, a closed Tag, Flags or a packed schema."
                )
            }
            if type.kind != .reference { continue }
            checkPacked(type.reference!, &known)
            if type.reference!.packedWidth == 0 { isWhole = false }
        }
        if !isWhole { return }
        var build = Build(parameters: GesSchemaParameters())
        for field in declaration.fields { try addField(&build, field.scope, field, "", 0, top: false) }
        var bits = 0
        for node in build.nodes { bits += node.width }
        let width = declaration.syntax.packedWidth
        if bits > 64 || (width > 0 && bits > width) {
            throw scope.error(Code.packedTooWide, declaration.syntax.packedOffset, "'\(declaration.name)' has \(bits) bits, more than \(width > 0 ? width : 64).")
        }
        declaration.packedBits = bits
        declaration.packedWidth = width > 0 ? width : bits <= 8 ? 8 : bits <= 16 ? 16 : bits <= 32 ? 32 : 64
    }

    /// A reached type (`asRoot` false) keeps the anchors that the records enclosing it hold, which its root has checked.
    static func bind(_ root: GesResolvedDeclaration, _ parameters: GesSchemaParameters, asRoot: Bool = true) throws -> GesBoundSchema {
        if root.isAbstract { throw root.scope.error(Code.invalidAbstract, root.offset, "'\(root.name)' is abstract; it is never encoded.") }
        try refuseAddedFields(root)
        if asRoot { try GesSchemaAnchors.checkRoot(root) }
        var declarations: [GesResolvedDeclaration] = []
        var reached: [String: GesSchemaTypeSyntax] = [:]
        try GesSchemaCanonical.reach(root, &declarations, &reached)
        let hash = GesSchemaCanonical.hash(try GesSchemaCanonical.form(root))
        var lines = GesSchemaCanonical.hex(hash) + "\n"
        for name in reached.keys.sorted(by: GesText.scalarLess) {
            guard let value = parameters.value(name) else { throw root.scope.error(Code.unknownName, root.offset, "Parameter '\(name)' has no value.") }
            try checkKind(root, name, reached[name]!, value)
            lines += "\(name) \(value.number.canonical)\n"
        }
        let bindingHash = GesSchemaCanonical.hash(lines)
        if root.kind == .messages {
            let members = try root.members.map { try bindNodes($0, parameters, hash, bindingHash) }
            let largest = members.map(\.maxBitCount).max() ?? 0
            // The set's parameters come first, then the member index and the message.
            let own = try bindNodes(root, parameters, hash, bindingHash)
            let width = bitLength(UInt64(members.count) - 1)
            let total = own.maxBitCount + largest + Int64(width)
            if total > maximumByteCount * 8 { throw root.scope.error(Code.tooLarge, root.offset, "The largest encoding of '\(root.name)' exceeds \(maximumByteCount) bytes.") }
            return GesBoundSchema(
                schema: root.schema!,
                name: root.name,
                kind: .messages,
                nodes: own.nodes,
                infos: own.infos,
                members: members,
                memberWidth: width,
                maxByteCount: Int((total + 7) / 8),
                maxBitCount: total,
                hash: hash,
                bindingHash: bindingHash,
                labels: own.labels
            )
        }
        return try bindNodes(root, parameters, hash, bindingHash)
    }

    // The values a document check uses must have their declared kind and unit, as at binding; others stay unchecked.
    @_spi(Syntax) public static func checkParameters(_ root: GesResolvedDeclaration, _ parameters: GesSchemaParameters) throws {
        var declarations: [GesResolvedDeclaration] = []
        var reached: [String: GesSchemaTypeSyntax] = [:]
        try GesSchemaCanonical.reach(root, &declarations, &reached)
        for name in reached.keys.sorted(by: GesText.scalarLess) {
            if let value = parameters.value(name) { try checkKind(root, name, reached[name]!, value) }
        }
    }

    // The same from the description, which holds the reached parameters already, so that checking a message allocates nothing.
    @_spi(Syntax) public static func checkParameters(_ root: GesSchema, _ parameters: GesSchemaParameters) throws {
        for parameter in root.parameters {
            if let value = parameters.value(parameter.name) { try checkKind(root.declaration, parameter.name, parameter.kind, parameter.unit, value) }
        }
    }

    private static func checkKind(_ root: GesResolvedDeclaration, _ name: String, _ declared: GesSchemaTypeSyntax, _ value: GesSchemaParameters.Value) throws {
        try checkKind(root, name, declared.kind, declared.unit, value)
    }

    private static func checkKind(_ root: GesResolvedDeclaration, _ name: String, _ kind: GesSchemaTypeKind, _ unit: GesQuantityUnit, _ value: GesSchemaParameters.Value) throws {
        if value.unit != unit || (value.isLiteral && value.isPercent != (kind == .percentage)) {
            throw root.scope.error(Code.unitMismatch, root.offset, "Parameter '\(name)' has another kind or unit.")
        }
    }

    // The nodes of one handle type on its own, with its version when it has one: the group, the id or the root's id, the
    // version and the part of a type with a part, as a field of the type would hold them. Generation lays them out.
    static func bindHandle(_ handle: GesResolvedHandle) throws -> (nodes: [GesSchemaNode], infos: [GesSchemaNodeInfo]) {
        var build = Build(parameters: GesSchemaParameters())
        let type = GesResolvedType(
            kind: .handle,
            unit: .none,
            tags: nil,
            max: nil,
            element: nil,
            constraints: GesResolvedConstraints(),
            axes: nil,
            reference: nil,
            referenceName: handle.name,
            offset: handle.offset
        )
        type.handle = handle
        type.versioned = handle.versioned
        try addType(&build, handle.scope, type, handle.name, "@" + handle.name, optional: false, key: false, 0)
        seal(&build.nodes)
        return (build.nodes, build.infos)
    }

    // The nodes of the value of an id of several values: the List and its element, or the fields of the record.
    static func bindId(_ scope: GesFileScope, _ type: GesResolvedType) throws -> (nodes: [GesSchemaNode], infos: [GesSchemaNodeInfo]) {
        var build = Build(parameters: GesSchemaParameters())
        if let record = type.reference {
            for field in record.fields { try addField(&build, field.scope, field, "", 0, top: false) }
        } else {
            try addType(&build, scope, type, "", "", optional: false, key: false, 0)
        }
        seal(&build.nodes)
        return (build.nodes, build.infos)
    }

    private static func bindNodes(_ declaration: GesResolvedDeclaration, _ parameters: GesSchemaParameters, _ hash: UInt64, _ bindingHash: UInt64) throws -> GesBoundSchema {
        var build = Build(parameters: parameters)
        build.levels[ObjectIdentifier(declaration)] = 1
        for field in declaration.fields { try addField(&build, field.scope, field, "", 0, top: true) }
        for tag in declaration.tags {
            var node = GesSchemaNode()
            node.kind = .boolean
            node.isTagBit = true
            node.width = 1
            node.next = build.nodes.count + 1
            build.nodes.append(node)
            var info = GesSchemaNodeInfo()
            info.name = tag
            info.path = "#" + tag
            build.infos.append(info)
        }
        seal(&build.nodes)
        var bits = cost(build.nodes, 0, build.nodes.count)
        // A packed record's delta is a change bit and its whole word.
        if declaration.kind == .schema { bits = max(bits, declaration.packedWidth > 0 ? 1 + bits : deltaCost(build.nodes)) }
        if bits > maximumByteCount * 8 { throw declaration.scope.error(Code.tooLarge, declaration.offset, "The largest encoding of '\(declaration.name)' exceeds \(maximumByteCount) bytes.") }
        return GesBoundSchema(
            schema: declaration.schema!,
            name: declaration.name,
            kind: declaration.kind,
            nodes: build.nodes,
            infos: build.infos,
            members: [],
            memberWidth: 0,
            maxByteCount: Int((bits + 7) / 8),
            maxBitCount: bits,
            deltaFieldCount: countFields(build.nodes, build.nodes.first?.key == true ? build.nodes[0].next : 0, build.nodes.count),
            hash: hash,
            bindingHash: bindingHash,
            labels: declaration.fields.map { $0.unlabeled ? "_" : $0.name }
        )
    }

    private static func countFields(_ nodes: [GesSchemaNode], _ start: Int, _ end: Int) -> Int {
        var count = 0
        var index = start
        while index < end {
            count += 1
            index = nodes[index].next
        }
        return count
    }

    private static func seal(_ nodes: inout [GesSchemaNode]) {
        for index in nodes.indices {
            nodes[index].after = nodes[index].next
            if nodes[index].kind == .group { nodes[index].childCount = countFields(nodes, index + 1, nodes[index].next) }
        }
        for union in nodes.indices where nodes[union].kind == .union {
            var alternative = union + 1
            while alternative < nodes[union].next {
                let end = nodes[alternative].next
                for index in alternative..<end where nodes[index].after == end { nodes[index].after = nodes[union].after }
                alternative = end
            }
        }
    }

    // The largest delta in bits: the key, then a change bit and the largest payload of each field.
    private static func deltaCost(_ nodes: [GesSchemaNode]) -> Int64 {
        let start = nodes.first?.key == true ? nodes[0].next : 0
        return min(maximumByteCount * 8 + 1, (start == 0 ? 0 : Int64(nodes[0].width)) + deltaCost(nodes, start, nodes.count))
    }

    private static func deltaCost(_ nodes: [GesSchemaNode], _ start: Int, _ end: Int) -> Int64 {
        let limit = maximumByteCount * 8 + 1
        var total: Int64 = 0
        var index = start
        while index < end {
            var payload = payloadCost(nodes, index)
            if nodes[index].optional { payload = 1 + max(payload, fullCost(nodes, index)) }
            total = min(limit, total + 1 + payload)
            index = nodes[index].next
        }
        return total
    }

    private static func payloadCost(_ nodes: [GesSchemaNode], _ index: Int) -> Int64 {
        let node = nodes[index]
        switch node.kind {
        case .boolean, .nothing:
            return 0
        case .group where node.packed:
            return fullCost(nodes, index)
        case .group:
            return deltaCost(nodes, index + 1, node.next)
        case .list where node.keyedElements:
            return keyedListCost(nodes, index)
        case .union:
            var largest: Int64 = 0
            var alternative = index + 1
            while alternative < node.next {
                largest = max(largest, max(fullCost(nodes, alternative), payloadCost(nodes, alternative)))
                alternative = nodes[alternative].next
            }
            return Int64(node.width) + largest
        default:
            return node.deltaRange > 0 ? 1 + Int64(max(node.deltaWidth, node.width)) : fullCost(nodes, index)
        }
    }

    // The form bit and the larger form: three counts, and a position and the larger of an element and its delta for each.
    private static func keyedListCost(_ nodes: [GesSchemaNode], _ index: Int) -> Int64 {
        let limit = maximumByteCount * 8 + 1
        let node = nodes[index]
        let delta = deltaCost(nodes, nodes[index + 2].next, nodes[index + 1].next)
        let each = Int64(node.positionWidth) + max(cost(nodes, index + 1, node.next), delta)
        let byElement = 3 * Int64(node.width) + min(node.maxCount, limit / max(each, 1) + 1) * each
        return min(limit, 1 + max(fullCost(nodes, index), byElement))
    }

    // The full encoding of a value, without its presence bit.
    private static func fullCost(_ nodes: [GesSchemaNode], _ index: Int) -> Int64 { cost(nodes, index, nodes[index].next) - (nodes[index].optional ? 1 : 0) }

    // The largest encoding in bits. Sums stop growing beyond the limit, so nothing overflows.
    private static func cost(_ nodes: [GesSchemaNode], _ start: Int, _ end: Int) -> Int64 {
        let limit = maximumByteCount * 8 + 1
        var full: Int64 = 0
        var index = start
        while index < end {
            let node = nodes[index]
            var field: Int64
            switch node.kind {
            case .boolean:
                field = 1
            case .text:
                field = Int64(node.width) + min(node.maxCount, limit) * 8
            case .list:
                let element = cost(nodes, index + 1, node.next)
                field = Int64(node.width) + (element == 0 ? 0 : min(node.maxCount, limit / max(element, 1) + 1) * element)
            case .group:
                field = cost(nodes, index + 1, node.next)
            case .union:
                var largest: Int64 = 0
                var alternative = index + 1
                while alternative < node.next {
                    largest = max(largest, cost(nodes, alternative, nodes[alternative].next))
                    alternative = nodes[alternative].next
                }
                field = Int64(node.width) + largest
            default:
                field = Int64(node.width)
            }
            if node.optional { field += 1 }
            full = min(full + field, limit)
            index = node.next
        }
        return full
    }

    private static func addField(_ build: inout Build, _ scope: GesFileScope, _ field: GesResolvedField, _ prefix: String, _ lists: Int, top: Bool) throws {
        let path = prefix.isEmpty ? field.name : prefix + "." + field.name
        let index = build.infos.count
        try addUnion(&build, scope, field.alternatives, field.name, path, optional: field.marker == .optional, key: top && field.marker == .key, lists)
        guard let fallback = field.defaultValue else { return }
        if fallback.kind == .number { try checkDefault(scope, defaultConstraints(field), fallback.value, fallback.offset, build.parameters) }
        if fallback.kind == .record { try checkRecord(scope, fallback, build.parameters) }
        build.infos[index].defaultValue = fallback
    }

    /// The constraints a number default meets: those of the field's type, or of a fixed List's element it fills.
    private static func defaultConstraints(_ field: GesResolvedField) -> GesResolvedConstraints {
        let type = field.alternatives[0]
        return type.exact ? type.element![0].constraints : type.constraints
    }

    /// The numbers of a record literal against the bounds its parameters decide.
    private static func checkRecord(_ scope: GesFileScope, _ fallback: GesResolvedDefault, _ parameters: GesSchemaParameters?) throws {
        for entry in fallback.record?.entries ?? [] {
            if entry.value.kind == .number {
                try checkDefault(scope, defaultConstraints(entry.field), entry.value.value, entry.value.offset, parameters)
            } else if entry.value.kind == .record {
                try checkRecord(scope, entry.value, parameters)
            }
        }
    }

    private static func addUnion(_ build: inout Build, _ scope: GesFileScope, _ alternatives: [GesResolvedType], _ name: String, _ path: String, optional: Bool, key: Bool, _ lists: Int) throws {
        if alternatives.count == 1 { return try addType(&build, scope, alternatives[0], name, path, optional: optional, key: key, lists) }
        try checkNodeCount(build, scope, alternatives[0].offset)
        let index = build.nodes.count
        var node = GesSchemaNode()
        node.kind = .union
        node.optional = optional
        node.maxIndex = UInt64(alternatives.count) - 1
        node.width = bitLength(node.maxIndex)
        build.nodes.append(node)
        var info = GesSchemaNodeInfo()
        info.name = name
        info.path = path
        build.infos.append(info)
        let byUnit = alternatives.count(where: { $0.kind == .quantity }) > 1
        for alternative in alternatives {
            let alternativePath = path + ":" + GesSchemaType.alternativeTypeName(alternative.kind, alternative.referenceName, alternative.unit, byUnit: byUnit)
            if alternative.kind == .nothing {
                try checkNodeCount(build, scope, alternative.offset)
                var nothing = GesSchemaNode()
                nothing.kind = .nothing
                nothing.next = build.nodes.count + 1
                build.nodes.append(nothing)
                var nothingInfo = GesSchemaNodeInfo()
                nothingInfo.name = name
                nothingInfo.path = alternativePath
                nothingInfo.valueKind = .nothing
                build.infos.append(nothingInfo)
            } else {
                try addType(&build, scope, alternative, name, alternativePath, optional: false, key: false, lists)
            }
        }
        build.nodes[index].next = build.nodes.count
    }

    private static let openFailure = "A :Failure without a set of tags has no hard limit and is only for documents and values."

    private static func addType(_ build: inout Build, _ scope: GesFileScope, _ type: GesResolvedType, _ name: String, _ path: String, optional: Bool, key: Bool, _ lists: Int) throws {
        try checkNodeCount(build, scope, type.offset)
        let index = build.nodes.count
        var node = GesSchemaNode()
        node.optional = optional
        node.key = key
        var info = GesSchemaNodeInfo()
        info.name = name
        info.path = path
        info.valueKind = type.kind
        info.unit = type.unit
        // The node keeps its place before its children.
        build.nodes.append(node)
        build.infos.append(info)
        switch type.kind {
        case .boolean:
            node.kind = .boolean
            node.width = 1
        case .number, .percentage, .quantity:
            try number(build.parameters, scope, type.constraints, type.offset, &node)
        case .duration:
            // Each part the form holds, an integer over its bound; an exact Duration's milliseconds over its range.
            node.kind = .group
            for part in 0..<3 where GesSchemaTemporal.holds(type.durationForm, part) {
                let bound = GesSchemaTemporal.partBounds[part]
                var range = GesResolvedConstraints()
                range.integer = true
                if part == 2, let lower = type.constraints.lower, let upper = type.constraints.upper {
                    range.lower = GesResolvedValue(value: lower.value, offset: type.offset)
                    range.upper = GesResolvedValue(value: upper.value, offset: type.offset)
                } else {
                    range.lower = GesResolvedValue(value: GesSchemaDecimal(-bound, 0), offset: type.offset)
                    range.upper = GesResolvedValue(value: GesSchemaDecimal(bound, 0), offset: type.offset)
                }
                try addAxis(&build, scope, GesSchemaTemporal.partNames[part], range, path, type.offset)
            }
        case let temporal where temporal.isTemporal:
            // The count as an integer with a range: `between`, or the full range of the type (specs/Schemas.md#date-and-time).
            var counts = GesResolvedConstraints()
            counts.integer = true
            counts.lower = GesResolvedValue(value: type.constraints.lower?.value ?? GesSchemaDecimal(GesSchemaTemporal.lower(temporal), 0), offset: type.offset)
            counts.upper = GesResolvedValue(value: type.constraints.upper?.value ?? GesSchemaDecimal(GesSchemaTemporal.upper(temporal), 0), offset: type.offset)
            try number(build.parameters, scope, counts, type.offset, &node)
        case .tag:
            guard let tags = type.tags else {
                guard let max = type.max else { throw scope.error(Code.notEncodable, type.offset, "A Tag without a set or max has no hard limit.") }
                node.kind = .text
                node.isTagText = true
                node.maxCount = max
                node.width = bitLength(UInt64(max))
                break
            }
            node.kind = .tag
            info.tags = tags
            info.tagSet = type.tagSet
            node.maxIndex = UInt64(tags.count) - 1
            node.width = bitLength(node.maxIndex)
        case .flags:
            let members = type.tags ?? []
            node.kind = .flags
            info.tags = members
            node.width = members.count
            node.maxIndex = members.count == 64 ? .max : (1 << UInt64(members.count)) - 1
        case .text, .bytes:
            guard let max = type.max else { throw scope.error(Code.notEncodable, type.offset, "A \(type.kind.rawValue) without max has no hard limit.") }
            node.kind = .text
            node.isBytes = type.kind == .bytes
            node.trimmed = !node.isBytes && !type.untrimmed
            node.maxCount = max
            node.width = bitLength(UInt64(max))
        case .list where type.recursion.map { (build.levels[ObjectIdentifier($0)] ?? 0) >= type.depth } ?? false:
            // The deepest level of a recursive List holds no element: it is empty, so it takes no bits and no list nesting.
            node.kind = .list
            node.depthLimit = type.depth
        case .list:
            guard let element = type.element, let max = type.max else { throw scope.error(Code.notEncodable, type.offset, "A List without element type and max has no hard limit.") }
            if lists >= maximumListNesting { throw scope.error(Code.notEncodable, type.offset, "Lists nest at most \(maximumListNesting) levels for encoding.") }
            node.kind = .list
            node.maxCount = max
            node.fixed = type.exact
            node.width = type.exact ? 0 : bitLength(UInt64(max))
            node.keyedElements = element.count == 1 && element[0].kind == .reference && element[0].reference?.fields.first?.marker == .key
            if type.exact && node.keyedElements { throw scope.error(Code.invalidConstraint, type.offset, "A List of keyed records has a count; it cannot be fixed.") }
            node.positionWidth = bitLength(UInt64(max - 1))
            try addUnion(&build, scope, element, "[]", path + "[]", optional: false, key: false, lists + 1)
            if !build.nodes[(index + 1)...].contains(where: { $0.width > 0 || $0.optional }) { throw scope.error(Code.notEncodable, type.offset, "A List element without bits has a count that no data limits.") }
        case .dice:
            guard let max = type.max else { throw scope.error(Code.notEncodable, type.offset, "A Dice without max has no hard limit.") }
            if lists >= maximumListNesting { throw scope.error(Code.notEncodable, type.offset, "Lists nest at most \(maximumListNesting) levels for encoding.") }
            try checkDice(scope, type.constraints, type.offset, build.parameters)
            node.kind = .list
            node.maxCount = max
            node.width = bitLength(UInt64(max))
            try checkNodeCount(build, scope, type.offset)
            var roll = GesSchemaNode()
            roll.next = build.nodes.count + 1
            try number(build.parameters, scope, rollConstraints(type.constraints), type.offset, &roll)
            build.nodes.append(roll)
            var rollInfo = GesSchemaNodeInfo()
            rollInfo.name = "[]"
            rollInfo.path = path + "[]"
            rollInfo.valueKind = .number
            build.infos.append(rollInfo)
        case .point, .vector:
            node.kind = .group
            try addAxes(&build, scope, type, path, ["x", "y", "z"])
        case .box:
            // Two corners of the axes of the block, each a Point; the value orders them.
            node.kind = .group
            try addCorner(&build, scope, type, "lower", path + ".lower", ["x", "y", "z"])
            try addCorner(&build, scope, type, "upper", path + ".upper", ["x", "y", "z"])
        case .disc:
            // A centre Point in the plane z = 0 and a radius, of the axes of the block.
            node.kind = .group
            try addCorner(&build, scope, type, "center", path + ".center", ["x", "y"])
            try addAxes(&build, scope, type, path, ["radius"])
        case .poly:
            // A List of Points in the plane z = 0.
            guard let max = type.max else { throw scope.error(Code.notEncodable, type.offset, "A Poly without max has no hard limit.") }
            if lists >= maximumListNesting { throw scope.error(Code.notEncodable, type.offset, "Lists nest at most \(maximumListNesting) levels for encoding.") }
            node.kind = .list
            node.maxCount = max
            node.width = bitLength(UInt64(max))
            node.positionWidth = bitLength(UInt64(max - 1))
            try addCorner(&build, scope, type, "[]", path + "[]", ["x", "y"])
            if !build.nodes[(index + 1)...].contains(where: { $0.width > 0 || $0.optional }) { throw scope.error(Code.notEncodable, type.offset, "A Poly point without bits has a count that no data limits.") }
        case .reference:
            node.kind = .group
            info.schemaName = type.referenceName
            let reference = type.reference!
            node.packed = reference.isPacked
            let level = build.levels[ObjectIdentifier(reference)] ?? 0
            build.levels[ObjectIdentifier(reference)] = level + 1
            for field in reference.fields { try addField(&build, field.scope, field, path, lists, top: false) }
            build.levels[ObjectIdentifier(reference)] = level == 0 ? nil : level
        case .failure:
            // The tag of the closed set. With details of the schema that `with` names it is laid out like a record of two fields,
            // the tag and the details, which a failure may leave out (specs/Schemas.md#failures).
            guard let reasons = type.tags else { throw scope.error(Code.notEncodable, type.offset, openFailure) }
            guard let details = type.details else {
                node.kind = .tag
                info.tags = reasons
                node.maxIndex = UInt64(reasons.count - 1)
                node.width = bitLength(node.maxIndex)
                break
            }
            node.kind = .group
            let tag = GesResolvedType(
                kind: .tag,
                unit: .none,
                tags: reasons,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: "",
                offset: type.offset
            )
            try addType(&build, scope, tag, "tag", path + ".tag", optional: false, key: false, lists)
            try addType(&build, scope, details[0], "details", path + ".details", optional: true, key: false, lists)
        case .handle:
            // The identity: the id, or the root id of a type with a root; the version for `~`, an attached type's its
            // root's; the part, if the type has one.
            let handle = type.handle!
            try checkRootReach(scope, handle, type.offset, build.levels)
            node.kind = .group
            info.schemaName = handle.name
            info.handleView = type.projection?.name
            node.keyedHandle = handle.isKeyed
            let identity = handle.root ?? handle
            try addIdentity(&build, identity, "id", path + ".id", lists)
            if type.versioned { try addVersion(&build, handle.versionOwner, path + ".version", lists) }
            if handle.hasPart { try addIdentity(&build, handle, "part", path + ".part", lists) }
        case .map:
            // Entries in ascending key order, each an entry group of the key and the value.
            guard let mapKey = type.handle else {
                throw scope.error(Code.notEncodable, type.offset, "A \(type.kind.rawValue) has no width and is only for documents.")
            }
            guard let max = type.max else { throw scope.error(Code.notEncodable, type.offset, "A Map without max has no hard limit.") }
            if lists >= maximumListNesting { throw scope.error(Code.notEncodable, type.offset, "Lists nest at most \(maximumListNesting) levels for encoding.") }
            node.kind = .list
            node.maxCount = max
            node.width = bitLength(UInt64(max))
            node.positionWidth = bitLength(UInt64(max - 1))
            try checkNodeCount(build, scope, type.offset)
            let entry = build.nodes.count
            var entryNode = GesSchemaNode()
            entryNode.kind = .group
            build.nodes.append(entryNode)
            var entryInfo = GesSchemaNodeInfo()
            entryInfo.name = "[]"
            entryInfo.path = path + "[]"
            entryInfo.valueKind = .map
            build.infos.append(entryInfo)
            let key = GesResolvedType(
                kind: .handle,
                unit: .none,
                tags: nil,
                max: nil,
                element: nil,
                constraints: GesResolvedConstraints(),
                axes: nil,
                reference: nil,
                referenceName: mapKey.name,
                offset: type.offset
            )
            key.handle = mapKey
            try addType(&build, scope, key, "key", path + "[].key", optional: false, key: false, lists + 1)
            try addUnion(&build, scope, type.element!, "value", path + "[].value", optional: false, key: false, lists + 1)
            build.nodes[entry].next = build.nodes.count
        default:
            throw scope.error(Code.notEncodable, type.offset, "A \(type.kind.rawValue) has no width and is only for documents.")
        }
        node.next = build.nodes.count
        build.nodes[index] = node
        build.infos[index] = info
    }

    // The id or part of a handle, a number or a Text, which names an object exactly and so is never trimmed.
    private static func addIdentity(_ build: inout Build, _ handle: GesResolvedHandle, _ name: String, _ path: String, _ lists: Int) throws {
        try addType(&build, handle.scope, handle.id, name, path, optional: false, key: false, lists)
        build.nodes[build.nodes.count - 1].trimmed = false
        build.nodes[build.nodes.count - 1].holdsIdValues = handle.id.idForm != nil
        build.infos[build.infos.count - 1].idForm = handle.id.idForm
    }

    // A handle's version: a revision as its integer, a hash as its bytes without a count.
    private static func addVersion(_ build: inout Build, _ identity: GesResolvedHandle, _ path: String, _ lists: Int) throws {
        if let revision = identity.revision {
            try addType(&build, identity.scope, revision, "version", path, optional: false, key: false, lists)
            return
        }
        try checkNodeCount(build, identity.scope, identity.offset)
        var node = GesSchemaNode()
        node.kind = .text
        node.isBytes = true
        node.fixed = true
        node.maxCount = identity.versionKind == .sha1 ? 20 : 32
        node.next = build.nodes.count + 1
        build.nodes.append(node)
        var info = GesSchemaNodeInfo()
        info.name = "version"
        info.path = path
        info.valueKind = .bytes
        build.infos.append(info)
    }

    // A handle of a type with a root reached from the state of its own root would repeat the root's identity in each element;
    // a relative encoding is an open point.
    private static func checkRootReach(_ scope: GesFileScope, _ handle: GesResolvedHandle, _ offset: Int, _ levels: [ObjectIdentifier: Int]) throws {
        if let root = handle.root, let rootState = root.state, levels[ObjectIdentifier(rootState)] != nil {
            throw scope.error(Code.notEncodable, offset, "'@\(handle.name)' inside the state of its root '@\(root.name)' points into its own root's value; each element would repeat the root's identity, so it has no encoding.")
        }
    }

    // Added fields have no encoding, since the other side of a connection cannot tell that it lacks them: the schema hashes leave them
    // out (specs/Schemas.md#added-fields). This is the one place that says so; everything behind it binds and encodes them like any
    // field.
    static func refuseAddedFields(_ root: GesResolvedDeclaration) throws {
        for error in try addedFieldErrors(root) { throw error }
    }

    // The same while the set loads, with one error for each block.
    static func reportAddedFields(_ root: GesResolvedDeclaration) {
        do {
            for error in try addedFieldErrors(root) { root.scope.report(error) }
        } catch { root.scope.report(error) }
    }

    private static func addedFieldErrors(_ root: GesResolvedDeclaration) throws -> [GesSchemaError] {
        var errors: [GesSchemaError] = []
        var reached: [GesResolvedDeclaration] = []
        var parameters: [String: GesSchemaTypeSyntax] = [:]
        try GesSchemaCanonical.reach(root, &reached, &parameters)
        for declaration in reached {
            var block: GesSourceLocation?
            for field in declaration.added where field.addedBy != block {
                block = field.addedBy
                let link = declaration === root ? "and" : "which it reaches, and"
                let message = "'\(root.name)' cannot be encoded: this block adds fields to ':\(declaration.name)', \(link) added fields have no encoding."
                errors.append(field.scope.error(Code.notEncodable, field.addedAt, message, other: declaration.scope.location(declaration.offset)))
            }
        }
        return errors
    }

    // References expand into nodes, so a small source can ask for more than any encoding holds.
    // The encodability of a wire root as far as it is known without parameter values: the same conditions as binding, in
    // the same depth-first order, so that `check` reports what binding would. Bounds that a parameter decides stay binding
    // errors.
    static func checkEncodable(_ root: GesResolvedDeclaration) {
        reportAddedFields(root)
        var known: Set<EncodableVisit> = []
        var levels: [ObjectIdentifier: Int] = [:]
        if root.kind == .messages {
            checkEncodable(root, 0, &known, &levels)
            for member in root.members { checkEncodable(member, 0, &known, &levels) }
            return
        }
        checkEncodable(root, 0, &known, &levels)
    }

    private struct EncodableVisit: Hashable {
        @_spi(Syntax) public let declaration: ObjectIdentifier
        let lists: Int
        let level: Int
    }

    private static func checkEncodable(_ declaration: GesResolvedDeclaration, _ lists: Int, _ known: inout Set<EncodableVisit>, _ levels: inout [ObjectIdentifier: Int]) {
        let outer = levels[ObjectIdentifier(declaration)] ?? 0
        guard known.insert(EncodableVisit(declaration: ObjectIdentifier(declaration), lists: lists, level: outer + 1)).inserted else { return }
        levels[ObjectIdentifier(declaration)] = outer + 1
        // An added field is an error already.
        for field in declaration.declared {
            do {
                if field.alternatives.count == 1 {
                    try checkEncodable(field.scope, field.alternatives[0], lists, &known, &levels)
                } else {
                    for alternative in field.alternatives where alternative.kind != .nothing { try checkEncodable(field.scope, alternative, lists, &known, &levels) }
                }
            } catch { field.scope.report(error) }
        }
        levels[ObjectIdentifier(declaration)] = outer == 0 ? nil : outer
    }

    private static func checkEncodable(_ scope: GesFileScope, _ type: GesResolvedType, _ lists: Int, _ known: inout Set<EncodableVisit>, _ levels: inout [ObjectIdentifier: Int]) throws {
        switch type.kind {
        case .boolean, .point, .vector, .box, .disc:
            for axis in type.axes ?? [] { try checkWrapping(scope, axis.constraints, type.offset) }
        case .poly:
            if type.max == nil { throw scope.error(Code.notEncodable, type.offset, "A Poly without max has no hard limit.") }
            if lists >= maximumListNesting { throw scope.error(Code.notEncodable, type.offset, "Lists nest at most \(maximumListNesting) levels for encoding.") }
            for axis in type.axes ?? [] { try checkWrapping(scope, axis.constraints, type.offset) }
            if type.axes?.isEmpty == true { throw scope.error(Code.notEncodable, type.offset, "A Poly point without bits has a count that no data limits.") }
        case .number, .percentage, .quantity:
            try checkWrapping(scope, type.constraints, type.offset)
        case let temporal where temporal.isTemporal:
            break
        case .tag:
            if type.tags == nil && type.max == nil { throw scope.error(Code.notEncodable, type.offset, "A Tag without a set or max has no hard limit.") }
        case .flags:
            break
        case .text, .bytes:
            if type.max == nil { throw scope.error(Code.notEncodable, type.offset, "A \(type.kind.rawValue) without max has no hard limit.") }
        case .list where type.recursion.map { (levels[ObjectIdentifier($0)] ?? 0) >= type.depth } ?? false:
            break
        case .list:
            guard let element = type.element, type.max != nil else { throw scope.error(Code.notEncodable, type.offset, "A List without element type and max has no hard limit.") }
            if lists >= maximumListNesting { throw scope.error(Code.notEncodable, type.offset, "Lists nest at most \(maximumListNesting) levels for encoding.") }
            if element.count == 1 {
                try checkEncodable(scope, element[0], lists + 1, &known, &levels)
            } else {
                for alternative in element where alternative.kind != .nothing { try checkEncodable(scope, alternative, lists + 1, &known, &levels) }
            }
            if !hasBits(element) { throw scope.error(Code.notEncodable, type.offset, "A List element without bits has a count that no data limits.") }
        case .dice:
            if type.max == nil { throw scope.error(Code.notEncodable, type.offset, "A Dice without max has no hard limit.") }
            if lists >= maximumListNesting { throw scope.error(Code.notEncodable, type.offset, "Lists nest at most \(maximumListNesting) levels for encoding.") }
        case .reference:
            checkEncodable(type.reference!, lists, &known, &levels)
        case .failure:
            if type.tags == nil { throw scope.error(Code.notEncodable, type.offset, openFailure) }
            if let details = type.reference { checkEncodable(details, lists, &known, &levels) }
        case .handle:
            try checkRootReach(scope, type.handle!, type.offset, levels)
        case .map where type.handle != nil:
            if type.max == nil { throw scope.error(Code.notEncodable, type.offset, "A Map without max has no hard limit.") }
            if lists >= maximumListNesting { throw scope.error(Code.notEncodable, type.offset, "Lists nest at most \(maximumListNesting) levels for encoding.") }
            try checkRootReach(scope, type.handle!, type.offset, levels)
            for alternative in type.element! where alternative.kind != .nothing { try checkEncodable(scope, alternative, lists + 1, &known, &levels) }
        default:
            throw scope.error(Code.notEncodable, type.offset, "A \(type.kind.rawValue) has no width and is only for documents.")
        }
    }

    private static func checkWrapping(_ scope: GesFileScope, _ constraints: GesResolvedConstraints, _ offset: Int) throws {
        if constraints.wrapping && constraints.step == nil && !constraints.integer {
            throw scope.error(Code.notEncodable, offset, "A wrapping field without a step or integer has no index and is only for documents.")
        }
    }

    // Whether an element takes bits whatever the parameters: only a Tag of one tag, a Nothing and a schema of such fields have none.
    private static func hasBits(_ alternatives: [GesResolvedType]) -> Bool { alternatives.count > 1 || hasBits(alternatives[0]) }

    private static func hasBits(_ type: GesResolvedType) -> Bool {
        switch type.kind {
        case .tag: return type.tags?.count != 1
        case .nothing: return false
        case .point, .vector, .box, .disc: return type.axes.map { !$0.isEmpty } ?? true
        // A broken field may have some.
        case .reference: return type.reference!.isIncomplete || type.reference!.fields.contains { $0.marker == .optional || hasBits($0.alternatives) }
        default: return true
        }
    }

    private static func checkNodeCount(_ build: Build, _ scope: GesFileScope, _ offset: Int) throws {
        if build.nodes.count >= maximumNodeCount { throw scope.error(Code.tooLarge, offset, "A bound layout has at most \(maximumNodeCount) fields.") }
    }

    // The axes of a block among `all`, the letters x, y and z or the word radius, or each of them as a binary64 without one.
    private static func addAxes(_ build: inout Build, _ scope: GesFileScope, _ type: GesResolvedType, _ path: String, _ all: [String]) throws {
        if let axes = type.axes {
            for axis in axes where all.contains(axis.axis) { try addAxis(&build, scope, axis.axis, axis.constraints, path, type.offset) }
        } else {
            for axis in all { try addAxis(&build, scope, axis, GesResolvedConstraints(), path, type.offset) }
        }
    }

    // A corner of a Box, a point of a Poly or the centre of a Disc: a Point of the type's unit and axes.
    private static func addCorner(_ build: inout Build, _ scope: GesFileScope, _ type: GesResolvedType, _ name: String, _ path: String, _ all: [String]) throws {
        try checkNodeCount(build, scope, type.offset)
        let index = build.nodes.count
        var node = GesSchemaNode()
        node.kind = .group
        var info = GesSchemaNodeInfo()
        info.name = name
        info.path = path
        info.valueKind = .point
        info.unit = type.unit
        build.nodes.append(node)
        build.infos.append(info)
        try addAxes(&build, scope, type, path, all)
        build.nodes[index].next = build.nodes.count
    }

    private static func addAxis(_ build: inout Build, _ scope: GesFileScope, _ axis: String, _ constraints: GesResolvedConstraints, _ path: String, _ offset: Int) throws {
        try checkNodeCount(build, scope, offset)
        var node = GesSchemaNode()
        node.next = build.nodes.count + 1
        try number(build.parameters, scope, constraints, offset, &node)
        build.nodes.append(node)
        var info = GesSchemaNodeInfo()
        info.name = axis
        info.path = path + "." + axis
        info.valueKind = .number
        build.infos.append(info)
    }

    // The rolls of a Dice are positive Int32 values.
    private static func rollConstraints(_ constraints: GesResolvedConstraints) -> GesResolvedConstraints {
        var rolls = GesResolvedConstraints()
        rolls.integer = true
        rolls.lower = constraints.lower ?? GesResolvedValue(value: GesSchemaDecimal(1, 0))
        rolls.upper = constraints.upper ?? GesResolvedValue(value: GesSchemaDecimal(Int64(Int32.max), 0))
        return rolls
    }

    static func checkDice(_ scope: GesFileScope, _ constraints: GesResolvedConstraints, _ offset: Int, _ parameters: GesSchemaParameters?) throws {
        let rolls = rollConstraints(constraints)
        let numeric = try compute(scope, rolls, parameters)
        if (parameters != nil || !rolls.lower!.isParameter) && numeric.lower < 1 { throw scope.error(Code.invalidBound, offset, "A Dice roll is at least 1.") }
        if (parameters != nil || !rolls.upper!.isParameter) && numeric.upper > Int64(Int32.max) { throw scope.error(Code.invalidBound, offset, "A Dice roll fits Int32.") }
    }

    private static func number(_ parameters: GesSchemaParameters, _ scope: GesFileScope, _ constraints: GesResolvedConstraints, _ offset: Int, _ node: inout GesSchemaNode) throws {
        let numeric = try compute(scope, constraints, parameters)
        node.hasRange = constraints.lower != nil
        node.wrapping = constraints.wrapping
        if constraints.step != nil {
            node.kind = .quantized
            node.p = numeric.p
            node.tenPower = scale(1, numeric.k) ?? 1
            node.pBinary = Double(numeric.p)
            node.sBinary = Double(node.tenPower)
            node.lower = numeric.lower
            let span = UInt64(numeric.upper - numeric.lower)
            node.maxIndex = constraints.wrapping ? span - 1 : span
            node.width = bitLength(node.maxIndex)
            node.lowerValue = Double(numeric.lower * numeric.p) / node.sBinary
            node.upperValue = Double(numeric.upper * numeric.p) / node.sBinary
        } else if constraints.integer {
            node.kind = .integer
            node.lower = numeric.lower
            if node.hasRange {
                let span = UInt64(bitPattern: numeric.upper) &- UInt64(bitPattern: numeric.lower)
                node.maxIndex = constraints.wrapping ? span - 1 : span
                node.width = bitLength(node.maxIndex)
            } else {
                node.maxIndex = .max
                node.width = 64
            }
        } else {
            if constraints.wrapping { throw scope.error(Code.notEncodable, offset, "A wrapping field without a step or integer has no index and is only for documents.") }
            node.kind = .float
            node.width = 64
            if node.hasRange {
                node.lowerValue = binary(constraints.lower!, parameters)
                node.upperValue = binary(constraints.upper!, parameters)
            }
        }
        if let delta = constraints.delta {
            node.deltaRange = numeric.deltaRange
            node.deltaWidth = bitLength(numeric.deltaRange * 2)
            if node.deltaWidth >= node.width { throw scope.error(Code.invalidConstraint, delta.offset, "A delta range is narrower than its field.") }
        }
    }

    private static func binary(_ value: GesResolvedValue, _ parameters: GesSchemaParameters) -> Double {
        let number = value.isParameter ? (parameters.value(value.parameter)?.number ?? value.value) : value.value
        return Double(number.canonical) ?? 0
    }
}
