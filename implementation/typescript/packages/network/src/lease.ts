// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * The client's side of leases (specs/Network.md#lease-views): which entry this client, somebody else or nobody works on, with
 * the requests that take, keep and return a lease. An entry point of its own, so a client without leases does not bundle it.
 * @packageDocumentation
 */

import { GesApiError, GesHandle, GesQuantityUnit, GesValue } from "@gameeventscript/runtime";
import type { GesNetworkConnection } from "./connection.js";
import { GesSubscriptionTarget, type GesStoreEntry, type GesStoreEvent, type GesTransactionReason } from "./store-types.js";
import type { GesNetworkCache } from "./stores.js";

/**
 * What a client knows of the lease on an entry: `mine` for its own lease, taken through a view, `other` for somebody else's,
 * `free` when the owner shows none, and `unknown` while the connection is not connected or no accepted subscription covers the
 * lease.
 */
export type GesLeaseViewState = "unknown" | "mine" | "other" | "free";

/**
 * Why a client no longer holds a lease: `takenOver` when it ended and another one followed; `ended` when none followed, since its
 * idle time passed or the owner released it or no longer shows it; `session` when the session that held it is gone; `refused` when
 * the owner answered a request of the holder that the client holds no lease.
 */
export type GesLeaseLostReason = "takenOver" | "ended" | "session" | "refused";

/**
 * The lease on one entry as a client sees it, with the requests that take, keep and return it (specs/Network.md#lease-views). It
 * needs a subscription to the lease or its whole store, which the application makes, and never takes a lease by itself. The
 * views of one entry on one connection share their state, since the session holds the lease, not the view.
 */
export class GesLeaseView {
    /** The handle of the lease, which a subscription to this one entry names. */
    readonly lease: GesHandle;
    /**
     * Called after the state, the holder, the lost reason or the refusal changed: once the events of the connection are taken, so
     * a poll of a client end reports at most one change. What it throws reaches whoever takes the events.
     */
    onChange: (() => void) | undefined = undefined;
    /** @internal The change the view reported last. */
    seen: number;
    private readonly views: LeaseViews;
    private readonly record: LeaseRecord;

    /**
     * Creates a view, which sends nothing by itself; the connection keeps it until {@link detach}.
     * @param connection The client's connection, such as {@link GesNetworkClientEnd.connection}.
     * @param leaseType The name of the lease type, without `@`.
     * @param entry A handle of the entry that is leased, or of its lease, whatever its version and view.
     * @throws {@link GesApiError} when the network has no such store that the server owns, its type cannot be a lease type or the
     * entry is of another type.
     */
    constructor(connection: GesNetworkConnection, leaseType: string, entry: GesHandle) {
        const cache = connection.store(leaseType);
        const type = cache.store.type;
        if (type.form !== "keyed" || type.part !== undefined) throw new GesApiError("@" + leaseType + " is no lease type.");
        if (entry.hasPart || (entry.typeName !== type.root && entry.typeName !== leaseType))
            throw new GesApiError("The entry is a handle of @" + entry.typeName + ", not of @" + type.root + " or @" + leaseType + ".");
        this.lease = entry.typeName === type.root ? GesHandle.createKeyed(leaseType, entry) : entry.identity;
        let views = connections.get(connection);
        if (views === undefined) connections.set(connection, (views = new LeaseViews(connection)));
        this.views = views;
        this.record = views.record(cache, this.lease);
        this.seen = this.record.changes;
        this.record.views.add(this);
    }

    /**
     * The state as of the last taken event. While a request to take or return the lease is unanswered, a connected view keeps the
     * state it had.
     */
    get state(): GesLeaseViewState {
        return this.record.shown.state;
    }

    /** The record of the lease, also of one's own, as the store's view shows it; Nothing while the state is `free` or `unknown`. */
    get holder(): GesValue {
        return this.record.shown.entry?.value ?? GesValue.nothing;
    }

    /** Why this client lost the lease it held, until it holds one again; undefined when it never held one or returned it itself. */
    get lostReason(): GesLeaseLostReason | undefined {
        return this.record.shown.lost;
    }

    /** Why the owner refused the last request to take the lease; `none` when it did not. */
    get refusal(): GesTransactionReason {
        return this.record.shown.refusal;
    }

    /** The detail tag of {@link refusal}, such as the one a policy gave, without `#`; undefined without one. */
    get refusalDetail(): string | undefined {
        return this.record.shown.detail || undefined;
    }

    /**
     * Asks for the lease; the answer sets the state to `mine` or gives a {@link refusal}. For the holder the request is an action
     * that keeps the lease. Returns whether the request was sent: not without a subscription, a session or room in the send queue.
     * @param idleMicroseconds A shorter idle time than the type's.
     * @throws {@link GesApiError} when the idle time is not positive.
     */
    acquire(idleMicroseconds?: number): boolean {
        return this.views.take(this.record, idleMicroseconds, false);
    }

    /**
     * Asks for the lease of whoever holds it, which the owner's policy decides; otherwise like {@link acquire}.
     * @param idleMicroseconds A shorter idle time than the type's.
     * @throws {@link GesApiError} when the idle time is not positive.
     */
    takeOver(idleMicroseconds?: number): boolean {
        return this.views.take(this.record, idleMicroseconds, true);
    }

    /**
     * Tells the owner that the holder is active, which starts the idle time again. Call it at every action of the user: it sends
     * only while the state is `mine`, at most every 30 seconds and at most three times in an idle time that the client asked for.
     * Returns whether a request was sent.
     */
    acted(): boolean {
        return this.views.act(this.record);
    }

    /**
     * Returns the lease and calls off a request to take it; without a lease of this client it sends nothing. The state changes once
     * the owner answered. Returns whether a request was sent: not without a lease, a session or room in the send queue.
     */
    release(): boolean {
        return this.views.giveBack(this.record);
    }

    /**
     * Ends the view: it reports no further change. It releases nothing, so a lease of this client stays until its idle time passes
     * or another view of the entry releases it. A second call does nothing.
     */
    detach(): void {
        this.record.views.delete(this);
    }
}

// The transaction ids of the views' requests start here, beyond those of an application.
const firstTransaction = 1n << 62n;
// The most often a view tells the owner that its holder is active.
const actedInterval = 30_000_000;

const connections = new WeakMap<GesNetworkConnection, LeaseViews>();

// What the views show, which follows the facts once no event waits and no request to take or return the lease is open.
interface Shown {
    readonly state: GesLeaseViewState;
    readonly entry: GesStoreEntry | undefined;
    readonly lost: GesLeaseLostReason | undefined;
    readonly refusal: GesTransactionReason;
    readonly detail: string;
}

// What the lease views of one entry on a connection share: the facts the taken events prove and what the views show of them.
class LeaseRecord {
    readonly views = new Set<GesLeaseView>();
    shown: Shown = { state: "unknown", entry: undefined, lost: undefined, refusal: "none", detail: "" };
    // Counts the changes of what the views show.
    changes = 0;
    mine = false;
    lost: GesLeaseLostReason | undefined = undefined;
    refusal: GesTransactionReason = "none";
    detail = "";
    // The unanswered requests to take and to return the lease.
    taking = 0;
    returning = 0;
    // When the last action was sent, and the shortest time to the next.
    actedAt = 0;
    interval = 0;

    constructor(
        readonly cache: GesNetworkCache,
        readonly lease: GesHandle,
    ) {}
}

// The lease views of a connection: they hear each store event it yields and settle once none waits, so that they never show a
// state between the events of one poll.
class LeaseViews {
    private readonly records: LeaseRecord[] = [];
    private readonly listening = new Set<GesNetworkCache>();
    private readonly open = new Map<bigint, { readonly record: LeaseRecord; readonly kind: "take" | "act" | "return" }>();
    private transaction = firstTransaction;
    private settling = false;

    constructor(private readonly connection: GesNetworkConnection) {
        connection.settled = () => this.settle();
    }

    record(cache: GesNetworkCache, lease: GesHandle): LeaseRecord {
        if (!this.listening.has(cache)) {
            this.listening.add(cache);
            cache.listen((event) => this.hear(cache, event));
        }
        let record = this.records.find((candidate) => candidate.lease.equals(lease));
        if (record === undefined) {
            this.records.push((record = new LeaseRecord(cache, lease)));
            this.show(record);
        }
        return record;
    }

    take(record: LeaseRecord, idle: number | undefined, overwrite: boolean): boolean {
        if (idle !== undefined && !(idle > 0)) throw new GesApiError("The idle time is positive.");
        const operand = idle === undefined ? GesValue.nothing : GesValue.float(idle / 1_000_000, GesQuantityUnit.second);
        if (!this.subscribed(record, false) || !this.send(record, "take", operand, overwrite)) return false;
        const interval = idle === undefined ? actedInterval : Math.min(actedInterval, Math.max(1, Math.floor(idle / 3)));
        // A request of the holder only keeps its lease, with the idle time that has.
        record.interval = record.mine || record.taking > 0 ? Math.min(record.interval, interval) : interval;
        record.actedAt = this.connection.now;
        record.taking++;
        return true;
    }

    act(record: LeaseRecord): boolean {
        const { state, now } = this.connection;
        if (record.shown.state !== "mine" || !record.mine || record.returning > 0 || state !== "connected" || now - record.actedAt < record.interval) return false;
        if (!this.send(record, "act", GesValue.tag("acted"), false)) return false;
        record.actedAt = now;
        return true;
    }

    giveBack(record: LeaseRecord): boolean {
        if ((record.taking === 0 && (!record.mine || record.returning > 0)) || !this.send(record, "return", GesValue.nothing, false)) return false;
        record.returning++;
        return true;
    }

    private subscribed(record: LeaseRecord, accepted: boolean): boolean {
        return [GesSubscriptionTarget.store(record.lease.typeName), GesSubscriptionTarget.entry(record.lease)].some((target) => {
            const subscription = record.cache.subscription(target);
            return subscription === "accepted" || (!accepted && subscription === "waiting");
        });
    }

    private send(record: LeaseRecord, kind: "take" | "act" | "return", operand: GesValue, overwrite: boolean): boolean {
        try {
            record.cache.requestChange(this.transaction, [{ verb: kind === "return" ? "remove" : "set", typeName: record.lease.typeName, entry: record.lease, operand }], { overwrite });
        } catch (error) {
            // The connection has no session or its send queue no room.
            if (error instanceof GesApiError && error.reason === "invalidOperation") return false;
            throw error;
        }
        this.open.set(this.transaction++, { record, kind });
        return true;
    }

    private hear(cache: GesNetworkCache, event: GesStoreEvent): void {
        if (event.kind === "changeAnswered") this.answered(event.transaction, event.reason, event.detail);
        if (event.kind !== "updated") return;
        for (const record of this.records) {
            if (record.cache !== cache) continue;
            const names = (handle: GesHandle): boolean => handle.equals(record.lease);
            const removal = record.mine ? event.removed.find((candidate) => names(candidate.handle)) : undefined;
            if (removal !== undefined) {
                record.mine = false;
                // A lease that ends while its return is under way is not lost.
                if (record.returning === 0) record.lost = removal.reason === "reset" ? "session" : "ended";
            }
            if (record.lost === "ended" && event.added.some(names)) record.lost = "takenOver";
            // Without a subscription the cache may drop the entry, after which nothing tells whether a lease is the same one.
            if (event.evicted.some((candidate) => names(candidate.handle))) record.mine = false;
            // A lease never changes, so another one took its place while nobody told this client.
            if (record.mine && event.changed.some(names)) {
                record.mine = false;
                record.lost = "takenOver";
            }
        }
    }

    private answered(transaction: bigint, reason: GesTransactionReason, detail: string): void {
        const request = this.open.get(transaction);
        if (request === undefined) return;
        this.open.delete(transaction);
        const { record, kind } = request;
        if (kind === "return") {
            record.returning--;
            record.mine = false;
            return;
        }
        if (record.mine && (reason === "leased" || reason === "indexOutOfBounds")) {
            record.mine = false;
            record.lost = "refused";
        }
        if (kind === "act") return;
        record.taking--;
        record.refusal = reason;
        record.detail = detail;
        if (reason !== "none") return;
        record.mine = true;
        record.lost = undefined;
    }

    // No event waits: the cache is at the state of the last taken event, so the views show it.
    private settle(): void {
        if (this.settling) return;
        this.settling = true;
        try {
            if (this.connection.state === "closed") this.close();
            for (let position = this.records.length - 1; position >= 0; position--) {
                const { views, mine, taking, returning } = this.records[position]!;
                if (views.size === 0 && !mine && taking + returning === 0) this.records.splice(position, 1);
            }
            for (const record of this.records) {
                this.show(record);
                for (const view of [...record.views]) {
                    if (view.seen === record.changes || !record.views.has(view)) continue;
                    view.seen = record.changes;
                    view.onChange?.();
                }
            }
        } finally {
            this.settling = false;
        }
    }

    // A closed connection answers nothing and holds no lease.
    private close(): void {
        this.open.clear();
        for (const record of this.records) {
            if (record.taking > 0) {
                record.refusal = "unreachable";
                record.detail = "";
            }
            if (record.mine && record.returning === 0) record.lost = "session";
            record.mine = false;
            record.taking = record.returning = 0;
        }
    }

    private show(record: LeaseRecord): void {
        const known = this.connection.state === "connected" && this.subscribed(record, true);
        if (known && record.taking + record.returning > 0) return;
        const { lost, refusal, detail, shown } = record;
        const entry = known ? record.cache.entry(record.lease) : undefined;
        const state = !known ? "unknown" : record.mine ? "mine" : entry === undefined ? "free" : "other";
        if (state === shown.state && sameEntry(entry, shown.entry) && lost === shown.lost && refusal === shown.refusal && detail === shown.detail) return;
        record.shown = { state, entry, lost, refusal, detail };
        record.changes++;
    }
}

// Whether both are the same record, by the hash of its encoding.
function sameEntry(left: GesStoreEntry | undefined, right: GesStoreEntry | undefined): boolean {
    return left === right || (left !== undefined && right !== undefined && left.entryHash.every((byte, index) => byte === right.entryHash[index]));
}
