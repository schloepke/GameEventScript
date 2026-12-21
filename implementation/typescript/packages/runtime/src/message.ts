// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import { GesApiError, GesMessageError } from "./errors.js";
import { decodeMessage, encodeMessage } from "./json.js";
import { isLowerName, isUpperName, mix, mixText, trimSpaces } from "./text.js";
import type { GesValue } from "./value.js";

const unlabeled = "_";

function isSystemEndpoint(name: string): boolean {
    return name === "initialization" || name === "undeliverable";
}

/**
 * An immutable message signature: a normalized message name and its ordered external argument labels, `_` for a
 * positional argument. Its identity is {@link signatureId}, such as `Hit(target,_)`.
 */
export class GesMessageSignature {
    /** The label of a positional argument. */
    static readonly unlabeledParameterName = unlabeled;
    /** The empty identity, with an empty name and no labels. */
    static readonly empty = new GesMessageSignature("");

    /** The normalized message name; empty for the empty identity. */
    readonly name: string;
    /** The normalized labels in order. */
    readonly parameters: readonly string[];
    /** The stable spelling `Name(label,_)`. */
    readonly signatureId: string;

    /**
     * Creates a signature, normalizing the name and labels. An empty name is the empty identity; positional `_` labels
     * may repeat.
     * @throws {@link GesMessageError} for an invalid name or label or a repeated named label.
     */
    constructor(name: string | null | undefined, parameters: ReadonlyArray<string | null | undefined> = []) {
        this.name = GesMessageSignature.normalizeMessageName(name);
        const labels: string[] = [];
        for (const parameter of parameters) {
            const label = GesMessageSignature.normalizeParameterName(parameter);
            if (label !== unlabeled && labels.includes(label)) throw new GesMessageError("duplicateArgumentName");
            labels.push(label);
        }
        this.parameters = Object.freeze(labels);
        this.signatureId = this.name + "(" + labels.join(",") + ")";
    }

    /**
     * Removes surrounding ASCII spaces and tabs and validates a message name; null, undefined and an empty result give
     * the empty identity, and the system endpoints `initialization` and `undeliverable` are kept.
     * @throws {@link GesMessageError} with `invalidName` for any other name that is no upper name.
     */
    static normalizeMessageName(name: string | null | undefined): string {
        const normalized = trimSpaces(name ?? "");
        if (normalized === "" || isSystemEndpoint(normalized) || isUpperName(normalized)) return normalized;
        throw new GesMessageError("invalidName");
    }

    /**
     * Removes surrounding ASCII spaces and tabs and validates an external label; null, undefined, empty and `_` give `_`.
     * @throws {@link GesMessageError} with `invalidParameterName` for a label that is no lower name.
     */
    static normalizeParameterName(name: string | null | undefined): string {
        const normalized = trimSpaces(name ?? "");
        if (normalized === "" || normalized === unlabeled) return unlabeled;
        if (!isLowerName(normalized)) throw new GesMessageError("invalidParameterName");
        return normalized;
    }

    /**
     * Formats a normalized signature id without constructing a signature; label order and repeated `_` are preserved.
     * @throws {@link GesMessageError} for an invalid name or label.
     */
    static makeSignatureId(name: string | null | undefined, parameterNames: ReadonlyArray<string | null | undefined> = []): string {
        return GesMessageSignature.normalizeMessageName(name) + "(" + parameterNames.map(GesMessageSignature.normalizeParameterName).join(",") + ")";
    }

    /** Whether a message has this name and ordered label identity. */
    matches(message: GameEventScriptMessage): boolean {
        return this.signatureId === message.signatureId;
    }

    /** Binds ordered values to the labels; undefined for an empty name, a system endpoint or a wrong argument count. */
    makeMessage(values: readonly GesValue[]): GameEventScriptMessage | undefined {
        if (this.name === "" || isSystemEndpoint(this.name) || values.length !== this.parameters.length) return undefined;
        return createMessage(this.name, new GesMessageArguments(this.parameters, values.slice()), this.signatureId, []);
    }

    /**
     * Binds ordered values to the labels.
     * @throws {@link GesMessageError} with `invalidName` for the empty identity or a system endpoint, or with
     * `argumentCountMismatch` for a wrong argument count.
     */
    withArguments(values: readonly GesValue[]): GameEventScriptMessage {
        if (isSystemEndpoint(this.name)) throw new GesMessageError("invalidName");
        const message = this.makeMessage(values);
        if (message === undefined) throw new GesMessageError(this.name === "" ? "invalidName" : "argumentCountMismatch");
        return message;
    }

    /** Whether both signatures have the same signature id. */
    equals(other: GesMessageSignature): boolean {
        return this.signatureId === other.signatureId;
    }

    /** A hash of the signature id, consistent with {@link equals}. */
    hashCode(): number {
        return mixText(0x10, this.signatureId) | 0;
    }

    /** The signature id. */
    toString(): string {
        return this.signatureId;
    }

    /** @internal The language text `Name(label, _)`. */
    get spacedId(): string {
        return this.signatureId.split(",").join(", ");
    }
}

/** One argument value with its normalized external label, `_` for a positional argument. */
export class GesMessageArgument {
    /** The normalized label. */
    readonly name: string;
    /** The value. */
    readonly value: GesValue;

    /**
     * Normalizes the label and keeps the value.
     * @throws {@link GesMessageError} with `invalidParameterName` for a label that is no lower name.
     */
    constructor(name: string | null | undefined, value: GesValue) {
        this.name = GesMessageSignature.normalizeParameterName(name);
        this.value = value;
    }
}

/** Immutable ordered message arguments; named labels are unique and `_` may repeat. */
export class GesMessageArguments implements Iterable<GesMessageArgument> {
    /** An empty argument list. */
    static readonly empty = new GesMessageArguments([], []);

    private readonly names: readonly string[];
    private readonly items: readonly GesValue[];

    /** @internal Trusted normalized labels and values. */
    constructor(names: readonly string[], values: readonly GesValue[]) {
        this.names = names;
        this.items = values;
    }

    /**
     * Copies ordered arguments and checks that named labels are unique.
     * @throws {@link GesMessageError} with `duplicateArgumentName` for a repeated named label.
     */
    static of(arguments_: readonly GesMessageArgument[]): GesMessageArguments {
        const names: string[] = [];
        for (const argument of arguments_) {
            if (argument.name !== unlabeled && names.includes(argument.name)) throw new GesMessageError("duplicateArgumentName");
            names.push(argument.name);
        }
        return new GesMessageArguments(names, arguments_.map((argument) => argument.value));
    }

    /** The number of arguments. */
    get count(): number {
        return this.items.length;
    }

    /** Whether there are no arguments. */
    get isEmpty(): boolean {
        return this.items.length === 0;
    }

    /** The labels in argument order, repeated `_` included. */
    get signatureLabels(): readonly string[] {
        return this.names;
    }

    /** The values in argument order. */
    get values(): readonly GesValue[] {
        return this.items;
    }

    /** The label at an index. */
    nameAt(index: number): string {
        return this.names[index]!;
    }

    /** The value at an index. */
    valueAt(index: number): GesValue {
        return this.items[index]!;
    }

    /**
     * The index of a normalized named label; undefined when it is absent or `_`, which is never found by name.
     * @throws {@link GesMessageError} with `invalidParameterName` for an invalid label.
     */
    indexOf(name: string | null | undefined): number | undefined {
        const normalized = GesMessageSignature.normalizeParameterName(name);
        if (normalized === unlabeled) return undefined;
        const index = this.names.indexOf(normalized);
        return index < 0 ? undefined : index;
    }

    /** Whether a named label is present. */
    containsKey(name: string | null | undefined): boolean {
        return this.indexOf(name) !== undefined;
    }

    /**
     * The value of a named label.
     * @throws {@link GesMessageError} with `missingArgument` when the label is absent.
     */
    get(name: string): GesValue {
        const index = this.indexOf(name);
        if (index === undefined) throw new GesMessageError("missingArgument");
        return this.items[index]!;
    }

    /** Iterates the arguments in order. */
    *[Symbol.iterator](): Iterator<GesMessageArgument> {
        for (let i = 0; i < this.items.length; i++) yield new GesMessageArgument(this.names[i], this.items[i]!);
    }

    /** Whether both lists have equal labels and values in order. */
    equals(other: GesMessageArguments): boolean {
        if (this === other) return true;
        if (this.items.length !== other.items.length) return false;
        for (let i = 0; i < this.items.length; i++) if (this.names[i] !== other.names[i] || !this.items[i]!.equals(other.items[i]!)) return false;
        return true;
    }

    /** `label: value` pairs separated by `, `. */
    toString(): string {
        return this.items.map((value, i) => this.names[i] + ": " + value.toText()).join(", ");
    }
}

let createMessage: (name: string, arguments_: GesMessageArguments, signatureId: string, tags: readonly string[]) => GameEventScriptMessage;

/**
 * An immutable message: a name, ordered labeled argument values and delivery tags. Equality compares the signature id,
 * the arguments and the tags in order.
 */
export class GameEventScriptMessage {
    /** The normalized message name. */
    readonly name: string;
    /** The ordered labeled arguments. */
    readonly arguments: GesMessageArguments;
    /** The normalized delivery tags in first-occurrence order, without `#`. */
    readonly tags: readonly string[];
    /** The signature id `Name(label,_)`. */
    readonly signatureId: string;
    private hash: number | undefined;

    /**
     * Creates a message, normalizing the name, labels and tags; a tag may carry a leading `#`, and repeated tags are
     * kept once.
     * @throws {@link GesMessageError} for an empty or invalid name, a system endpoint, an invalid label or tag, or a
     * repeated named label.
     */
    constructor(name: string, arguments_: readonly GesMessageArgument[] = [], tags: readonly string[] = []) {
        const normalized = GesMessageSignature.normalizeMessageName(name);
        if (normalized === "") throw new GesMessageError("emptyMessageName");
        if (isSystemEndpoint(normalized)) throw new GesMessageError("invalidName");
        this.name = normalized;
        this.arguments = GesMessageArguments.of(arguments_);
        this.signatureId = normalized + "(" + this.arguments.signatureLabels.join(",") + ")";
        this.tags = Object.freeze(normalizeTags(tags));
    }

    /**
     * Reads message JSON V1 (specs/MessageFormat.md).
     * @throws {@link GesMessageFormatError} with a stable `message.*` code for invalid, unsupported or over-limit input.
     */
    static fromJson(json: string): GameEventScriptMessage {
        return decodeMessage(json);
    }

    /**
     * Writes compact message JSON V1.
     * @throws {@link GesMessageFormatError} for a value without a portable JSON form, such as a handle with a ref, or
     * over-limit data.
     */
    toJson(): string {
        return encodeMessage(this);
    }

    /**
     * Whether the message carries a tag; a leading `#` and surrounding spaces are accepted.
     * @throws {@link GesMessageError} with `invalidTag` for a tag that is no lower name.
     */
    hasTag(tag: string): boolean {
        const normalized = normalizeTag(tag);
        return normalized !== "" && this.tags.includes(normalized);
    }

    /**
     * Returns the message with additional tags merged in first-occurrence order.
     * @throws {@link GesMessageError} with `invalidTag` for a tag that is no lower name.
     */
    withTags(tags: readonly string[]): GameEventScriptMessage {
        const merged = this.tags.slice();
        for (const tag of normalizeTags(tags)) if (!merged.includes(tag)) merged.push(tag);
        return createMessage(this.name, this.arguments, this.signatureId, merged);
    }

    /** Whether both messages have the same signature id, argument values and tags in order. */
    equals(other: GameEventScriptMessage): boolean {
        return (
            this === other ||
            (this.signatureId === other.signatureId &&
                this.arguments.equals(other.arguments) &&
                this.tags.length === other.tags.length &&
                this.tags.every((tag, i) => tag === other.tags[i]))
        );
    }

    /** A hash consistent with {@link equals}. */
    hashCode(): number {
        if (this.hash === undefined) {
            let hash = mixText(0x11, this.signatureId);
            for (const value of this.arguments.values) hash = mix(hash, value.hashCode());
            for (const tag of this.tags) hash = mixText(hash, tag);
            this.hash = hash | 0;
        }
        return this.hash;
    }

    /** The name, the arguments in parentheses when present and `with #tag, ...` when tagged. */
    toString(): string {
        const message = this.arguments.isEmpty ? this.name : this.name + "(" + this.arguments.toString() + ")";
        return this.tags.length === 0 ? message : message + " with " + this.tags.map((tag) => "#" + tag).join(", ");
    }
}

// Builds a message from trusted normalized parts.
{
    const prototype = GameEventScriptMessage.prototype;
    createMessage = (name, arguments_, signatureId, tags) => {
        const message = Object.create(prototype) as { -readonly [K in keyof GameEventScriptMessage]: GameEventScriptMessage[K] };
        message.name = name;
        message.arguments = arguments_;
        message.signatureId = signatureId;
        message.tags = Object.freeze(tags.slice());
        return message as GameEventScriptMessage;
    };
}

/** @internal Creates a message from parts that the JSON reader validated, without normalizing them again. */
export function trustedMessage(name: string, names: readonly string[], values: readonly GesValue[], tags: readonly string[]): GameEventScriptMessage {
    const seen: string[] = [];
    for (const label of names) {
        if (label !== unlabeled && seen.includes(label)) throw new GesMessageError("duplicateArgumentName");
        seen.push(label);
    }
    return createMessage(name, new GesMessageArguments(names, values), name + "(" + names.join(",") + ")", normalizeTags(tags));
}

function normalizeTag(tag: string): string {
    let normalized = trimSpaces(tag);
    if (normalized.startsWith("#")) normalized = normalized.slice(1);
    if (normalized !== "" && !isLowerName(normalized)) throw new GesMessageError("invalidTag");
    return normalized;
}

function normalizeTags(tags: readonly string[]): string[] {
    const normalized: string[] = [];
    for (const tag of tags) {
        const name = normalizeTag(tag);
        if (name !== "" && !normalized.includes(name)) normalized.push(name);
    }
    return normalized;
}

/** An immutable handler set: distinct message signatures in their order. Equality compares them in order. */
export class GesHandlerSet implements Iterable<GesMessageSignature> {
    /** The empty handler set. */
    static readonly empty = new GesHandlerSet([]);

    /** The signatures in order. */
    readonly signatures: readonly GesMessageSignature[];
    /** The canonical text `:HandlerSet(SetLevel(level), Stop())`. */
    readonly text: string;

    /**
     * Creates a handler set of distinct signatures in the given order.
     * @throws {@link GesApiError} when a signature repeats.
     */
    constructor(signatures: Iterable<GesMessageSignature>) {
        const list = Array.from(signatures);
        for (let i = 1; i < list.length; i++) {
            for (let j = 0; j < i; j++) if (list[i]!.equals(list[j]!)) throw new GesApiError("A handler set holds each signature once.");
        }
        this.signatures = Object.freeze(list);
        this.text = ":HandlerSet(" + list.map((signature) => signature.spacedId).join(", ") + ")";
    }

    /** The number of signatures. */
    get length(): number {
        return this.signatures.length;
    }

    /** Whether the set holds a signature. */
    contains(signature: GesMessageSignature): boolean {
        return this.signatures.some((item) => item.equals(signature));
    }

    /** Iterates the signatures in order. */
    [Symbol.iterator](): Iterator<GesMessageSignature> {
        return this.signatures[Symbol.iterator]();
    }

    /** Whether both sets hold equal signatures in the same order. */
    equals(other: GesHandlerSet): boolean {
        return this.signatures.length === other.signatures.length && this.signatures.every((signature, i) => signature.equals(other.signatures[i]!));
    }

    /** A hash consistent with {@link equals}. */
    hashCode(): number {
        return mixText(0x14, this.text) | 0;
    }

    /** The canonical text. */
    toString(): string {
        return this.text;
    }
}
