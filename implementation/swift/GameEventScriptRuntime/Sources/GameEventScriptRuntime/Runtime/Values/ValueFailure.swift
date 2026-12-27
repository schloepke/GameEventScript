// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The tag and the details of a failure that has details (specs/Language.md#failures). A failure without details keeps its tag
// itself in the value, as a Tag does, and the word of the tag stands in the value's numeric word in both cases.
final class GesFailure: GesValue.Payload {
    let tag: GesTagName
    // A Map or a Record.
    let details: GesValue
    // The nesting depth and marks of the failure, which is one level above its details (specs/HostRuntime.md#value-nesting).
    let containerWord: UInt64

    init(_ tag: GesTagName, _ details: GesValue) {
        self.tag = tag
        self.details = details
        containerWord = UInt64(bitPattern: GesValue.containerDepth([details])) | GesValue.holdsFailureBit
    }
}

// Failures: a Nothing with a reason (specs/Language.md#failures).
extension GesValue {
    /// Creates a failure: a Nothing that carries a reason (specs/Language.md#failures). Everything that treats Nothing as
    /// absent treats a failure alike, and equality ignores the reason.
    ///
    /// - Parameters:
    ///   - tag: The reason's tag name without the leading `#`.
    ///   - details: A Map or a Record with details, or Nothing for none.
    /// - Returns: The failure, whose `valueKind` is `.nothing`.
    /// - Throws: `GesValueError.invalidTag` when `tag` is no tag name, or `GesApiError.invalidArgument` when `details` is
    ///   neither a Map, a Record nor Nothing.
    public static func failure(_ tag: String, details: GesValue = .nothing) throws -> Self {
        let word = GesNameWord.tag(tag)
        guard word != GesNameWord.none else { throw GesValueError.invalidTag(tag) }
        return try failure(GesTagName(tag, word: word), details: details)
    }

    /// Creates a failure from a checked tag name, without checking it again.
    ///
    /// - Parameters:
    ///   - tag: The reason's tag name.
    ///   - details: A Map or a Record with details, or Nothing for none.
    /// - Returns: The failure, whose `valueKind` is `.nothing`.
    /// - Throws: `GesApiError.invalidArgument` when `details` is neither a Map, a Record nor Nothing.
    public static func failure(_ tag: GesTagName, details: GesValue = .nothing) throws(GesApiError) -> Self {
        guard details.kind == .nothing || details.isFailureDetails else { throw .invalidArgument("Failure details are a Map or a Record.") }
        return makeFailure(tag, details)
    }

    // The details are a Map, a Record or Nothing.
    static func makeFailure(_ tag: GesTagName, _ details: GesValue) -> Self {
        var result = Self.nothing
        result.setFailure(tag, details)
        return result
    }

    // The tag of a failure's reason.
    var failureTagName: GesTagName? { isFailure ? failurePayload?.tag ?? tagName : nil }

    /// The tag name of a failure's reason without the leading `#`, otherwise nil.
    public var failureTag: String? { failureTagName?.text }

    /// The details of a failure, a Map or a Record; Nothing for a failure without details and every other value.
    public var failureDetails: GesValue { failurePayload?.details ?? .nothing }

    // Whether the value is a Nothing without a reason.
    var isPlainNothing: Bool { kind == .nothing && !isFailure }

    // Whether a verb that writes the value clears its place: a nothing, but no failure, which the place has taken before.
    var clears: Bool { isNothing && !isFailure }

    // Whether equal values also hold the same failures at the same places. Equality leaves the reason of a nothing out
    // (specs/Language.md#failures), but a state that changes one changes (specs/HostRuntime.md#storage).
    func equalsWithReasons(_ other: GesValue) -> Bool { self == other && hasReasons(of: other) }

    private func hasReasons(of other: GesValue) -> Bool {
        if !holdsFailure { return !other.holdsFailure }
        if !other.holdsFailure { return false }
        switch kind {
        case .nothing: return failureTagName == other.failureTagName && failureDetails.equalsWithReasons(other.failureDetails)
        case .list: return Self.haveReasons(listValue!, of: other.listValue!)
        case .message: return Self.haveReasons(messageValue!.arguments.values, of: other.messageValue!.arguments.values)
        default: return Self.haveReasons(asMap!.valueStorage, of: other.asMap!.valueStorage)
        }
    }

    private static func haveReasons(_ items: some Sequence<GesValue>, of others: some Sequence<GesValue>) -> Bool { zip(items, others).allSatisfy { $0.hasReasons(of: $1) } }

    // Whether the value may be a failure's details: a Map or a Record, but no external value.
    var isFailureDetails: Bool { kind == .map || kind == .record }

    // What `fail tag with details` and `:Failure(tag, details)` give: a failure in place of the tag stays as it is, another value
    // that is no tag gives #invalidFailure, and details that are neither a Map nor a Record are left out.
    static func makeFailure(tag: GesValue, details: GesValue) -> Self {
        if tag.isFailure { return tag }
        let isTag = tag.kind == .tag && tag.tagWord != GesNameWord.none
        return makeFailure(isTag ? tag.tagName : invalidFailure, details.isFailureDetails ? details : .nothing)
    }

    // The reasons GES gives itself, without details (specs/Language.md#reasons-of-ges).
    // The value is present and has no form in the type it was cast to.
    static var invalidCast: Self { makeFailure(invalidCastTag, .nothing) }
    // The text does not read as what it was to be read as.
    static var invalidText: Self { makeFailure(invalidTextTag, .nothing) }
    // Present operands have no mathematical result.
    static var invalidMath: Self { makeFailure(invalidMathTag, .nothing) }

    private static let invalidCastTag = GesTagName("invalidCast", word: GesNameWord.tag("invalidCast"))
    private static let invalidTextTag = GesTagName("invalidText", word: GesNameWord.tag("invalidText"))
    private static let invalidMathTag = GesTagName("invalidMath", word: GesNameWord.tag("invalidMath"))
    private static let invalidFailure = GesTagName("invalidFailure", word: GesNameWord.tag("invalidFailure"))

    // The value with a plain Nothing in place of every failure: no state holds the reason of one (specs/HostRuntime.md#stores).
    // A value without failures is returned as it is, without a look inside.
    var withoutFailures: GesValue {
        guard holdsFailure else { return self }
        switch kind {
        case .list: return .list(listValue!.map(\.withoutFailures))
        case .map: return .map(Self.withoutFailures(asMap!))
        case .record: return .record(typeName: customTypeName!, fields: Self.withoutFailures(asMap!))
        case .message: return .message(messageValue!.withoutFailures)
        default: return .nothing
        }
    }

    private static func withoutFailures(_ map: GesValueMap) -> GesValueMap { map.withValues(map.valueStorage.map(\.withoutFailures)) }
}
