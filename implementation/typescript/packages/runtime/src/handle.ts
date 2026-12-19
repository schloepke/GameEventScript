// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import { GesApiError } from "./errors.js";
import { Kind } from "./kinds.js";
import { int64Max, int64Min } from "./number.js";
import { isLowerName, isUpperName, mix, mixText, scalarCompare } from "./text.js";
import { GesValue } from "./value.js";

/**
 * An immutable reference to an object outside the host: a handle type name, an id and, for a type with a root and a
 * part, a part, with an optional version or unresolved ref and the projection it reads through.
 *
 * Equality, hashing, order and the text form use the type name, the id and the part; they ignore the version, the ref
 * and the projection. The id and part are an integer Number or a Text; the version is an integer Number for a revision
 * or 20 or 32 Bytes for a hash. An attached handle carries its root's version and ref, a keyed handle its own version.
 */
export class GesHandle {
    /** The name of the handle type, without its `@`. */
    readonly typeName: string;
    /** The id: an integer Number or a Text; that of a handle of a type with a root is its root's. */
    readonly id: GesValue;
    /** The version: an integer Number, 20 or 32 Bytes, or Nothing. */
    readonly version: GesValue;
    /** An unresolved ref that names a version: a Tag or a Text, or Nothing. */
    readonly ref: GesValue;
    /** The part of a handle of a type with a root and a part: an integer Number or a Text, otherwise Nothing. */
    readonly part: GesValue;
    /**
     * Whether the handle is a keyed handle with a part, whose text form writes its own version after the part; equality
     * and order ignore it.
     */
    readonly isKeyed: boolean;
    /** The name of the projection the handle reads its state through, without `:`; empty for the full view. */
    readonly projection: string;
    private hash: number | undefined;

    private constructor(typeName: string, id: GesValue, version: GesValue, ref: GesValue, part: GesValue, isKeyed: boolean, projection = "") {
        this.typeName = typeName;
        this.id = id;
        this.version = version;
        this.ref = ref;
        this.part = part;
        this.isKeyed = isKeyed && !part.isNothing;
        this.projection = projection;
    }

    /**
     * Creates a plain handle with an optional version.
     * @throws {@link GesApiError} for a name that is no type name, an id that is neither an integer Number without unit
     * nor a Text, or a version that is neither Nothing, an integer Number without unit nor 20 or 32 Bytes.
     */
    static create(typeName: string, id: GesValue, version: GesValue = GesValue.nothing): GesHandle {
        return new GesHandle(checkTypeName(typeName), checkKey(id), checkVersion(version), GesValue.nothing, GesValue.nothing, false);
    }

    /**
     * Creates an attached handle: an object that belongs to the object of a root handle, with the root's id, version
     * and ref and optionally a part.
     * @throws {@link GesApiError} for an invalid type name or part, or a root that carries a part.
     */
    static createAttached(typeName: string, root: GesHandle, part: GesValue = GesValue.nothing): GesHandle {
        if (root.hasPart) throw new GesApiError("A root carries no part.");
        return new GesHandle(checkTypeName(typeName), root.id, root.version, root.ref, part.isNothing ? part : checkKey(part), false);
    }

    /**
     * Creates a keyed handle: an object of its own, identified by a root handle's id and optionally a part, with its own
     * version; the root's version and ref are not carried.
     * @throws {@link GesApiError} for an invalid type name, part or version, or a root that carries a part.
     */
    static createKeyed(typeName: string, root: GesHandle, part: GesValue = GesValue.nothing, version: GesValue = GesValue.nothing): GesHandle {
        if (root.hasPart) throw new GesApiError("A root carries no part.");
        return new GesHandle(checkTypeName(typeName), root.id, checkVersion(version), GesValue.nothing, part.isNothing ? part : checkKey(part), true);
    }

    /**
     * Reads the text form `@Type:id[~version|~#tag|~'ref'][/part]`, such as `@Drone:7~120`, the attached
     * `@UnitSlot:drone.gnabblo~3f2a…/1` or the keyed `@Stats:3/7~12`, whose version after the part marks it as keyed.
     * @throws {@link GesApiError} for text that is no handle.
     */
    static parse(text: string): GesHandle {
        const handle = read(text);
        if (handle === undefined) throw new GesApiError("'" + text + "' is no handle.");
        return handle;
    }

    /** @internal A handle read from the wire, whose parts the reader checked. */
    static fromWire(typeName: string, id: GesValue, version: GesValue, part: GesValue, isKeyed: boolean, projection = ""): GesHandle {
        return new GesHandle(typeName, id, version, GesValue.nothing, part, isKeyed, projection);
    }

    /** The identity of the handle: the same type name, id and part, without version, ref and projection. */
    get identity(): GesHandle {
        return this.version.isNothing && this.ref.isNothing && this.projection === "" ? this : new GesHandle(this.typeName, this.id, GesValue.nothing, GesValue.nothing, this.part, this.isKeyed);
    }

    /** Whether the handle carries a version. */
    get hasVersion(): boolean {
        return !this.version.isNothing;
    }

    /** Whether the handle carries a part. */
    get hasPart(): boolean {
        return !this.part.isNothing;
    }

    /**
     * Returns the handle with another version and without a ref; an attached handle takes it as its root's.
     * @throws {@link GesApiError} for a version that is neither Nothing, an integer Number without unit nor 20 or 32 Bytes.
     */
    withVersion(version: GesValue): GesHandle {
        return new GesHandle(this.typeName, this.id, checkVersion(version), GesValue.nothing, this.part, this.isKeyed, this.projection);
    }

    /**
     * Returns the handle reading its state through a projection, or through the full view for an empty name.
     * @throws {@link GesApiError} for a name that is no type name.
     */
    withProjection(projection: string): GesHandle {
        if (projection !== "" && !isUpperName(projection)) throw new GesApiError("'" + projection + "' is no projection name.");
        return projection === this.projection ? this : new GesHandle(this.typeName, this.id, this.version, this.ref, this.part, this.isKeyed, projection);
    }

    /** Handles are equal with the same type name, id and part; version, ref and projection are ignored. */
    equals(other: GesHandle): boolean {
        return this === other || (this.typeName === other.typeName && keyEquals(this.id, other.id) && keyEquals(this.part, other.part));
    }

    /** A hash of the type name, id and part, consistent with {@link equals}. */
    hashCode(): number {
        if (this.hash === undefined) this.hash = mixKey(mixKey(mixText(0x2f, this.typeName), this.id), this.part) | 0;
        return this.hash;
    }

    /** Orders handles by type name in Unicode scalar order, then id (integers before Texts), then part, none first. */
    static compare(left: GesHandle, right: GesHandle): number {
        if (left === right) return 0;
        const names = scalarCompare(left.typeName, right.typeName);
        if (names !== 0) return names < 0 ? -1 : 1;
        const ids = compareKey(left.id, right.id);
        return ids !== 0 ? ids : compareKey(left.part, right.part);
    }

    /**
     * The canonical text form `@Type:id[~version|~#tag|~'ref'][/part]`; a keyed handle with a part writes
     * `@Type:id/part[~version]`.
     */
    toString(): string {
        let text = "@" + this.typeName + ":" + writeKey(this.id, false);
        if (this.isKeyed) text += "/" + writeKey(this.part, true);
        if (this.hasVersion) {
            text += "~" + (this.version.valueKind === Kind.Integer ? String(this.version.integerValue) : hex(this.version.asBytes));
        } else if (!this.ref.isNothing) {
            text += "~" + (this.ref.valueKind === Kind.Tag ? "#" + this.ref.textValue : quote(this.ref.textValue!));
        }
        if (this.hasPart && !this.isKeyed) text += "/" + writeKey(this.part, true);
        return text;
    }
}

function checkTypeName(typeName: string): string {
    if (!isUpperName(typeName)) throw new GesApiError("'" + typeName + "' is no handle type name.");
    return typeName;
}

function checkKey(key: GesValue): GesValue {
    const kind = key.valueKind;
    if (!((kind === Kind.Integer && !key.hasUnit) || kind === Kind.Text)) throw new GesApiError("A handle id or part is an integer Number or a Text.");
    return key;
}

function checkVersion(version: GesValue): GesValue {
    if (version.isNothing) return version;
    const kind = version.valueKind;
    if ((kind === Kind.Integer && !version.hasUnit) || (kind === Kind.Bytes && (version.length === 20 || version.length === 32))) return version;
    throw new GesApiError("A handle version is an integer Number or 20 or 32 Bytes.");
}

function keyEquals(left: GesValue, right: GesValue): boolean {
    return left.valueKind === right.valueKind && (left.valueKind === Kind.Integer ? left.integerValue === right.integerValue : left.textValue === right.textValue);
}

function mixKey(hash: number, key: GesValue): number {
    if (key.valueKind === Kind.Integer) return mix(mix(hash, 1), Number(BigInt.asIntN(32, key.integerValue!)) ^ Number(key.integerValue! >> 32n));
    return key.valueKind === Kind.Text ? mixText(mix(hash, 2), key.textValue!) : mix(hash, 0);
}

function rank(key: GesValue): number {
    return key.isNothing ? 0 : key.valueKind === Kind.Integer ? 1 : 2;
}

function compareKey(left: GesValue, right: GesValue): number {
    if (left.valueKind !== right.valueKind) return rank(left) - rank(right);
    if (left.valueKind === Kind.Integer) return left.integerValue! < right.integerValue! ? -1 : left.integerValue! > right.integerValue! ? 1 : 0;
    if (left.valueKind === Kind.Text) {
        const order = scalarCompare(left.textValue!, right.textValue!);
        return order < 0 ? -1 : order > 0 ? 1 : 0;
    }
    return 0;
}

function hex(bytes: Uint8Array): string {
    let text = "";
    for (const byte of bytes) text += (byte < 16 ? "0" : "") + byte.toString(16);
    return text;
}

function quote(text: string): string {
    return "'" + text.replace(/'/g, "''") + "'";
}

// A bare id or part is a nonempty run of ASCII letters, digits, `.`, `_`, `-` and, in a part, `/`.
const bareId = /^[A-Za-z0-9._-]+$/;
const barePart = /^[A-Za-z0-9._\-/]+$/;

// Whether an unquoted word reads as an integer: a decimal with an optional `-` and no leading zero.
function readsAsInteger(text: string): boolean {
    return /^-?(?:0|[1-9][0-9]*)$/.test(text);
}

function writeKey(key: GesValue, isPart: boolean): string {
    if (key.valueKind === Kind.Integer) return String(key.integerValue);
    const text = key.textValue ?? "";
    const bare = (isPart ? barePart : bareId).test(text) && !readsAsInteger(text) && (!isPart || (text[0] !== "/" && !text.includes("//")));
    return bare ? text : quote(text);
}

// The scanner of the handle text form; `position` advances through `text`.
function read(text: string): GesHandle | undefined {
    let position = 0;
    const length = text.length;
    const at = (index: number): string => (index < length ? text[index]! : "");
    const isComment = (index: number): boolean => at(index) === "/" && at(index + 1) === "/";
    const quoted = (): string | undefined => {
        let output = "";
        position++;
        while (position < length) {
            const character = text[position++]!;
            if (character !== "'") output += character;
            else if (at(position) === "'") {
                output += "'";
                position++;
            } else return output;
        }
        return undefined;
    };
    const key = (isPart: boolean): GesValue | undefined => {
        if (position >= length) return undefined;
        if (at(position) === "'") {
            const value = quoted();
            return value === undefined ? undefined : GesValue.text(value);
        }
        const start = position;
        while (position < length && /[A-Za-z0-9._-]/.test(text[position]!) || (isPart && at(position) === "/" && !isComment(position))) position++;
        if (position === start) return undefined;
        const bare = text.slice(start, position);
        if (!readsAsInteger(bare)) return GesValue.text(bare);
        const integer = BigInt(bare);
        return integer < int64Min || integer > int64Max ? undefined : GesValue.integer(integer);
    };
    // `~` then `#tag`, a quoted Text, 40 or 64 lowercase hexadecimal digits or a decimal revision.
    const version = (): { version: GesValue; ref: GesValue } | undefined => {
        if (at(position) === "#") {
            const start = ++position;
            while (/[A-Za-z0-9]/.test(at(position))) position++;
            const tag = text.slice(start, position);
            return isLowerName(tag) ? { version: GesValue.nothing, ref: GesValue.tag(tag) } : undefined;
        }
        if (at(position) === "'") {
            const value = quoted();
            return value === undefined ? undefined : { version: GesValue.nothing, ref: GesValue.text(value) };
        }
        const start = position;
        while (/[A-Za-z0-9-]/.test(at(position))) position++;
        const word = text.slice(start, position);
        if ((word.length === 40 || word.length === 64) && /^[0-9a-f]+$/.test(word)) {
            const bytes = new Uint8Array(word.length / 2);
            for (let i = 0; i < bytes.length; i++) bytes[i] = parseInt(word.slice(2 * i, 2 * i + 2), 16);
            return { version: GesValue.bytes(bytes), ref: GesValue.nothing };
        }
        if (!readsAsInteger(word)) return undefined;
        const revision = BigInt(word);
        return revision < int64Min || revision > int64Max ? undefined : { version: GesValue.integer(revision), ref: GesValue.nothing };
    };

    if (at(0) !== "@" || !/[A-Z]/.test(at(1))) return undefined;
    position = 1;
    while (/[A-Za-z0-9_]/.test(at(position))) position++;
    const typeName = text.slice(1, position);
    if (!isUpperName(typeName) || at(position) !== ":") return undefined;
    position++;
    const id = key(false);
    if (id === undefined) return undefined;
    let versioned: { version: GesValue; ref: GesValue } | undefined = { version: GesValue.nothing, ref: GesValue.nothing };
    let hasVersion = false;
    if (at(position) === "~") {
        position++;
        versioned = version();
        if (versioned === undefined) return undefined;
        hasVersion = true;
    }
    let part = GesValue.nothing;
    let keyed = false;
    if (at(position) === "/" && !isComment(position)) {
        position++;
        const read = key(true);
        if (read === undefined) return undefined;
        part = read;
        // A keyed handle's version follows its part; a version after the id and after the part is no handle.
        if (at(position) === "~") {
            if (hasVersion) return undefined;
            position++;
            versioned = version();
            if (versioned === undefined) return undefined;
            keyed = true;
        }
    }
    if (position !== length) return undefined;
    return createParsed(typeName, id, versioned.version, versioned.ref, part, keyed);
}

let createParsed: (typeName: string, id: GesValue, version: GesValue, ref: GesValue, part: GesValue, keyed: boolean) => GesHandle;

// Gives the scanner access to the private constructor.
{
    const factory = GesHandle as unknown as new (...parts: [string, GesValue, GesValue, GesValue, GesValue, boolean]) => GesHandle;
    createParsed = (...parts) => new factory(...parts);
}
