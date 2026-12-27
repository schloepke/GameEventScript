// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The public vocabulary of stores on the client (specs/Network.md#stores): entries, updates, subscription targets,
// change operations and the store source a view reads, as the C# and Swift types of the same concepts.

import { GesApiError, GesHandle, type GesChangeBase, type GesValue } from "@gameeventscript/runtime";

/**
 * One object of a store as the client holds it: its handle, its view state as a Record and as its full record, the hash
 * the client compares and its native version. Immutable; a change replaces the entry.
 */
export class GesStoreEntry {
    /** The entry id: the handle's text form after `@Type:`, such as `fleet.alpha` or `crew/3`. */
    readonly id: string;
    /**
     * The handle without projection, carrying the version a resolve answers: the content hash for a type versioned by
     * `hash(#ges)`, the native version for a revision or SHA type, none otherwise and in a store that hides its versions.
     */
    readonly handle: GesHandle;
    /**
     * The view state, a Record of the view's name with the computed fields of its schema at every depth
     * (specs/Schemas.md#computed-fields), which the encoding and the content hash leave out.
     */
    readonly value: GesValue;
    /**
     * The 32-byte hash that tells whether the entry changed: in a network cache the entry hash, SHA-256 over the full
     * record (specs/Schemas.md#entry-deltas); in a static store the content hash of the export
     * (specs/Schemas.md#content-hash).
     */
    readonly entryHash: Uint8Array;
    /** The native version: an integer revision, SHA bytes or the content hash for such a type, else Nothing. */
    readonly nativeVersion: GesValue;
    /** The view state's full record (specs/Schemas.md#records). */
    readonly encoded: Uint8Array;

    /** @internal */
    constructor(id: string, handle: GesHandle, value: GesValue, entryHash: Uint8Array, nativeVersion: GesValue, encoded: Uint8Array) {
        this.id = id;
        this.handle = handle;
        this.value = value;
        this.entryHash = entryHash;
        this.nativeVersion = nativeVersion;
        this.encoded = encoded;
    }
}

/** @internal The entry id of a handle: its text form after `@Type:`, without version or projection. */
export function entryId(handle: GesHandle): string {
    return handle.identity.toString().slice(handle.typeName.length + 2);
}

/** @internal Whether two handle keys are equal: both the same integer or the same Text. */
export function sameKey(left: GesValue, right: GesValue): boolean {
    return left.integerValue !== undefined ? left.integerValue === right.integerValue : left.textValue !== undefined && left.textValue === right.textValue;
}

/**
 * Why the client's cache does not hold an entry (specs/Network.md#cache-updates), as C# GesStoreRemovalReason:
 * `missing`, `notVisible` or `removed` as the owner answered or pushed it, `unlisted` when an index no longer lists it,
 * which does not tell which of these, `evicted` when this side made room, and `reset` when a reconnected client started a
 * new session, which empties every cache (specs/Network.md#reconnecting).
 */
export type GesStoreRemovalReason = "missing" | "notVisible" | "removed" | "unlisted" | "evicted" | "reset";

/** One entry the client's cache dropped, with its reason, as C# GesStoreRemoval. */
export interface GesStoreRemoval {
    /** The entry's identity. */
    readonly handle: GesHandle;
    /** Why the cache dropped it. */
    readonly reason: GesStoreRemovalReason;
}

/**
 * How an entry changed for the watchers of a store: a pushed state creates, changes and removes entries. The reason of
 * a removal stands in the `removed` list of the same `updated` event.
 */
export interface GesStoreChange {
    /** What happened to the entry. */
    readonly kind: "created" | "changed" | "removed";
    /** The entry's identity. */
    readonly handle: GesHandle;
}

/**
 * The target of a store subscription (specs/Network.md#store-subscriptions): a whole store, the parts of one root of a
 * type with a part, or one entry, read through one view. Create it with {@link GesSubscriptionTarget.store}, {@link GesSubscriptionTarget.root}
 * or {@link GesSubscriptionTarget.entry}.
 */
export class GesSubscriptionTarget {
    /** What the target covers. */
    readonly kind: "store" | "root" | "entry";
    /** The handle type's name, without `@`. */
    readonly typeName: string;
    /** The root of a root target, as a handle of the type without part, or the entry's identity; undefined for a store. */
    readonly handle: GesHandle | undefined;
    /**
     * The name of the view the target subscribes to, without `:`: a projection, or the state schema for the full state.
     * Empty when the target names none: the full state, else the only view (specs/Network.md#choosing-a-view).
     */
    readonly projection: string;

    private constructor(kind: "store" | "root" | "entry", typeName: string, handle: GesHandle | undefined, projection: string) {
        this.kind = kind;
        this.typeName = typeName;
        this.handle = handle;
        this.projection = projection;
    }

    /** Every entry of a store. */
    static store(typeName: string, projection = ""): GesSubscriptionTarget {
        return new GesSubscriptionTarget("store", typeName, undefined, projection);
    }

    /**
     * The parts of one root of a type with a part: pass a handle of the type without part, such as
     * `GesHandle.createKeyed("Slot", GesHandle.create("Crew", GesValue.text("alpha")))`.
     * @throws {@link GesApiError} for a handle with a part.
     */
    static root(handle: GesHandle, projection = ""): GesSubscriptionTarget {
        if (handle.hasPart) throw new GesApiError("A root target names its root without part.");
        return new GesSubscriptionTarget("root", handle.typeName, handle.identity, projection);
    }

    /** One entry; the version and projection of the handle are ignored. */
    static entry(handle: GesHandle, projection = ""): GesSubscriptionTarget {
        return new GesSubscriptionTarget("entry", handle.typeName, handle.identity, projection);
    }

    /** @internal The same target of a named view. */
    of(projection: string): GesSubscriptionTarget {
        return new GesSubscriptionTarget(this.kind, this.typeName, this.handle, projection);
    }

    /** Targets are equal with the same kind, type, handle identity and named view. */
    equals(other: GesSubscriptionTarget): boolean {
        return this.kind === other.kind && this.typeName === other.typeName && this.projection === other.projection && (this.handle === undefined ? other.handle === undefined : other.handle !== undefined && this.handle.equals(other.handle));
    }

    /** @internal Whether the target covers an entry: a store target every entry, a root target its parts, an entry target itself. */
    covers(identity: GesHandle): boolean {
        if (this.kind === "store") return true;
        if (this.kind === "entry") return this.handle!.equals(identity);
        const id = this.handle!.id;
        return id.integerValue !== undefined ? id.integerValue === identity.id.integerValue : id.textValue !== undefined && id.textValue === identity.id.textValue;
    }
}

/**
 * Why the owner, or this side's cache limit, refused a store subscription: `missing` for an entry the owner has no object
 * for; an entry it does not show is accepted with a `notVisible` removal as its initial state. `notShared` is this side's
 * own refusal, without asking the owner, of a view the network does not list (specs/Network.md#choosing-a-view)
 * and of an attached type without a line in its root's block (specs/Network.md#attached-types).
 */
export type GesSubscriptionRefusal = "limit" | "missing" | "notEnumerable" | "notShared";

/** The verb of a change operation, as the transaction verbs of specs/Language.md#transactions. */
export type GesChangeVerb = "set" | "add" | "subtract" | "scale" | "raise" | "lower" | "append" | "removeFirst" | "remove" | "removeAll";

/** @internal The verbs in wire order. */
export const changeVerbs: readonly GesChangeVerb[] = ["set", "add", "subtract", "scale", "raise", "lower", "append", "removeFirst", "remove", "removeAll"];

/** One operation of a change request (specs/Network.md#change-requests), as C# GesChangeOperation. */
export interface GesChangeOperation {
    /** The verb. */
    readonly verb: GesChangeVerb;
    /** The handle type of the store the operation changes, without `@`. */
    readonly typeName: string;
    /**
     * The name of the view whose rights the operation uses, without `:`: a projection, or the state schema for the full state;
     * absent for the cache's own view, or for another type its full state, else its only view.
     */
    readonly projection?: string;
    /** The entry; for `removeAll` optionally a root of the type, else required. Its version and projection are ignored. */
    readonly entry?: GesHandle;
    /**
     * The place in the state the verb changes (specs/HostRuntime.md#change-paths), such as `mass`, `card.bio`, `tags[2]` or
     * `steps[3].name`, in the names of the state also where the view renames a field; absent for the whole entry.
     */
    readonly path?: string;
    /** The operand; Nothing or absent for none. */
    readonly operand?: GesValue;
    /** The base of a `set`, `removeFirst` or `remove`, and of every verb below a List element. */
    readonly base?: GesChangeBase;
}

/** The reason of a rejected change request or compensation, as C# GesTransactionReason; `none` when it applied. */
export type GesTransactionReason =
    | "none"
    | "storageLimit"
    | "indexOutOfBounds"
    | "typeMismatch"
    | "fieldRule"
    | "notOwned"
    | "readOnly"
    | "sourceFailed"
    | "severalSources"
    | "noRight"
    | "refused"
    | "undecided"
    | "ownerLimit"
    | "unreachable"
    | "pendingLimit"
    | "conflict"
    | "overwriteForbidden"
    | "missingRoot"
    | "expired"
    | "notFound"
    | "notCompensable"
    | "leased"
    | "documentLimit"
    | "failedValue";

/**
 * One issue of a rejected change request, as C# GesChangeIssue (specs/HostRuntime.md#answer-issues): the 0-based position
 * of the operation it concerns in the request and its detail tag name, without `#`; `""` when the owner named none.
 */
export interface GesChangeIssue {
    readonly operation: number;
    readonly detail: string;
}

/** @internal The reasons in their numeric order, `none` first. */
export const transactionReasons: readonly GesTransactionReason[] = [
    "none",
    "storageLimit",
    "indexOutOfBounds",
    "typeMismatch",
    "fieldRule",
    "notOwned",
    "readOnly",
    "sourceFailed",
    "severalSources",
    "noRight",
    "refused",
    "undecided",
    "ownerLimit",
    "unreachable",
    "pendingLimit",
    "conflict",
    "overwriteForbidden",
    "missingRoot",
    "expired",
    "notFound",
    "notCompensable",
    "leased",
    "documentLimit",
    "failedValue",
];

/**
 * An event of one store, which its listeners receive and a connection reports as an event of the same kind
 * (specs/Network.md#events):
 * - `updated`: entries arrived, changed or left the cache. `changes` are what the watchers of the store hear: a pushed
 *   state creates, changes and removes entries, other arrivals only change entries held at another content hash that
 *   no unanswered subscription covers. `added`, `changed`, `removed` and `evicted` are the cache view, each sorted by
 *   handle; each entry of `removed` and `evicted` carries its {@link GesStoreRemovalReason}.
 * - `changeAnswered`: the owner's answer to a change request, `none` when it applied.
 * - `compensationAnswered`: the owner's answer to a compensation, `none` when it compensated.
 * - `subscriptionRefused`: the owner, or this side's cache limit, ended a subscription.
 */
export type GesStoreEvent =
    | {
          readonly kind: "updated";
          readonly typeName: string;
          readonly changes: readonly GesStoreChange[];
          readonly added: readonly GesHandle[];
          readonly changed: readonly GesHandle[];
          readonly removed: readonly GesStoreRemoval[];
          readonly evicted: readonly GesStoreRemoval[];
      }
    | {
          readonly kind: "changeAnswered";
          readonly typeName: string;
          readonly transaction: bigint;
          readonly reason: GesTransactionReason;
          readonly detail: string;
          readonly conflicts: number;
          readonly issues: readonly GesChangeIssue[];
      }
    | { readonly kind: "compensationAnswered"; readonly typeName: string; readonly transaction: bigint; readonly reason: GesTransactionReason }
    | { readonly kind: "subscriptionRefused"; readonly typeName: string; readonly target: GesSubscriptionTarget; readonly refusal: GesSubscriptionRefusal };

/** Receives the events of a store. An error it throws propagates to the caller that took the event. */
export type GesStoreListener = (event: GesStoreEvent) => void;

/**
 * What a view reads: the entries of one store and their changes. A connection's {@link GesNetworkCache} implements it;
 * so does a store loaded from a document export. Entries are sorted by id in Unicode scalar order.
 */
export interface GesStoreSource {
    /** The handle type's name, without `@`. */
    readonly typeName: string;
    /** Every entry, sorted by id. */
    readonly entries: readonly GesStoreEntry[];
    /** The entry of a handle or an entry id, or undefined. */
    entry(key: GesHandle | string): GesStoreEntry | undefined;
    /** The entries of a module: those whose id starts with the module name and `.`, sorted by id. */
    module(name: string): readonly GesStoreEntry[];
    /** The identities of every entry, or of the keyed entries of one root of a keyed type, sorted by id. */
    handles(root?: GesHandle): readonly GesHandle[];
    /** Adds a listener of the store's events; the returned function removes it. */
    listen(listener: GesStoreListener): () => void;
}
