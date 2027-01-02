// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// The kinds of types a schema field can have.
public enum GesSchemaTypeKind: String, Sendable, Equatable {
    /// A Boolean.
    case boolean = "Boolean"
    /// A Number.
    case number = "Number"
    /// A Percentage.
    case percentage = "Percentage"
    /// A Number with a unit.
    case quantity = "Quantity"
    /// A Point.
    case point = "Point"
    /// A Vector.
    case vector = "Vector"
    /// A Tag, of a closed set or any.
    case tag = "Tag"
    /// A Text.
    case text = "Text"
    /// A List.
    case list = "List"
    /// A reference to a schema.
    case reference = "Reference"
    /// A Map.
    case map = "Map"
    /// A Range.
    case range = "Range"
    /// A built-in Series.
    case series = "Series"
    /// A Dice value.
    case dice = "Dice"
    /// A Message.
    case message = "Message"
    /// A Handler.
    case handler = "Handler"
    /// Nothing.
    case nothing = "Nothing"
    /// A Bytes value.
    case bytes = "Bytes"
    /// Flags of a closed set, as a Map of the set members.
    case flags = "Flags"
    /// An axis-aligned Box between two Points.
    case box = "Box"
    /// A polygon of Points in the plane z = 0.
    case poly = "Poly"
    /// A filled circle in the plane z = 0: a centre Point and a radius.
    case disc = "Disc"
    /// A handle of a handle type, an identity of an object outside the host.
    case handle = "Handle"
    /// A type value, of any kind or of the kind ``GesSchemaTypeBound`` names.
    case type = "Type"
    /// A handler set, the ordered signatures of a message set.
    case handlerSet = "HandlerSet"
    /// A value whose type another field decides: `type at f` or `value of f`.
    case dependent = "Dependent"
    /// An Instant, a moment in UTC in milliseconds (specs/Semantics/Time.md).
    case instant = "Instant"
    /// A DateTime, a local date and time without a zone.
    case dateTime = "DateTime"
    /// A Date of the proleptic Gregorian calendar.
    case date = "Date"
    /// A Time of day in milliseconds.
    case time = "Time"
    /// A YearWeek, a week of the ISO week-numbering year.
    case yearWeek = "YearWeek"
    /// A YearMonth, a month of a year.
    case yearMonth = "YearMonth"
    /// A Duration of months, days and milliseconds, of the form ``GesSchemaDurationForm`` names.
    case duration = "Duration"
    /// A failure, a `nothing` with a reason, as an alternative of a union: any reason, or one of a closed set.
    case failure = "Failure"
    /// `:Name` of an `external` declaration, a type of the application without an encoding, which only extension and external
    /// declarations name (specs/Schemas.md#external-types).
    case external = "External"

    /// Whether the kind is one of the seven date and time types.
    @_spi(Syntax) public var isTemporal: Bool {
        switch self {
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration: true
        default: false
        }
    }
}

/// The parts a `:Duration` field holds (specs/Schemas.md#date-and-time).
public enum GesSchemaDurationForm: String, Sendable, Equatable {
    /// `:Duration`: months, days and milliseconds.
    case full = "Full"
    /// `:Duration exact`: milliseconds only; months and days are zero.
    case exact = "Exact"
    /// `:Duration calendar`: months and days only; milliseconds are zero.
    case calendar = "Calendar"
}

/// The kind of type a `:Type` field holds.
public enum GesSchemaTypeBound: String, Sendable, Equatable {
    /// Any type: `:Type`.
    case any = "Any"
    /// A handle type: `:Type handle`, or `:Type of @Name` for one handle type.
    case handle = "Handle"
    /// A schema or projection: `:Type schema`, or `:Type of :Name` for one schema and its projections.
    case schema = "Schema"
    /// A named type, `type :Name as ...`: `:Type named`, or `:Type of :Name` for one named type.
    case named = "Named"
}

/// The part of a block that a field fills, as its `block` marker names it (specs/Schemas.md#block-forms).
public enum GesSchemaBlockPart: String, Sendable, Equatable {
    /// No marker: in a block, the field is written as a labelled value.
    case none = "None"
    /// `block word`: the closed Tag whose tags, written without `#`, are the head words of a block.
    case word = "Word"
    /// `block value`: the field a block's positional value fills.
    case value = "Value"
    /// `block body`: the List the elements between a block's braces fill.
    case body = "Body"
}

/// How a dependent field relates to its anchor, the field its constraint names (specs/Schemas.md#dependent-fields).
public enum GesSchemaAnchorKind: String, Sendable, Equatable {
    /// No anchor.
    case none = "None"
    /// `:Text … path in f`: a path in the type the anchor holds.
    case path = "Path"
    /// `:Text … name in f`: a name that an entry of the root list `f` declares.
    case name = "Name"
    /// `:Text … argument of f`: a label of the handler the anchor holds.
    case argument = "Argument"
    /// `:Handler in f`: a signature of the handler set the anchor holds.
    case handler = "Handler"
    /// `type at f`: a value of the type the anchor selects.
    case typeAt = "TypeAt"
    /// `value of f`: a value of the type the anchor holds.
    case valueOf = "ValueOf"
    /// `:List(T) … covering f`: one element for each label of the handler the anchor holds.
    case covering = "Covering"
}

/// How a handle type names its objects: by its own id, as part of a root it is attached to, keyed by a root with its own
/// source, or as the leases on a root's entries.
@_spi(Syntax) public enum GesSchemaHandleForm: UInt8, Sendable, Equatable {
    /// A type with its own id, `with id`.
    case plain
    /// A type attached to a root, `attached to @Root`, with the root's version.
    case attached
    /// A type keyed by a root, `keyed by @Root`, with its own version, owner and source.
    case keyed
    /// The leases on a root's entries, `leases @Root`: a keyed type without part, version and policies.
    case lease
}

/// What the owner of a handle type does with a change request whose base no longer matches (specs/Schemas.md#handles).
public enum GesConflictPolicy: UInt8, Sendable, Equatable {
    /// The owner rejects the request whole, written `conflicts reject` or without a `conflicts` clause.
    case reject
    /// The owner parks the request and records each conflict in `@Conflict`, written `conflicts keep [max n]`.
    case keep
}

/// What happens to the entries of a handle type with a root when their root is removed (specs/Schemas.md#handles).
public enum GesRemovePolicy: UInt8, Sendable, Equatable {
    /// The entries stay, written `on remove keep` or without an `on remove` clause.
    case keep
    /// The entries are removed with their root, written `on remove cascade`; a type attached to a root always does so.
    case cascade
    /// A root with entries cannot be removed, written `on remove restrict`.
    case restrict
}

/// The kind of version a handle type declares.
public enum GesHandleVersionKind: UInt8, Sendable, Equatable {
    /// The type has no versions, written without `versioned by`; every handle means the current state.
    case none
    /// An integer revision the owner counts, ascending with each change, written `revision` or `revision max n`.
    case revision
    /// A SHA-1 hash of 20 bytes the owner computes over its own representation, written `hash(#sha1)`.
    case sha1
    /// A SHA-256 hash of 32 bytes the owner computes over its own representation, written `hash(#sha256)`.
    case sha256
    /// The content hash of 32 bytes that GES computes over the state, written `hash(#ges)`.
    case gesHash
}

@_spi(Syntax) public enum GesSchemaTypeNames {
    // A name no declaration can take: the types below and the language's Record, which is no schema type.
    @_spi(Syntax) public static func isBuiltIn(_ name: String) -> Bool { name == "Record" || kind(name) != nil }

    // The built-in type of a name; any other name refers to a declaration.
    @_spi(Syntax) public static func kind(_ name: String) -> GesSchemaTypeKind? {
        switch name {
        case "Boolean": .boolean
        case "Number": .number
        case "Percentage": .percentage
        case "Quantity": .quantity
        case "Point": .point
        case "Vector": .vector
        case "Box": .box
        case "Poly": .poly
        case "Disc": .disc
        case "Tag": .tag
        case "Text": .text
        case "Bytes": .bytes
        case "Flags": .flags
        case "List": .list
        case "Map": .map
        case "Range": .range
        case "Series": .series
        case "Dice": .dice
        case "Message": .message
        case "Handler": .handler
        case "HandlerSet": .handlerSet
        case "Type": .type
        case "Nothing": .nothing
        case "Instant": .instant
        case "DateTime": .dateTime
        case "Date": .date
        case "Time": .time
        case "YearWeek": .yearWeek
        case "YearMonth": .yearMonth
        case "Duration": .duration
        case "Failure": .failure
        default: nil
        }
    }
}

@_spi(Syntax) public enum GesSchemaFieldMarker: Sendable, Equatable {
    case none
    case optional
    case key
}

@_spi(Syntax) public enum GesSchemaDeclarationKind: Sendable, Equatable {
    /// A broken declaration whose keyword was not read.
    case none
    case constant
    case parameter
    case schema
    case message
    case messages
    case tagSet
    case network
    case handle
    case projection
    case union
    case `extension`
    case external
    case extend
    case imports
}

@_spi(Syntax) public enum GesSchemaRouteClass: Sendable, Equatable {
    case reliable
    case latest
    case bulk
}

/// One route of a network: `client sends :Root reliable`, `client sends Move reliable` or
/// `server publishes :Root latest at most every 200ms`.
@_spi(Syntax) public struct GesSchemaRouteSyntax: Sendable {
    @_spi(Syntax) public var server = false
    @_spi(Syntax) public var publishes = false
    @_spi(Syntax) public var root = ""
    /// The root is a message, written without a colon; otherwise a schema or message set.
    @_spi(Syntax) public var isMessage = false
    @_spi(Syntax) public var rootOffset = 0
    @_spi(Syntax) public var routeClass = GesSchemaRouteClass.reliable
    @_spi(Syntax) public var classOffset = 0
    /// The interval of `at most every`, a literal or a constant; nil without one.
    @_spi(Syntax) public var rate: GesSchemaValueSyntax?
    /// `server owns @Target`: the root names the handle type, and the route has no class or rate.
    @_spi(Syntax) public var owns = false
    /// `client subscribes @Target`: the root names the handle type, and the route has no class, rate or other part.
    @_spi(Syntax) public var subscribes = false
    /// The projection of `client subscribes @Target(:P)`, without `:`; empty without one.
    @_spi(Syntax) public var projection = ""
    @_spi(Syntax) public var projectionOffset = 0
    /// The lines of an `owns` route in declared order: those of its block, or the one view of a route without a block.
    @_spi(Syntax) public var lines: [GesSchemaOwnsLineSyntax] = []
    /// Whether the `owns` route is written with a block.
    @_spi(Syntax) public var block = false
    @_spi(Syntax) public var offset = 0
}

/// One line of an `owns` block, `as @Unit|:UnitPublic` or `attached @Part` with its clauses, or the view of a route without a
/// block, whose full state has no name.
@_spi(Syntax) public struct GesSchemaOwnsLineSyntax: Sendable {
    /// `attached @Part`, a type attached to the owned root; otherwise a view of the owned type.
    @_spi(Syntax) public var attached = false
    /// The handle type after `as @` or `attached @`, without `@`; empty for a projection and the route without a block.
    @_spi(Syntax) public var handle = ""
    /// The projection after `as :`, which the other side reads, without `:`; empty for the full state.
    @_spi(Syntax) public var projection = ""
    /// Where the handle type or the projection stands.
    @_spi(Syntax) public var nameOffset = 0
    /// `sending state`: the owner sends the state its party reads with each handle.
    @_spi(Syntax) public var sendingState = false
    /// The side of `accepting changes from client|server`, whose change requests the owner takes; empty without one.
    @_spi(Syntax) public var changesFrom = ""
    @_spi(Syntax) public var changesOffset = 0
    /// The rule of `accepting changes from client where rule` and where `where` starts; nil without one.
    @_spi(Syntax) public var changeRule: GesSchemaExpressionSyntax?
    @_spi(Syntax) public var changeRuleOffset = 0
    /// The rule of `visible where rule`, which decides per entry and party whether the owner shows an entry to the other side,
    /// and where `visible` starts; nil without one.
    @_spi(Syntax) public var visibility: GesSchemaExpressionSyntax?
    @_spi(Syntax) public var visibilityOffset = 0
    @_spi(Syntax) public var offset = 0
}

/// A party value of a network, `party viewer: @Profile`: a value the embedding sets per connection, which visibility rules read
/// as `party.viewer`.
@_spi(Syntax) public struct GesSchemaPartySyntax: Sendable {
    @_spi(Syntax) public var name = ""
    @_spi(Syntax) public var type: GesSchemaTypeSyntax
    @_spi(Syntax) public var offset = 0
}

/// An exact decimal in lowest terms: no trailing zero in the significand, and zero is 0e0.
@_spi(Syntax) public struct GesSchemaDecimal: Sendable, Equatable {
    @_spi(Syntax) public let significand: Int64
    @_spi(Syntax) public let exponent: Int

    @_spi(Syntax) public init(_ significand: Int64, _ exponent: Int) {
        var significand = significand
        var exponent = significand == 0 ? 0 : exponent
        while significand != 0 && significand % 10 == 0 {
            significand /= 10
            exponent += 1
        }
        self.significand = significand
        self.exponent = exponent
    }

    /// The canonical spelling of the schema hash.
    @_spi(Syntax) public var canonical: String { "\(significand)e\(exponent)" }
}

/// A literal, a constant, or a name of a let or parameter in a bound, step, delta range or let.
@_spi(Syntax) public struct GesSchemaValueSyntax: Sendable {
    @_spi(Syntax) public var value = GesSchemaDecimal(0, 0)
    @_spi(Syntax) public var unit = GesQuantityUnit.none
    @_spi(Syntax) public var isPercent = false
    /// The spelling of a literal, which formatting keeps.
    @_spi(Syntax) public var text = ""
    /// The decoded text of a quoted bound of a date and time type, `'2026-01-01'`; nil for every other value.
    @_spi(Syntax) public var quoted: String?
    /// The name of a constant, or a lowercase name of a let of the schema or a parameter of the file; empty for a literal.
    @_spi(Syntax) public var constant = ""
    @_spi(Syntax) public var name = ""
    @_spi(Syntax) public var offset = 0
}

@_spi(Syntax) public struct GesSchemaConstraintsSyntax: Sendable {
    @_spi(Syntax) public var integer = false
    @_spi(Syntax) public var wrapping = false
    @_spi(Syntax) public var lower: GesSchemaValueSyntax?
    @_spi(Syntax) public var upper: GesSchemaValueSyntax?
    @_spi(Syntax) public var step: GesSchemaValueSyntax?
    @_spi(Syntax) public var delta: GesSchemaValueSyntax?

    @_spi(Syntax) public init() {}
}

@_spi(Syntax) public struct GesSchemaAxisSyntax: Sendable {
    @_spi(Syntax) public let axis: String
    @_spi(Syntax) public let constraints: GesSchemaConstraintsSyntax
    @_spi(Syntax) public let offset: Int
}

@_spi(Syntax) public struct GesSchemaTypeSyntax: Sendable {
    @_spi(Syntax) public var kind = GesSchemaTypeKind.nothing
    @_spi(Syntax) public var unit = GesQuantityUnit.none
    /// Whether the word `unit` stands in place of a unit, which only extension and external declarations write: one unit or none,
    /// the same at every place of the declaration (specs/Schemas.md#the-unit-word).
    @_spi(Syntax) public var freeUnit = false
    /// The referenced schema's name, or a handle type's name without `@`.
    @_spi(Syntax) public var name = ""
    /// A handle type written `@Name~`, with its version.
    @_spi(Syntax) public var versioned = false
    /// The projection of a handle type written `@Name(:P)`, without `:`, and where it starts; empty otherwise.
    @_spi(Syntax) public var projection = ""
    @_spi(Syntax) public var projectionOffset = 0
    /// The filtered projection of a handle type written `@Name in :P`, without `:`, whose rule the entry it names passes, and
    /// where it starts; empty otherwise (specs/Schemas.md#restricted-handles).
    @_spi(Syntax) public var within = ""
    @_spi(Syntax) public var withinOffset = 0
    /// The key handle type of a handle Map `:Map(@Name → T)`, empty for any other type, and where it starts.
    @_spi(Syntax) public var key = ""
    @_spi(Syntax) public var keyOffset = 0
    @_spi(Syntax) public var tags: [String]?
    /// The schema of the details a `:Failure ... with :Details` may have, without `:`, and where it starts; empty for any other type.
    @_spi(Syntax) public var details = ""
    @_spi(Syntax) public var detailsOffset = 0
    /// The written maximum of Text and List, or the let that holds it, and where that name starts.
    @_spi(Syntax) public var max: Int64?
    @_spi(Syntax) public var maxName = ""
    @_spi(Syntax) public var maxOffset = 0
    /// Whether a Text was written `untrimmed`: a network that trims its client's Texts keeps it as sent.
    @_spi(Syntax) public var untrimmed = false
    /// Whether a List's maximum was written `exactly n`: the List always holds that many elements.
    @_spi(Syntax) public var exact = false
    /// The alternatives of a List's element.
    @_spi(Syntax) public var element: [GesSchemaTypeSyntax]?
    /// The written `depth` of a List whose element is the schema that declares it, and where it starts; 0 without one.
    @_spi(Syntax) public var depth = 0
    @_spi(Syntax) public var depthOffset = 0
    @_spi(Syntax) public var constraints = GesSchemaConstraintsSyntax()
    /// The parts a `:Duration` holds, `exact` or `calendar` when written.
    @_spi(Syntax) public var durationForm = GesSchemaDurationForm.full
    @_spi(Syntax) public var axes: [GesSchemaAxisSyntax]?
    @_spi(Syntax) public var offset = 0
    /// The label of a union alternative, such as `bind` in `bind: :Loadout_UnitBind`, or empty, and where it starts.
    @_spi(Syntax) public var label = ""
    @_spi(Syntax) public var labelOffset = 0
    /// The kind of type a `:Type` holds, and for `:Type of @Name` or `:Type of :Name` that name without its prefix and where it
    /// starts, prefix included.
    @_spi(Syntax) public var bound = GesSchemaTypeBound.any
    @_spi(Syntax) public var boundName = ""
    @_spi(Syntax) public var boundOffset = 0
    /// The anchor of a dependent field (specs/Schemas.md#dependent-fields): how it relates, the field it names and where.
    @_spi(Syntax) public var anchor = GesSchemaAnchorKind.none
    @_spi(Syntax) public var anchorName = ""
    @_spi(Syntax) public var anchorOffset = 0
    /// The root lists of `path in f with roots r, s`, and where each starts.
    @_spi(Syntax) public var roots: [String] = []
    @_spi(Syntax) public var rootOffsets: [Int] = []
    /// `relative`, the sibling of `relative to g` and the enclosing field of `relative to enclosing g`, with where each starts.
    @_spi(Syntax) public var relative = false
    @_spi(Syntax) public var relativeTo = ""
    @_spi(Syntax) public var relativeToOffset = 0
    @_spi(Syntax) public var enclosing = ""
    @_spi(Syntax) public var enclosingOffset = 0
    /// The Tag field `t` of `relative to enclosing g or t (#a: :A, ...)` and where it starts, with the type each listed tag
    /// starts a path at (specs/Schemas.md#dependent-fields); empty without the clause.
    @_spi(Syntax) public var enclosingTag = ""
    @_spi(Syntax) public var enclosingTagOffset = 0
    @_spi(Syntax) public var tagStarts: [GesSchemaTagStartSyntax] = []
    /// Whether `or first` follows the anchor, so that a value left out stands for the first name, and the Tag field `t` of
    /// `when t (#a, ...)`, also after `in :P`, with its listed tags, where each starts (specs/Schemas.md#dependent-fields); empty
    /// without the clause.
    @_spi(Syntax) public var orFirst = false
    @_spi(Syntax) public var when = ""
    @_spi(Syntax) public var whenOffset = 0
    @_spi(Syntax) public var whenTags: [GesSchemaWhenTagSyntax] = []
    /// The List in the entry the anchor's handle names, of `name in h.l` and `covering h.l by ...`; nil for an anchor of the own
    /// entry.
    @_spi(Syntax) public var entryList: GesSchemaEntryListSyntax?
}

/// The keyed List `l` of `h.l` in the entry a handle names and, for a covering List, the fields that name its entries: `n` of
/// `by n`, or the Tag `t` of `by t (#a: n, ...)` with a field for each listed tag, and the Boolean field `b` of `unless b`; empty
/// without the clause (specs/Schemas.md#names-in-another-entry).
@_spi(Syntax) public struct GesSchemaEntryListSyntax: Sendable {
    @_spi(Syntax) public let list: String
    @_spi(Syntax) public var listOffset: Int
    @_spi(Syntax) public var by = ""
    @_spi(Syntax) public var byOffset = 0
    @_spi(Syntax) public var byTags: [GesSchemaByTagSyntax] = []
    @_spi(Syntax) public var unless = ""
    @_spi(Syntax) public var unlessOffset = 0

    init(list: String, listOffset: Int) {
        self.list = list
        self.listOffset = listOffset
    }

    /// The clause where a named type is used, at whose position its errors stand.
    @_spi(Syntax) public func at(_ offset: Int) -> GesSchemaEntryListSyntax {
        var copy = self
        copy.listOffset = offset
        copy.byOffset = offset
        for index in copy.byTags.indices {
            copy.byTags[index].offset = offset
            copy.byTags[index].fieldOffset = offset
        }
        copy.unlessOffset = offset
        return copy
    }

    /// ` by n` or ` by t (#a: n, ...)`, and ` or first` and ` unless b`, with the marks between a tag and its field and between
    /// two pairs that the reader or the canonical form writes.
    @_spi(Syntax) public func writeBy(_ output: inout String, orFirst: Bool, fieldMark: String, pairMark: String) {
        if !by.isEmpty { output += " by " + by }
        if !byTags.isEmpty { output += " (" + byTags.map { "#" + $0.tag + fieldMark + $0.field }.joined(separator: pairMark) + ")" }
        if orFirst { output += " or first" }
        if !unless.isEmpty { output += " unless " + unless }
    }
}

/// One pair of `by t (#a: n, ...)`: the tag without `#` and the field that names an entry under it, and where each starts.
@_spi(Syntax) public struct GesSchemaByTagSyntax: Sendable {
    @_spi(Syntax) public let tag: String
    @_spi(Syntax) public var offset: Int
    @_spi(Syntax) public let field: String
    @_spi(Syntax) public var fieldOffset: Int
}

/// One tag of a `when t (#a, ...)` clause, without `#`, and where it starts.
@_spi(Syntax) public struct GesSchemaWhenTagSyntax: Sendable {
    @_spi(Syntax) public let tag: String
    @_spi(Syntax) public var offset: Int
}

/// One `#tag: :Type` pair of an enclosing tag clause: the tag without `#`, where it starts, and the type it starts a path at.
@_spi(Syntax) public struct GesSchemaTagStartSyntax: Sendable {
    @_spi(Syntax) public let tag: String
    @_spi(Syntax) public let offset: Int
    @_spi(Syntax) public let type: GesSchemaTypeSyntax
}

@_spi(Syntax) public struct GesSchemaFieldSyntax: Sendable {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let unlabeled: Bool
    @_spi(Syntax) public let alternatives: [GesSchemaTypeSyntax]
    @_spi(Syntax) public let marker: GesSchemaFieldMarker
    /// The part of a block the field fills, `block word`, `block value` or `block body`, and where its `block` starts.
    @_spi(Syntax) public var block = GesSchemaBlockPart.none
    @_spi(Syntax) public var blockOffset = 0
    @_spi(Syntax) public let defaultValue: GesSchemaDefaultSyntax?
    @_spi(Syntax) public let offset: Int
    /// The expression of a field written `computed by`, which is never encoded.
    @_spi(Syntax) public var computed: GesSchemaExpressionSyntax?
    /// The index of the entry among all fields, lets and withs of its schema, which orders computed and taken fields.
    @_spi(Syntax) public var sequence = 0

    /// A field as written, or with only an expression and an offset, as the rule of a filtered projection is checked.
    @_spi(Syntax) public init(
        name: String = "",
        unlabeled: Bool = false,
        alternatives: [GesSchemaTypeSyntax] = [],
        marker: GesSchemaFieldMarker = .none,
        defaultValue: GesSchemaDefaultSyntax? = nil,
        offset: Int,
        computed: GesSchemaExpressionSyntax? = nil
    ) {
        self.name = name
        self.unlabeled = unlabeled
        self.alternatives = alternatives
        self.marker = marker
        self.defaultValue = defaultValue
        self.offset = offset
        self.computed = computed
    }
}

/// The kinds of the expressions of computed fields.
@_spi(Syntax) public enum GesSchemaExpressionKind: Sendable {
    /// A number literal.
    case literal
    /// `true` or `false`.
    case boolean
    /// A file constant.
    case constant
    /// A field, let or projection variable.
    case name
    /// A field of a record.
    case member
    /// Unary minus.
    case negate
    /// `not`.
    case not
    /// `abs`.
    case abs
    /// A binary operator.
    case binary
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
    /// `[:count]` or `[:count item where condition]`.
    case count
    /// `[:any item where condition]`.
    case any
    /// `[:all item where condition]`.
    case all
    /// A function with its arguments and its ASCII spelling in `name`, such as `sqrt`, `round half up` or `atan2`.
    case function
    /// A spatial constructor such as `:Vector(x: 1m, y: 2m)`, with the type in `name` and its arguments.
    case construct
    /// A list literal `[a, b, …]` with its items.
    case list
    /// `[:select item => value]`.
    case select
    /// A tag literal `#name` with its name in `name`, which `=` and `<>` compare with a closed Tag.
    case tag
    /// `self`, the handle of the entry a visibility rule tests.
    case `self`
    /// `party.name` with the name in `name`, a party value of the network a visibility rule reads.
    case party
    /// A meta member `handle.@name` with the name in `name`, of a handle a visibility rule reads.
    case meta
}

/// The binary operators of computed expressions.
@_spi(Syntax) public enum GesSchemaBinaryOperator: Sendable {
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
    /// `^`, `²` or `³`.
    case power
}

/// An expression of a computed field, a subset of GES expressions with their spellings. A member reads `name` from its one
/// child; a choice holds value and condition pairs and then the fallback; a sum holds its list and, with a variable in
/// `name`, the projection, and a count the condition after `where`, which any and all always hold; a clamp holds the value and both bounds; a function holds its arguments and the function's ASCII
/// spelling in `name`. A construct builds the spatial type in `name` (`Vector`, `Point`, `Box`, `Disc` or `Poly`) from its
/// arguments, each with its label in `labels` or an empty one for a positional argument; a list holds the items of a list
/// literal; a select holds its list and the projection, with its variable in `name`.
@_spi(Syntax) public final class GesSchemaExpressionSyntax: Sendable {
    @_spi(Syntax) public let kind: GesSchemaExpressionKind
    @_spi(Syntax) public let binary: GesSchemaBinaryOperator
    @_spi(Syntax) public let literal: GesSchemaValueSyntax?
    @_spi(Syntax) public let boolean: Bool
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let children: [GesSchemaExpressionSyntax]
    /// The label of each argument of a construct, empty for a positional one.
    @_spi(Syntax) public let labels: [String]
    /// The depth of the tree below and including this node, which the reader limits.
    @_spi(Syntax) public let depth: Int
    @_spi(Syntax) public let offset: Int

    init(
        _ kind: GesSchemaExpressionKind,
        offset: Int,
        binary: GesSchemaBinaryOperator = .add,
        literal: GesSchemaValueSyntax? = nil,
        boolean: Bool = false,
        name: String = "",
        children: [GesSchemaExpressionSyntax] = [],
        labels: [String] = []
    ) {
        self.kind = kind
        self.binary = binary
        self.literal = literal
        self.boolean = boolean
        self.name = name
        self.children = children
        self.labels = labels
        depth = (children.map(\.depth).max() ?? 0) + 1
        self.offset = offset
    }
}

/// The value a field takes when a value or document leaves it out: `default` with a number, a constant, a let or a sibling
/// field (all in `value`), `true` or `false`, a tag, a text literal, or a record literal such as `[:]` or `[efficiency: 90%]`.
@_spi(Syntax) public struct GesSchemaDefaultSyntax: Sendable {
    @_spi(Syntax) public var value: GesSchemaValueSyntax?
    @_spi(Syntax) public var boolean: Bool?
    @_spi(Syntax) public var tag: String?
    /// The decoded text of a text literal, `"17:00"` or `'it''s'`.
    @_spi(Syntax) public var text: String?
    /// The named fields of a record literal in written order, empty for `[:]`; nil for every other default.
    @_spi(Syntax) public var record: [GesSchemaRecordEntrySyntax]?
    /// Whether the default is `[]`, the empty List.
    @_spi(Syntax) public var emptyList = false
    @_spi(Syntax) public var offset = 0
}

/// One `name: value` of a record literal; the value is again a number, a constant, `true`, `false`, a tag, a text or a record
/// literal.
@_spi(Syntax) public struct GesSchemaRecordEntrySyntax: Sendable {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let value: GesSchemaDefaultSyntax
    @_spi(Syntax) public let offset: Int
}

/// A constant of a schema, `let name be value`, which its fields can name.
@_spi(Syntax) public struct GesSchemaLetSyntax: Sendable {
    @_spi(Syntax) public let name: String
    @_spi(Syntax) public let value: GesSchemaValueSyntax
    @_spi(Syntax) public let offset: Int
}

/// `with :Name all optional without (a, b)` inside a schema: the fields of another schema, copied where it stands.
@_spi(Syntax) public struct GesSchemaWithSyntax: Sendable {
    @_spi(Syntax) public var name = ""
    @_spi(Syntax) public var allOptional = false
    @_spi(Syntax) public var without: [String] = []
    @_spi(Syntax) public var withoutOffsets: [Int] = []
    /// The number of the schema's own fields declared before it.
    @_spi(Syntax) public var position = 0
    /// The index of the entry among all fields, lets and withs of its schema.
    @_spi(Syntax) public var sequence = 0
    @_spi(Syntax) public var offset = 0
}

/// One `function name(...) -> result [optional]` or `predicate name(...)` of an `extension` block.
@_spi(Syntax) public struct GesSchemaExtensionMemberSyntax: Sendable {
    @_spi(Syntax) public var name = ""
    @_spi(Syntax) public var isPredicate = false
    @_spi(Syntax) public var arguments: [GesSchemaFieldSyntax] = []
    /// The alternatives of the result, whether `optional` follows them and where they start; empty for a predicate.
    @_spi(Syntax) public var result: [GesSchemaTypeSyntax] = []
    @_spi(Syntax) public var resultOptional = false
    @_spi(Syntax) public var resultOffset = 0
    @_spi(Syntax) public var offset = 0

    /// The argument labels in order, `_` for an argument without one.
    @_spi(Syntax) public var labels: [String] { arguments.map { $0.unlabeled ? "_" : $0.name } }
}

/// One `constructor (a, b: :Type optional)` of an `external` declaration. An argument written without a type has no alternatives
/// and takes those of the field it names.
@_spi(Syntax) public struct GesSchemaConstructorSyntax: Sendable {
    @_spi(Syntax) public var arguments: [GesSchemaFieldSyntax] = []
    @_spi(Syntax) public var offset = 0
}

/// One entry of an `imports` block, a standard import of the host or, after the word `open`, one that scripts may write themselves. The
/// places of the import count in the schema source.
@_spi(Syntax) public struct GesSchemaImportEntrySyntax: Sendable {
    @_spi(Syntax) public let syntax: GesImportSyntax
    @_spi(Syntax) public let isOpen: Bool
    @_spi(Syntax) public let offset: Int
}

@_spi(Syntax) public struct GesSchemaDeclarationSyntax: Sendable {
    @_spi(Syntax) public var kind = GesSchemaDeclarationKind.constant
    @_spi(Syntax) public var name = ""
    @_spi(Syntax) public var offset = 0
    /// Where its name ends, through which an error about the whole declaration reaches.
    var nameEnd = 0
    /// A declaration that was not read: only its text is known and, where its head was read so far, its kind and name.
    var isBroken = false
    /// Whether something of a declaration that was read is missing: a broken entry, its closing bracket or what stands behind it and is no
    /// declaration.
    var isIncomplete = false
    /// The text that was not read and belongs to it, or may.
    var skipped: [Range<Int>] = []
    @_spi(Syntax) public var value: GesSchemaValueSyntax?
    /// The kind and unit of a parameter.
    @_spi(Syntax) public var type: GesSchemaTypeSyntax?
    @_spi(Syntax) public var fields: [GesSchemaFieldSyntax] = []
    @_spi(Syntax) public var lets: [GesSchemaLetSyntax] = []
    @_spi(Syntax) public var withs: [GesSchemaWithSyntax] = []
    /// The fields written `computed by`, in declared order; `fields` holds the others.
    @_spi(Syntax) public var computed: [GesSchemaFieldSyntax] = []
    /// An abstract schema only lends its fields with `with`.
    @_spi(Syntax) public var isAbstract = false
    /// An open schema can be extended by `extend schema` blocks.
    @_spi(Syntax) public var isOpen = false
    /// Where the schema an `extend schema :Name` block extends, its name, is written.
    @_spi(Syntax) public var targetOffset = 0
    /// A shared constant is visible in every source of its schema set.
    @_spi(Syntax) public var isShared = false
    /// A packed schema is one machine word.
    @_spi(Syntax) public var isPacked = false
    /// The width of a schema written `packed(width)`, 8, 16, 32 or 64; 0 otherwise.
    @_spi(Syntax) public var packedWidth = 0
    /// The UTF-8 offset of the word `packed`.
    @_spi(Syntax) public var packedOffset = 0
    @_spi(Syntax) public var tags: [String] = []
    /// The members of an `extension` block, whose namespace without `:` is its name.
    @_spi(Syntax) public var extensionMembers: [GesSchemaExtensionMemberSyntax] = []
    /// The constructors of an `external` declaration, whose fields are `fields`.
    @_spi(Syntax) public var constructors: [GesSchemaConstructorSyntax] = []
    /// The entries of an `imports` block.
    @_spi(Syntax) public var importEntries: [GesSchemaImportEntrySyntax] = []
    /// The alternatives of a named type, `type :Name as :A | :B`, one or more.
    @_spi(Syntax) public var union: [GesSchemaTypeSyntax] = []
    @_spi(Syntax) public var members: [String] = []
    @_spi(Syntax) public var memberOffsets: [Int] = []
    /// The routes of a network in declared order.
    @_spi(Syntax) public var routes: [GesSchemaRouteSyntax] = []
    /// The party values of a network in declared order.
    @_spi(Syntax) public var parties: [GesSchemaPartySyntax] = []
    /// How many routes stand before a network's line `trim text from client`; nil without the line.
    @_spi(Syntax) public var trimIndex: Int?
    /// The fields a projection takes from its source, which `state` names, in written order; `takesAll` without `as { … }`,
    /// where the projection takes every stored field of its source under its own name.
    @_spi(Syntax) public var taken: [GesSchemaTakenSyntax] = []
    @_spi(Syntax) public var takesAll = false
    /// The rule of a filtered projection written `where`, and where the word starts; nil without one.
    @_spi(Syntax) public var filter: GesSchemaExpressionSyntax?
    @_spi(Syntax) public var filterOffset = 0
    /// A handle declaration: its state schema (empty for a type without state), its form, the root without `@` of a type
    /// attached to or keyed by one or leasing one, the id of a plain type or the optional part of the others, the version kind and the
    /// revision's type, each with where it starts.
    @_spi(Syntax) public var state = ""
    @_spi(Syntax) public var stateOffset = 0
    @_spi(Syntax) public var form = GesSchemaHandleForm.plain
    @_spi(Syntax) public var root = ""
    @_spi(Syntax) public var rootOffset = 0
    @_spi(Syntax) public var id: GesSchemaTypeSyntax?
    @_spi(Syntax) public var version = GesHandleVersionKind.none
    @_spi(Syntax) public var revision: GesSchemaTypeSyntax?
    @_spi(Syntax) public var versionOffset = 0
    /// The owner's policy of a handle type (specs/Schemas.md#handles): its conflict policy, the most `@Conflict` entries a
    /// `conflicts keep` type holds (0 when not written), whether `without overwrite` forbids blind writes, and where the
    /// `conflicts` clause starts (0 without one).
    @_spi(Syntax) public var conflicts = GesConflictPolicy.reject
    @_spi(Syntax) public var maxConflicts = 0
    @_spi(Syntax) public var withoutOverwrite = false
    @_spi(Syntax) public var conflictsOffset = 0
    /// What happens to the entries when their root is removed, and where the `on remove` clause starts (0 without one).
    @_spi(Syntax) public var onRemove = GesRemovePolicy.keep
    @_spi(Syntax) public var onRemoveOffset = 0
    /// The times of a lease type, `idle <time> [grace <time>]`: how long a lease outlives its holder's last action, nil for
    /// any other type, and how long it outlives the holder's suspended session, nil when not written.
    @_spi(Syntax) public var idle: GesSchemaValueSyntax?
    @_spi(Syntax) public var grace: GesSchemaValueSyntax?
    /// The group of a wire or model root, or nil when the declaration has no such role.
    @_spi(Syntax) public var wireGroup: String?
    @_spi(Syntax) public var modelGroup: String?

    /// Notes texts that were not read as they are meant, in their order, and takes the entries in them out again.
    mutating func skip(_ texts: [Range<Int>]) {
        skipped += texts

        func isKept(_ offset: Int) -> Bool {
            var (low, high) = (0, texts.count)
            while low < high {
                let middle = (low + high) / 2
                if texts[middle].lowerBound <= offset { low = middle + 1 } else { high = middle }
            }
            // Two texts overlap only where the first is an entry that the second goes on with.
            return (low == 0 || offset >= texts[low - 1].upperBound) && (low < 2 || offset >= texts[low - 2].upperBound)
        }

        fields.removeAll { !isKept($0.offset) }
        computed.removeAll { !isKept($0.offset) }
        lets.removeAll { !isKept($0.offset) }
        withs.removeAll { !isKept($0.offset) }
        extensionMembers.removeAll { !isKept($0.offset) }
        constructors.removeAll { !isKept($0.offset) }
        importEntries.removeAll { !isKept($0.offset) }
        members = members.indices.filter { isKept(memberOffsets[$0]) }.map { members[$0] }
        memberOffsets.removeAll { !isKept($0) }
        routes.removeAll { !isKept($0.offset) }
        parties.removeAll { !isKept($0.offset) }
        taken.removeAll { !isKept($0.offset) }
        if !isKept(filterOffset) { filter = nil }
    }
}

/// A field a projection takes: its name and the path of field names from the source's root, one segment for a bare name.
@_spi(Syntax) public struct GesSchemaTakenSyntax: Sendable {
    @_spi(Syntax) public var name = ""
    @_spi(Syntax) public var path: [String] = []
    @_spi(Syntax) public var offset = 0
    /// Where each path segment starts.
    @_spi(Syntax) public var pathOffsets: [Int] = []

    /// A taken field; a projection without `as` takes each stored field of its source by its bare name.
    @_spi(Syntax) public init(name: String = "", path: [String] = [], offset: Int = 0, pathOffsets: [Int] = []) {
        self.name = name
        self.path = path
        self.offset = offset
        self.pathOffsets = pathOffsets
    }
}

@_spi(Syntax) public struct GesSchemaDiagnostic: Sendable, Equatable {
    @_spi(Syntax) public static let syntax = "schema.syntax"
    @_spi(Syntax) public static let duplicateName = "schema.duplicateName"
    @_spi(Syntax) public static let unknownName = "schema.unknownName"
    @_spi(Syntax) public static let ambiguousName = "schema.ambiguousName"
    @_spi(Syntax) public static let cycle = "schema.cycle"
    @_spi(Syntax) public static let unitMismatch = "schema.unitMismatch"
    @_spi(Syntax) public static let invalidRange = "schema.invalidRange"
    @_spi(Syntax) public static let invalidStep = "schema.invalidStep"
    @_spi(Syntax) public static let invalidConstraint = "schema.invalidConstraint"
    @_spi(Syntax) public static let notEncodable = "schema.notEncodable"
    @_spi(Syntax) public static let invalidKey = "schema.invalidKey"
    @_spi(Syntax) public static let invalidUnion = "schema.invalidUnion"
    @_spi(Syntax) public static let invalidBound = "schema.invalidBound"
    @_spi(Syntax) public static let tooWide = "schema.tooWide"
    @_spi(Syntax) public static let tooLarge = "schema.tooLarge"
    @_spi(Syntax) public static let invalidRole = "schema.invalidRole"
    @_spi(Syntax) public static let duplicateRole = "schema.duplicateRole"
    @_spi(Syntax) public static let invalidDefault = "schema.invalidDefault"
    @_spi(Syntax) public static let invalidAbstract = "schema.invalidAbstract"
    @_spi(Syntax) public static let packedField = "schema.packedField"
    @_spi(Syntax) public static let packedTooWide = "schema.packedTooWide"
    @_spi(Syntax) public static let invalidExpression = "schema.invalidExpression"
    @_spi(Syntax) public static let computedMayBeAbsent = "schema.computedMayBeAbsent"
    @_spi(Syntax) public static let invalidRoute = "schema.invalidRoute"
    @_spi(Syntax) public static let duplicateRoute = "schema.duplicateRoute"
    @_spi(Syntax) public static let invalidHandle = "schema.invalidHandle"
    @_spi(Syntax) public static let invalidProjection = "schema.invalidProjection"
    @_spi(Syntax) public static let invalidAnchor = "schema.invalidAnchor"
    @_spi(Syntax) public static let invalidRoot = "schema.invalidRoot"
    @_spi(Syntax) public static let invalidBlock = "schema.invalidBlock"
    @_spi(Syntax) public static let reservedName = "schema.reservedName"
    @_spi(Syntax) public static let invalidExtension = "schema.invalidExtension"
    @_spi(Syntax) public static let invalidExternal = "schema.invalidExternal"
    @_spi(Syntax) public static let invalidExtend = "schema.invalidExtend"

    @_spi(Syntax) public let code: String
    /// The UTF-8 offset of the error.
    @_spi(Syntax) public let offset: Int
    /// Where the token at the error ends (specs/Schemas.md#source-errors).
    @_spi(Syntax) public let end: Int
    @_spi(Syntax) public let line: Int
    @_spi(Syntax) public let column: Int
    @_spi(Syntax) public let endLine: Int
    @_spi(Syntax) public let endColumn: Int
    @_spi(Syntax) public let message: String

    init(code: String, offset: Int, end: Int, place: (line: Int, column: Int), endPlace: (line: Int, column: Int), message: String) {
        self.code = code
        self.offset = offset
        self.end = end
        (line, column) = place
        (endLine, endColumn) = endPlace
        self.message = message
    }
}

@_spi(Syntax) public struct GesSchemaSourceSyntax: Sendable {
    /// The UTF-8 bytes of the text, which all offsets index.
    @_spi(Syntax) public let bytes: [UInt8]
    @_spi(Syntax) public let declarations: [GesSchemaDeclarationSyntax]
    /// Every syntax error, in the order of the text. With one, `declarations` holds what could be read, and of a broken declaration what is known.
    @_spi(Syntax) public let errors: [GesSchemaDiagnostic]
    /// The module the source names (specs/Schemas.md#schema-modules), or empty.
    @_spi(Syntax) public var module = ""
    /// Where the module declaration starts.
    @_spi(Syntax) public var moduleOffset = 0
    /// Where it ends.
    @_spi(Syntax) public var moduleEnd = 0
}
