// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// Exact storage discriminants; integer and binary64 range payloads remain distinct.
enum GesValueKind: Hashable {
    /// Absence of a value.
    case nothing
    /// Boolean value.
    case boolean
    /// Exact signed Int64 number.
    case integer
    /// IEEE 754 binary64 number.
    case float
    /// Binary64 ratio carrying Percentage kind.
    case percentage
    /// Unicode text.
    case text
    /// Validated tag name.
    case tag
    /// Three-coordinate vector.
    case vector
    /// Three-coordinate point.
    case point
    /// Descending Int32 dice rolls.
    case dice
    /// Immutable bytes.
    case bytes
    /// Ordered immutable value collection.
    case list
    /// Canonical Text-keyed value map.
    case map
    /// A script record carrying its declared type name and fields.
    case record
    /// A lazy range with exact Int64 bounds and step.
    case integerRange
    /// A lazy range with binary64 bounds and step.
    case floatRange
    /// Message signature, arguments and tags.
    case message
    /// A reference to an object outside the host.
    case handle
    /// Message-handler signature.
    case handler
    /// Type value: a reference to a built-in, custom or handle type.
    case type
    /// Handler set value: distinct message signatures in their given order.
    case handlerSet
    /// Lazy built-in numeric series.
    case series
    /// A host-provided external value.
    case external
    /// Instant: milliseconds since 1970-01-01T00:00Z in the numeric word.
    case instant
    /// Date and time of day without a zone: milliseconds since 1970-01-01T00:00.
    case dateTime
    /// Calendar day: days since 1970-01-01.
    case date
    /// Time of day: milliseconds since midnight.
    case time
    /// ISO week: weeks since the week of 1970-01-01.
    case yearWeek
    /// Month of a year: months since 1970-01.
    case yearMonth
    /// Duration: milliseconds in the numeric word, months and days in a payload when either is not zero.
    case duration
}

/// An immutable vector or point's binary64 coordinates.
struct GesSpatialValue: Hashable {
    /// Binary64 x coordinate.
    public let x: Double
    /// Binary64 y coordinate.
    public let y: Double
    /// Binary64 z coordinate.
    public let z: Double

    /// Creates coordinates, normalizing signed zero; omitted y and z coordinates are zero.
    public init(x: Double, y: Double = 0, z: Double = 0) {
        self.x = GesNumber.canonicalZero(x)
        self.y = GesNumber.canonicalZero(y)
        self.z = GesNumber.canonicalZero(z)
    }
}

/// Invalid arguments to public value factories.
public enum GesValueError: Error, Equatable {
    /// The associated name violates the portable lowercase tag-name grammar.
    case invalidTag(String)
}

/// Immutable metadata for a built-in series; execution of series terms belongs to the VM.
@_spi(Compiler) public struct GesSeriesValue: Hashable {
    /// Portable series signature identifying the built-in series.
    public let signatureID: String
    /// Signed term offset applied before series evaluation.
    public let offset: Int64

    /// Creates a series descriptor with a signature and optional term offset.
    public init(signatureID: String, offset: Int64 = 0) {
        self.signatureID = signatureID
        self.offset = offset
    }

    /// Compares scalar-exact series signatures and exact term offsets.
    public static func == (left: Self, right: Self) -> Bool { GesText.scalarEqual(left.signatureID, right.signatureID) && left.offset == right.offset }

    /// Hashes the scalar-exact signature and offset consistently with equality.
    public func hash(into hasher: inout Hasher) {
        GesText.hashScalars(signatureID, into: &hasher)
        hasher.combine(offset)
    }
}

// Base of every object a value holds. A native Swift class reference lets ARC use the native retain and release
// entry points; an `AnyObject` reference would go through the unknown-object entry points, which first test for an
// Objective-C object (Darwin) and cost an extra call per copy.
extension GesValue {
    class Payload {}
}

// Immutable reference payloads correspond to C# ObjectValue. Scalars never allocate a payload.
final class GesValueObject<Value>: GesValue.Payload {
    let value: Value

    init(_ value: Value) { self.value = value }
}

struct GesTextPayload {
    let text: String
    let count: Int
}

private struct GesRecordPayload {
    let name: String
    let fields: GesValueMap
    // Whether `stored()` made the object. The allocation has the room anyway.
    var isStored = false
}

/// Immutable portable GES value with strict structural equality and copy-on-write collection ownership.
/// Factories canonicalize invalid numeric values to Nothing and never expose mutable shared storage.
/// Not `Sendable`, because an External value is a live host object; send a `json()` snapshot across isolation domains.
public struct GesValue: Hashable, CustomStringConvertible {
    // Same architecture as C#: one numeric word, one object reference, kind, unit and flags.
    // Double.bitPattern gives the Int64/Double union without depending on Swift struct layout.
    private var numericBits: UInt64 = 0
    private var object: GesValue.Payload?
    private var storageKind: GesValueKind = .nothing
    private var valueUnit: GesQuantityUnit = .none
    private var flags: UInt8 = 0

    private static let trueFlag: UInt8 = 1
    private static let falseFlag: UInt8 = 2
    private static let hasValueFlag: UInt8 = 4
    private static let numericFlag: UInt8 = 8
    private static let objectFlag: UInt8 = 16
    // A Record whose payload is a GesLazyRecord rather than its fields (specs/PublicApi.md#lazy-records).
    private static let lazyFlag: UInt8 = 32
    // A failure whose payload is a GesFailure rather than the text of a long tag; no failure is a Record.
    private static let detailsFlag: UInt8 = 32
    private static let iteratorFlag: UInt8 = 64
    private static let builderFlag: UInt8 = 128
    // These shared payloads contain only immutable empty data, never host values or VM objects.
    nonisolated(unsafe) private static let emptyRange = GesValueObject(GesIntegerRange(from: 0, to: 0, step: 0))
    // These shared payloads contain only immutable empty data, never host values or VM objects.
    nonisolated(unsafe) private static let emptyList = GesValueObject([GesValue]())
    // These shared payloads contain only immutable empty data, never host values or VM objects.
    nonisolated(unsafe) private static let emptyDice = GesValueObject([Int32]())
    // These shared payloads contain only immutable empty data, never host values or VM objects.
    nonisolated(unsafe) private static let emptyBytes = GesValueObject([UInt8]())

    private init() {}

    /// Quantity unit carried by numeric or spatial storage.
    public var unit: GesQuantityUnit { valueUnit }

    // Exact storage kind, including integer versus binary64 range distinctions; the public kind is `valueKind`.
    var kind: GesValueKind { storageKind }
    // The identity of the payload object, shared by every copy of the value; nil without one.
    var payloadIdentity: ObjectIdentifier? { object.map(ObjectIdentifier.init) }

    /// Portable value kind, the same type kinds as bytecode casts and checks. Integer and binary64 ranges are both
    /// `.range`; records and external values are `.custom`.
    public var valueKind: GesBytecodeTypeKind {
        switch storageKind {
        case .nothing: .nothing
        case .boolean: .boolean
        case .integer: .integer
        case .float: .float
        case .percentage: .percentage
        case .text: .text
        case .tag: .tag
        case .vector: .vector
        case .point: .point
        case .dice: .dice
        case .bytes: .bytes
        case .list: .list
        case .map: .map
        case .record, .external: .custom
        case .integerRange, .floatRange: .range
        case .message: .message
        case .handle: .handle
        case .handler: .handler
        case .type: .type
        case .handlerSet: .handlerSet
        case .series: .series
        case .instant: .instant
        case .dateTime: .dateTime
        case .date: .date
        case .time: .time
        case .yearWeek: .yearWeek
        case .yearMonth: .yearMonth
        case .duration: .duration
        }
    }

    // Every object accessor is guarded by a private discriminator set together with its payload.
    private func payload<Value>(_ type: Value.Type) -> Value { unsafeDowncast(object!, to: GesValueObject<Value>.self).value }

    // Scalar setters run per instruction; skip the runtime release call when no payload is held.
    @inline(__always)
    private mutating func releaseObject() { if object != nil { object = nil } }

    @inline(__always)
    mutating func setNothing() {
        storageKind = .nothing
        valueUnit = .none
        flags = 0
        numericBits = 0
        releaseObject()
    }

    @inline(__always)
    mutating func setBoolean(_ value: Bool) {
        storageKind = .boolean
        valueUnit = .none
        flags = Self.numericFlag | Self.hasValueFlag | (value ? Self.trueFlag : Self.falseFlag)
        numericBits = value ? 1 : 0
        releaseObject()
    }

    @inline(__always)
    mutating func setInteger(_ value: Int64, unit: GesQuantityUnit = .none) {
        storageKind = .integer
        valueUnit = unit
        flags = Self.numericFlag | Self.hasValueFlag | (value != 0 ? Self.trueFlag : Self.falseFlag)
        numericBits = UInt64(bitPattern: value)
        releaseObject()
    }

    @inline(__always)
    mutating func setFloat(_ value: Double, unit: GesQuantityUnit = .none) {
        if value.isNaN {
            setNothing()
            return
        }
        setNumber(value, unit: unit)
    }

    // setFloat of a value that is no NaN.
    @inline(__always)
    mutating func setNumber(_ value: Double, unit: GesQuantityUnit) {
        if let integer = GesNumber.exactInteger(value) {
            setInteger(integer, unit: unit)
            return
        }
        storageKind = .float
        valueUnit = unit
        flags = Self.numericFlag | Self.hasValueFlag | (value != 0 ? Self.trueFlag : Self.falseFlag)
        numericBits = value.bitPattern
        releaseObject()
    }

    @inline(__always)
    mutating func setPercentage(_ value: Double) {
        if !value.isFinite {
            setFloat(value)
            return
        }
        storageKind = .percentage
        valueUnit = .none
        flags = Self.numericFlag | Self.hasValueFlag | (value != 0 ? Self.trueFlag : Self.falseFlag)
        numericBits = GesNumber.canonicalZero(value).bitPattern
        releaseObject()
    }

    private mutating func setObject(_ kind: GesValueKind, _ value: GesValue.Payload, unit: GesQuantityUnit = .none, hasValue: Bool = true, truth: Bool? = nil, numeric: Bool = false) {
        storageKind = kind
        valueUnit = unit
        flags = Self.objectFlag | (hasValue ? Self.hasValueFlag : 0) | (truth == true ? Self.trueFlag : truth == false ? Self.falseFlag : 0) | (numeric ? Self.numericFlag : 0)
        numericBits = 0
        object = value
    }

    mutating func setText(_ value: String) {
        let truth = value.utf8.elementsEqual("1".utf8) || value.utf8.lazy.map { $0 >= 65 && $0 <= 90 ? $0 + 32 : $0 }.elementsEqual("true".utf8)
        setObject(.text, GesValueObject(GesTextPayload(text: value, count: value.unicodeScalars.count)), hasValue: !value.isEmpty, truth: truth)
    }

    mutating func setTag(_ value: String) throws {
        let word = GesNameWord.tag(value)
        guard word != GesNameWord.none else { throw GesValueError.invalidTag(value) }
        setTag(word, GesNameWord.isPacked(word) ? nil : GesValueObject(GesTextPayload(text: value, count: value.utf8.count)))
    }

    // A Tag keeps the word of its name in the numeric word (GesNameWord). A short one is complete with it, a long one has
    // its text as payload.
    @inline(__always)
    private mutating func setTag(_ word: UInt64, _ payload: GesValue.Payload?) {
        storageKind = .tag
        valueUnit = .none
        flags = Self.hasValueFlag | Self.falseFlag | (payload == nil ? 0 : Self.objectFlag)
        numericBits = word
        if let payload { object = payload } else { releaseObject() }
    }

    // A failure is a Nothing with the word of its tag in the numeric word, which is never 0, so that plain Nothing is the only
    // one with 0 there. A short tag without details is complete with it; a long one has its text as payload, as a Tag has, and
    // a failure with details a GesFailure (specs/Language.md#failures).
    mutating func setFailure(_ tag: GesTagName, _ details: GesValue) {
        let payload: GesValue.Payload? = details.storageKind == .nothing ? tag.payload : GesFailure(tag, details)
        storageKind = .nothing
        valueUnit = .none
        flags = (payload == nil ? 0 : Self.objectFlag) | (details.storageKind == .nothing ? 0 : Self.detailsFlag)
        numericBits = tag.word
        object = payload
    }

    /// Whether the value is a failure, a Nothing with a reason; `isNothing` is true for it too.
    public var isFailure: Bool { storageKind == .nothing && numericBits != 0 }

    // The tag and the details of a failure that has details.
    var failurePayload: GesFailure? { storageKind == .nothing && flags & Self.detailsFlag != 0 ? unsafeDowncast(object.unsafelyUnwrapped, to: GesFailure.self) : nil }

    // Whether the value is a failure or a List, Map, Record or Message with one anywhere inside.
    var holdsFailure: Bool {
        switch storageKind {
        case .nothing: return numericBits != 0
        case .list, .map, .record, .message: return numericBits & Self.holdsFailureBit != 0
        default: return false
        }
    }

    // The Tag of a linked string constant, which shares the Text's payload when it is long. A Program's tag names are not
    // validated: without a word such a text is compared itself.
    static func tag(constant text: GesValue) -> GesValue {
        var result = Self()
        let word = GesNameWord.tag(text.textValue!)
        result.setTag(word, GesNameWord.isPacked(word) ? nil : text.object)
        return result
    }

    // Calls body with the texts of two Text or long Tag payloads. They are borrowed, so comparing them retains nothing and
    // values shared between threads are not contended.
    @inline(__always)
    private func withTexts<Result>(_ other: GesValue, _ body: (String, String) -> Result) -> Result {
        Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesTextPayload>.self))._withUnsafeGuaranteedRef { left in
            Unmanaged.passUnretained(unsafeDowncast(other.object.unsafelyUnwrapped, to: GesValueObject<GesTextPayload>.self))._withUnsafeGuaranteedRef { right in body(left.value.text, right.value.text) }
        }
    }

    // Whether two Text values, or two Tag values without a packed word, have the same text.
    @inline(__always)
    func equalsText(_ other: GesValue) -> Bool { object === other.object || withTexts(other, GesText.scalarEqual) }

    // Whether two Tag values have the same name: the word of a short one decides, and different words mean different names.
    @inline(__always)
    func equalsTag(_ other: GesValue) -> Bool { numericBits == other.numericBits && (GesNameWord.isPacked(numericBits) || equalsText(other)) }

    // The order of two Text values, or of two Tag values, which is that of their texts; packed words have the same.
    func compareText(_ other: GesValue) -> Int {
        guard object != nil && other.object != nil else {
            if object == nil && other.object == nil { return numericBits < other.numericBits ? -1 : numericBits > other.numericBits ? 1 : 0 }
            // A short and a long name are never equal.
            return GesText.scalarLess(textValue!, other.textValue!) ? -1 : 1
        }
        return withTexts(other, GesText.scalarCompare).signum()
    }

    /// The word of a Tag's name (GesNameWord).
    var tagWord: UInt64 { numericBits }

    /// The name of a Tag, sharing the text of a long one.
    var tagName: GesTagName { GesTagName(word: numericBits, payload: object.map { unsafeDowncast($0, to: GesValueObject<GesTextPayload>.self) }) }

    /// The position of a Tag's name among tags, or nil, without making the text of a short one.
    func tagIndex(in tags: [String]) -> Int? {
        if object != nil {
            let text = textValue!
            return tags.firstIndex { GesText.scalarEqual($0, text) }
        }
        return GesNameWord.withBytes(numericBits) { name in tags.firstIndex { $0.utf8.count == name.count && $0.utf8.elementsEqual(name) } }
    }

    mutating func setVector(x: Double, y: Double = 0, z: Double = 0, unit: GesQuantityUnit = .none) {
        guard !x.isNaN, !y.isNaN, !z.isNaN else {
            setNothing()
            return
        }
        setObject(.vector, GesValueObject(GesSpatialValue(x: x, y: y, z: z)), unit: unit, truth: x != 0 || y != 0 || z != 0)
    }

    mutating func setPoint(x: Double, y: Double = 0, z: Double = 0, unit: GesQuantityUnit = .none) {
        guard !x.isNaN, !y.isNaN, !z.isNaN else {
            setNothing()
            return
        }
        setObject(.point, GesValueObject(GesSpatialValue(x: x, y: y, z: z)), unit: unit, truth: x != 0 || y != 0 || z != 0)
    }

    mutating func setDice(_ value: [Int32]) {
        setObject(.dice, value.isEmpty ? Self.emptyDice : GesValueObject(value.sorted(by: >)), hasValue: !value.isEmpty, numeric: true)
        numericBits = UInt64(bitPattern: value.reduce(Int64(0)) { $0 + Int64($1) })
    }

    mutating func setBytes(_ value: [UInt8]) {
        setObject(.bytes, value.isEmpty ? Self.emptyBytes : GesValueObject(value), hasValue: !value.isEmpty)
    }

    // Lists, Maps, Records and Messages keep their nesting depth in the numeric word, which they use for nothing else, so
    // the depth of a new container follows from its items without walking them (specs/HostRuntime.md#value-nesting).
    // holdsHandleBit of that word marks a container with a handle anywhere inside, so the check for handle refs skips all
    // others without walking them, and holdsFailureBit one with a failure anywhere inside.
    static let holdsHandleBit: UInt64 = 1 << 62
    static let holdsFailureBit: UInt64 = 1 << 61
    static let containerMarks: UInt64 = holdsHandleBit | holdsFailureBit

    var nestingDepth: Int64 {
        switch storageKind {
        case .list, .map, .record, .message: return Int64(bitPattern: numericBits & ~Self.containerMarks)
        case .nothing: return failurePayload.map { Int64(bitPattern: $0.containerWord & ~Self.containerMarks) } ?? 0
        default: return 0
        }
    }

    /// Whether the value is a handle or a container with a handle inside.
    @_spi(Network) public var mayHoldHandle: Bool { markBits & Self.holdsHandleBit != 0 }

    // The marks a container takes over from the value.
    var markBits: UInt64 {
        switch storageKind {
        case .handle: return Self.holdsHandleBit
        case .list, .map, .record, .message: return numericBits & Self.containerMarks
        case .nothing: return numericBits == 0 ? 0 : failureWord & Self.containerMarks
        default: return 0
        }
    }

    // The word a failure would have as a container: a failure with details is one level above them.
    private var failureWord: UInt64 { failurePayload?.containerWord ?? Self.holdsFailureBit }

    // That word of a container whose items are neither containers, handles nor failures.
    static let flatContainer: UInt64 = 1

    // The word of a List, Map, Record or Message.
    var containerWord: UInt64 { numericBits }

    // Whether another value nests at least as deep and holds a handle or a failure when this one does, so that a container in
    // which the other one replaces this one has the word that follows from both containers' words.
    func nests(within other: GesValue) -> Bool {
        switch storageKind {
        case .list, .map, .record, .message, .handle, .nothing: return nestingDepth <= other.nestingDepth && markBits & ~other.markBits == 0
        default: return true
        }
    }

    static func containerDepth(_ items: [GesValue], handleKeys: Bool = false) -> Int64 {
        // One kind test per item: a container contributes its word's depth and marks, a handle only its mark, and a Nothing with
        // a reason those of its details.
        var deepest: UInt64 = 0
        var marks = handleKeys ? holdsHandleBit : 0
        for item in items {
            switch item.storageKind {
            case .list, .map, .record, .message:
                let word = item.numericBits
                marks |= word
                let depth = word & ~containerMarks
                if depth > deepest { deepest = depth }
            case .handle:
                marks |= holdsHandleBit
            case .nothing where item.numericBits != 0:
                marks |= item.markBits
                deepest = max(deepest, UInt64(bitPattern: item.nestingDepth))
            default:
                break
            }
        }
        return Int64(bitPattern: (deepest + 1) | (marks & containerMarks))
    }

    mutating func setList(_ value: [GesValue]) {
        setObject(.list, value.isEmpty ? Self.emptyList : GesValueObject(value), hasValue: !value.isEmpty)
        numericBits = UInt64(bitPattern: Self.containerDepth(value))
    }

    mutating func setMap(_ entries: [GesMapEntry]) { setMap(GesValueMap(entries)) }

    mutating func setMap(_ map: GesValueMap) {
        setObject(.map, GesValueObject(map), hasValue: map.length != 0)
        numericBits = UInt64(bitPattern: Self.containerDepth(map.values, handleKeys: map.hasHandleKeys))
    }

    // Whether both values are copies of one value, so that they are equal without looking inside; false says nothing.
    @inline(__always)
    func isIdentical(to other: GesValue) -> Bool {
        numericBits == other.numericBits && object === other.object && storageKind == other.storageKind && valueUnit == other.valueUnit && flags == other.flags
    }

    // Whether the value is a lazy Record, also after its map is built.
    var isLazyRecord: Bool { storageKind == .record && flags & Self.lazyFlag != 0 }

    // Whether the object is the payload of the value.
    func holds(_ payload: GesValue.Payload) -> Bool { object === payload }

    // The payload object of a Record `stored()` made; nil for any other value.
    var storedRecord: GesValue.Payload? {
        guard storageKind == .record && flags & Self.lazyFlag == 0 else { return nil }
        return unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesRecordPayload>.self).value.isStored ? object : nil
    }

    // The same Record in an object of its own that is marked as the state of an entry the host stores itself. The caller vouches
    // that it holds neither a lazy Record nor an external value, also inside: such a Record is immutable down to its leaves, so
    // that any thread may release it. A copy, because hosts on other threads may read the given object (a constant, a default).
    func stored() -> GesValue {
        guard storageKind == .record && flags & Self.lazyFlag == 0 else { return self }
        assert(isPlain, "A stored state holds a lazy Record or an external value.")
        var payload = payload(GesRecordPayload.self)
        payload.isStored = true
        var copy = self
        copy.object = GesValueObject(payload)
        return copy
    }

    // Whether neither a lazy Record nor an external value is the value or in it; only assertions and tests ask.
    var isPlain: Bool {
        switch storageKind {
        case .record, .map: flags & Self.lazyFlag == 0 && withFields { $0.valueStorage.allSatisfy(\.isPlain) }
        case .list: withItems { $0.allSatisfy(\.isPlain) }
        case .external, .message: false
        default: true
        }
    }

    // Calls body with the map of a Map or the fields of a Record that is not lazy, which are borrowed.
    @inline(__always)
    func withFields<Result>(_ body: (borrowing GesValueMap) -> Result) -> Result {
        if storageKind == .map { return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesValueMap>.self))._withUnsafeGuaranteedRef { body($0.value) } }
        return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesRecordPayload>.self))._withUnsafeGuaranteedRef { body($0.value.fields) }
    }

    // Calls body with the elements of a List, which are borrowed.
    @inline(__always)
    func withItems<Result>(_ body: (UnsafeBufferPointer<GesValue>) -> Result) -> Result {
        Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<[GesValue]>.self))._withUnsafeGuaranteedRef { $0.value.withUnsafeBufferPointer(body) }
    }

    // Whether a Record has this type name.
    func isRecord(named name: String) -> Bool {
        if flags & Self.lazyFlag != 0 { return GesText.scalarEqual(customTypeName!, name) }
        return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesRecordPayload>.self))._withUnsafeGuaranteedRef {
            GesText.sameStorage($0.value.name, name) || GesText.scalarEqual($0.value.name, name)
        }
    }

    // The UTF-8 bytes of a Text or of a Tag's name.
    var textLength: Int {
        if object == nil { return GesNameWord.length(numericBits) }
        return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesTextPayload>.self))._withUnsafeGuaranteedRef { $0.value.text.utf8.count }
    }

    // Calls body with the maps of two Map values, which are borrowed: copying a map retains three arrays.
    @inline(__always)
    func withMaps<Result>(_ other: GesValue, _ body: (borrowing GesValueMap, borrowing GesValueMap) -> Result) -> Result {
        Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesValueMap>.self))._withUnsafeGuaranteedRef { left in
            Unmanaged.passUnretained(unsafeDowncast(other.object.unsafelyUnwrapped, to: GesValueObject<GesValueMap>.self))._withUnsafeGuaranteedRef { right in body(left.value, right.value) }
        }
    }

    // A map whose word, the depth and marks of containerDepth, is known without walking its values.
    mutating func setMap(_ map: consuming GesValueMap, word: UInt64) {
        let hasValue = map.length != 0
        setObject(.map, GesValueObject(map), hasValue: hasValue)
        numericBits = word
    }

    mutating func setRecord(typeName: String, entries: [GesMapEntry]) {
        setRecord(typeName: typeName, fields: GesValueMap(entries))
    }

    mutating func setRecord(typeName: String, fields: GesValueMap) {
        setObject(.record, GesValueObject(GesRecordPayload(name: typeName, fields: fields)), hasValue: fields.length != 0)
        numericBits = UInt64(bitPattern: Self.containerDepth(fields.values, handleKeys: fields.hasHandleKeys))
    }

    mutating func setLazyRecord(_ lazy: GesLazyRecord) {
        setObject(.record, lazy, hasValue: lazy.count != 0)
        flags |= Self.lazyFlag
        numericBits = lazy.word()
    }

    // The lazy form of a Record, also after its map is built, otherwise nil.
    var lazyRecord: GesLazyRecord? { storageKind == .record && flags & Self.lazyFlag != 0 ? unsafeDowncast(object.unsafelyUnwrapped, to: GesLazyRecord.self) : nil }

    mutating func setIntegerRange(from: Int64, to: Int64, step: Int64 = 1) {
        let range = GesIntegerRange(from: from, to: to, step: step)
        let count = range.count
        setObject(.integerRange, count == 0 ? Self.emptyRange : GesValueObject(range), hasValue: count != 0)
    }

    mutating func setFloatRange(from: Double, to: Double, step: Double = 1) {
        guard from.isFinite, to.isFinite, step.isFinite else {
            setNothing()
            return
        }
        if let from = GesNumber.exactInteger(from), let to = GesNumber.exactInteger(to), let step = GesNumber.exactInteger(step) {
            setIntegerRange(from: from, to: to, step: step)
            return
        }
        let range = GesFloatRange(from: from, to: to, step: step)
        let count = range.count
        if count == 0 {
            setIntegerRange(from: 0, to: 0, step: 0)
            return
        }
        setObject(.floatRange, GesValueObject(range))
    }

    mutating func setMessage(_ value: GameEventScriptMessage) {
        setObject(.message, value.storage)
        numericBits = UInt64(bitPattern: value.storage.containerWord)
    }

    mutating func setHandler(_ value: GesMessageSignature) { setObject(.handler, unsafeBitCast(value.storage, to: GesValue.Payload.self)) }

    mutating func setTypeReference(_ value: GesValueObject<GesTypeReference>) { setObject(.type, value) }

    mutating func setHandlerSet(_ value: GesValueObject<GesHandlerSetValue>) { setObject(.handlerSet, value) }

    // Safety: `GesHandle` and the storage of a signature, which Syntax declares, are final native Swift classes that cannot derive from the
    // internal payload base. Their reference is stored reinterpreted as that base: native retain and release act on the object's own header and
    // metadata, whatever the static class, so its lifetime and deinit are unchanged. Only `handleValue` and
    // `signatureValue` read it back, after testing the kind that one setter alone writes, and no member of the base is ever called on it.
    mutating func setHandle(_ value: GesHandle) { setObject(.handle, unsafeBitCast(value, to: GesValue.Payload.self)) }

    mutating func setSeries(_ value: GesSeriesValue) { setObject(.series, GesValueObject(value)) }

    mutating func setExternal(_ value: any GesExternalValue) {
        let storage = GesExternalStorage(value: value)
        setObject(.external, storage)
    }

    // The date and time values (specs/Semantics/Time.md) keep their count in the numeric word: milliseconds of an Instant
    // or DateTime, days of a Date, milliseconds of a Time, weeks of a YearWeek, months of a YearMonth and the milliseconds
    // of a Duration, whose months and days stand in a shared payload when either is not zero.
    @inline(__always)
    mutating func setTemporal(_ kind: GesValueKind, _ count: Int64) {
        storageKind = kind
        valueUnit = .none
        flags = Self.hasValueFlag
        numericBits = UInt64(bitPattern: count)
        releaseObject()
    }

    mutating func setDuration(months: Int64, days: Int64, milliseconds: Int64) {
        if months == 0 && days == 0 {
            setTemporal(.duration, milliseconds)
            return
        }
        setObject(.duration, GesValueObject(GesDurationParts(months: months, days: days)))
        numericBits = UInt64(bitPattern: milliseconds)
    }

    /// The count of a date or time value, the milliseconds of a Duration.
    var temporalCount: Int64 { Int64(bitPattern: numericBits) }
    /// The months and days of a Duration; zero for every other value.
    var durationParts: GesDurationParts { storageKind == .duration && object != nil ? payload(GesDurationParts.self) : GesDurationParts(months: 0, days: 0) }

    mutating func setIterator(_ value: GesIterator) {
        setObject(.nothing, value, hasValue: false)
        flags |= Self.iteratorFlag
    }

    mutating func setBuilder(_ value: GesCollectionBuilder) {
        setObject(.nothing, value, hasValue: false)
        flags |= Self.builderFlag
    }

    var truth: Bool? { flags & Self.trueFlag != 0 ? true : flags & Self.falseFlag != 0 ? false : nil }

    var iteratorValue: GesIterator? { flags & Self.iteratorFlag != 0 ? unsafeDowncast(object!, to: GesIterator.self) : nil }
    // Safety: the iterator stays referenced by this register while the VM steps it. The caller uses the unretained
    // reference only within one instruction, during which nothing writes that register, so no retain and release
    // around each step are needed (they were the most frequent ARC calls of integer-range loops).
    @inline(__always)
    var unretainedIntegerRangeIterator: Unmanaged<GesIntegerRangeIterator>? {
        guard flags & Self.iteratorFlag != 0 else { return nil }
        let iterator = Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesIterator.self))
        guard iterator._withUnsafeGuaranteedRef({ $0.isIntegerRange }) else { return nil }
        return Unmanaged.passUnretained(unsafeDowncast(iterator.takeUnretainedValue(), to: GesIntegerRangeIterator.self))
    }

    var builderValue: GesCollectionBuilder? { flags & Self.builderFlag != 0 ? unsafeDowncast(object!, to: GesCollectionBuilder.self) : nil }
    /// Whether this value holds no payload object, so copying or overwriting it needs no reference counting.
    @inline(__always)
    var isPayloadFree: Bool { object == nil }

    // Copying a value assigns its payload reference, and Swift then calls retain on the source's and release on the
    // destination's reference even when both are absent (about half of all ARC calls of the compute benchmark). When
    // neither side holds a payload, the plain fields are the whole value, so this copies them and leaves the absent
    // payload untouched. Returns false, changing nothing, when either side holds one.
    /// A copy of this payload-free value built from its fields, so the compiler knows it holds no payload.
    @inline(__always)
    var payloadFreeCopy: GesValue {
        var copy = GesValue()
        copy.numericBits = numericBits
        copy.storageKind = storageKind
        copy.valueUnit = valueUnit
        copy.flags = flags
        return copy
    }

    /// Copies `source` field by field when neither value holds a payload; false otherwise.
    @inline(__always)
    mutating func assignPayloadFree(_ source: GesValue) -> Bool {
        guard object == nil, source.object == nil else { return false }
        numericBits = source.numericBits
        storageKind = source.storageKind
        valueUnit = source.valueUnit
        flags = source.flags
        return true
    }

    var isRegisterData: Bool { flags & (Self.iteratorFlag | Self.builderFlag) == 0 }
    var registerValue: GesValue { isRegisterData ? self : .nothing }

    @inline(__always)
    var integerOperand: (value: Int64, unit: GesQuantityUnit)? { kind == .integer ? (Int64(bitPattern: numericBits), valueUnit) : nil }

    /// The canonical absence value.
    public static var nothing: Self { Self() }

    /// Creates a Boolean value.
    public static func boolean(_ value: Bool) -> Self {
        var result = Self()
        result.setBoolean(value)
        return result
    }

    /// Creates an exact signed Int64 value with an optional quantity unit.
    public static func integer(_ value: Int64, unit: GesQuantityUnit = .none) -> Self {
        var result = Self()
        result.setInteger(value, unit: unit)
        return result
    }

    /// Creates a number, normalizing NaN, zero, and finite integral Int64 values.
    public static func float(_ value: Double, unit: GesQuantityUnit = .none) -> Self {
        var result = Self()
        result.setFloat(value, unit: unit)
        return result
    }

    /// Stores finite ratios as Percentage. Infinite ratios become unitless binary64 infinity.
    public static func percentage(_ ratio: Double) -> Self {
        var result = Self()
        result.setPercentage(ratio)
        return result
    }

    /// Preserves text verbatim; equality uses Unicode scalars rather than canonical-equivalence normalization.
    public static func text(_ value: String) -> Self {
        var result = Self()
        result.setText(value)
        return result
    }

    /// Creates a tag from its name without a leading #.
    ///
    /// - Throws: `GesValueError.invalidTag` when the name violates the lowercase portable grammar.
    public static func tag(_ name: String) throws -> Self {
        var result = Self()
        try result.setTag(name)
        return result
    }

    /// Creates a tag from its checked name, which is not checked again; equal to the tag of the name's text.
    public static func tag(_ name: GesTagName) -> Self {
        var result = Self()
        result.setTag(name.word, name.payload)
        return result
    }

    /// Creates a binary64 vector with optional unit. Any NaN coordinate yields Nothing; signed zeros are normalized.
    public static func vector(x: Double, y: Double = 0, z: Double = 0, unit: GesQuantityUnit = .none) -> Self {
        var result = Self()
        result.setVector(x: x, y: y, z: z, unit: unit)
        return result
    }

    /// Creates a binary64 point with optional unit. Any NaN coordinate yields Nothing; signed zeros are normalized.
    public static func point(x: Double, y: Double = 0, z: Double = 0, unit: GesQuantityUnit = .none) -> Self {
        var result = Self()
        result.setPoint(x: x, y: y, z: z, unit: unit)
        return result
    }

    /// Copies and sorts supplied Int32 rolls in descending order without drawing random numbers.
    public static func dice(_ rolls: [Int32]) -> Self {
        var result = Self()
        result.setDice(rolls)
        return result
    }

    /// Creates an immutable Bytes value; the array is shared through its copy-on-write storage.
    public static func bytes(_ bytes: [UInt8]) -> Self {
        var result = Self()
        result.setBytes(bytes)
        return result
    }

    /// Creates an immutable ordered list of values.
    public static func list(_ values: [GesValue]) -> Self {
        var result = Self()
        result.setList(values)
        return result
    }

    /// Creates a map from parallel keys and values in scalar key order, keeping the last value for duplicate keys.
    /// Extra keys or values beyond the shorter array are ignored, as in C# `GesValue.GesMap`.
    public static func map(keys: [String], values: [GesValue]) -> Self { map(GesValueMap(keys: keys, values: values)) }

    /// Creates a map from ordered entries in scalar key order, keeping the last value for duplicate keys.
    public static func map(_ entries: [(key: String, value: GesValue)]) -> Self { map(entries.map { GesMapEntry(key: $0.key, value: $0.value) }) }

    /// Creates a map whose keys are Text or handle values, in any order; the last value of an equal key wins. Text keys
    /// come first in scalar order, then handle keys in handle order.
    ///
    /// - Throws: `GesApiError.invalidArgument` when the counts differ or a key is neither a Text nor a handle.
    public static func map(keyValues keys: [GesValue], values: [GesValue]) throws(GesApiError) -> Self {
        guard keys.count == values.count else { throw .invalidArgument("Keys and values differ in length.") }
        guard let map = GesValueMap.fromKeyValues(keys, values) else { throw .invalidArgument("A Map key is a Text or a handle.") }
        return .map(map)
    }

    static func map(_ entries: [GesMapEntry]) -> Self {
        var result = Self()
        result.setMap(entries)
        return result
    }

    static func map(_ map: GesValueMap) -> Self {
        var result = Self()
        result.setMap(map)
        return result
    }

    /// Creates a Record from parallel field names and values in scalar key order, keeping the last value for duplicate
    /// names. Extra names or values beyond the shorter array are ignored, as in C# `GesValue.GesRecord`.
    public static func record(typeName: String, keys: [String], values: [GesValue]) -> Self {
        record(typeName: typeName, fields: GesValueMap(keys: keys, values: values))
    }

    /// Creates a Record from ordered fields in scalar key order, keeping the last value for duplicate names.
    public static func record(typeName: String, _ fields: [(key: String, value: GesValue)]) -> Self {
        record(typeName: typeName, entries: fields.map { GesMapEntry(key: $0.key, value: $0.value) })
    }

    static func record(typeName: String, entries: [GesMapEntry]) -> Self {
        var result = Self()
        result.setRecord(typeName: typeName, entries: entries)
        return result
    }

    static func record(typeName: String, fields: GesValueMap) -> Self {
        var result = Self()
        result.setRecord(typeName: typeName, fields: fields)
        return result
    }

    /// Creates a lazy Record from an immutable source (specs/PublicApi.md#lazy-records): a Record of the source's type and
    /// present fields that scripts and APIs cannot tell from an eager one. Its fields are read on demand: a field read
    /// reads one field, and a use of the whole Record, such as equality, hashing, text, JSON, iteration, `asMap` or
    /// storing, builds the full map once. Creation reads only the `.handle` and `.nested` fields.
    ///
    /// - Parameter source: The immutable snapshot of the fields; see `GesRecordSource` for its contract.
    /// - Returns: The Record value, whose `recordSource` is `source`.
    /// - Throws: `GesApiError.invalidArgument` when the present field count lies outside 0 and the shape's field count.
    public static func record(_ source: any GesRecordSource) throws(GesApiError) -> Self {
        let shape = source.shape
        let count = source.presentFieldCount
        guard count >= 0 && count <= shape.fieldCount else { throw .invalidArgument("The present field count lies outside the shape.") }
        var result = Self()
        result.setLazyRecord(GesLazyRecord(source: source, shape: shape, count: count))
        return result
    }

    // A lazy Record whose map the root of `parent` pays for, as a projection of `parent` does (specs/HostRuntime.md#lazy-records).
    static func record(_ source: any GesRecordSource, chargingTo parent: GesLazyRecord) -> Self {
        let lazy = GesLazyRecord(source: source, shape: source.shape, count: source.presentFieldCount)
        lazy.chargeTo(parent)
        var result = Self()
        result.setLazyRecord(lazy)
        return result
    }

    /// The source of a lazy Record, otherwise nil.
    public var recordSource: (any GesRecordSource)? { lazyRecord?.source }

    /// Creates an exact lazy Int64 range; a zero step or incompatible direction yields the canonical empty range.
    public static func integerRange(from: Int64, to: Int64, step: Int64 = 1) -> Self {
        var result = Self()
        result.setIntegerRange(from: from, to: to, step: step)
        return result
    }

    /// Creates a lazy range, using exact Int64 arithmetic when all three values are integral and representable.
    /// Nonfinite bounds or step yield Nothing; empty results use the canonical empty
    /// integer range.
    public static func floatRange(from: Double, to: Double, step: Double = 1) -> Self {
        var result = Self()
        result.setFloatRange(from: from, to: to, step: step)
        return result
    }

    /// Wraps a message as a value.
    public static func message(_ value: GameEventScriptMessage) -> Self {
        var result = Self()
        result.setMessage(value)
        return result
    }

    /// Wraps a handle as a value.
    public static func handle(_ value: GesHandle) -> Self {
        var result = Self()
        result.setHandle(value)
        return result
    }

    /// Wraps a message signature as a Handler value.
    public static func handler(_ value: GesMessageSignature) -> Self {
        var result = Self()
        result.setHandler(value)
        return result
    }

    /// Wraps a type reference as a type value.
    public static func type(_ reference: GesTypeReference) -> Self {
        var result = Self()
        result.setTypeReference(GesValueObject(reference))
        return result
    }

    /// Creates a handler set value of distinct signatures in the given order.
    ///
    /// - Parameter signatures: The signatures; their order is part of the value.
    /// - Throws: `GesApiError.invalidArgument` when a signature repeats.
    public static func handlerSet(_ signatures: [GesMessageSignature]) throws(GesApiError) -> Self {
        guard let set = GesHandlerSetValue.make(signatures) else { throw .invalidArgument("A handler set holds each signature once.") }
        return handlerSet(set)
    }

    static func handlerSet(_ set: GesValueObject<GesHandlerSetValue>) -> Self {
        var result = Self()
        result.setHandlerSet(set)
        return result
    }

    /// Wraps a built-in series descriptor without evaluating terms.
    @_spi(Compiler) public static func series(_ value: GesSeriesValue) -> Self {
        var result = Self()
        result.setSeries(value)
        return result
    }

    /// Wraps a host-provided external value and captures its declared type definition.
    public static func external(_ value: any GesExternalValue) -> Self {
        var result = Self()
        result.setExternal(value)
        return result
    }

    /// Host object of an external value, otherwise nil; the fastest way to its data.
    public var externalValue: (any GesExternalValue)? { externalStorage?.value }

    private var externalStorage: GesExternalStorage? { kind == .external ? unsafeDowncast(object!, to: GesExternalStorage.self) : nil }

    /// Reads one declared field of an external value by running only its getter, and applies the declared type.
    /// Undeclared names, absent fields and values that are not external give nil. Getter failures propagate as `GesFatalRuntimeError`.
    public func readField(_ name: String) throws -> GesValue? { try externalStorage?.field(name) }

    /// Returns stored Map or Record data, or reads every declared field of an external value. Each call runs the
    /// getters again and keeps nothing, so an external value can change between handlers. Getter failures propagate as `GesFatalRuntimeError`.
    public func materializedMap() throws -> GesValueMap? { try asMap ?? externalMap() }

    func externalMap() throws -> GesValueMap? { try externalStorage?.map() }

    /// Whether storage participates in numeric conversion: Boolean, integer, binary64, Percentage or Dice.
    public var isNumeric: Bool { flags & Self.numericFlag != 0 }
    /// Whether the value represents absence.
    public var isNothing: Bool { kind == .nothing }

    // The immutable object a value holds, as C#'s ObjectValue; nil for scalars.
    var payloadObject: AnyObject? { object }
    /// Whether a quantity unit other than none is attached.
    public var hasUnit: Bool { unit != .none }
    /// False for Nothing or an empty text/collection/range; true for other values, including false and zero.
    public var hasValue: Bool { flags & Self.hasValueFlag != 0 }
    /// Applies the portable Boolean conversion. Text accepts 1 or ASCII case-insensitive true; unsupported values yield false.
    public var asBoolean: Bool { flags & Self.trueFlag != 0 }

    /// Numeric projection of Boolean, Number, Percentage or summed Dice; other storage yields NaN. Text parsing belongs to the language cast operation.
    public var asNumber: Double {
        switch kind {
        case .boolean, .integer, .dice: Double(Int64(bitPattern: numericBits))
        case .float, .percentage: Double(bitPattern: numericBits)
        default: .nan
        }
    }

    /// Preserves exact integer storage; otherwise saturates the numeric projection to Int64, with NaN becoming zero.
    public var asInteger: Int64 { numericIntegerValue ?? GesNumber.saturatedInteger(asNumber) }
    /// Number of Unicode scalars or collection entries; range lengths saturate at Int32.max like the API. Numeric payload bits never define a length.
    /// An external value counts its declared fields without running a getter, also those a materialized map leaves out.
    public var length: Int {
        switch kind {
        case .text: payload(GesTextPayload.self).count
        case .tag: object == nil ? GesNameWord.length(numericBits) : payload(GesTextPayload.self).count
        case .list: listValue!.count
        case .dice: diceRolls!.count
        case .bytes: bytesValue!.count
        case .map: asMap!.length
        case .record: lazyRecord?.count ?? asMap!.length
        case .external: externalStorage!.definition.fields.count
        case .integerRange: Int(min(integerRangeValue!.count, Int64(Int32.max)))
        case .floatRange: Int(min(floatRangeValue!.count, Int64(Int32.max)))
        default: 0
        }
    }

    @inline(__always)
    var numericIntegerValue: Int64? { kind == .integer || kind == .boolean || kind == .dice ? Int64(bitPattern: numericBits) : nil }
    /// Exact Int64 payload when stored as integer, otherwise nil.
    public var integerValue: Int64? { kind == .integer ? Int64(bitPattern: numericBits) : nil }
    /// Binary64 payload for Number or Percentage storage, otherwise nil.
    public var floatValue: Double? { kind == .float || kind == .percentage ? Double(bitPattern: numericBits) : nil }
    /// Unquoted text or bare tag name, otherwise nil.
    public var textValue: String? {
        if kind == .text { return payload(GesTextPayload.self).text }
        guard kind == .tag else { return nil }
        return object == nil ? GesNameWord.text(numericBits) : payload(GesTextPayload.self).text
    }
    /// Coordinates for a Vector or Point, otherwise nil.
    var spatialValue: GesSpatialValue? { kind == .vector || kind == .point ? payload(GesSpatialValue.self) : nil }
    /// Spatial x coordinate, or zero for non-spatial values.
    public var x: Double { spatialValue?.x ?? 0 }
    /// Spatial y coordinate, or zero for non-spatial values.
    public var y: Double { spatialValue?.y ?? 0 }
    /// Spatial z coordinate, or zero for non-spatial values.
    public var z: Double { spatialValue?.z ?? 0 }
    /// Stored List elements, or nil for other kinds.
    public var listValue: [GesValue]? { kind == .list ? payload([GesValue].self) : nil }
    /// Stored descending dice rolls, or nil for other kinds.
    public var diceRolls: [Int32]? { kind == .dice ? payload([Int32].self) : nil }
    /// Stored bytes, or nil for other kinds.
    public var bytesValue: [UInt8]? { kind == .bytes ? payload([UInt8].self) : nil }

    // Safety: this value keeps its payload referenced for the whole call, and the payload is immutable, so the lookup
    // borrows the map in place through an unretained reference instead of copying the `GesValueMap` (three array
    // retains and releases). Only the found entry is copied out.
    /// The entry of a Map named by a Tag, without making the text of a short one; nil for every other pair of kinds.
    func borrowedMapEntry(tag key: GesValue) -> GesValue? {
        guard kind == .map, key.kind == .tag, key.object == nil else { return nil }
        return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesValueMap>.self))._withUnsafeGuaranteedRef { map in
            map.value.get(packed: key.numericBits) ?? .nothing
        }
    }

    /// `borrowedMapEntry(_:)` for an instruction, which remembers at `place` where it found its last key.
    @inline(__always)
    func borrowedMapEntry(_ key: String, _ place: UnsafeMutablePointer<UInt16>) -> GesValue? { borrowedMapEntry(key) { $0.indexOfKey(key, place) } }

    /// The same for the one constant key of an instruction, whose word as a Tag `tag` gives.
    @inline(__always)
    func borrowedMapEntry(constant key: String, _ place: UnsafeMutablePointer<UInt16>, tag: () -> UInt64) -> GesValue? {
        borrowedMapEntry(key) { $0.indexOfConstantKey(key, place, tag: tag) }
    }

    @inline(__always)
    private func borrowedMapEntry(_ key: String, _ index: (borrowing GesValueMap) -> Int) -> GesValue? {
        switch kind {
        case .map:
            return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesValueMap>.self))._withUnsafeGuaranteedRef { Self.entry($0.value, index($0.value)) }
        case .record:
            if flags & Self.lazyFlag != 0 { return unsafeDowncast(object.unsafelyUnwrapped, to: GesLazyRecord.self).field(named: key) }
            return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesRecordPayload>.self))._withUnsafeGuaranteedRef { Self.entry($0.value.fields, index($0.value.fields)) }
        default: return nil
        }
    }

    @inline(__always)
    private static func entry(_ map: borrowing GesValueMap, _ index: Int) -> GesValue { index < 0 ? .nothing : map.valueStorage[index] }

    /// The entry of a Map or the field of a Record named `key`, Nothing when absent; nil for every other kind.
    @inline(__always)
    func borrowedMapEntry(_ key: String) -> GesValue? {
        switch kind {
        case .map:
            return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesValueMap>.self))._withUnsafeGuaranteedRef { $0.value.get(key) ?? .nothing }
        case .record:
            if flags & Self.lazyFlag != 0 { return unsafeDowncast(object.unsafelyUnwrapped, to: GesLazyRecord.self).field(named: key) }
            return Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesRecordPayload>.self))._withUnsafeGuaranteedRef { $0.value.fields.get(key) ?? .nothing }
        default: return nil
        }
    }

    /// Stored Map or Record fields, otherwise nil; does not invoke external field getters. A lazy Record builds its full
    /// map on the first call and keeps it.
    public var asMap: GesValueMap? {
        switch kind {
        case .map: payload(GesValueMap.self)
        case .record: flags & Self.lazyFlag != 0 ? unsafeDowncast(object.unsafelyUnwrapped, to: GesLazyRecord.self).map : payload(GesRecordPayload.self).fields
        default: nil
        }
    }

    /// Reads a member by name: the field of a Record, the entry of a Map, or the coordinate `x`, `y` or `z` of a Vector
    /// or Point. A missing name and every other value, including an external value, give Nothing; external field
    /// getters are not invoked, and a stored Nothing reads like a missing name.
    public subscript(name: String) -> GesValue {
        if let lazy = lazyRecord { return lazy.field(named: name) }
        if let map = asMap { return map.get(name) ?? .nothing }
        guard let spatial = spatialValue else { return .nothing }
        switch name {
        case "x": return .float(spatial.x, unit: unit)
        case "y": return .float(spatial.y, unit: unit)
        case "z": return .float(spatial.z, unit: unit)
        default: return .nothing
        }
    }

    /// Stored List elements, or an empty array for other kinds.
    public var asList: [GesValue] { listValue ?? [] }
    /// Stored Dice rolls, or an empty array for other kinds.
    public var asDice: [Int32] { diceRolls ?? [] }
    /// Stored bytes, or an empty array for other kinds.
    public var asBytes: [UInt8] { bytesValue ?? [] }
    var mapEntries: [GesMapEntry]? { asMap?.entries }
    /// Declared Record or external type name, otherwise nil.
    public var customTypeName: String? {
        switch kind {
        case .record: flags & Self.lazyFlag != 0 ? unsafeDowncast(object.unsafelyUnwrapped, to: GesLazyRecord.self).shape.typeName : payload(GesRecordPayload.self).name
        case .external: externalStorage!.definition.name
        default: nil
        }
    }
    /// Exact integer range descriptor, or nil for other kinds.
    public var integerRangeValue: GesIntegerRange? { kind == .integerRange ? payload(GesIntegerRange.self) : nil }
    /// Binary64 range descriptor, or nil for other kinds.
    public var floatRangeValue: GesFloatRange? { kind == .floatRange ? payload(GesFloatRange.self) : nil }
    /// Stored Message, or nil for other kinds.
    public var messageValue: GameEventScriptMessage? { kind == .message ? .init(storage: unsafeDowncast(object!, to: GesMessageStorage.self)) : nil }
    /// Stored handle, or nil for other kinds.
    public var handleValue: GesHandle? { kind == .handle ? unsafeBitCast(object.unsafelyUnwrapped, to: GesHandle.self) : nil }
    /// Stored Handler signature, or nil for other kinds.
    public var signatureValue: GesMessageSignature? { kind == .handler ? .init(storage: unsafeBitCast(object.unsafelyUnwrapped, to: GesSignatureStorage.self)) : nil }
    /// Type reference of a type value, or nil for other kinds.
    public var typeReference: GesTypeReference? { kind == .type ? payload(GesTypeReference.self) : nil }
    /// Signatures of a handler set value in their order, or nil for other kinds.
    public var handlerSetValue: [GesMessageSignature]? { kind == .handlerSet ? payload(GesHandlerSetValue.self).signatures : nil }
    var handlerSetPayload: GesHandlerSetValue? { kind == .handlerSet ? payload(GesHandlerSetValue.self) : nil }
    /// Stored series descriptor, or nil for other kinds.
    @_spi(Compiler) public var seriesValue: GesSeriesValue? { kind == .series ? payload(GesSeriesValue.self) : nil }

    /// Compares exact kinds, units and immutable payloads, with scalar-exact text and record names.
    public static func == (a: Self, b: Self) -> Bool {
        guard a.kind == b.kind, a.unit == b.unit else { return false }
        switch a.kind {
        // The reason of a failure never counts (specs/Language.md#failures).
        case .nothing: return true
        case .boolean, .integer, .float, .percentage: return a.numericBits == b.numericBits
        case .text: return a.equalsText(b)
        case .tag: return a.equalsTag(b)
        case .vector, .point: return a.spatialValue == b.spatialValue
        case .dice: return a.diceRolls == b.diceRolls
        case .bytes: return a.bytesValue == b.bytesValue
        case .list: return a.listValue == b.listValue
        case .map: return a.asMap == b.asMap
        case .record: return GesText.scalarEqual(a.customTypeName!, b.customTypeName!) && a.asMap == b.asMap
        case .integerRange: return a.integerRangeValue == b.integerRangeValue
        case .floatRange: return a.floatRangeValue == b.floatRangeValue
        case .message: return a.messageValue == b.messageValue
        case .handle: return a.handleValue! == b.handleValue!
        case .handler: return a.signatureValue == b.signatureValue
        case .type: return a.typeReference == b.typeReference
        case .handlerSet: return a.handlerSetPayload == b.handlerSetPayload
        case .series: return a.seriesValue == b.seriesValue
        case .external: return a.externalStorage == b.externalStorage
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth: return a.numericBits == b.numericBits
        case .duration: return a.numericBits == b.numericBits && a.durationParts == b.durationParts
        }
    }

    /// Hashes exact kinds, units and scalar-exact payloads consistently with structural equality.
    public func hash(into hasher: inout Hasher) {
        hasher.combine(kind)
        hasher.combine(unit)
        switch kind {
        case .nothing: break
        case .boolean, .integer, .float, .percentage: hasher.combine(numericBits)
        case .text: Unmanaged.passUnretained(unsafeDowncast(object.unsafelyUnwrapped, to: GesValueObject<GesTextPayload>.self))._withUnsafeGuaranteedRef { GesText.hashScalars($0.value.text, into: &hasher) }
        case .tag: hasher.combine(numericBits)
        case .vector, .point: hasher.combine(spatialValue!)
        case .dice: hasher.combine(diceRolls!)
        case .bytes: hasher.combine(bytesValue!)
        case .list: hasher.combine(listValue!)
        case .map: hasher.combine(asMap!)
        case .record:
            GesText.hashScalars(customTypeName!, into: &hasher)
            hasher.combine(asMap!)
        case .integerRange: hasher.combine(integerRangeValue!)
        case .floatRange: hasher.combine(floatRangeValue!)
        case .message: hasher.combine(messageValue!)
        case .handle: hasher.combine(handleValue!)
        case .handler: hasher.combine(signatureValue!)
        case .type: hasher.combine(typeReference!)
        case .handlerSet: hasher.combine(handlerSetPayload!)
        case .series: hasher.combine(seriesValue!)
        case .external: hasher.combine(externalStorage!)
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration:
            hasher.combine(numericBits)
            hasher.combine(durationParts)
        }
    }

    /// Typed API text view. Tags expose their name; use toText for the language representation with '#'.
    public var asText: String { textValue ?? toText }
    /// The same portable language text representation as `toText`.
    public var description: String { toText }

    /// Language text representation, quoting nested Text values and preserving canonical map ordering.
    public var toText: String {
        switch kind {
        case .nothing: return "nothing"
        case .boolean:
            let value = asBoolean
            return value ? "true" : "false"
        case .integer:
            let value = asInteger
            return String(value) + unit.suffix
        case .float:
            let value = asNumber
            return GesNumber.format(value) + unit.suffix
        case .percentage:
            let value = asNumber
            return GesNumber.formatPercentage(value)
        case .text:
            let value = textValue!
            return value
        case .tag:
            return object == nil ? GesNameWord.literal(numericBits) : "#" + textValue!
        case .vector:
            let value = spatialValue!
            return formatSpatial(":Vector", value)
        case .point:
            let value = spatialValue!
            return formatSpatial(":Point", value)
        case .dice:
            let values = diceRolls!
            return ":Dice[" + values.map(String.init).joined(separator: ", ") + "]"
        case .bytes:
            return GesBytesText.format(bytesValue!)
        case .list:
            let values = listValue!
            return "[" + values.map(\.nestedText).joined(separator: ", ") + "]"
        case .map:
            let map = asMap!
            return (map.length == 0 ? "[:" : "[")
                + (0..<map.length).map { index in
                    let key = map.key(at: index)
                    return (map.handleKey(at: index) != nil || GesText.isLowerName(key) ? key : GesText.quoted(key)) + ": " + map.value(at: index).nestedText
                }.joined(separator: ", ") + "]"
        case .record:
            let name = customTypeName!
            let map = asMap!
            return ":Record(" + GesText.quoted(name) + ", " + GesValue.map(map).toText + ")"
        case .integerRange:
            let range = integerRangeValue!
            return ":Range(from: \(range.from), to: \(range.to), step: \(range.step))"
        case .floatRange:
            let range = floatRangeValue!
            return ":Range(from: \(GesNumber.format(range.from)), to: \(GesNumber.format(range.to)), step: \(GesNumber.format(range.step)))"
        case .message:
            let value = messageValue!

            let arguments = (0..<value.arguments.count).map { index in
                let label = value.arguments.nameAt(index)
                return (label == "_" ? "" : label + ": ") + value.arguments[index].nestedText
            }.joined(separator: ", ")
            let tags = value.tags.isEmpty ? "" : " with " + value.tags.map { "#" + $0 }.joined(separator: ", ")
            return ":Message(" + value.name + "(" + arguments + ")" + tags + ")"
        case .handle: return handleValue!.description
        case .handler:
            let value = signatureValue!
            return ":Handler(" + value.signatureId.split(separator: ",", omittingEmptySubsequences: false).joined(separator: ", ") + ")"
        case .type: return ":Type(" + typeReference!.text + ")"
        case .handlerSet: return handlerSetPayload!.text
        case .series:
            let value = seriesValue!
            return ":Series(\(value.signatureID), offset: \(value.offset))"
        case .external: return "Custom"
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth, .duration: return temporalText
        }
    }

    private var nestedText: String {
        if kind == .text { return GesText.quoted(textValue!) }
        return toText
    }

    private func formatSpatial(_ name: String, _ value: GesSpatialValue) -> String { "\(name)(x: \(GesNumber.format(value.x))\(unit.suffix), y: \(GesNumber.format(value.y))\(unit.suffix), z: \(GesNumber.format(value.z))\(unit.suffix))" }
}
