// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

@_spi(Syntax) import GameEventScriptSyntax

/// The namespace a ``GesTypeReference`` names.
public enum GesTypeReferenceKind: UInt8, Sendable, Hashable {
    /// A built-in type such as `:Number`, `:Quantity(m)` or `:List`.
    case builtIn
    /// A record, schema or external type such as `:Unit`.
    case custom
    /// A handle type such as `@Drone` or the projected handle type `@Drone(:DroneView)`.
    case handle
}

/// An immutable reference to a type, the content of a `:Type` value.
///
/// Its text is the type reference as source writes it: `:Number`, `:Quantity(m)`, `:Unit`, `@Drone` or
/// `@Drone(:DroneView)`. Two references are equal when their canonical texts are equal, compared by Unicode scalars.
public struct GesTypeReference: Hashable, Sendable, CustomStringConvertible {
    /// The namespace the reference names.
    public let kind: GesTypeReferenceKind
    /// The type name without its `:` or `@`, such as `Number`, `Quantity`, `Unit` or `Drone`.
    public let name: String
    /// The unit of a `:Quantity(unit)` reference; `.none` for every other reference, since `:Quantity(none)` is `:Number`.
    public let unit: GesQuantityUnit
    /// The projection of a projected handle type, such as `DroneView` for `@Drone(:DroneView)`, otherwise nil.
    public let projection: String?
    /// The canonical text, which ``init(parsing:)`` reads back: a quantity writes its canonical unit symbol.
    public let text: String

    private init(kind: GesTypeReferenceKind, name: String, unit: GesQuantityUnit, projection: String?, text: String) {
        self.kind = kind
        self.name = name
        self.unit = unit
        self.projection = projection
        self.text = text
    }

    /// Reads a type reference from its text.
    ///
    /// Built-in names are case-sensitive; a quantity accepts every unit spelling of `:Quantity(unit)`, and
    /// `:Quantity(none)` reads as `:Number`. The text contains no whitespace.
    ///
    /// - Parameter text: The reference text, such as `:Quantity(m/s)` or `@Drone(:DroneView)`.
    /// - Throws: `GesApiError.invalidArgument` when `text` is no type reference.
    public init(parsing text: String) throws(GesApiError) {
        guard let parts = GesTypeReferenceText.parse(text) else {
            throw .invalidArgument("A type reference is ':Name', ':Quantity(unit)', '@Name' or '@Name(:Projection)' with a built-in, record, schema or handle type name.")
        }
        self = Self.fromParts(parts)
    }

    /// The canonical text, the same as ``text``.
    public var description: String { text }

    /// Compares the canonical texts by Unicode scalars.
    public static func == (left: Self, right: Self) -> Bool { GesText.scalarEqual(left.text, right.text) }

    /// Hashes the canonical text's Unicode scalars consistently with equality.
    public func hash(into hasher: inout Hasher) { GesText.hashScalars(text, into: &hasher) }

    // The shared payload of a built-in type without a unit, such as `Number`.
    static func builtIn(_ name: String) -> GesValueObject<GesTypeReference> { builtIns[name]! }

    // The shared payload of `:Quantity(unit)`, or `:Number` without a unit.
    static func quantity(_ unit: GesQuantityUnit) -> GesValueObject<GesTypeReference> { unit == .none ? builtIns["Number"]! : quantities[unit]! }

    static func custom(_ name: String) -> Self { Self(kind: .custom, name: name, unit: .none, projection: nil, text: ":" + name) }

    static func handleType(_ name: String, projection: String?) -> Self {
        Self(kind: .handle, name: name, unit: .none, projection: projection, text: projection.map { "@" + name + "(:" + $0 + ")" } ?? "@" + name)
    }

    static func fromParts(_ parts: GesTypeReferenceParts) -> Self {
        switch parts.category {
        case .builtIn: parts.name == "Quantity" ? quantity(parts.unit).value : builtIn(parts.name).value
        case .custom: custom(parts.name)
        case .handle: handleType(parts.name, projection: parts.projection)
        }
    }

    // These shared payloads hold only immutable references, never host values or VM objects.
    nonisolated(unsafe) private static let builtIns: [String: GesValueObject<GesTypeReference>] = Dictionary(
        uniqueKeysWithValues: ["Boolean", "Number", "Percentage", "Vector", "Point", "Series", "Range", "Message", "Handler", "HandlerSet", "Tag", "Text", "List", "Map", "Dice", "Bytes", "Type"].map {
            ($0, GesValueObject(Self(kind: .builtIn, name: $0, unit: .none, projection: nil, text: ":" + $0)))
        }
    )

    // These shared payloads hold only immutable references, never host values or VM objects.
    nonisolated(unsafe) private static let quantities: [GesQuantityUnit: GesValueObject<GesTypeReference>] = Dictionary(
        uniqueKeysWithValues: (1...UInt8.max).compactMap { GesQuantityUnit(unitID: $0) }.map {
            ($0, GesValueObject(Self(kind: .builtIn, name: "Quantity", unit: $0, projection: nil, text: ":Quantity(" + $0.suffix + ")")))
        }
    )
}

/// Codable as the type value object of the V1 value JSON, as `GesValue.type(_:)` writes it.
extension GesTypeReference: Codable {
    /// Writes the reference as the type value object of the V1 value JSON.
    public func encode(to encoder: any Encoder) throws { try GesValue.type(self).encode(to: encoder) }

    /// Reads a type value object; any other value is `DecodingError.typeMismatch`.
    public init(from decoder: any Decoder) throws {
        guard let reference = try GesValue(from: decoder).typeReference else {
            throw DecodingError.typeMismatch(GesTypeReference.self, .init(codingPath: decoder.codingPath, debugDescription: "The JSON value is no type value."))
        }
        self = reference
    }
}
