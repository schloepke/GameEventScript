// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// A store read from a store export (specs/Documents.md#store-exports), which `ges store export` writes from store files:
// the reads of a network cache over data that never changes, without an owner to ask. Nothing of the connection is
// needed, so a client that only reads static stores bundles this module without the network client.

import { GesApiError, GesError, GesMessageFormatError, GesValue, GesValueJson, GesWireRules, type GesHandle, type GesJsonNode, type GesSchemaLayout } from "@gameeventscript/runtime";
import {
    GesStoreEntry,
    entryId,
    sameKey,
    type GesChangeOperation,
    type GesStoreListener,
    type GesStoreSource,
    type GesSubscriptionTarget,
} from "./store-types.js";
import { utf8 } from "./wire.js";

/**
 * A request a store cannot carry out, with a stable `store.*` code: a store read from an export refuses change requests
 * and compensations with {@link GesStoreError.readOnly}.
 */
export class GesStoreError extends GesError {
    /** The store has no owner that could apply a change or compensation. */
    static readonly readOnly = "store.readOnly";

    /** The stable `store.*` code. */
    readonly code: string;

    /** Creates the error with its stable code and a human-readable message, which is not a stable contract. */
    constructor(code: string, message: string) {
        super(message);
        this.code = code;
    }
}

function invalid(): never {
    throw new GesMessageFormatError("message.invalidValue");
}

// The node of an object with exactly the given properties, optionally one more.
function object(node: GesJsonNode, names: readonly string[], optional?: string): Map<string, GesJsonNode> {
    if (!(node instanceof Map)) return invalid();
    for (const key of node.keys()) if (!names.includes(key) && key !== optional) invalid();
    for (const name of names) if (!node.has(name)) invalid();
    return node;
}

function array(node: GesJsonNode | undefined): GesJsonNode[] {
    return Array.isArray(node) ? node : invalid();
}

function text(node: GesJsonNode | undefined): string {
    return typeof node === "string" ? node : invalid();
}

function hash(node: GesJsonNode | undefined): Uint8Array {
    const digits = text(node);
    if (!/^[0-9a-f]{64}$/.test(digits)) invalid();
    const bytes = new Uint8Array(32);
    for (let index = 0; index < 32; index++) bytes[index] = parseInt(digits.slice(index * 2, index * 2 + 2), 16);
    return bytes;
}

const empty = new Uint8Array(0);

/**
 * A store read from a store export (specs/Documents.md#store-exports): the entries that `ges store export` wrote from
 * store files, which never change. It offers the reads of {@link GesStoreSource} and the requests of a
 * {@link GesNetworkCache}, so a view reads both alike: requests for entries answer at once from the export, a
 * subscription is held without effect, listeners never hear an event, and change requests and compensations fail with
 * {@link GesStoreError.readOnly}, since there is no owner. An entry's {@link GesStoreEntry.encoded} is empty and its
 * native version Nothing: the export holds no wire form, and a store read from files has no native version.
 */
export class GesStaticStore implements GesStoreSource {
    /** The handle type's name, without `@`. */
    readonly typeName: string;
    /** The name of the root type of a type with a root, without `@`; undefined for another type. */
    readonly rootTypeName: string | undefined;
    /** Every entry, sorted by id. */
    readonly entries: readonly GesStoreEntry[];
    private readonly byId: Map<string, GesStoreEntry>;

    private constructor(typeName: string, rootTypeName: string | undefined, entries: GesStoreEntry[]) {
        this.typeName = typeName;
        this.rootTypeName = rootTypeName;
        this.entries = entries.sort((left, right) => GesWireRules.compareText(left.id, right.id));
        this.byId = new Map(entries.map((entry) => [entry.id, entry]));
    }

    /**
     * Reads every store of a store export, in the export's order. Each handle and state is read under the limits of value
     * JSON; the document itself has no length limit. Neither the states nor the content hashes are checked. With a
     * generation or a model layout, each state holds the computed fields (specs/Schemas.md#computed-fields) of every Record whose type
     * the layout holds, as {@link GesSchemaLayout.withComputedFields} derives them; the export carries only stored fields.
     * @throws {@link GesMessageFormatError} `message.invalidJson` for invalid JSON, `message.unsupportedVersion` for another
     * version and `message.invalidValue` for any other violation of the export's structure (specs/Documents.md#store-exports).
     * @throws {@link GesApiError} when a computed field of the layout is a Box, Disc or Poly, which have no value in the
     * TypeScript client.
     */
    static read(json: string, layout?: GesSchemaLayout): GesStaticStore[] {
        const root = object(GesValueJson.read(json), ["stores", "version"]);
        if (root.get("version") !== 1n) throw new GesMessageFormatError("message.unsupportedVersion");
        const stores: GesStaticStore[] = [];
        for (const node of array(root.get("stores"))) {
            const store = object(node, ["entries", "type"], "root");
            const typeName = text(store.get("type"));
            const rootTypeName = store.has("root") ? text(store.get("root")) : undefined;
            if (stores.some((other) => other.typeName === typeName)) invalid();
            const entries: GesStoreEntry[] = [];
            const ids = new Set<string>();
            for (const item of array(store.get("entries"))) {
                const entry = object(item, ["contentHash", "handle", "state"]);
                const handle = GesValueJson.decode(entry.get("handle")!).handleValue;
                if (handle === undefined || handle.typeName !== typeName || (handle.hasPart && rootTypeName === undefined)) invalid();
                const id = entryId(handle);
                if (ids.has(id)) invalid();
                ids.add(id);
                const state = GesValueJson.decode(entry.get("state")!);
                entries.push(new GesStoreEntry(id, handle, layout === undefined ? state : layout.withComputedFields(state), hash(entry.get("contentHash")), GesValue.nothing, empty));
            }
            stores.push(new GesStaticStore(typeName, rootTypeName, entries));
        }
        return stores;
    }

    /** The entry of a handle or an entry id, or undefined. */
    entry(key: GesHandle | string): GesStoreEntry | undefined {
        if (typeof key !== "string" && key.typeName !== this.typeName) return undefined;
        return this.byId.get(typeof key === "string" ? key : entryId(key));
    }

    /** The entries of a module: those whose id starts with the module name and `.`, sorted by id. */
    module(name: string): readonly GesStoreEntry[] {
        const prefix = name + ".";
        return this.entries.filter((entry) => entry.id.startsWith(prefix));
    }

    /**
     * The identities of every entry; with a root, the entries of a type with a root that belong to that root (a handle of
     * the root type), sorted by id.
     */
    handles(root?: GesHandle): readonly GesHandle[] {
        const result: GesHandle[] = [];
        for (const entry of this.entries) {
            if (root !== undefined && (this.rootTypeName !== root.typeName || !sameKey(entry.handle.id, root.id))) continue;
            result.push(entry.handle.identity);
        }
        return result;
    }

    /** Adds a listener; the store never changes, so it hears no event. The returned function removes it. */
    listen(_listener: GesStoreListener): () => void {
        return () => {};
    }

    /**
     * Answers at once what a network cache asks its owner for: the entries of a module, or every entry for the empty name.
     * @throws {@link GesApiError} for a module name longer than 256 UTF-8 bytes, as the network cache does.
     */
    fetch(module: string): readonly GesStoreEntry[] {
        if (utf8(module).length > 256) throw new GesApiError("The module name is longer than 256 UTF-8 bytes.");
        return module.length === 0 ? this.entries : this.module(module);
    }

    /**
     * Answers at once the entries of handles of this store, in order; undefined for a handle without an entry.
     * @throws {@link GesApiError} for a handle of another type.
     */
    resolve(handles: readonly GesHandle[]): readonly (GesStoreEntry | undefined)[] {
        for (const handle of handles) if (handle.typeName !== this.typeName) throw new GesApiError("The handle " + handle.toString() + " is no handle of @" + this.typeName + ".");
        return handles.map((handle) => this.byId.get(entryId(handle)));
    }

    /**
     * Holds a subscription without effect, since nothing changes: true for a target of this store, false for another type or
     * a named view that its entries, the full states of the export, do not show.
     */
    subscribe(target: GesSubscriptionTarget): boolean {
        return target.typeName === this.typeName && (target.projection === "" || this.entries.every((entry) => entry.value.customTypeName === target.projection));
    }

    /** Ends a subscription; nothing to do. */
    unsubscribe(_target: GesSubscriptionTarget): void {}

    /** `accepted` for a target of this store, which every subscription would be, `none` where {@link subscribe} is false. */
    subscription(target: GesSubscriptionTarget): "none" | "waiting" | "accepted" {
        return this.subscribe(target) ? "accepted" : "none";
    }

    /**
     * Refuses a change request: the store has no owner.
     * @throws {@link GesStoreError} {@link GesStoreError.readOnly} always.
     */
    requestChange(_transaction: bigint | number, _operations: readonly GesChangeOperation[], _options: { readonly key?: GesValue | undefined; readonly overwrite?: boolean | undefined } = {}): never {
        throw new GesStoreError(GesStoreError.readOnly, "The store @" + this.typeName + " is read from an export and has no owner to change it.");
    }

    /**
     * Refuses a compensation: the store has no owner.
     * @throws {@link GesStoreError} {@link GesStoreError.readOnly} always.
     */
    compensate(_transaction: bigint | number): never {
        throw new GesStoreError(GesStoreError.readOnly, "The store @" + this.typeName + " is read from an export and has no owner to compensate a change.");
    }
}
