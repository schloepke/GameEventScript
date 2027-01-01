// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The operations of a checked computed expression.
@_spi(Syntax) public enum GesComputedOp: Sendable, CaseIterable {
    /// A number, percentage or Boolean literal.
    case literal
    /// A field of the record.
    case field
    /// A field of a list element, or the element itself.
    case item
    /// Unary minus.
    case negate
    /// `not`.
    case not
    /// `abs`.
    case abs
    /// `+`.
    case add
    /// `-`.
    case subtract
    /// `*`.
    case multiply
    /// `/`.
    case divide
    /// `<`.
    case less
    /// `<=`.
    case lessOrEqual
    /// `>`.
    case greater
    /// `>=`.
    case greaterOrEqual
    /// `=`.
    case equal
    /// `<>`.
    case notEqual
    /// `and`.
    case and
    /// `or`.
    case or
    /// `value when condition, …, otherwise fallback`.
    case choice
    /// `min of`.
    case min
    /// `max of`.
    case max
    /// `clamp … between … and …`.
    case clamp
    /// `default`.
    case `default`
    /// `has value`.
    case hasValue
    /// `[:sum]`.
    case sum
    /// `[:count]` and `[:count item where condition]`.
    case count
    /// `[:any item where condition]`.
    case any
    /// `[:all item where condition]`.
    case all
    /// `^`, `²` and `³`.
    case power
    /// `sqrt` and `√`.
    case sqrt
    /// `cbrt` and `∛`.
    case cbrt
    /// `sin`.
    case sin
    /// `cos`.
    case cos
    /// `tan`.
    case tan
    /// `asin`.
    case asin
    /// `acos`.
    case acos
    /// `atan`.
    case atan
    /// `atan2`.
    case atan2
    /// `hypot`.
    case hypot
    /// `exp`.
    case exp
    /// `ln`.
    case ln
    /// `floor`.
    case floor
    /// `ceil`.
    case ceil
    /// `truncate`.
    case truncate
    /// `round half even`.
    case roundHalfEven
    /// `round half up`.
    case roundHalfUp
    /// `round half down`.
    case roundHalfDown
    /// `rad`.
    case rad
    /// `deg`.
    case deg
    /// `:Vector(…)`.
    case vector
    /// `:Point(…)`.
    case point
    /// `:Box(lower:, upper:)`.
    case box
    /// `:Box(center:, size:)`.
    case boxAround
    /// `:Disc(center:, radius:)`.
    case disc
    /// `:Disc(radius:)`.
    case discAround
    /// `:Poly(points: [a, b, …])`.
    case poly
    /// `:Poly(points: list)` or `:Poly(points: list[:select item => point])`.
    case polyOf
    /// A part of a spatial value, such as `.x`, `.center` or `.radius`.
    case part
    /// `.points[:count]` of a Poly.
    case pointCount
    /// `self`, the handle of the entry a visibility rule tests.
    case `self`
    /// `party.name`, a party value (the path's only name) of the network whose visibility rule reads it.
    case party
    /// A meta member (the path's only name) of the handle that the child gives: `root`, the root's handle, or `id` or `part`,
    /// a Number.
    case meta

    /// The name in the canonical form and the layouts.
    @_spi(Syntax) public var name: String {
        switch self {
        case .literal: "literal"
        case .field: "field"
        case .item: "item"
        case .negate: "negate"
        case .not: "not"
        case .abs: "abs"
        case .add: "add"
        case .subtract: "subtract"
        case .multiply: "multiply"
        case .divide: "divide"
        case .less: "less"
        case .lessOrEqual: "lessOrEqual"
        case .greater: "greater"
        case .greaterOrEqual: "greaterOrEqual"
        case .equal: "equal"
        case .notEqual: "notEqual"
        case .and: "and"
        case .or: "or"
        case .choice: "choice"
        case .min: "min"
        case .max: "max"
        case .clamp: "clamp"
        case .default: "default"
        case .hasValue: "hasValue"
        case .sum: "sum"
        case .count: "count"
        case .any: "any"
        case .all: "all"
        case .power: "power"
        case .sqrt: "sqrt"
        case .cbrt: "cbrt"
        case .sin: "sin"
        case .cos: "cos"
        case .tan: "tan"
        case .asin: "asin"
        case .acos: "acos"
        case .atan: "atan"
        case .atan2: "atan2"
        case .hypot: "hypot"
        case .exp: "exp"
        case .ln: "ln"
        case .floor: "floor"
        case .ceil: "ceil"
        case .truncate: "truncate"
        case .roundHalfEven: "roundHalfEven"
        case .roundHalfUp: "roundHalfUp"
        case .roundHalfDown: "roundHalfDown"
        case .rad: "rad"
        case .deg: "deg"
        case .vector: "vector"
        case .point: "point"
        case .box: "box"
        case .boxAround: "boxAround"
        case .disc: "disc"
        case .discAround: "discAround"
        case .poly: "poly"
        case .polyOf: "polyOf"
        case .part: "part"
        case .pointCount: "pointCount"
        case .`self`: "self"
        case .party: "party"
        case .meta: "meta"
        }
    }

    /// Whether the operation is a function or a power, whose helpers generated code holds only where a field uses one.
    @_spi(Syntax) public var isFunction: Bool {
        switch self {
        case .power, .sqrt, .cbrt, .sin, .cos, .tan, .asin, .acos, .atan, .atan2, .hypot, .exp, .ln, .floor, .ceil, .truncate, .roundHalfEven,
            .roundHalfUp, .roundHalfDown, .rad, .deg:
            true
        default: false
        }
    }
}

/// The static type of a node: a number with a unit, a percentage, a Boolean, a spatial value with a unit, a record or list
/// that only a path, `has value` or an aggregate reads, a closed Tag or a handle, which only `=`, `<>` and `has value`
/// read, or a date and time value, which comparisons, choices, `default`, `has value` and its numeric parts read.
@_spi(Syntax) public enum GesComputedType: String, Sendable {
    /// A number with its unit.
    case number = "Number"
    /// A percentage ratio.
    case percentage = "Percentage"
    /// A Boolean.
    case boolean = "Boolean"
    /// A record, or a field that is read only by `has value`.
    case record = "Record"
    /// A list.
    case list = "List"
    /// A Vector with its unit.
    case vector = "Vector"
    /// A Point with its unit.
    case point = "Point"
    /// A Box with its unit.
    case box = "Box"
    /// A Disc with its unit.
    case disc = "Disc"
    /// A Poly with its unit.
    case poly = "Poly"
    /// A Tag of a closed set, or a tag literal.
    case tag = "Tag"
    /// A handle of one handle type.
    case handle = "Handle"
    /// An Instant.
    case instant = "Instant"
    /// A DateTime.
    case dateTime = "DateTime"
    /// A Date.
    case date = "Date"
    /// A Time.
    case time = "Time"
    /// A YearWeek.
    case yearWeek = "YearWeek"
    /// A YearMonth.
    case yearMonth = "YearMonth"
    /// A Duration.
    case duration = "Duration"

    /// Whether the type is a spatial value.
    @_spi(Syntax) public var isSpatial: Bool { self == .vector || self == .point || self == .box || self == .disc || self == .poly }

    /// Whether the type is a date and time value, which comparisons, choices, `default`, `has value` and its numeric parts read.
    @_spi(Syntax) public var isTemporal: Bool {
        switch self {
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration: true
        default: false
        }
    }

    /// The fixed range of the whole numbers of a numeric part of a date and time value of the type, or nil for a name that is
    /// none (specs/Schemas.md#computed-date-and-time).
    @_spi(Syntax) public func partRange(_ name: String) -> (lower: Int64, upper: Int64)? { GesSchemaTemporal.partRange(self, name) }
}

/// The kinds of a computed scalar.
@_spi(Syntax) public enum GesComputedKind: Sendable {
    /// Nothing.
    case nothing
    /// An exact Int64.
    case integer
    /// A binary64.
    case float
    /// A percentage ratio.
    case percentage
    /// False.
    case `false`
    /// True.
    case `true`
    /// A Vector.
    case vector
    /// A Point.
    case point
    /// A Box.
    case box
    /// A Disc.
    case disc
    /// A Poly.
    case poly
    /// A Tag.
    case tag
    /// A handle.
    case handle
    /// An Instant.
    case instant
    /// A DateTime.
    case dateTime
    /// A Date.
    case date
    /// A Time.
    case time
    /// A YearWeek.
    case yearWeek
    /// A YearMonth.
    case yearMonth
    /// A Duration.
    case duration
}

/// The value of a literal or closed tag in a computed expression: a number, a percentage ratio, a Boolean or a tag, or nothing for
/// every node that is no literal. Runtime evaluates it as a `GesComputedValue`.
@_spi(Syntax) public struct GesComputedLiteral: Sendable {
    /// The kind.
    @_spi(Syntax) public let kind: GesComputedKind
    /// The value of an integer.
    @_spi(Syntax) public let integer: Int64
    /// The binary64 of a float, or the ratio of a percentage.
    @_spi(Syntax) public let number: Double
    /// The name of a tag; empty for any other kind.
    @_spi(Syntax) public let tagName: String

    private init(_ kind: GesComputedKind, integer: Int64 = 0, number: Double = 0, tagName: String = "") {
        self.kind = kind
        self.integer = integer
        self.number = number
        self.tagName = tagName
    }

    static let nothing = GesComputedLiteral(.nothing)

    /// The numeric view: an Int64 converted to binary64, or the binary64 or ratio.
    @_spi(Syntax) public var numeric: Double { kind == .integer ? Double(integer) : number }

    static func of(integer value: Int64) -> GesComputedLiteral { GesComputedLiteral(.integer, integer: value) }

    /// A binary64: NaN is nothing, and an integral value within Int64 is an integer.
    static func of(float value: Double) -> GesComputedLiteral {
        if value.isNaN { return nothing }
        if let whole = GesNumber.exactInteger(value) { return of(integer: whole) }
        return GesComputedLiteral(.float, number: value)
    }

    /// A percentage: NaN is nothing, zero is positive, and an infinite ratio is a plain number.
    static func of(percentage ratio: Double) -> GesComputedLiteral {
        if ratio.isNaN { return nothing }
        let canonical = GesNumber.canonicalZero(ratio)
        return GesComputedLiteral(canonical.isFinite ? .percentage : .float, number: canonical)
    }

    static func of(boolean value: Bool) -> GesComputedLiteral { GesComputedLiteral(value ? .true : .false) }

    static func of(tag name: String) -> GesComputedLiteral { GesComputedLiteral(.tag, tagName: name) }
}

/// A checked expression. Units are resolved at binding: each node knows its static type and unit, and an operation knows the
/// unit checks that GES makes at run time, as flags, since a percentage that becomes infinite turns into a plain number
/// there. Add and subtract: `first` = equal units, `second` = the left unit takes a percentage. Multiply: `first` = a product
/// unit exists, `second` and `third` = the left and right unit take a percentage. Divide: `first` = a quotient unit exists,
/// `second` = the left unit takes a percentage, `third` = the right side has no unit. Comparisons, min, max and clamp:
/// `first` = equal units. Sin, cos and tan: `first` = the angle is in degrees. The other functions check their units at
/// binding alone.
@_spi(Syntax) public final class GesComputedNode: @unchecked Sendable {
    /// The operation.
    @_spi(Syntax) public let op: GesComputedOp
    /// The static type.
    @_spi(Syntax) public let type: GesComputedType
    /// The unit of a number.
    @_spi(Syntax) public let unit: GesQuantityUnit
    /// The operands.
    @_spi(Syntax) public let children: [GesComputedNode]
    /// The value of a literal.
    @_spi(Syntax) public let literal: GesComputedLiteral
    /// The exact decimal of a literal, which the canonical form writes.
    @_spi(Syntax) public let decimal: GesSchemaDecimal
    /// The field names from the record, or from the element for an item; for a part, the part's
    /// name; for a meta member, its name.
    @_spi(Syntax) public let path: [String]
    /// The first unit check.
    @_spi(Syntax) public let first: Bool
    /// The second unit check.
    @_spi(Syntax) public let second: Bool
    /// The third unit check.
    @_spi(Syntax) public let third: Bool
    /// For a path: whether each field on it is optional. The checker sets it and the next two while it builds the
    /// expression, before the node is shared, so the node is immutable once a schema set holds it.
    var optionalSteps: [Bool] = []
    /// The members of the closed tag set a Tag field reads; nil for a tag literal and every other node.
    @exclusivity(unchecked) @usableFromInline var _tags: [String]?
    @_spi(Syntax) public internal(set) var tags: [String]? {
        @inlinable get { _tags }
        _modify { yield &_tags }
    }
    /// The handle type a node of type Handle gives, unowned as in `GesResolvedType`, and its name.
    @exclusivity(unchecked) @usableFromInline unowned var _handle: GesResolvedHandle? { didSet { handleName = handle?.name ?? "" } }
    @_spi(Syntax) public internal(set) var handle: GesResolvedHandle? {
        @inlinable get { _handle }
        _modify { yield &_handle }
    }
    @exclusivity(unchecked) @usableFromInline var _handleName: String = ""
    @_spi(Syntax) public private(set) var handleName: String {
        @inlinable get { _handleName }
        _modify { yield &_handleName }
    }
    /// The parts a node of type Duration may hold: those of its field's form, or all where the forms of a choice differ.
    @exclusivity(unchecked) @usableFromInline var _form: GesSchemaDurationForm = GesSchemaDurationForm.full
    @_spi(Syntax) public internal(set) var form: GesSchemaDurationForm {
        @inlinable get { _form }
        _modify { yield &_form }
    }
    /// For a path, the declared type of the stored value it reaches, or the computed field it ends at, which lives as long as
    /// its schema.
    var stored: GesResolvedType?
    @exclusivity(unchecked) @usableFromInline unowned var _computed: GesResolvedComputed?
    @_spi(Syntax) public internal(set) var computed: GesResolvedComputed? {
        @inlinable get { _computed }
        _modify { yield &_computed }
    }
    /// How many leading fields of the path `has value` around the read proves present.
    @exclusivity(unchecked) @usableFromInline var _present: Int = 0
    @_spi(Syntax) public internal(set) var present: Int {
        @inlinable get { _present }
        _modify { yield &_present }
    }
    /// Whether the node gives nothing where an optional field it reads is absent; NaN, which is nothing too, is not counted.
    @exclusivity(unchecked) @usableFromInline var _mayBeAbsent: Bool = false
    @_spi(Syntax) public internal(set) var mayBeAbsent: Bool {
        @inlinable get { _mayBeAbsent }
        _modify { yield &_mayBeAbsent }
    }

    /// The handle read whose identity a meta member gives, through every meta member; the node itself for any other node. A
    /// meta member is present exactly where that handle is.
    @_spi(Syntax) public var identified: GesComputedNode {
        var node = self
        while node.op == .meta { node = node.children[0] }
        return node
    }

    /// How a handle of the node's type is keyed: whether it has a part beside its root, and whether its id, or the part it
    /// has, is a Text or a whole number with a declared range, unbounded without one.
    @_spi(Syntax) public var handleKey: (hasPart: Bool, isText: Bool, lower: Double, upper: Double) {
        let type = handle!.id!
        return (
            hasPart: handle!.hasPart,
            isText: type.kind == .text,
            lower: type.constraints.lower.map { Double($0.value.canonical)! } ?? -Double.infinity,
            upper: type.constraints.upper.map { Double($0.value.canonical)! } ?? Double.infinity
        )
    }

    /// Whether the id of a handle of the node's type, its root's for a type with a part, holds several values, so that generated
    /// handles hold its canonical text (specs/Schemas.md#ids-of-several-values).
    @_spi(Syntax) public var handleHoldsIdValues: Bool {
        var declarer = handle!
        while let root = declarer.root { declarer = root }
        return declarer.id.idForm != nil
    }

    init(
        _ op: GesComputedOp,
        _ type: GesComputedType,
        unit: GesQuantityUnit = .none,
        children: [GesComputedNode] = [],
        literal: GesComputedLiteral = .nothing,
        decimal: GesSchemaDecimal = GesSchemaDecimal(0, 0),
        path: [String] = [],
        first: Bool = false,
        second: Bool = false,
        third: Bool = false
    ) {
        self.op = op
        self.type = type
        self.unit = unit
        self.children = children
        self.literal = literal
        self.decimal = decimal
        self.path = path
        self.first = first
        self.second = second
        self.third = third
    }
}

/// The canonical spelling of computed fields, which the schema hash covers: a prefix form with literals as exact decimals.
enum GesComputedCanonical {
    static func write(_ node: GesComputedNode, _ output: inout String) {
        output += "("
        switch node.op {
        case .literal:
            switch node.literal.kind {
            case .tag: output += "tag " + node.literal.tagName
            case .true: output += "true"
            case .false: output += "false"
            default:
                if node.type == .percentage {
                    output += "percentage " + node.decimal.canonical
                } else if node.unit == .none {
                    output += "number " + node.decimal.canonical
                } else {
                    output += "quantity \(node.unit.rawValue) " + node.decimal.canonical
                }
            }
        case .field, .item:
            output += node.op == .field ? "field" : "item"
            for name in node.path { output += " " + name }
        case .part, .meta:
            output += node.op.name + " " + node.path[0] + " "
            write(node.children[0], &output)
        case .party:
            output += "party " + node.path[0]
        default:
            output += node.op.name
            for child in node.children {
                output += " "
                write(child, &output)
            }
        }
        output += ")"
    }
}
