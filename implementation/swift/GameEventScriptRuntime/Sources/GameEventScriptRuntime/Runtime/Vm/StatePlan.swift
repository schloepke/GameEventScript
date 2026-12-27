// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The state schema of a handle type, compiled into flat tables, against which one walk both checks a state and normalizes it
/// (specs/HostRuntime.md#handles). The walk gives exactly what GesSchemaValueCheck, GesSchemaValues.documentShapes and
/// GesSchemaValues.normalizeState give together, or leaves the state to them: they stay the authority that reports why a state
/// does not fit. A part that already is in normal form is kept as it is. Built with the schema set and immutable, so hosts on other threads share it.
final class GesStatePlan: @unchecked Sendable {
    /// What the walk found out about a state.
    enum Outcome {
        /// It fits and already is in normal form.
        case same
        /// It fits; its normal form is another value.
        case changed
        /// It does not fit.
        case fails
        /// Only the full check decides.
        case unknown
    }

    // The constraints of a number, computed once: a bound without a value excludes nothing.
    struct Number {
        var integer = false
        var wrapping = false
        var lowerInteger = Int64.min
        var upperInteger = Int64.max
        var lower = -Double.infinity
        var upper = Double.infinity

        init() {}

        init(_ constraints: GesResolvedConstraints) {
            integer = constraints.integer
            wrapping = constraints.wrapping
            // A state has no parameters, so a bound that names one is not checked.
            if let bound = constraints.lower, !bound.isParameter {
                lower = Double(bound.value.canonical)!
                let (whole, beyond) = Self.whole(bound.value, up: true)
                lowerInteger = whole
                if beyond > 0 { upperInteger = .min }
            }
            if let bound = constraints.upper, !bound.isParameter {
                upper = Double(bound.value.canonical)!
                let (whole, beyond) = Self.whole(bound.value, up: false)
                upperInteger = min(upperInteger, whole)
                if beyond < 0 { lowerInteger = .max }
            }
        }

        // A decimal rounded up or down to an Int64, and the side on which it lies beyond every Int64: 1 above, -1 below, 0 within.
        private static func whole(_ value: GesSchemaDecimal, up: Bool) -> (Int64, Int) {
            var result = value.significand
            if value.exponent >= 0 {
                for _ in 0..<value.exponent {
                    let (next, overflow) = result.multipliedReportingOverflow(by: 10)
                    if overflow { return result > 0 ? (.max, 1) : (.min, -1) }
                    result = next
                }
                return (result, 0)
            }
            var rest = false
            for _ in 0..<min(-value.exponent, 19) {
                rest = rest || result % 10 != 0
                result /= 10
            }
            if rest { result += value.significand > 0 ? (up ? 1 : 0) : (up ? 0 : -1) }
            return (result, 0)
        }

        // GesSchemaRules.numeric.
        @inline(__always)
        func holds(_ isInteger: Bool, _ whole: Int64, _ number: Double) -> Bool {
            var written = whole
            var isInteger = isInteger
            if integer && !isInteger {
                guard number == number.rounded(.down), number < 9_223_372_036_854_775_808, number >= -9_223_372_036_854_775_808 else { return false }
                written = Int64(number)
                isInteger = true
            }
            if wrapping { return isInteger || number.isFinite }
            return isInteger ? written >= lowerInteger && written <= upperInteger : !(number < lower) && !(number > upper)
        }
    }

    enum NodeKind: UInt8 {
        case boolean
        case number
        case text
        case tag
        case bytes
        case temporal
        case spatial
        case nothing
        // A failure, whose one element is the type of its details.
        case failure
        case handle
        case flags
        case record
        case list
        // A Map keyed by handles.
        case map
        // A Box, Disc or Poly, which GesSchemaValueCheck checks and GesSchemaValues shapes.
        case geometry
        // Any other type, whose value GesSchemaValueCheck checks and which stays as it is.
        case other
        // A schema the walk does not know.
        case unknown
    }

    // One alternative of a field, List element or Map value.
    struct Node {
        var kind: NodeKind
        // The exact kind of a scalar value; a Number may also be a binary64.
        var valueKind = GesValueKind.nothing
        var unit = GesQuantityUnit.none
        var isPercentage = false
        var hasTags = false
        var isExact = false
        var max = Int.max
        var number = Number()
        // The alternatives of the elements, the axes of a spatial value, or the record.
        var first = 0
        var count = 0
        // Whether the normal form of a value of the alternatives, or of the elements, is in normal form itself, so that a part which
        // a committed state already holds needs no second look.
        var isStable = true
        // Whether a Record in the elements computes fields.
        var hasComputed = false
        // The record a List with depth holds itself through, or -1, and that depth.
        var recursion = -1
        var depth = 0
        var type: Unmanaged<GesResolvedType>
    }

    // A field in the canonical order of its record.
    struct Field {
        var name: String
        var first = 0
        var count = 0
        var isOptional = false
        // Without a value and default the record does not fit.
        var isRequired = false
        // Whether an alternative takes a failure, which is a nothing elsewhere.
        var takesFailure = false
        // Whether every alternative is a schema, so that a sibling's value may only be a Record.
        var isRecord = false
        // The siblings a default names, one after another, as positions in the record.
        var siblings: [Int] = []
        // What the literal at the end of the default gives, and what it gives a state a script reads; nil when only the full
        // normalization says.
        var fallback: GesValue?
        var derivedFallback: GesValue?
        // Whether a literal default fills a shorter fixed List, and with which element.
        var isFilled = false
        var fill: GesValue?
        var derivedFill: GesValue?

        // Whether a record that holds this nothing leaves the field out.
        @inline(__always)
        func isLeftOut(_ value: GesValue) -> Bool { isOptional && value.kind == .nothing && !(takesFailure && value.isFailure) }

        // Whether the normal form of its value is in normal form itself, and whether a Record inside computes fields.
        var isStable = true
        var hasComputed = false
    }

    // A schema a state holds.
    struct Record {
        var name = ""
        var first = 0
        var count = 0
        var isRecursive = false
        // As for a field; `hasDepth` is whether a List with depth may stand inside.
        var isStable = true
        var hasDepth = false
        var hasComputed = false
        // The names of the stored fields, and of the computed ones among them, in canonical order.
        var storedKeys: [String] = []
        var keys: [String] = []
        // The place of each stored and each computed field among all keys.
        var storedPlaces: [Int] = []
        var computedPlaces: [Int] = []
        var computed: [GesResolvedComputed] = []
    }

    // The most fields of one record: which were left out is kept in this many bits.
    static let maxFields = 256

    fileprivate let nodes: UnsafeMutableBufferPointer<Node>
    fileprivate let fields: UnsafeMutableBufferPointer<Field>
    fileprivate let records: UnsafeMutableBufferPointer<Record>
    fileprivate let axes: UnsafeMutableBufferPointer<Number>
    /// Whether a state may hold data of no declared schema, which may hold Records with computed fields.
    let hasFreeData: Bool
    // Whether a computed field holds a geometry value, which equals only itself, so that states never share one.
    fileprivate let computesShapes: Bool
    // The names of the schema set, which own the declarations that hold every type a node refers to.
    private let owner: GesSchemaSet.Names

    /// Compiles a state schema of a set with the given declarations; nil for one with too many fields.
    init?(_ declaration: GesResolvedDeclaration, _ declarations: [String: GesResolvedDeclaration], _ owner: GesSchemaSet.Names) {
        if declaration.fields.count > Self.maxFields { return nil }
        self.owner = owner
        let builder = GesStatePlanBuilder(declarations)
        _ = builder.record(declaration)
        nodes = Self.table(builder.nodes)
        fields = Self.table(builder.fields)
        records = Self.table(builder.records)
        axes = Self.table(builder.axes)
        hasFreeData = builder.nodes.contains { $0.kind == .other || $0.kind == .unknown }
        computesShapes = builder.records.contains { $0.computed.contains { $0.kind == .box || $0.kind == .disc || $0.kind == .poly } }
        settle()
    }

    // Marks what is stable and what computes fields: a record depends on those it holds, so until nothing changes any more.
    private func settle() {
        var isSettled = false
        while !isSettled {
            isSettled = true
            for index in records.indices {
                var isRecordStable = true
                var hasComputed = !records[index].computed.isEmpty
                var hasDepth = false
                for field in records[index].first..<records[index].first + records[index].count {
                    fields[field].isStable = isStable(fields[field].first, fields[field].count, isFilled: fields[field].isFilled) && hasStableDefault(field)
                    fields[field].hasComputed = computes(fields[field].first, fields[field].count)
                    isRecordStable = isRecordStable && fields[field].isStable
                    hasComputed = hasComputed || fields[field].hasComputed
                    hasDepth = hasDepth || nests(fields[field].first, fields[field].count)
                }
                if isRecordStable != records[index].isStable || hasComputed != records[index].hasComputed || hasDepth != records[index].hasDepth { isSettled = false }
                records[index].isStable = isRecordStable
                records[index].hasComputed = hasComputed
                records[index].hasDepth = hasDepth
            }
        }
    }

    // Whether what a field takes for its default is in normal form.
    private func hasStableDefault(_ field: Int) -> Bool {
        if !fields[field].siblings.isEmpty { return false }
        if fields[field].isRequired && !fields[field].isFilled { return true }
        var walk = GesStateWalk(self, GesSchemaSet.Names(), false)
        if fields[field].isFilled {
            guard let fill = fields[field].fill else { return false }
            let list = nodes[fields[field].first]
            if !walk.keeps(fill, list.first, list.count) { return false }
        }
        guard let fallback = fields[field].fallback else { return false }
        return walk.keeps(fallback, fields[field].first, fields[field].count)
    }

    // What the walk leaves to the full check may give a state that does not fit when checked again: a fixed List that is shorter
    // than declared and a List with depth inside a union.
    private func isStable(_ first: Int, _ count: Int, isFilled: Bool = false) -> Bool {
        if count > 1 && nests(first, count) { return false }
        for index in first..<first + count {
            if nodes[index].isExact && !isFilled { return false }
            switch nodes[index].kind {
            case .record: if !records[nodes[index].first].isStable { return false }
            case .list, .map:
                nodes[index].isStable = isStable(nodes[index].first, nodes[index].count)
                if !nodes[index].isStable { return false }
            case .failure: if !isStable(nodes[index].first, nodes[index].count) { return false }
            case .other: if count > 1 { return false }
            case .unknown: return false
            default: break
            }
        }
        return true
    }

    private func nests(_ first: Int, _ count: Int) -> Bool {
        (first..<first + count).contains { index in
            switch nodes[index].kind {
            case .record: records[nodes[index].first].hasDepth
            case .list, .map, .failure: nodes[index].recursion >= 0 || nests(nodes[index].first, nodes[index].count)
            default: false
            }
        }
    }

    private func computes(_ first: Int, _ count: Int) -> Bool {
        var found = false
        for index in first..<first + count {
            switch nodes[index].kind {
            case .record: if records[nodes[index].first].hasComputed { found = true }
            case .list, .map, .failure:
                nodes[index].hasComputed = computes(nodes[index].first, nodes[index].count)
                if nodes[index].hasComputed { found = true }
            default: break
            }
        }
        return found
    }

    deinit {
        Self.free(nodes)
        Self.free(fields)
        Self.free(records)
        Self.free(axes)
    }

    private static func table<Element>(_ items: [Element]) -> UnsafeMutableBufferPointer<Element> {
        let table = UnsafeMutableBufferPointer<Element>.allocate(capacity: items.count)
        _ = table.initialize(from: items)
        return table
    }

    private static func free<Element>(_ table: UnsafeMutableBufferPointer<Element>) {
        table.deinitialize()
        table.deallocate()
    }

    /// Checks a Record of the state schema and gives its normal form, with the computed fields of every Record when a script
    /// reads it. `earlier` is a state in normal form of which the state may hold parts, which need no second look, and what a
    /// script reads of it.
    func normalize(_ state: GesValue, names: GesSchemaSet.Names, derive: Bool, earlier: (stored: GesValue, read: GesValue)? = nil) -> (outcome: Outcome, state: GesValue) {
        var walk = GesStateWalk(self, names, derive)
        let outcome = withUnsafePointer(to: state) { state in
            guard let earlier, earlier.stored.kind == .record, !earlier.stored.isLazyRecord else { return walk.reference(state, 0, GesStateTwin()) }
            return withUnsafePointer(to: earlier.stored) { stored in
                withUnsafePointer(to: earlier.read) { read in walk.reference(state, 0, GesStateTwin(stored: stored, read: !computesShapes && read.pointee.kind == .record && !read.pointee.isLazyRecord ? read : nil)) }
            }
        }
        return (outcome, outcome == .changed ? walk.value : state)
    }

    /// Checks the fields of a state in canonical order, Nothing for one left out, and gives the normal form of those that
    /// differ from it by their positions. `committed` gives the value a field has in the state before, in normal form, or nil.
    func normalize(_ state: UnsafeBufferPointer<GesValue>, names: GesSchemaSet.Names, changed: inout [(field: Int, value: GesValue)], committed: (Int) -> GesValue?) -> Outcome {
        var walk = GesStateWalk(self, names, false)
        return walk.root(state, &changed, committed)
    }
}

// The part of an earlier state at the place of a value, in normal form, and what a script reads of it; nil where it has none.
private struct GesStateTwin {
    var stored: UnsafePointer<GesValue>?
    var read: UnsafePointer<GesValue>?
}

// The places of an earlier Record, walked beside the fields of a schema: its keys are among them, in the same order.
private struct GesTwinCursor {
    private let stored: GesValueMap?
    private let read: GesValueMap?
    private var position = 0
    private var readPosition = 0

    init(_ twin: GesStateTwin) {
        guard let value = twin.stored, value.pointee.kind == .record, !value.pointee.isLazyRecord else {
            stored = nil
            read = nil
            return
        }
        stored = value.pointee.asMap
        read = twin.read.flatMap { $0.pointee.kind == .record && !$0.pointee.isLazyRecord ? $0.pointee.asMap : nil }
    }

    // The values of the next field. The Records outlive the walk, so their arrays do.
    @inline(__always)
    mutating func next(_ name: String) -> GesStateTwin {
        guard let stored, position < stored.keyStorage.count, Self.same(stored.keyStorage[position], name) else { return GesStateTwin() }
        var twin = GesStateTwin(stored: stored.valueStorage.withUnsafeBufferPointer { $0.baseAddress! + position })
        position += 1
        if let read {
            while readPosition < read.keyStorage.count && !Self.same(read.keyStorage[readPosition], name) { readPosition += 1 }
            if readPosition < read.keyStorage.count { twin.read = read.valueStorage.withUnsafeBufferPointer { $0.baseAddress! + readPosition } }
        }
        return twin
    }

    @inline(__always)
    private static func same(_ left: String, _ right: String) -> Bool { GesText.sameStorage(left, right) || GesText.scalarEqual(left, right) }
}

// Compiles the declarations a state reaches, the state's first.
private final class GesStatePlanBuilder {
    var nodes: [GesStatePlan.Node] = []
    var fields: [GesStatePlan.Field] = []
    var records: [GesStatePlan.Record] = []
    var axes: [GesStatePlan.Number] = []
    private let declarations: [String: GesResolvedDeclaration]
    private var known: [ObjectIdentifier: Int] = [:]

    init(_ declarations: [String: GesResolvedDeclaration]) { self.declarations = declarations }

    func record(_ declaration: GesResolvedDeclaration) -> Int {
        if let index = known[ObjectIdentifier(declaration)] { return index }
        let index = records.count
        known[ObjectIdentifier(declaration)] = index
        records.append(GesStatePlan.Record(name: declaration.name))
        let order = declaration.canonicalFieldOrder
        let first = fields.count
        for position in order { fields.append(GesStatePlan.Field(name: declaration.fields[position].name)) }
        for (place, position) in order.enumerated() {
            let field = declaration.fields[position]
            let (firstNode, count) = alternatives(field.alternatives)
            fields[first + place].first = firstNode
            fields[first + place].count = count
            fields[first + place].isOptional = field.marker == .optional
            fields[first + place].takesFailure = GesSchemaRules.failureType(field.alternatives) != nil
            fields[first + place].isRecord = field.alternatives.allSatisfy { $0.kind == .reference }
            defaults(declaration, field, order, &fields[first + place])
        }
        records[index].first = first
        records[index].count = order.count
        records[index].storedKeys = order.map { declaration.fields[$0].name }
        var keys = records[index].storedKeys + declaration.computed.map(\.name)
        keys.sort { GesText.scalarLess($0, $1) }
        records[index].keys = keys
        records[index].storedPlaces = records[index].storedKeys.map { name in keys.firstIndex { GesText.scalarEqual($0, name) }! }
        records[index].computedPlaces = declaration.computed.map { field in keys.firstIndex { GesText.scalarEqual($0, field.name) }! }
        records[index].computed = declaration.computed
        return index
    }

    private func defaults(_ declaration: GesResolvedDeclaration, _ field: GesResolvedField, _ order: [Int], _ result: inout GesStatePlan.Field) {
        if let list = GesSchemaRules.filled(field) {
            result.isFilled = true
            result.fill = Self.kept(GesSchemaValues.fillElement(list, field, declarations, derive: false))
            result.derivedFill = Self.kept(GesSchemaValues.fillElement(list, field, declarations, derive: true))
        }
        if GesSchemaRules.keepsNothing(field) {
            result.fallback = .nothing
            result.derivedFallback = .nothing
            return
        }
        var current = field
        for _ in 0...declaration.fields.count {
            guard let fallback = current.defaultValue else {
                result.isRequired = true
                return
            }
            if fallback.kind != .field {
                result.fallback = Self.kept(GesSchemaValues.defaultState(field, GesSchemaValues.literal(current, fallback), declarations, derive: false))
                result.derivedFallback = Self.kept(GesSchemaValues.defaultState(field, GesSchemaValues.literal(current, fallback), declarations, derive: true))
                return
            }
            guard let place = order.firstIndex(where: { declaration.fields[$0].name == fallback.name }) else {
                result.isRequired = true
                return
            }
            result.siblings.append(place)
            current = declaration.fields[order[place]]
        }
        result.isRequired = true
    }

    // A value every state may share; an external value is equal only to itself, so each state gets its own.
    private static func kept(_ value: GesValue?) -> GesValue? { value.flatMap { holdsExternal($0) ? nil : $0 } }

    private static func holdsExternal(_ value: GesValue) -> Bool {
        if value.externalValue != nil { return true }
        if let items = value.listValue { return items.contains(where: holdsExternal) }
        return value.asMap?.values.contains(where: holdsExternal) ?? false
    }

    private func alternatives(_ types: [GesResolvedType]) -> (Int, Int) {
        let first = nodes.count
        for type in types { nodes.append(GesStatePlan.Node(kind: .other, type: .passUnretained(type))) }
        for (index, type) in types.enumerated() { fill(first + index, type, types) }
        return (first, types.count)
    }

    private func fill(_ index: Int, _ type: GesResolvedType, _ types: [GesResolvedType]) {
        nodes[index].unit = type.unit
        nodes[index].max = type.max.map { Int(clamping: $0) } ?? .max
        switch type.kind {
        case .boolean:
            nodes[index].kind = .boolean
        case .number, .percentage, .quantity:
            nodes[index].kind = .number
            nodes[index].isPercentage = type.kind == .percentage
            nodes[index].number = GesStatePlan.Number(type.constraints)
        case .text:
            nodes[index].kind = .text
        case .tag:
            nodes[index].kind = .tag
            nodes[index].hasTags = type.tags != nil
        case .bytes:
            nodes[index].kind = .bytes
        case .instant, .dateTime, .date, .time, .yearWeek, .yearMonth:
            nodes[index].kind = .temporal
            nodes[index].valueKind = GesSchemaValues.valueKind(type.kind)
            if let lower = type.constraints.lower { nodes[index].number.lowerInteger = GesSchemaTemporal.count(lower.value) }
            if let upper = type.constraints.upper { nodes[index].number.upperInteger = GesSchemaTemporal.count(upper.value) }
        case .point, .vector:
            nodes[index].kind = .spatial
            nodes[index].valueKind = type.kind == .point ? .point : .vector
            if let declared = type.axes {
                nodes[index].first = axes.count
                nodes[index].count = 3
                for name in ["x", "y", "z"] {
                    if let axis = declared.first(where: { $0.axis == name }) {
                        axes.append(GesStatePlan.Number(axis.constraints))
                    } else {
                        // An axis that the block leaves out: zero alone.
                        var zero = GesStatePlan.Number()
                        zero.integer = true
                        zero.lowerInteger = 0
                        zero.upperInteger = 0
                        axes.append(zero)
                    }
                }
            }
        case .nothing:
            nodes[index].kind = .nothing
        case .failure:
            nodes[index].kind = .failure
            guard let details = type.details else { return }
            let (first, count) = alternatives(details)
            nodes[index].first = first
            nodes[index].count = count
        case .handle:
            nodes[index].kind = .handle
        case .box, .disc, .poly:
            nodes[index].kind = .geometry
        case .flags:
            nodes[index].kind = .flags
        case .reference:
            let reference = type.reference!
            let taken = types.first { $0.kind == .reference }!.reference!
            let resolved = GesText.scalarEqual(type.referenceName, taken.name) ? taken : declarations[type.referenceName] ?? taken
            if reference.kind != .schema || reference.isAbstract || !GesText.scalarEqual(type.referenceName, reference.name) || resolved !== reference || reference.fields.count > GesStatePlan.maxFields {
                nodes[index].kind = .unknown
                return
            }
            nodes[index].kind = .record
            nodes[index].first = record(reference)
        case .list:
            guard let element = type.element else { return }
            nodes[index].kind = .list
            nodes[index].isExact = type.exact
            if let recursion = type.recursion {
                nodes[index].recursion = record(recursion)
                nodes[index].depth = type.depth
                records[nodes[index].recursion].isRecursive = true
            }
            let (first, count) = alternatives(element)
            nodes[index].first = first
            nodes[index].count = count
        case .map where type.handle != nil:
            nodes[index].kind = .map
            let (first, count) = alternatives(type.element!)
            nodes[index].first = first
            nodes[index].count = count
        default:
            break
        }
    }
}

// One walk over a state. Values are read in place through pointers into the arrays that hold them, which the state keeps alive, so
// that looking at a value retains nothing.
private struct GesStateWalk {
    typealias Outcome = GesStatePlan.Outcome

    // More visits in alternatives that failed are left to the full check, which remembers what each container answered.
    private static let mostWasted = 8192

    private let nodes: UnsafePointer<GesStatePlan.Node>
    private let fields: UnsafePointer<GesStatePlan.Field>
    private let records: UnsafePointer<GesStatePlan.Record>
    private let axes: UnsafePointer<GesStatePlan.Number>
    private let names: GesSchemaSet.Names
    private let derive: Bool
    // The normal form of the part visited last, when it is another value.
    private(set) var value = GesValue.nothing
    private var visits = 0
    private var wasted = 0
    private var unions = 0
    // How many Records of each recursive schema enclose the value; empty until the first.
    private var levels: [Int] = []

    init(_ plan: GesStatePlan, _ names: GesSchemaSet.Names, _ derive: Bool) {
        nodes = UnsafePointer(plan.nodes.baseAddress!)
        fields = UnsafePointer(plan.fields.baseAddress!)
        records = UnsafePointer(plan.records.baseAddress!)
        axes = UnsafePointer(plan.axes.baseAddress!)
        self.names = names
        self.derive = derive
    }

    // A Record of a schema, or a Map of its fields.
    mutating func reference(_ state: UnsafePointer<GesValue>, _ index: Int, _ twin: GesStateTwin) -> Outcome {
        let kind = state.pointee.kind
        guard kind == .record || kind == .map else { return .fails }
        let record = records + index
        if state.pointee.isLazyRecord {
            // Reading the Map first charges for it, as the full check does also for a Record of another schema.
            let map = state.pointee.asMap!
            guard state.pointee.isRecord(named: record.pointee.name) else { return .fails }
            let outcome = body(map, record, twin)
            if outcome != .same { return outcome }
            value = .record(typeName: record.pointee.name, fields: map)
            return .changed
        }
        if kind == .record && !state.pointee.isRecord(named: record.pointee.name) { return .fails }
        let outcome = state.pointee.withFields { body($0, record, twin) }
        if outcome != .same || kind == .record { return outcome }
        value = .record(typeName: record.pointee.name, fields: state.pointee.asMap!)
        return .changed
    }

    private mutating func body(_ map: borrowing GesValueMap, _ record: UnsafePointer<GesStatePlan.Record>, _ twin: GesStateTwin) -> Outcome {
        visits += 1
        guard record.pointee.isRecursive else { return content(map, record, twin) }
        let index = record - records
        while levels.count <= index { levels.append(0) }
        levels[index] += 1
        defer { levels[index] -= 1 }
        return content(map, record, twin)
    }

    private mutating func content(_ map: borrowing GesValueMap, _ record: UnsafePointer<GesStatePlan.Record>, _ twin: GesStateTwin) -> Outcome {
        let keys = map.keyStorage
        return map.valueStorage.withUnsafeBufferPointer { values in
            keys.withUnsafeBufferPointer { keys in
                if derive && !record.pointee.computed.isEmpty { return derived(map, keys, values, record, twin) }
                return stored(map, keys, values, record, twin)
            }
        }
    }

    // The value of a field a record leaves out: `same` for one that stays out, `changed` with the value.
    private mutating func absent(_ map: borrowing GesValueMap, _ field: UnsafePointer<GesStatePlan.Field>, _ record: UnsafePointer<GesStatePlan.Record>) -> Outcome {
        for sibling in field.pointee.siblings {
            guard let given = map.get(fields[record.pointee.first + sibling].name) else { continue }
            return take(given, for: field)
        }
        return fallback(field)
    }

    // The value of the sibling a field takes its default from.
    private mutating func take(_ given: GesValue, for field: UnsafePointer<GesStatePlan.Field>) -> Outcome {
        switch given.kind {
        case .nothing: if field.pointee.isOptional { return .same }
        case .list, .map, .record, .external: return .unknown
        default: if field.pointee.isRecord { return .fails }
        }
        // Only a field of one type takes a sibling's value, so a failure is a nothing here.
        value = given.kind == .nothing ? .nothing : given
        return .changed
    }

    private mutating func fallback(_ field: UnsafePointer<GesStatePlan.Field>) -> Outcome {
        if field.pointee.isRequired { return field.pointee.isOptional ? .same : .fails }
        guard let fallback = derive ? field.pointee.derivedFallback : field.pointee.fallback else { return .unknown }
        if fallback.isNothing && field.pointee.isOptional { return .same }
        value = fallback
        return .changed
    }

    // The stored fields alone; the values are copied only from the first one that changes.
    private mutating func stored(_ map: borrowing GesValueMap, _ keys: UnsafeBufferPointer<String>, _ values: UnsafeBufferPointer<GesValue>, _ record: UnsafePointer<GesStatePlan.Record>, _ twin: GesStateTwin) -> Outcome {
        let count = record.pointee.count
        let first = fields + record.pointee.first
        var output: [GesValue] = []
        var isChanged = false
        var hasOtherKeys = false
        var left = SIMD4<UInt64>()
        var position = 0
        var twins = GesTwinCursor(twin)
        for index in 0..<count {
            let field = first + index
            let twin = twins.next(field.pointee.name)
            let outcome: Outcome
            let given = position
            if position < keys.count && Self.isKey(keys, position, field) {
                position += 1
                outcome = self.field(values.baseAddress! + given, field, twin)
                if outcome == .same && !field.pointee.isLeftOut(values.baseAddress![given]) {
                    if isChanged { output.append(values.baseAddress![given]) }
                    continue
                }
            } else {
                outcome = absent(map, field, record)
                if outcome == .same {
                    left[index &>> 6] |= 1 &<< UInt64(index & 63)
                    continue
                }
            }
            if outcome == .fails || outcome == .unknown { return outcome }
            if !isChanged {
                isChanged = true
                output.reserveCapacity(count)
                output.append(contentsOf: values[..<given])
            }
            if outcome == .same {
                // An optional field that holds nothing is left out.
                left[index &>> 6] |= 1 &<< UInt64(index & 63)
                hasOtherKeys = true
                continue
            }
            if given == position { hasOtherKeys = true }
            output.append(take())
        }
        if position < keys.count { return .fails }
        if !isChanged { return .same }
        let fields =
            !hasOtherKeys ? map.withValues(output) : GesValueMap(canonicalKeys: left == SIMD4() ? record.pointee.storedKeys : Self.names(record.pointee.storedKeys, left), values: output)
        value = .record(typeName: record.pointee.name, fields: fields)
        return .changed
    }

    // Whether a value of the alternatives already is in normal form.
    mutating func keeps(_ state: GesValue, _ first: Int, _ count: Int) -> Bool { withUnsafePointer(to: state) { union($0, first, count, GesStateTwin()) } == .same }

    // The fields of the state itself.
    mutating func root(_ state: UnsafeBufferPointer<GesValue>, _ changed: inout [(field: Int, value: GesValue)], _ committed: (Int) -> GesValue?) -> Outcome {
        if records.pointee.isRecursive { levels = [1] }
        for index in 0..<records.pointee.count {
            let field = fields + index
            let given = state.baseAddress! + index
            var outcome: Outcome
            // A failure without its alternative is a nothing, which takes its place.
            let isLost = given.pointee.isNothing && given.pointee.isFailure && !field.pointee.takesFailure
            if given.pointee.isNothing && (isLost || !given.pointee.isFailure) {
                outcome = absent(state, field)
            } else if let earlier = committed(index) {
                outcome = withUnsafePointer(to: earlier) { self.field(given, field, GesStateTwin(stored: $0)) }
            } else {
                outcome = self.field(given, field, GesStateTwin())
            }
            if outcome == .same {
                if isLost { changed.append((index, .nothing)) }
                continue
            }
            if outcome != .changed { return outcome }
            // A required field that may hold nothing keeps it.
            if given.pointee.isNothing && !given.pointee.isFailure && value.isNothing { continue }
            changed.append((index, take()))
        }
        return changed.isEmpty ? .same : .changed
    }

    private mutating func absent(_ state: UnsafeBufferPointer<GesValue>, _ field: UnsafePointer<GesStatePlan.Field>) -> Outcome {
        for sibling in field.pointee.siblings where !state[sibling].isNothing { return take(state[sibling], for: field) }
        return fallback(field)
    }

    private static func names(_ keys: [String], _ left: SIMD4<UInt64>) -> [String] {
        var names: [String] = []
        names.reserveCapacity(keys.count)
        for index in keys.indices where left[index &>> 6] &>> UInt64(index & 63) & 1 == 0 { names.append(keys[index]) }
        return names
    }

    // The stored fields and then the computed ones, each reading the fields and the computed fields before it.
    private mutating func derived(_ map: borrowing GesValueMap, _ keys: UnsafeBufferPointer<String>, _ values: UnsafeBufferPointer<GesValue>, _ record: UnsafePointer<GesStatePlan.Record>, _ twin: GesStateTwin) -> Outcome {
        let first = fields + record.pointee.first
        var twins = GesTwinCursor(twin)
        let scope = GesStatePlanScope(record.pointee.keys)
        var left = 0
        var position = 0
        for index in 0..<record.pointee.count {
            let field = first + index
            let twin = twins.next(field.pointee.name)
            var outcome: Outcome
            if position < keys.count && Self.isKey(keys, position, field) {
                outcome = self.field(values.baseAddress! + position, field, twin)
                if outcome == .same && !field.pointee.isLeftOut(values.baseAddress![position]) {
                    scope.values[record.pointee.storedPlaces[index]] = values.baseAddress![position]
                    position += 1
                    continue
                }
                position += 1
            } else {
                outcome = absent(map, field, record)
            }
            if outcome == .fails || outcome == .unknown { return outcome }
            if outcome == .same { left += 1 } else { scope.values[record.pointee.storedPlaces[index]] = take() }
            if outcome == .same { scope.leave(record.pointee.storedPlaces[index]) }
        }
        if position < keys.count { return .fails }
        for index in 0..<record.pointee.computed.count {
            scope.values[record.pointee.computedPlaces[index]] = GesSchemaValues.computedValue(record.pointee.computed[index], scope)
        }
        value = .record(typeName: record.pointee.name, fields: left == 0 ? GesValueMap(canonicalKeys: record.pointee.keys, values: scope.values) : scope.present())
        return .changed
    }

    @inline(__always)
    private static func isKey(_ keys: UnsafeBufferPointer<String>, _ position: Int, _ field: UnsafePointer<GesStatePlan.Field>) -> Bool {
        GesText.sameStorage(keys.baseAddress![position], field.pointee.name) || GesText.scalarEqual(keys.baseAddress![position], field.pointee.name)
    }

    @inline(__always)
    private mutating func take() -> GesValue {
        let taken = value
        value.setNothing()
        return taken
    }

    private mutating func field(_ state: UnsafePointer<GesValue>, _ field: UnsafePointer<GesStatePlan.Field>, _ twin: GesStateTwin) -> Outcome {
        if field.pointee.isOptional && state.pointee.isNothing {
            return field.pointee.takesFailure && state.pointee.isFailure ? failure(state, field.pointee.first, field.pointee.count) : .same
        }
        if let known = known(state, twin, field.pointee.isStable, field.pointee.hasComputed) { return known }
        if field.pointee.isFilled { return list(state, nodes + field.pointee.first, field, twin) }
        return union(state, field.pointee.first, field.pointee.count, twin)
    }

    // What is known of a part that the earlier state holds as well: it is in normal form, and what a script reads of it.
    @inline(__always)
    private mutating func known(_ state: UnsafePointer<GesValue>, _ twin: GesStateTwin, _ isStable: Bool, _ hasComputed: Bool) -> Outcome? {
        guard isStable, let stored = twin.stored, state.pointee.isIdentical(to: stored.pointee) else { return nil }
        if !derive || !hasComputed { return .same }
        guard let read = twin.read else { return nil }
        value = read.pointee
        return .changed
    }

    // The first alternative that holds decides. An earlier part may have taken another one, so its own parts say nothing then.
    @inline(__always)
    private mutating func union(_ state: UnsafePointer<GesValue>, _ first: Int, _ count: Int, _ twin: GesStateTwin) -> Outcome {
        count == 1 ? node(state, nodes + first, twin) : several(state, first, count)
    }

    // A failure takes its own alternative; without one it is a nothing.
    private mutating func failure(_ state: UnsafePointer<GesValue>, _ first: Int, _ count: Int) -> Outcome {
        for index in first..<first + count where nodes[index].kind == .failure {
            let details = state.pointee.failureDetails
            guard nodes[index].type._withUnsafeGuaranteedRef({ GesSchemaRules.failure($0, state.pointee.failureTag!, hasDetails: !details.isNothing) }) == nil else { return .fails }
            if details.isNothing { return .same }
            let outcome = withUnsafePointer(to: details) { node($0, nodes + nodes[index].first, GesStateTwin()) }
            if outcome == .changed { value = .makeFailure(state.pointee.failureTagName!, value) }
            return outcome
        }
        value.setNothing()
        return (first..<first + count).contains { nodes[$0].kind == .nothing } ? .changed : .fails
    }

    private mutating func several(_ state: UnsafePointer<GesValue>, _ first: Int, _ count: Int) -> Outcome {
        if state.pointee.isFailure { return failure(state, first, count) }
        unions += 1
        defer { unions -= 1 }
        for index in first..<first + count {
            let before = visits
            let outcome = node(state, nodes + index, GesStateTwin())
            if outcome == .fails {
                wasted += visits - before
                if wasted > Self.mostWasted && wasted > visits - visits / 8 { return .unknown }
                continue
            }
            return outcome
        }
        return .fails
    }

    private mutating func node(_ state: UnsafePointer<GesValue>, _ node: UnsafePointer<GesStatePlan.Node>, _ twin: GesStateTwin) -> Outcome {
        let kind = state.pointee.kind
        switch node.pointee.kind {
        case .boolean:
            return kind == .boolean ? .same : .fails
        case .number:
            guard kind == .integer || kind == .float || kind == .percentage, (kind == .percentage) == node.pointee.isPercentage, state.pointee.unit == node.pointee.unit else { return .fails }
            return node.pointee.number.holds(kind == .integer, kind == .integer ? state.pointee.asInteger : 0, state.pointee.asNumber) ? .same : .fails
        case .text:
            return kind == .text && state.pointee.textLength <= node.pointee.max ? .same : .fails
        case .tag:
            guard kind == .tag, state.pointee.textLength <= node.pointee.max else { return .fails }
            return !node.pointee.hasTags || state.pointee.tagIndex(in: node.pointee.type._withUnsafeGuaranteedRef { $0.tags! }) != nil ? .same : .fails
        case .bytes:
            return kind == .bytes && state.pointee.asBytes.count <= node.pointee.max ? .same : .fails
        case .temporal:
            guard kind == node.pointee.valueKind else { return .fails }
            return state.pointee.temporalCount >= node.pointee.number.lowerInteger && state.pointee.temporalCount <= node.pointee.number.upperInteger ? .same : .fails
        case .spatial:
            guard kind == node.pointee.valueKind, state.pointee.unit == node.pointee.unit else { return .fails }
            if node.pointee.count == 0 { return .same }
            let part = state.pointee.spatialValue!
            let axis = axes + node.pointee.first
            return axis[0].holds(false, 0, part.x) && axis[1].holds(false, 0, part.y) && axis[2].holds(false, 0, part.z) ? .same : .fails
        case .nothing:
            return kind == .nothing ? .same : .fails
        case .failure:
            return .fails
        case .handle:
            guard kind == .handle else { return .fails }
            return node.pointee.type._withUnsafeGuaranteedRef { GesSchemaRules.handle($0.handle!, nil, versioned: $0.versioned, state.pointee.handleValue!) } == nil ? .same : .fails
        case .flags:
            return kind == .map && flags(state.pointee.asMap!, node.pointee.type._withUnsafeGuaranteedRef { $0.tags ?? [] }) ? .same : .fails
        case .record:
            return reference(state, node.pointee.first, twin)
        case .list:
            return list(state, node, nil, twin)
        case .map:
            return kind == .map ? handleMap(state, node) : .fails
        case .geometry:
            return geometry(state, node)
        case .other:
            guard node.pointee.type._withUnsafeGuaranteedRef({ GesSchemaValueCheck.holds($0, state.pointee, names) }) else { return .fails }
            if !state.pointee.holdsFailure { return .same }
            // Free data takes no failure.
            value = state.pointee.withoutFailures
            return .changed
        case .unknown:
            return .unknown
        }
    }

    // Each key names a member and each value is a Boolean.
    private func flags(_ map: GesValueMap, _ members: [String]) -> Bool {
        for index in 0..<map.length {
            guard map.handleKey(at: index) == nil, map.value(at: index).kind == .boolean, members.contains(where: { GesText.scalarEqual($0, map.key(at: index)) }) else { return false }
        }
        return true
    }

    // A geometry value stays; the Map or List of its parts becomes one.
    private mutating func geometry(_ state: UnsafePointer<GesValue>, _ node: UnsafePointer<GesStatePlan.Node>) -> Outcome {
        guard node.pointee.type._withUnsafeGuaranteedRef({ GesSchemaValueCheck.holds($0, state.pointee, names) }) else { return .fails }
        if state.pointee.kind == .external { return .same }
        value = GesSchemaValues.documentShape([node.pointee.type.takeUnretainedValue()], state.pointee, "", [:])
        return value.kind == .external ? .changed : .unknown
    }

    // `field` is the field of a fixed List whose default fills a shorter one.
    private mutating func list(_ state: UnsafePointer<GesValue>, _ node: UnsafePointer<GesStatePlan.Node>, _ field: UnsafePointer<GesStatePlan.Field>?, _ twin: GesStateTwin) -> Outcome {
        guard state.pointee.kind == .list else { return .fails }
        visits += 1
        return state.pointee.withItems { items in
            let count = items.count
            if node.pointee.recursion >= 0, count > 0, (node.pointee.recursion < levels.count ? levels[node.pointee.recursion] : 0) >= node.pointee.depth { return unions > 0 ? .unknown : .fails }
            if count > node.pointee.max { return .fails }
            var fill = GesValue.nothing
            let missing = node.pointee.isExact ? node.pointee.max - count : 0
            if missing > 0 {
                guard let field, let element = derive ? field.pointee.derivedFill : field.pointee.fill else { return .unknown }
                fill = element
            }
            // The elements of the earlier List, which outlive the walk as the List does.
            var stored: UnsafeBufferPointer<GesValue>?
            var read: UnsafeBufferPointer<GesValue>?
            if let earlier = twin.stored, earlier.pointee.kind == .list {
                stored = earlier.pointee.withItems { $0 }
                if let earlier = twin.read, earlier.pointee.kind == .list { read = earlier.pointee.withItems { $0 } }
            }
            let hasComputed = derive && node.pointee.hasComputed
            var output: [GesValue] = []
            var isChanged = false
            for index in 0..<count {
                let item = items.baseAddress! + index
                var twin = GesStateTwin()
                if let stored, index < stored.count {
                    twin.stored = stored.baseAddress! + index
                    if let read, read.count == stored.count { twin.read = read.baseAddress! + index }
                }
                switch known(item, twin, node.pointee.isStable, hasComputed) ?? union(item, node.pointee.first, node.pointee.count, twin) {
                case .same:
                    if isChanged { output.append(item.pointee) }
                case .changed:
                    if !isChanged {
                        isChanged = true
                        output.reserveCapacity(count + missing)
                        output.append(contentsOf: items[..<index])
                    }
                    output.append(take())
                case .fails: return .fails
                case .unknown: return .unknown
                }
            }
            if missing > 0 {
                if !isChanged {
                    output.reserveCapacity(count + missing)
                    output.append(contentsOf: items)
                }
                for _ in 0..<missing { output.append(fill) }
            } else if !isChanged {
                return .same
            }
            value = .list(output)
            return .changed
        }
    }

    private mutating func handleMap(_ state: UnsafePointer<GesValue>, _ node: UnsafePointer<GesStatePlan.Node>) -> Outcome {
        visits += 1
        let map = state.pointee.asMap!
        if map.length > node.pointee.max { return .fails }
        let key = node.pointee.type._withUnsafeGuaranteedRef { $0.handle! }
        return map.valueStorage.withUnsafeBufferPointer { values in
            var output: [GesValue] = []
            var isChanged = false
            for index in 0..<values.count {
                guard let handle = map.handleKey(at: index), GesSchemaRules.handle(key, nil, versioned: false, handle) == nil else { return .fails }
                let outcome = union(values.baseAddress! + index, node.pointee.first, node.pointee.count, GesStateTwin())
                if outcome == .fails || outcome == .unknown { return outcome }
                if outcome == .changed && !isChanged {
                    isChanged = true
                    output.reserveCapacity(values.count)
                    output.append(contentsOf: values[..<index])
                }
                if isChanged { output.append(outcome == .changed ? take() : values[index]) }
            }
            if !isChanged { return .same }
            value = .map(map.withValues(output))
            return .changed
        }
    }
}

// The fields of one Record as its computed fields read them, at the places of all its keys; nothing for one left out.
final class GesStatePlanScope: GesComputedScope {
    private let keys: [String]
    // Each value is set at once, before a computed field reads the values, so no two accesses overlap.
    @exclusivity(unchecked) fileprivate(set) var values: [GesValue]
    private var left: [Int] = []

    fileprivate init(_ keys: [String]) {
        self.keys = keys
        values = [GesValue](repeating: .nothing, count: keys.count)
    }

    fileprivate func leave(_ place: Int) { left.append(place) }

    // The fields without those left out.
    fileprivate func present() -> GesValueMap {
        var names: [String] = []
        var present: [GesValue] = []
        names.reserveCapacity(keys.count - left.count)
        present.reserveCapacity(keys.count - left.count)
        for index in keys.indices where !left.contains(index) {
            names.append(keys[index])
            present.append(values[index])
        }
        return GesValueMap(canonicalKeys: names, values: present)
    }

    func read(_ path: [String], percentage: Bool) -> GesComputedValue { GesSchemaValues.computedOperand(walk(path)) }

    func has(_ path: [String]) -> Bool { !walk(path).isNothing }

    func count(_ path: [String]) -> Int { walk(path).listValue?.count ?? 0 }

    func element(_ path: [String], _ index: Int) -> any GesComputedScope { GesSchemaValues.elementScope(walk(path).listValue![index]) }

    private func walk(_ path: [String]) -> GesValue {
        guard var current = field(path[0]) else { return .nothing }
        for segment in path.indices.dropFirst() {
            guard let found = current.borrowedMapEntry(path[segment]) else { return .nothing }
            current = found
        }
        return current
    }

    private func field(_ name: String) -> GesValue? {
        for index in keys.indices where GesText.sameStorage(keys[index], name) { return values[index] }
        return keys.firstIndex { GesText.scalarEqual($0, name) }.map { values[$0] }
    }
}
