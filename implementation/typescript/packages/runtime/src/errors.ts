// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/** The common base of every error the GameEventScript runtime throws. */
export abstract class GesError extends Error {
    /** Creates the error with a human-readable message, which is not a stable contract. */
    protected constructor(message: string) {
        super(message);
        this.name = new.target.name;
    }
}

/**
 * Whether a {@link GesApiError} rejects an argument or a call in the current state, the two cases of Swift's
 * `GesApiError` (C#'s `ArgumentException` and `InvalidOperationException`).
 */
export type GesApiErrorReason = "invalidArgument" | "invalidOperation";

/**
 * An invalid argument to a public API, such as a tag name that violates the name grammar or a handle id that is
 * neither an integer Number nor a Text, or a call that the object's current state does not allow, such as a second
 * `beginTick` while a tick is open. Corresponds to C#'s `ArgumentException` and `InvalidOperationException` and to
 * Swift's `GesApiError`.
 */
export class GesApiError extends GesError {
    /** Whether an argument or the call in the current state was rejected. */
    readonly reason: GesApiErrorReason;

    /** Creates the error with a description of the rejected argument or call; the reason defaults to an argument. */
    constructor(message: string, reason: GesApiErrorReason = "invalidArgument") {
        super(message);
        this.reason = reason;
    }
}

/** The reason of a {@link GesMessageError}, the same cases as Swift's `GesMessageError`. */
export type GesMessageErrorReason =
    | "invalidName"
    | "invalidParameterName"
    | "duplicateArgumentName"
    | "invalidTag"
    | "emptyMessageName"
    | "argumentCountMismatch"
    | "missingArgument";

/** A validation failure of the ordered message API: a message name, label or tag violates its grammar. */
export class GesMessageError extends GesError {
    /** Which rule the input violated. */
    readonly reason: GesMessageErrorReason;

    /** Creates the error for one violated rule. */
    constructor(reason: GesMessageErrorReason) {
        super("Invalid message input: " + reason + ".");
        this.reason = reason;
    }
}

/**
 * Invalid, unsupported or over-limit message/value JSON (specs/MessageFormat.md). {@link code} is one of the stable
 * codes `message.invalidJson`, `message.invalidValue`, `message.unsupportedVersion`, `message.unsupportedSeries` and
 * `message.resourceLimit`.
 */
export class GesMessageFormatError extends GesError {
    /** The stable language-neutral `message.*` failure code. */
    readonly code: string;

    /** Creates a failure carrying a stable code. */
    constructor(code: string) {
        super(code);
        this.code = code;
    }
}

/**
 * A failure of the schema wire format: a record or delta that does not encode or decode. {@link GesWireError.code}
 * is one of the stable `wire.*` codes of specs/Schemas.md, the same as C#'s `GesWireException` and Swift's
 * `GesWireError`; {@link GesWireError.path} names the field.
 */
export class GesWireError extends GesError {
    /** The data ends before the value. */
    static readonly truncated = "wire.truncated";
    /** An index exceeds its field's largest index. */
    static readonly invalidIndex = "wire.invalidIndex";
    /** A count exceeds its field's maximum. */
    static readonly invalidCount = "wire.invalidCount";
    /** Text bytes are no well-formed UTF-8. */
    static readonly invalidText = "wire.invalidText";
    /** A tag name violates the tag grammar. */
    static readonly invalidTag = "wire.invalidTag";
    /** A binary64 is NaN, negative zero or out of a range's infinity rule. */
    static readonly invalidNumber = "wire.invalidNumber";
    /** The padding bits of the last byte are not zero. */
    static readonly invalidPadding = "wire.invalidPadding";
    /** The keys of a keyed list do not ascend. */
    static readonly invalidKeyOrder = "wire.invalidKeyOrder";
    /** A store entry lacks the native version its type requires, or carries one its type has not. */
    static readonly missingVersion = "wire.missingVersion";
    /** The data reaches the reader's byte limit. */
    static readonly limitExceeded = "wire.limitExceeded";
    /** A value lies outside its field's range. */
    static readonly outOfRange = "wire.outOfRange";
    /** A Text exceeds its maximum. */
    static readonly tooLong = "wire.tooLong";
    /** The buffer is too small for the encoding. */
    static readonly bufferTooSmall = "wire.bufferTooSmall";
    /** A delta's record has another key than its baseline. */
    static readonly keyMismatch = "wire.keyMismatch";
    /** A delta is not the canonical delta of a change. */
    static readonly invalidDelta = "wire.invalidDelta";
    /** The type is no schema. */
    static readonly typeMismatch = "wire.typeMismatch";
    /** A target buffer overlaps an input. */
    static readonly overlappingBuffers = "wire.overlappingBuffers";
    /** A value has no wire value in its field, such as NaN or a fraction in an integer field. */
    static readonly notRepresentable = "wire.notRepresentable";
    /** A record lacks a required field. */
    static readonly missingField = "wire.missingField";
    /** A required field holds Nothing. */
    static readonly nothingValue = "wire.nothingValue";
    /** A handle carries an unresolved ref where its version must be known. */
    static readonly unresolvedRef = "wire.unresolvedRef";
    /** A tag or flag is no member of its field. */
    static readonly unknownTag = "wire.unknownTag";
    /** A List of a fixed count holds fewer elements. */
    static readonly tooShort = "wire.tooShort";
    /** A recursive List nests deeper than its depth. */
    static readonly tooDeep = "wire.tooDeep";
    /** The fields of a record arrive out of order. */
    static readonly fieldOrder = "wire.fieldOrder";

    /** The stable `wire.*` code. */
    readonly code: string;
    /** The path of the field, empty for the record itself. */
    readonly path: string;
    /** What the data breaks, such as `deeper than depth 3`, or empty; informative text, not a portable comparison value. */
    readonly detail: string;

    /** Creates the error with its code, the path of its field and an optional explanation for people. */
    constructor(code: string, path: string, detail = "") {
        super(code + " at '" + path + "'" + (detail === "" ? "" : ": " + detail));
        this.code = code;
        this.path = path;
        this.detail = detail;
    }
}
