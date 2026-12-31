// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The kinds of declarations that have a hash and can be bound.
public enum GesSchemaKind: Sendable {
    /// A schema.
    case schema
    /// A message.
    case message
    /// A message set.
    case messages
}

/// A bound, step or delta range: a parameter or an exact decimal.
public struct GesSchemaBound: Sendable {
    /// The parameter's name, or an empty text for an exact decimal.
    public let parameter: String
    /// The significand of the exact decimal, without trailing zeros.
    public let significand: Int64
    /// The decimal exponent of the exact decimal.
    public let exponent: Int

    init(_ value: GesResolvedValue) {
        parameter = value.parameter
        significand = value.value.significand
        exponent = value.value.exponent
    }

    /// Whether the value comes from a parameter at binding.
    public var isParameter: Bool { !parameter.isEmpty }

    /// The closest Binary64 of the exact decimal, or nil for a parameter.
    public var doubleValue: Double? { isParameter ? nil : Double("\(significand)e\(exponent)") }
}

/// The limits of a numeric axis of a Point, Vector, Box, Poly or Disc, or of the radius of a Disc.
public struct GesSchemaAxisInfo: Sendable {
    /// The axis: `x`, `y` or `z`, or `radius` for the radius of a Disc.
    public let name: String
    /// Whether the axis holds whole numbers.
    public let isInteger: Bool
    /// Whether the range wraps around.
    public let isWrapping: Bool
    /// The lower bound, if there is a range.
    public let lower: GesSchemaBound?
    /// The upper bound, if there is a range.
    public let upper: GesSchemaBound?
    /// The step, if the axis is quantized.
    public let step: GesSchemaBound?
    /// The range of a delta, if there is one.
    public let delta: GesSchemaBound?

    init(_ axis: GesResolvedAxis) {
        name = axis.axis
        let constraints = axis.constraints
        isInteger = constraints.integer
        isWrapping = constraints.wrapping
        lower = constraints.lower.map(GesSchemaBound.init)
        upper = constraints.upper.map(GesSchemaBound.init)
        step = constraints.step.map(GesSchemaBound.init)
        delta = constraints.delta.map(GesSchemaBound.init)
    }
}

/// The type of a field, or one alternative of a union.
public struct GesSchemaType: Sendable {
    /// The kind of type.
    public let kind: GesSchemaTypeKind
    /// The unit of a Quantity, Point, Vector, Box, Poly or Disc.
    public let unit: GesQuantityUnit
    /// Whether the word `unit` stands in place of the unit: one unit or none, the same at every place of the extension function or
    /// constructor (specs/Schemas.md#the-unit-word). ``unit`` is `.none` then.
    public let hasFreeUnit: Bool
    /// The name of the external type a ``GesSchemaTypeKind/external`` names, one of ``GesSchemaSet/externalTypes``, or an empty
    /// string.
    public let externalType: String
    /// Whether a number holds whole numbers.
    public let isInteger: Bool
    /// Whether the range wraps around.
    public let isWrapping: Bool
    /// The lower bound, if there is a range; for a date and time type the count of its text, such as days since 1970-01-01
    /// for a Date or the milliseconds of an exact Duration (specs/Schemas.md#date-and-time).
    public let lower: GesSchemaBound?
    /// The upper bound, if there is a range; for a date and time type the count of its text.
    public let upper: GesSchemaBound?
    /// The parts a ``GesSchemaTypeKind/duration`` holds; ``GesSchemaDurationForm/full`` for every other type.
    public let durationForm: GesSchemaDurationForm
    /// The step, if the number is quantized.
    public let step: GesSchemaBound?
    /// The range of a delta, if there is one.
    public let delta: GesSchemaBound?
    /// The closed set of a Tag or of the reasons of a Failure, empty when any tag is allowed, or the members of Flags in declared order.
    public let tags: [String]
    /// The name of the declared tag set a Tag takes its members from, or an empty string; the name belongs to no hash and
    /// does not change the encoding.
    public let tagSet: String
    /// The name of the declared union, `type :Name as ...` with several alternatives, when the field, List element or Map
    /// value this alternative belongs to is that union written by name, or an empty string; every alternative of it carries
    /// the name. A named union flattened into another union, and a named type of one alternative, leave it empty; the name
    /// belongs to no hash and does not change the encoding.
    public let union: String
    /// The name of the named type of one alternative, `type :Name as ...`, that the field, List element, Map value or union
    /// alternative was written as, or an empty string; where one named type names another, the name written at the use wins.
    /// A type written in place leaves it empty, and so does a named union of several alternatives, which `union` names; the
    /// name belongs to no hash and does not change the encoding.
    public let named: String
    /// The label of a union alternative, as in `bind: :Loadout_UnitBind`, or an empty string; generated code names the
    /// alternative after it, and it belongs to no hash.
    public let label: String
    /// The maximum of a Text in UTF-8 bytes, of a List in elements or of a Poly in points, if there is one.
    public let max: Int64?
    /// Whether a Text is written `untrimmed`: white space at its ends counts, so a network that trims its client's Texts leaves
    /// it as it is (specs/Schemas.md#untrimmed-text).
    public let isUntrimmed: Bool
    /// Whether a List is fixed, written `exactly n`: it always holds `max` elements, which the wire writes without a count.
    public let isExact: Bool
    /// The alternatives of a List's element; empty when any element is allowed.
    public let element: [GesSchemaType]
    /// The `depth` of a List whose element is the schema that declares it: how many records of that schema nest in each
    /// other at most; 0 for every other type.
    public let depth: Int
    /// The axes of an axis block in x, y, z, radius order; empty without a block, when every axis is stored in full: x, y and
    /// z, x and y of a Poly, or x, y and the radius of a Disc.
    public let axes: [GesSchemaAxisInfo]
    /// The schema a `.reference` refers to, that a `.type` written `:Type of :Name` names, or that a `.failure` written `with :Name` has
    /// as its details.
    public var schema: GesSchema? { schemaLink.target }
    /// The handle type of a `.handle`, the key type of a handle Map, or the handle type a `.type` written `:Type of @Name`
    /// names; nil for every other type.
    public var handleType: GesHandleType? { handleTypeLink.target }
    /// The kind of type a `.type` holds; `.any` for every other type (specs/Schemas.md#dependent-fields).
    public let bound: GesSchemaTypeBound
    /// The named type a `.type` written `:Type of :Name` names, `type :Name as ...`, or an empty string; a schema it names is
    /// ``schema``.
    public let boundType: String
    /// How a dependent field relates to its anchor: a `.text` path, name or argument, a `.handler` in a set, a `.dependent`
    /// value or a covering `.list`; `.none` without one.
    public let anchorKind: GesSchemaAnchorKind
    /// The field the constraint names, looked up in the own record and then outward, or an empty string.
    public let anchor: String
    /// The List `l` of a name written `name in h.l` or a List written `covering h.l by ...`: a keyed List in the state of the
    /// entry that the handle field `anchor` names (specs/Schemas.md#names-in-another-entry), or an empty string for an anchor of
    /// the own entry.
    public let anchorList: String
    /// The root lists of a path written `with roots r, s`, in written order; empty for every other type.
    public let roots: [String]
    /// Whether a path is written `relative`, with or without `to`.
    public let isRelative: Bool
    /// The sibling of a path written `relative to g`, or an empty string.
    public let relativeTo: String
    /// The enclosing field of a path written `relative to enclosing g`, or an empty string; a path written plain `relative`
    /// continues the enclosing field of its own name.
    public let relativeToEnclosing: String
    /// The clause `or t (#a: :A, ...)` after `relative to enclosing g` as a reader writes it, or an empty string; generated
    /// model comments describe the field with it.
    @_spi(Generator) public let enclosingTagClause: String
    /// The clauses `or first` and `when t (#a, ...)` after an anchor as a reader writes them, or an empty string; for the same
    /// comments.
    @_spi(Generator) public let conditionClause: String
    /// Whether a handle is written `@Name~` and carries its version.
    public let isVersioned: Bool
    /// The projection a handle written `@Name(:P)` reads through; nil for every other type (specs/Schemas.md#projections).
    public var projection: GesSchema? { projectionLink.target }

    /// The filtered projection of a handle written `@Name in :P`, whose rule the entry a document names passes when a store is
    /// read; the handle itself keeps its full view. Nil for every other type (specs/Schemas.md#restricted-handles).
    public var within: GesSchema? { withinLink.target }

    // The links to the schemas and handle types of the set that the four properties above give.
    private let schemaLink: Link<GesSchema>
    private let handleTypeLink: Link<GesHandleType>
    private let projectionLink: Link<GesSchema>
    private let withinLink: Link<GesSchema>

    // A field type's link to a schema or handle type of its set. It holds the target strongly, unless the link would close a
    // cycle of strong references between the public objects of the set (`GesSchemaSet.cycleLinks`): a field of a handle
    // type's state or projection that holds a handle of that type, its state or projection (both held by the type), or a
    // recursive schema. Such a link is weak, since Swift frees no cycle; C# holds it strongly, as its collector frees cycles.
    // The target of a weak link is held along the cycle by the object that the link points back to: while the set or that
    // object lives, the link gives the same object as a strong one would; once both are freed it gives nil, never a freed
    // object. Field types are read when describing or generating code, never when a host reads a state.
    private enum Link<Target: AnyObject & Sendable>: Sendable {
        case owned(Target?)
        case cycle(WeakTarget<Target>)

        var target: Target? {
            switch self {
            case .owned(let target): target
            case .cycle(let link): link.target
            }
        }

        // The link to `target`, which `resolved` declares: weak when the declaration's links to `resolved` close a cycle.
        init(_ target: Target?, _ resolved: AnyObject?, _ cycles: Set<ObjectIdentifier>) {
            if let target, let resolved, cycles.contains(ObjectIdentifier(resolved)) {
                self = .cycle(WeakTarget(target))
            } else {
                self = .owned(target)
            }
        }
    }

    // The weak side of a link; immutable after its creation, so it can be shared between threads.
    private final class WeakTarget<Target: AnyObject & Sendable>: @unchecked Sendable {
        weak var target: Target?

        init(_ target: Target) { self.target = target }
    }

    // A type outside a declaration, such as a named type, links its targets strongly; a field type of a declaration takes the
    // targets whose links close a cycle from `cycles`.
    init(_ type: GesResolvedType, _ cycles: Set<ObjectIdentifier> = []) {
        kind = type.kind
        unit = type.unit
        hasFreeUnit = type.freeUnit
        externalType = type.kind == .external ? type.referenceName : ""
        let constraints = type.constraints
        isInteger = constraints.integer
        isWrapping = constraints.wrapping
        lower = constraints.lower.map(GesSchemaBound.init)
        upper = constraints.upper.map(GesSchemaBound.init)
        step = constraints.step.map(GesSchemaBound.init)
        delta = constraints.delta.map(GesSchemaBound.init)
        durationForm = type.durationForm
        tags = type.tags ?? []
        tagSet = type.tagSet
        union = type.union
        named = type.named
        label = type.label
        max = type.max
        isUntrimmed = type.untrimmed
        isExact = type.exact
        element = (type.element ?? []).map { GesSchemaType($0, cycles) }
        depth = type.depth
        axes = (type.axes ?? []).map(GesSchemaAxisInfo.init)
        let schema = type.reference?.schema != nil ? type.reference : type.boundSchema
        schemaLink = Link(schema?.schema, schema, cycles)
        let handle = type.handle?.publicType != nil ? type.handle : type.boundHandle
        handleTypeLink = Link(handle?.publicType, handle, cycles)
        isVersioned = type.versioned
        projectionLink = Link(type.projection?.schema, type.projection, cycles)
        withinLink = Link(type.within?.schema, type.within, cycles)
        bound = type.bound
        boundType = type.boundNamed
        anchorKind = type.anchor
        anchor = type.anchorName
        anchorList = type.entryList?.list ?? ""
        roots = type.roots
        isRelative = type.relative
        relativeTo = type.relativeTo
        relativeToEnclosing = type.enclosing
        enclosingTagClause = Self.tagClause(type)
        conditionClause = Self.conditions(type)
    }

    // The clauses after an anchor's name as a reader writes them, such as `.slots by kind (#fill: slot) or first unless optional
    // when kind (#view)`, or an empty string.
    private static func conditions(_ type: GesResolvedType) -> String {
        var text = ""
        if let list = type.entryList {
            text += "." + list.list
            list.writeBy(&text, orFirst: type.orFirst, fieldMark: ": ", pairMark: ", ")
        } else if type.orFirst {
            text += " or first"
        }
        if !type.when.isEmpty { text += " when " + type.when + " (" + type.whenTags.map { "#" + $0.tag }.joined(separator: ", ") + ")" }
        return text
    }

    // The enclosing tag clause as a reader writes it, ` or t (#a: :A, #b: :List(:B) max 4)`, or an empty string.
    private static func tagClause(_ type: GesResolvedType) -> String {
        if type.enclosingTag.isEmpty { return "" }
        var text = " or " + type.enclosingTag + " ("
        for (index, start) in type.tagStarts.enumerated() {
            if index > 0 { text += ", " }
            text += "#" + start.tag + ": "
            if !start.type.named.isEmpty {
                text += ":" + start.type.named
            } else if start.type.kind == .reference {
                text += ":" + start.start.name
            } else {
                text += ":List(:" + start.start.name + ")"
                if let max = start.type.max { text += (start.type.exact ? " exactly " : " max ") + String(max) }
            }
        }
        return text + ")"
    }

    /// The type name of a union alternative in its path, such as `facing:Tag`. Several Quantity alternatives differ by unit,
    /// so each then names its unit as the canonical form does: `size:Quantity(displayPoint)` (specs/Schemas.md#rules).
    @_spi(Generator) public static func alternativeTypeName(_ kind: GesSchemaTypeKind, _ referenceName: String, _ unit: GesQuantityUnit, byUnit: Bool) -> String {
        switch kind {
        case .reference: referenceName
        case .handle: "@" + referenceName
        case .quantity where byUnit: "Quantity(\(unit.rawValue))"
        default: kind.rawValue
        }
    }

    /// The label that names a union alternative in generated code: its own, or for a Quantity beside another its unit's
    /// type name, such as `displayPoint`; empty when the alternative is named after its type.
    @_spi(Generator) public static func alternativeLabel(_ label: String, _ kind: GesSchemaTypeKind, _ unit: GesQuantityUnit, byUnit: Bool) -> String {
        label.isEmpty && byUnit && kind == .quantity ? unit.rawValue : label
    }
}

/// A field of a schema or an argument of a message.
public struct GesSchemaFieldInfo: Sendable {
    /// The name.
    public let name: String
    /// Whether a message argument has no label.
    public let isUnlabeled: Bool
    /// Whether the field may be absent.
    public let isOptional: Bool
    /// Whether the field is the key of its schema.
    public let isKey: Bool
    /// The part of a block the field fills, as its `block` marker names it, or `.none`. Markers only choose how a document may
    /// spell the record: they are not part of the canonical form or any hash, and a projection's fields carry none.
    public let block: GesSchemaBlockPart
    /// The types of the field: one, or the alternatives of a union in source order.
    public let alternatives: [GesSchemaType]
    /// The value the field takes when a value or document leaves it out, or nil when it has none.
    public let defaultValue: GesSchemaDefaultInfo?
    /// The source, line and column of the `extend schema` block that adds the field, or nil for a field its schema declares or takes
    /// with `with` (specs/Schemas.md#added-fields).
    public let addedBy: GesSourceLocation?

    init(_ field: GesResolvedField, _ cycles: Set<ObjectIdentifier>) {
        name = field.name
        isUnlabeled = field.unlabeled
        isOptional = field.marker == .optional
        isKey = field.marker == .key
        block = field.block
        alternatives = field.alternatives.map { GesSchemaType($0, cycles) }
        defaultValue = field.defaultValue.map(GesSchemaDefaultInfo.init)
        addedBy = field.addedBy
    }
}

/// A field written `computed by`: a value derived from the other fields that is never encoded or read from a document.
public struct GesSchemaComputedFieldInfo: Sendable {
    /// The name.
    public let name: String
    /// The type: `.number`, `.quantity`, `.percentage`, `.boolean`, or a spatial `.vector`, `.point`, `.box`, `.disc` or
    /// `.poly`.
    public let kind: GesSchemaTypeKind
    /// The unit of a Quantity or a spatial value.
    public let unit: GesQuantityUnit
    /// Whether the field is written `integer`: its value is whole and lies within Int64, as binding proved.
    public let isInteger: Bool
    /// Whether the value may be absent, which generated code then gives an optional type.
    public let isOptional: Bool
    /// The checked expression in the prefix form of the canonical form, with literals as exact decimals.
    public let expression: String
    /// The checked expression tree, which generated code translates.
    @_spi(Generator) public let tree: GesComputedNode
    /// The expression as its source spells it, on one line.
    @_spi(Generator) public let spelling: String
    /// For the rule test a generated model holds, `matches<Projection>`: the filtered projection whose rule it is; empty
    /// otherwise.
    @_spi(Generator) public let projection: String
    /// The proven lower bound of an integer field.
    @_spi(Generator) public let lower: Int64
    /// The proven upper bound of an integer field.
    @_spi(Generator) public let upper: Int64
    /// The computed type of the field, which is spatial for a Vector, Point, Box, Disc or Poly.
    @_spi(Generator) public var type: GesComputedType { kind == .boolean ? .boolean : kind == .percentage ? .percentage : GesResolvedComputed.spatial(kind) ?? .number }
    /// Whether the field holds a Vector, Point, Box, Disc or Poly.
    @_spi(Generator) public var isSpatial: Bool { GesResolvedComputed.spatial(kind) != nil }

    // The names of the schema set, which own the declarations and handles the expression tree names.
    private let owner: GesSchemaSet.Names

    init(_ field: GesResolvedComputed, _ owner: GesSchemaSet.Names) { self.init(field, owner, name: field.name, projection: field.projection) }

    init(_ field: GesResolvedComputed, _ owner: GesSchemaSet.Names, name: String, projection: String) {
        self.owner = owner
        self.name = name
        self.projection = projection
        kind = field.kind
        unit = field.unit
        isInteger = field.isInteger
        isOptional = field.isOptional
        lower = field.range.lower
        upper = field.range.upper
        var text = ""
        GesComputedCanonical.write(field.expression, &text)
        expression = text
        tree = field.expression
        spelling = GesSchemaFormatter.expression(field.syntax.computed!)
    }
}

/// The fields a schema takes from another with `with`.
public struct GesSchemaTakeInfo: Sendable {
    /// The schema whose fields are taken.
    public let schema: GesSchema
    /// Whether `all optional` makes every taken field optional and drops its default.
    public let isAllOptional: Bool
    /// The fields that `without` leaves out, in written order.
    public let without: [String]

    /// Whether the fields are taken unchanged, so that generated models take the schema's protocol or interface.
    public var isUnchanged: Bool { !isAllOptional && without.isEmpty }
}

/// The kinds of a field's default.
public enum GesSchemaDefaultKind: Sendable {
    /// A number of a numeric field, in base units; a Percentage holds its ratio.
    case number
    /// `true` or `false` of a Boolean field.
    case boolean
    /// A tag of a Tag field.
    case tag
    /// A sibling field of the same type, whose value the field takes.
    case field
    /// A record literal of a field whose type is a schema: the fields it names, each other field taking its own default.
    case record
    /// The empty value of a Map field, written `[:]`, or of a List field, written `[]`.
    case empty
    /// A text literal of a Text field, such as `"17:00"` or `""`, or of a date and time field, kept as its canonical text,
    /// such as `17:00` for `'1700'`.
    case text
}

/// The value a field takes when a value or document leaves it out, declared with `default`; the wire always carries the field.
public struct GesSchemaDefaultInfo: Sendable {
    /// The kind of default.
    public let kind: GesSchemaDefaultKind
    /// The exact number in base units of a ``GesSchemaDefaultKind/number`` default.
    public let number: GesSchemaBound?
    /// The value of a ``GesSchemaDefaultKind/boolean`` default.
    public let boolean: Bool
    /// The tag without `#` of a ``GesSchemaDefaultKind/tag`` default, the sibling field of a ``GesSchemaDefaultKind/field``
    /// default, the text of a ``GesSchemaDefaultKind/text`` default, or an empty string.
    public let name: String
    /// The fields a ``GesSchemaDefaultKind/record`` default names, in the field order of its schema; empty for `[:]` and every
    /// other kind.
    public let entries: [GesSchemaDefaultEntryInfo]

    init(_ fallback: GesResolvedDefault) {
        kind = fallback.kind
        number = fallback.kind == .number ? GesSchemaBound(GesResolvedValue(value: fallback.value)) : nil
        boolean = fallback.boolean
        name = fallback.name
        entries = (fallback.record?.entries ?? []).map(GesSchemaDefaultEntryInfo.init)
    }
}

/// A field that a record literal default names, with its value.
public struct GesSchemaDefaultEntryInfo: Sendable {
    /// The name of the field in the record's schema.
    public let name: String
    /// The value: a ``GesSchemaDefaultKind/number``, ``GesSchemaDefaultKind/boolean``, ``GesSchemaDefaultKind/tag``,
    /// ``GesSchemaDefaultKind/text`` or nested ``GesSchemaDefaultKind/record`` default.
    public let value: GesSchemaDefaultInfo

    init(_ entry: GesResolvedRecordEntry) {
        name = entry.field.name
        value = GesSchemaDefaultInfo(entry.value)
    }
}

/// A parameter that a declaration reaches and every binding must supply.
public struct GesSchemaParameterInfo: Sendable {
    /// The name.
    public let name: String
    /// The kind: `.number`, `.percentage` or `.quantity`.
    public let kind: GesSchemaTypeKind
    /// The unit of a Quantity.
    public let unit: GesQuantityUnit
}

/// A constant of a schema, declared as `let name be value`: never encoded, part of the hash, and generated as a static
/// member of the schema's types.
public struct GesSchemaConstantInfo: Sendable {
    /// The name.
    public let name: String
    /// The kind its literal gives it: `.number`, `.percentage` or `.quantity`.
    public let kind: GesSchemaTypeKind
    /// The unit of a Quantity.
    public let unit: GesQuantityUnit
    /// Whether the value is a whole Number within Int64; any other value is a Binary64 in base units.
    public let isInteger: Bool
    /// The exact value in base units; a Percentage holds its ratio.
    public let value: GesSchemaBound

    init(_ declared: GesResolvedLet) {
        name = declared.name
        kind = declared.kind
        unit = declared.unit
        isInteger = declared.integer
        value = GesSchemaBound(GesResolvedValue(value: declared.value))
    }
}

/// The immutable description of one schema, message or message set of a `GesSchemaSet`. It can be shared between threads
/// and bound any number of times.
public final class GesSchema: @unchecked Sendable {
    let declaration: GesResolvedDeclaration
    // The names of its schema set, which checking a document looks up.
    let names: GesSchemaSet.Names
    /// The name.
    public let name: String
    /// The module of the source that declares it, such as `engine.damage`; empty when that source names none. It is not part of the
    /// canonical form or any hash (specs/Schemas.md#schema-modules).
    public let module: String
    /// The kind of declaration.
    public let kind: GesSchemaKind
    /// The tags of a message, in declared order.
    public let tags: [String]
    /// The group in which the declaration is a wire root, `default` for `wire` without a group, or nil when it is no wire
    /// root. Roles are generation metadata: they are not part of the canonical form or any hash.
    public let wireGroup: String?
    /// The group in which the schema is a model root, `default` for `model` without a group, or nil when it is no model
    /// root. Roles are not part of the canonical form or any hash.
    public let modelGroup: String?
    /// Whether the schema is abstract: it only lends its fields with `with` and is never bound, checked against a document
    /// or generated as a type.
    public let isAbstract: Bool
    /// Whether the schema is written `open schema`, so `extend schema` blocks may add fields to it. The word is not part of the
    /// canonical form or any hash.
    public let isOpen: Bool
    /// The width of a packed schema's word, 8, 16, 32 or 64 bits, or 0 for a schema that is not packed.
    public let packedWidth: Int
    /// How many bits of its word a packed schema's fields take, those of its record on the wire; 0 for a schema that is not
    /// packed.
    public let packedBits: Int
    /// The source of a projection, the schema or projection it selects its fields from; nil for any other declaration
    /// (specs/Schemas.md#projections).
    public var source: GesSchema? { declaration.source?.schema }
    /// The schemas whose fields this schema takes with `with`, in declared order. Their fields are part of ``fields``, as if
    /// written in place.
    public private(set) var takes: [GesSchemaTakeInfo] = []
    /// The schema hash: FNV-1a 64 over the canonical form. Added fields leave it as it is; ``extensionHash`` covers them.
    public private(set) var hash: UInt64 = 0
    /// The hash of the fields that `extend schema` blocks add to this declaration and to everything it reaches, or 0 when there are
    /// none. It does not depend on the order of sources, blocks or added fields; together with ``hash`` it tells whether two sets
    /// describe the same values (specs/Schemas.md#extension-hash).
    public private(set) var extensionHash: UInt64 = 0
    /// The parameters it reaches, in ascending name order.
    public private(set) var parameters: [GesSchemaParameterInfo] = []
    /// The fields of a schema or the arguments of a message, in declared order. The fields that `extend schema` blocks add follow in
    /// source order; ``GesSchemaFieldInfo/addedBy`` tells them apart.
    public private(set) var fields: [GesSchemaFieldInfo] = []
    /// The fields of a schema written `computed by`, own and taken, in the order their expressions may read each other.
    public private(set) var computedFields: [GesSchemaComputedFieldInfo] = []
    /// The constants a schema declares with `let`, in declared order.
    public private(set) var constants: [GesSchemaConstantInfo] = []
    /// The members of a message set, in declared order.
    public private(set) var members: [GesSchema] = []

    /// Whether this projection narrows another schema: it selects its fields from it, directly or through projections
    /// between (specs/Schemas.md#projections).
    @_spi(Compiler) public func narrows(_ other: GesSchema) -> Bool { declaration.narrows(other.declaration) }

    /// This schema with every schema its fields reach, the details of failures included, each once.
    @_spi(Compiler) public func reachedSchemas() -> [GesSchema] { Self.reached(from: [declaration]) }

    static func reached(from declarations: [GesResolvedDeclaration]) -> [GesSchema] {
        var result: [GesSchema] = []
        var visited = Set<ObjectIdentifier>()
        var pending = declarations

        func reach(_ type: GesResolvedType) {
            if type.kind == .reference || type.kind == .failure, let reference = type.reference { pending.append(reference) }
            for alternative in type.element ?? [] { reach(alternative) }
        }

        while let declaration = pending.popLast() {
            guard declaration.kind == .schema, !declaration.isAbstract, visited.insert(ObjectIdentifier(declaration)).inserted, let schema = declaration.schema else { continue }
            result.append(schema)
            for field in declaration.fields { field.alternatives.forEach(reach) }
        }
        return result
    }

    /// The schemas a projection selects from, its source and every schema below it, nearest first, each with the field
    /// names of every taken field's path within it, in the projection's field order; empty for a schema that is no
    /// projection. A source that is itself a projection replaces a path's first field by that field's path one level down.
    /// The schemas are nil once only the projection is left of its set; the paths stay.
    @_spi(Generator) @_spi(Compiler) public var projectionSources: [(source: GesSchema?, paths: [[String]])] {
        guard var source = declaration.source else { return [] }
        var paths = declaration.paths.map { $0.map(\.name) }
        var result: [(source: GesSchema?, paths: [[String]])] = []
        while true {
            result.append((source.schema, paths))
            guard let next = source.source else { return result }
            for index in paths.indices {
                let below = source.paths[source.fields.firstIndex { $0.name == paths[index][0] }!]
                paths[index].replaceSubrange(0..<1, with: below.map(\.name))
            }
            source = next
        }
    }

    /// The rule test of a filtered projection that a generated model of its source holds, `matches<Name>`, a Boolean; nil
    /// for a projection without `where` and any other declaration (specs/Schemas.md#filtered-projections).
    @_spi(Generator) public var match: GesSchemaComputedFieldInfo? {
        guard let filter = declaration.filter else { return nil }
        return GesSchemaComputedFieldInfo(filter, names, name: "matches" + name, projection: name)
    }

    init(_ declaration: GesResolvedDeclaration, _ names: GesSchemaSet.Names) {
        self.declaration = declaration
        self.names = names
        name = declaration.name
        module = declaration.scope.module
        kind = declaration.kind
        tags = declaration.tags
        wireGroup = declaration.syntax.wireGroup
        modelGroup = declaration.syntax.modelGroup
        isAbstract = declaration.isAbstract
        isOpen = declaration.syntax.isOpen
        packedWidth = declaration.isPacked ? declaration.packedWidth : 0
        packedBits = declaration.packedBits
    }

    /// The canonical form, which the hash runs over, without added fields. It is computed on each call.
    public var canonicalForm: String {
        // Reading the set has already computed it once without an error.
        (try? GesSchemaCanonical.form(declaration)) ?? ""
    }

    /// Binds the declaration for encoding and decoding. It can be bound any number of times.
    /// - Parameter parameters: The values of the parameters it reaches, if it has any.
    /// - Returns: The immutable bound schema.
    /// - Throws: `GesSchemaError` when the declaration cannot be encoded or a value breaks a rule.
    public func bind(parameters: GesSchemaParameters = GesSchemaParameters()) throws -> GesBoundSchema {
        try GesSchemaBinder.bind(declaration, parameters)
    }

    /// Binds the declaration as a type that a root reaches, as the generation layout and generated code bind each type on its
    /// own. It binds as `bind(parameters:)` does, except that the anchors and root lists its dependent fields look up in the
    /// records that enclose it are not checked: a root that reaches it checks them. The bytes, hashes and values are those of
    /// `bind(parameters:)`, since a dependent field encodes as its base type.
    /// - Parameter parameters: The values of the parameters it reaches, if it has any.
    /// - Returns: The immutable bound schema.
    /// - Throws: `GesSchemaError` as `bind(parameters:)`, except for an anchor or root list that only an enclosing record holds.
    public func bindReached(parameters: GesSchemaParameters = GesSchemaParameters()) throws -> GesBoundSchema {
        try GesSchemaBinder.bind(declaration, parameters, asRoot: false)
    }

    /// Whether a dependent field of the declaration looks up an anchor or root list that only an enclosing record can hold,
    /// so that the declaration cannot be a root (specs/Schemas.md#dependent-fields).
    @_spi(Tool) public var needsEnclosingRecord: Bool { GesSchemaAnchors.needsEnclosingRecord(declaration) }

    /// Checks a GES document against this schema, whatever its header says.
    /// - Parameters:
    ///   - text: The document text.
    ///   - parameters: Parameter values; a bound whose parameter has no value is not checked.
    /// - Throws: `GesSchemaError` with a `document.*` code and its position, or a `schema.*` code when this is no schema or a
    ///   parameter value has another kind.
    public func checkDocument(_ text: String, parameters: GesSchemaParameters? = nil) throws {
        try GesSchemaSet.check(try GesSchemaSet.readDocument(text, .default), declaration, parameters, names)
    }

    // Declarations can refer to each other, so the sets are filled once every declaration has its object. `cycles` holds the
    // declarations and handles that the field types link weakly (`GesSchemaSet.cycleLinks`).
    func complete(_ cycles: Set<ObjectIdentifier>) throws {
        var declarations: [GesResolvedDeclaration] = []
        var reached: [String: GesSchemaTypeSyntax] = [:]
        try GesSchemaCanonical.reach(declaration, &declarations, &reached)
        parameters = reached.keys.sorted(by: GesText.scalarLess).map { GesSchemaParameterInfo(name: $0, kind: reached[$0]!.kind, unit: reached[$0]!.unit) }
        hash = GesSchemaCanonical.hash(try GesSchemaCanonical.form(declaration))
        declaration.schemaHash = hash
        extensionHash = try GesSchemaCanonical.extensionHash(declaration, declarations)
        declaration.extensionHash = extensionHash
        fields = declaration.fields.map { GesSchemaFieldInfo($0, cycles) }
        computedFields = declaration.computed.map { GesSchemaComputedFieldInfo($0, names) }
        constants = declaration.lets.map(GesSchemaConstantInfo.init)
        members = declaration.members.map { $0.schema! }
        takes = declaration.takes.map { GesSchemaTakeInfo(schema: $0.schema.schema!, isAllOptional: $0.with.allOptional, without: $0.with.without) }
    }
}
