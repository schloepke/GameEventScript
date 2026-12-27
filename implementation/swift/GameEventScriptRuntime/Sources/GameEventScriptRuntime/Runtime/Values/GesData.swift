// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Data holds no external value, whose fields may change between handlers, anywhere inside: not in List items, Map
// entries, Record fields or Message arguments. GES's own geometry values, which never change, are data. The walk keeps its own stack, so that no nesting depth exhausts the thread's;
// it checks scalar children in place and fills the stack only with nested Lists, Maps and Messages.
func gesIsData(_ value: GesValue) -> Bool {
    if let external = value.externalValue { return GesExternalStorage.isGeometry(external) }
    var pending: [GesValue] = []
    var next = value
    while true {
        if let items = next.listValue {
            for item in items where !gesVisitData(item, &pending) { return false }
        } else if let fields = next.asMap {
            for item in fields.valueStorage where !gesVisitData(item, &pending) { return false }
        } else if let message = next.messageValue {
            for item in message.arguments.values where !gesVisitData(item, &pending) { return false }
        }
        guard let deferred = pending.popLast() else { return true }
        next = deferred
    }
}

// Rejects an external child and defers a nested one to the walk.
private func gesVisitData(_ child: GesValue, _ pending: inout [GesValue]) -> Bool {
    if let external = child.externalValue { return GesExternalStorage.isGeometry(external) }
    if child.listValue != nil || child.asMap != nil || child.messageValue != nil { pending.append(child) }
    return true
}

// The value JSON writes a geometry value as the Record of its fields; data takes it back as the value it was, so that coding keeps
// data equal. A Record of another shape stays a Record.
private func gesRestoringGeometry(_ value: GesValue) -> GesValue {
    if let items = value.listValue { return .list(items.map(gesRestoringGeometry)) }
    guard value.externalValue == nil, let fields = value.asMap else { return value }
    let name = value.customTypeName
    if let shape = name.flatMap({ gesGeometry($0, fields) }) { return shape }
    let keys = (0..<fields.length).map { fields.key(at: $0) }
    if keys.isEmpty || !fields.valueStorage.contains(where: { $0.listValue != nil || $0.asMap != nil }) { return value }
    let values = fields.valueStorage.map(gesRestoringGeometry)
    return name.map { .record(typeName: $0, keys: keys, values: values) } ?? .map(GesValueMap(canonicalKeys: keys, values: values))
}

private func gesGeometry(_ name: String, _ fields: GesValueMap) -> GesValue? {
    let shape: GesValue
    switch name {
    case "Box":
        guard let lower = fields.get("lower"), let upper = fields.get("upper"), lower.unit == upper.unit, let min = GesPoint(lower, unit: lower.unit), let max = GesPoint(upper, unit: lower.unit) else { return nil }
        shape = GesBox(min, max).value(unit: lower.unit)
    case "Poly":
        guard let items = fields.get("points")?.listValue else { return nil }
        let unit = items.first?.unit ?? .none
        let points = items.compactMap { GesPoint($0, unit: unit) }
        guard points.count == items.count else { return nil }
        shape = GesPoly(points).value(unit: unit)
    case "Disc":
        guard let center = fields.get("center"), let radius = fields.get("radius"), radius.unit == center.unit, let point = GesPoint(center, unit: center.unit), radius.valueKind == .integer || radius.valueKind == .float else { return nil }
        shape = GesDisc(center: point, radius: radius.asNumber).value(unit: center.unit)
    default: return nil
    }
    // Only the snapshot itself is the value: other fields, or fields that the shape does not give, stay a Record.
    guard let snapshot = try? shape.externalMap(), snapshot == fields else { return nil }
    return shape
}

/// An immutable plain Map that holds only data: no external value anywhere inside, whose fields could change between
/// handlers, apart from `:Box`, `:Poly` and `:Disc`, which never change. Keys are unique in ascending Unicode scalar
/// order; equality and hashing follow GES Map semantics.
///
/// A data map is `Sendable`: its values are immutable and the only mutable references a value may hold, external host
/// objects, are rejected when the map is created.
public struct GesDataMap: Hashable, @unchecked Sendable, Sequence, CustomStringConvertible {
    /// The entries, shared without copying.
    public let asMap: GesValueMap

    /// Creates the map without entries.
    public init() { asMap = GesValueMap(canonicalKeys: [], values: []) }

    /// Creates a data map that shares the entries of `map`; the stored fields of a Record become plain entries.
    ///
    /// - Throws: `GesApiError.invalidArgument` when an entry holds another external value anywhere inside.
    public init(_ map: GesValueMap) throws(GesApiError) {
        guard map.valueStorage.allSatisfy(gesIsData) else { throw GesApiError.invalidArgument("A data map holds no external value") }
        asMap = map
    }

    /// Reads a plain Map value that holds only data, sharing its entries; a Record, an external value, every other kind
    /// and a Map holding an external value anywhere inside give nil.
    public init?(value: GesValue) {
        guard value.kind == .map, let map = value.asMap, gesIsData(value) else { return nil }
        asMap = map
    }

    /// The map without entries.
    public static var empty: Self { Self() }

    /// The number of entries.
    public var length: Int { asMap.length }

    /// Looks up an exact scalar key, distinguishing absence from a stored Nothing.
    public func get(_ key: String) -> GesValue? { asMap.get(key) }

    /// Tests whether a scalar-exact key is present, including keys storing Nothing.
    public func containsKey(_ key: String) -> Bool { asMap.containsKey(key) }

    /// The key at a zero-based index in ascending Unicode scalar key order. Invalid indices are caller errors.
    public func key(at index: Int) -> String { asMap.key(at: index) }

    /// The value at a zero-based index, in the same order as `key(at:)`. Invalid indices are caller errors.
    public func value(at index: Int) -> GesValue { asMap.value(at: index) }

    /// The Map value that holds the entries, without copying them.
    public func toValue() -> GesValue { .map(asMap) }

    /// Returns an iterator over the entries in ascending Unicode scalar key order.
    public func makeIterator() -> GesValueMap.Iterator { asMap.makeIterator() }

    /// The exact number of entries.
    public var underestimatedCount: Int { asMap.length }

    /// The GES text of the Map.
    public var description: String { toValue().description }
}

/// An immutable List that holds only data: no external value anywhere inside, whose fields could change between
/// handlers, apart from `:Box`, `:Poly` and `:Disc`, which never change. Equality and hashing follow GES List semantics.
///
/// A data list is `Sendable`: its values are immutable and the only mutable references a value may hold, external host
/// objects, are rejected when the list is created.
public struct GesDataList: Hashable, @unchecked Sendable, RandomAccessCollection, CustomStringConvertible {
    /// The elements in order, shared without copying.
    public let asList: [GesValue]

    /// Creates the list without elements.
    public init() { asList = [] }

    /// Creates a data list from elements in order.
    ///
    /// - Throws: `GesApiError.invalidArgument` when an element holds another external value anywhere inside.
    public init(_ items: [GesValue]) throws(GesApiError) {
        guard items.allSatisfy(gesIsData) else { throw GesApiError.invalidArgument("A data list holds no external value") }
        asList = items
    }

    /// Reads a List value that holds only data, sharing its elements; every other kind and a List holding an external
    /// value anywhere inside give nil.
    public init?(value: GesValue) {
        guard let items = value.listValue, gesIsData(value) else { return nil }
        asList = items
    }

    /// The list without elements.
    public static var empty: Self { Self() }

    /// The number of elements.
    public var length: Int { asList.count }

    /// The position of the first element, always 0.
    public var startIndex: Int { 0 }

    /// The position after the last element, equal to `length`.
    public var endIndex: Int { asList.count }

    /// The element at a zero-based position. Invalid positions are caller errors.
    public subscript(position: Int) -> GesValue { asList[position] }

    /// The List value that holds the elements, without copying them.
    public func toValue() -> GesValue { .list(asList) }

    /// The GES text of the List.
    public var description: String { toValue().description }
}

/// Codable as the Map value object of the V1 value JSON, as `GesValue` writes a Map.
extension GesDataMap: Codable {
    /// Writes the map as the Map value object of the V1 value JSON.
    public func encode(to encoder: any Encoder) throws { try toValue().encode(to: encoder) }

    /// Reads a Map value object; any other value is `DecodingError.typeMismatch`.
    public init(from decoder: any Decoder) throws {
        guard let map = GesDataMap(value: gesRestoringGeometry(try GesValue(from: decoder))) else {
            throw DecodingError.typeMismatch(GesDataMap.self, .init(codingPath: decoder.codingPath, debugDescription: "The JSON value is no Map."))
        }
        self = map
    }
}

/// Codable as the List value object of the V1 value JSON, as `GesValue` writes a List.
extension GesDataList: Codable {
    /// Writes the list as the List value object of the V1 value JSON.
    public func encode(to encoder: any Encoder) throws { try toValue().encode(to: encoder) }

    /// Reads a List value object; any other value is `DecodingError.typeMismatch`.
    public init(from decoder: any Decoder) throws {
        guard let list = GesDataList(value: gesRestoringGeometry(try GesValue(from: decoder))) else {
            throw DecodingError.typeMismatch(GesDataList.self, .init(codingPath: decoder.codingPath, debugDescription: "The JSON value is no List."))
        }
        self = list
    }
}

/// An immutable value of any kind that holds only data: no external value anywhere inside, whose fields could change
/// between handlers, apart from `:Box`, `:Poly` and `:Disc`, which never change. Generated models hold the values whose type another field decides in it. Equality, hashing and text
/// follow the value.
///
/// A data value is `Sendable`: its value is immutable and the only mutable references a value may hold, external host
/// objects, are rejected when the data value is created.
public struct GesDataValue: Hashable, @unchecked Sendable, CustomStringConvertible {
    private let value: GesValue

    /// Creates the data value `nothing`.
    public init() { value = .nothing }

    /// Creates a data value.
    ///
    /// - Throws: `GesApiError.invalidArgument` when `value` holds another external value anywhere inside.
    public init(_ value: GesValue) throws(GesApiError) {
        guard gesIsData(value) else { throw GesApiError.invalidArgument("A data value holds no external value") }
        self.value = value
    }

    /// Reads a value that holds only data; a value holding an external value anywhere inside gives nil.
    public init?(value: GesValue) {
        guard gesIsData(value) else { return nil }
        self.value = value
    }

    /// The data value `nothing`.
    public static var nothing: Self { Self() }

    /// The value, without copying it.
    public func toValue() -> GesValue { value }

    /// The GES text of the value.
    public var description: String { value.description }
}

/// Codable as the value object of the V1 value JSON, as `GesValue` writes it.
extension GesDataValue: Codable {
    /// Writes the value as the value object of the V1 value JSON.
    public func encode(to encoder: any Encoder) throws { try value.encode(to: encoder) }

    /// Reads a value object; decoding never creates an external value.
    public init(from decoder: any Decoder) throws {
        guard let data = GesDataValue(value: gesRestoringGeometry(try GesValue(from: decoder))) else {
            throw DecodingError.typeMismatch(GesDataValue.self, .init(codingPath: decoder.codingPath, debugDescription: "The JSON value holds an external value."))
        }
        self = data
    }
}
