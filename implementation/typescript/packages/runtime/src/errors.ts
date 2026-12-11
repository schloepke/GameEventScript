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
 * An invalid argument to a public API, such as a tag name that violates the name grammar or a handle id that is
 * neither an integer Number nor a Text. Corresponds to C#'s `ArgumentException` and Swift's `GesApiError`.
 */
export class GesApiError extends GesError {
    /** Creates the error with a description of the rejected argument. */
    constructor(message: string) {
        super(message);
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
