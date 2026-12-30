// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/// A schema source or a binding that breaks a rule. Callers branch on `code`, a stable `schema.*` code; a document check
/// reports a `document.*` code. The message is informative text.
public struct GesSchemaError: Error, Sendable, Equatable {
    /// The stable code.
    public let code: String
    /// The name of the source the error is in.
    public let sourceName: String
    /// The one-based line, or 0 when the error has no position.
    public let line: Int
    /// The one-based Unicode-scalar column, or 0 when the error has no position.
    public let column: Int
    /// Informative text, not a portable comparison value.
    public let message: String
    /// The other declaration a conflict involves, such as the first of two shared constants of one name, or `nil`; its
    /// `moduleName` is empty.
    public internal(set) var other: GesSourceLocation? = nil
}

/// A value that cannot be encoded, or data that is not a valid encoding. The error names the field path and holds no value
/// from the data, so it can be logged safely.
public struct GesWireError: Error, Sendable, Equatable {
    /// The stable `wire.*` code.
    public let code: String
    /// The path of the field, such as `position.x`; empty for the record as a whole.
    public let path: String
    /// What the data breaks, such as `deeper than depth 3`, or empty; informative text, not a portable comparison value.
    public let detail: String

    /// The code `wire.truncated`: the data ends before the record does.
    public static let truncated = "wire.truncated"
    /// The code `wire.invalidIndex`: an index is at least the size of its range, tag set, union or message set.
    public static let invalidIndex = "wire.invalidIndex"
    /// The code `wire.invalidCount`: a Text, Tag, List or Dice count exceeds its `max`.
    public static let invalidCount = "wire.invalidCount"
    /// The code `wire.invalidText`: Text is not valid UTF-8.
    public static let invalidText = "wire.invalidText"
    /// The code `wire.invalidTag`: a `:Tag max n` holds or receives no valid tag name.
    public static let invalidTag = "wire.invalidTag"
    /// The code `wire.invalidNumber`: data holds NaN or negative zero, or an infinity with a range.
    public static let invalidNumber = "wire.invalidNumber"
    /// The code `wire.invalidPadding`: a padding bit is not zero.
    public static let invalidPadding = "wire.invalidPadding"
    /// The code `wire.invalidKeyOrder`: the keys of a handle Map are not strictly ascending.
    public static let invalidKeyOrder = "wire.invalidKeyOrder"
    /// The code `wire.missingVersion`: an `@Name~` field receives a handle without a version.
    public static let missingVersion = "wire.missingVersion"
    /// The code `wire.unresolvedRef`: a handle that still holds a ref reaches the wire.
    public static let unresolvedRef = "wire.unresolvedRef"
    /// The code `wire.limitExceeded`: the record exceeds the caller's byte limit.
    public static let limitExceeded = "wire.limitExceeded"
    /// The code `wire.outOfRange`: a value is outside its range, not finite in a quantized field, or more than 2^50 steps from zero.
    public static let outOfRange = "wire.outOfRange"
    /// The code `wire.notRepresentable`: an integer field receives a fractional value, or a value does not fit its stored form.
    public static let notRepresentable = "wire.notRepresentable"
    /// The code `wire.missingField`: a field that is neither `optional` nor has a `:Nothing` alternative has no value.
    public static let missingField = "wire.missingField"
    /// The code `wire.nothingValue`: a field, argument or list element is `nothing` without allowing it.
    public static let nothingValue = "wire.nothingValue"
    /// The code `wire.keyMismatch`: a record and its baseline have different keys.
    public static let keyMismatch = "wire.keyMismatch"
    /// The code `wire.invalidDelta`: a delta is not canonical, leaves its range, or its key differs from the baseline's.
    public static let invalidDelta = "wire.invalidDelta"
    /// The code `wire.overlappingBuffers`: the target buffer of a delta overlaps an input.
    public static let overlappingBuffers = "wire.overlappingBuffers"
    /// The code `wire.typeMismatch`: a value has another kind or unit than its field.
    public static let typeMismatch = "wire.typeMismatch"
    /// The code `wire.unknownTag`: a tag is not in its set.
    public static let unknownTag = "wire.unknownTag"
    /// The code `wire.tooLong`: a Text, Tag, List or Dice exceeds its `max`.
    public static let tooLong = "wire.tooLong"
    /// The code `wire.tooShort`: a fixed List, written `exactly n`, holds fewer than its `n` elements.
    public static let tooShort = "wire.tooShort"
    /// The code `wire.tooDeep`: a recursive List holds records deeper than its `depth`.
    public static let tooDeep = "wire.tooDeep"
    /// The code `wire.bufferTooSmall`: the caller's buffer is too small.
    public static let bufferTooSmall = "wire.bufferTooSmall"
    /// The code `wire.fieldOrder`: a typed writer or reader uses a field out of order.
    public static let fieldOrder = "wire.fieldOrder"

    /// Creates an error with a stable code and a field path.
    /// - Parameters:
    ///   - code: The stable `wire.*` code, one of the constants of this type.
    ///   - path: The path of the field; empty for the record as a whole.
    public init(code: String, path: String = "") {
        self.code = code
        self.path = path
        self.detail = ""
    }

    /// Creates an error with a stable code, a field path and an explanation for people.
    /// - Parameters:
    ///   - code: The stable `wire.*` code, one of the constants of this type.
    ///   - path: The path of the field; empty for the record as a whole.
    ///   - detail: What the data breaks, such as `deeper than depth 3`; informative text.
    public init(code: String, path: String, detail: String) {
        self.code = code
        self.path = path
        self.detail = detail
    }

    init(_ code: String, _ path: String = "") {
        self.code = code
        self.path = path
        self.detail = ""
    }

    // A recursive List at its deepest level holds nothing; data that goes on is deeper than the depth.
    static func tooDeep(_ path: String, _ depth: Int) -> GesWireError { GesWireError(code: tooDeep, path: path, detail: "deeper than depth \(depth)") }
}

/// One place of a message that does not fit its declaration, as ``GesSchemaValues/checkMessage(_:_:parameters:)`` lists it
/// (specs/Schemas.md#message-check). It holds no value of the message, so it can be logged safely.
public struct GesSchemaIssue: Hashable, Sendable, CustomStringConvertible {
    /// The stable `wire.*` code, one of the constants of ``GesWireError``, with which encoding refuses the value.
    public let code: String
    /// The place in the message, the ``path`` with the 1-based index of each element, such as `entries[3].level`; empty for the
    /// message as a whole.
    public let place: String
    /// The path of the field as encoding names it, such as `entries[].level`; empty for the message as a whole.
    public let path: String
    /// What the schema allows there, such as `between 0 and 100`; informative English text, not a portable comparison value.
    public let detail: String

    init(code: String, place: String, path: String, detail: String) {
        self.code = code
        self.place = place
        self.path = path
        self.detail = detail
    }

    /// The code, the place and the detail, such as `wire.outOfRange at 'entries[3].level': between 0 and 100`.
    public var description: String { "\(code) at '\(place)': \(detail)" }
}
