// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The send and receive buffers of a stream or message connection, as C# GesNetworkBuffers without its datagram parts.

import type { GesBoundSchema } from "@gameeventscript/runtime";

/** @internal The most reliable messages that wait to be sent. */
export const maximumReliable = 65536;
/** @internal The most transfers a connection holds. */
export const maximumStarted = 8192;

interface QueueEntry {
    readonly route: number;
    bytes: Uint8Array;
    readonly number: number;
    readonly id: number;
    cancelled: boolean;
    code: string;
    /** The packet that carried the last fragment of a written message. */
    packet: number;
}

/**
 * @internal A FIFO of reliable or bulk messages; the first message not yet written is sent in fragments, then kept
 * with the packet that carried its last fragment until the peer acknowledges that packet (specs/Network.md#retention).
 */
export class SendQueue {
    private entries: QueueEntry[] = [];
    private first = 0;
    private total = 0;
    /** The serial of the head message: every enqueued message takes the next serial. */
    firstSerial = 0;
    /** The messages, counted from the head, that are written and wait for the acknowledgement of their last packet. */
    written = 0;
    started = false;
    offset = 0;
    id = 0;

    constructor(readonly preassigned = false) {}

    get count(): number {
        return this.entries.length - this.first;
    }

    /** Bytes of the messages the queue holds: not yet completely sent, or not yet acknowledged. */
    get bytes(): number {
        return this.total;
    }

    get hasUnwritten(): boolean {
        return this.count > this.written;
    }

    /** The serial of the first message not yet written. */
    get writtenSerial(): number {
        return this.firstSerial + this.written;
    }

    get currentRoute(): number {
        return this.entries[this.first + this.written]!.route;
    }

    get current(): Uint8Array {
        return this.entries[this.first + this.written]!.bytes;
    }

    /** The serial the next enqueued message takes. */
    get nextSerial(): number {
        return this.firstSerial + this.count;
    }

    entryId(index: number): number {
        return this.entries[this.first + index]!.id;
    }

    isCancelled(index: number): boolean {
        return this.entries[this.first + index]!.cancelled;
    }

    code(index: number): string {
        return this.entries[this.first + index]!.code;
    }

    cancel(index: number, code: string): void {
        const entry = this.entries[this.first + index]!;
        entry.cancelled = true;
        entry.code = code;
    }

    /** The index of the held, not cancelled transfer with the route and id, or -1. */
    findTransfer(route: number, id: number): number {
        for (let index = 0; index < this.count; index++) {
            const entry = this.entries[this.first + index]!;
            if (entry.route === route && entry.id === id && !entry.cancelled) return index;
        }
        return -1;
    }

    /** Adds a message; number is the topic state's number, or -1. */
    enqueue(route: number, payload: Uint8Array, number = -1, id = 0): void {
        this.entries.push({ route, bytes: payload.slice(), number, id, cancelled: false, code: "", packet: 0 });
        this.total += payload.length;
    }

    /** Shortens the newest message to the length. */
    shrink(length: number): void {
        const entry = this.entries[this.entries.length - 1]!;
        this.total -= entry.bytes.length - length;
        entry.bytes = entry.bytes.subarray(0, length);
    }

    /** Keeps the message being written, completely written in the packet, until the peer acknowledges that packet. */
    markWritten(packet: number): void {
        this.entries[this.first + this.written++]!.packet = packet;
        this.started = false;
        this.offset = 0;
    }

    /** Removes the written messages whose last packet the peer acknowledged with the packet at the index. */
    release(acknowledged: number): void {
        while (this.written > 0 && this.entries[this.first]!.packet <= acknowledged) {
            this.written--;
            this.pop();
        }
    }

    private pop(): void {
        this.total -= this.entries[this.first]!.bytes.length;
        this.entries[this.first++] = undefined as unknown as QueueEntry;
        this.firstSerial++;
        if (this.first === this.entries.length) {
            this.entries = [];
            this.first = 0;
        } else if (this.first >= 64 && this.first * 2 >= this.entries.length) {
            this.entries = this.entries.slice(this.first);
            this.first = 0;
        }
    }

    /** The route of the held message at the index, counted from the head. */
    route(index: number): number {
        return this.entries[this.first + index]!.route;
    }

    /**
     * A resumed session sends again from the message with the serial: the earlier ones, which the peer received, leave,
     * and every later one is written anew from offset 0 and waits for a new acknowledgement (specs/Network.md#resuming).
     */
    rewind(serial: number): void {
        while (this.count > 0 && this.firstSerial < serial) this.pop();
        this.written = this.offset = 0;
        this.started = false;
    }

    clear(): void {
        this.firstSerial += this.count;
        this.entries = [];
        this.first = this.written = 0;
        this.total = 0;
        this.started = false;
        this.offset = 0;
    }
}

/** @internal The message of a latest route being sent and the newer one waiting in its place. */
export class LatestSlot {
    current = new Uint8Array(0);
    private waiting = new Uint8Array(0);
    hasCurrent = false;
    started = false;
    offset = 0;
    id = 0;
    hasWaiting = false;
    nextId = 0;
    currentMember = false;
    private waitingMember = false;
    /** Whether a message was ever completely sent: id then names the newest one. */
    hasSent = false;
    /**
     * The reliable serial below which every message must be written before the current message starts: the store
     * frames queued before it (specs/Network.md#store-frames).
     */
    barrier = 0;
    private waitingBarrier = 0;
    /** Whether the current buffer still holds the last completely written message, which a resumed session sends again. */
    private resendable = false;

    set(payload: Uint8Array, member = false, barrier = 0): void {
        if (this.hasCurrent && this.started) {
            this.waitingBarrier = barrier;
            this.waiting = payload.slice();
            this.waitingMember = member || (this.hasWaiting && this.waitingMember);
            this.hasWaiting = true;
            return;
        }
        this.current = payload.slice();
        this.resendable = false;
        this.currentMember = member || (this.hasCurrent && !this.started && this.currentMember);
        this.barrier = barrier;
        this.hasCurrent = true;
        this.started = false;
        this.offset = 0;
    }

    complete(): void {
        this.started = false;
        this.offset = 0;
        this.hasSent = true;
        if (this.hasWaiting) {
            [this.current, this.waiting] = [this.waiting, this.current];
            this.currentMember = this.waitingMember;
            this.barrier = this.waitingBarrier;
            this.hasWaiting = false;
            return;
        }
        this.currentMember = this.hasCurrent = false;
        this.resendable = true;
    }

    clear(): void {
        this.hasCurrent = this.hasWaiting = this.started = this.currentMember = this.waitingMember = this.hasSent = this.resendable = false;
        this.offset = 0;
    }

    /**
     * A resumed session (specs/Network.md#resuming): the newest state, sent or not, is sent again in full under a restarted
     * numbering, since the drop may have lost it; no state is a tick member any longer.
     */
    resume(): void {
        if (this.hasWaiting) {
            [this.current, this.waiting] = [this.waiting, this.current];
            this.barrier = this.waitingBarrier;
            this.hasWaiting = false;
            this.hasCurrent = true;
        } else if (this.resendable) this.hasCurrent = true;
        this.started = this.hasSent = this.currentMember = this.waitingMember = this.resendable = false;
        this.offset = this.nextId = this.id = 0;
    }

    /** Drops every message and restarts the numbering, as for a new session. */
    reset(): void {
        this.clear();
        this.nextId = this.id = 0;
    }

    /** Drops the messages not yet started; returns whether a dropped one was a tick member. */
    dropUnstarted(): boolean {
        let member = this.hasWaiting && this.waitingMember;
        this.hasWaiting = this.waitingMember = false;
        if (this.started) return member;
        member ||= this.hasCurrent && this.currentMember;
        if (this.hasCurrent) this.resendable = false;
        this.hasCurrent = this.currentMember = false;
        return member;
    }
}

/** @internal A message being received in fragments. */
export class Reassembly {
    private buffer = new Uint8Array(0);
    active = false;
    channel = 0;
    id = 0;
    total = 0;
    received = 0;
    nextId = 0;

    get message(): Uint8Array {
        return this.buffer.subarray(0, this.received);
    }

    /** Drops a partly received message; a new session also restarts the numbering. */
    reset(numbering: boolean): void {
        this.active = false;
        this.received = 0;
        if (numbering) this.nextId = 0;
    }

    start(channel: number, id: number, total: number): void {
        this.active = true;
        this.channel = channel;
        this.id = id;
        this.total = total;
        this.received = 0;
    }

    append(chunk: Uint8Array): void {
        const needed = this.received + chunk.length;
        if (this.buffer.length < needed) {
            const grown = new Uint8Array(Math.min(this.total, Math.max(needed, this.buffer.length * 2)));
            grown.set(this.buffer.subarray(0, this.received));
            this.buffer = grown;
        }
        this.buffer.set(chunk, this.received);
        this.received = needed;
    }
}

/** @internal The states of one topic in one direction: their numbers and the ring of recent full records. */
export class Topic {
    static readonly maximumStates = 32;
    private readonly records: Uint8Array[] = [];
    private readonly numbers: number[] = [];
    private readonly packets: number[] = [];
    private first = 0;
    private count = 0;
    private held = 0;
    private added = 0;
    private completed = 0;
    /** The number of the next reliable state. */
    next = 0;
    /** The message being encoded or decoded: the mode byte and up to one record. */
    readonly scratch: Uint8Array;
    /** The message of the latest state being sent. */
    message = new Uint8Array(0);

    constructor(readonly schema: GesBoundSchema) {
        this.scratch = new Uint8Array(schema.maxByteCount + 1);
    }

    private slot(index: number): number {
        return (this.first + index) % Topic.maximumStates;
    }

    /** Adds a state; older states leave while the ring would exceed its limits. */
    add(record: Uint8Array, limit: number, number: number): void {
        while (this.count > 0 && (this.count + 1 > Topic.maximumStates || this.held + record.length > limit)) {
            this.held -= this.records[this.first]!.length;
            this.first = (this.first + 1) % Topic.maximumStates;
            this.count--;
        }
        const slot = this.slot(this.count);
        this.records[slot] = record.slice();
        this.numbers[slot] = number;
        this.packets[slot] = -1;
        this.held += record.length;
        this.count++;
        this.added++;
    }

    /** Records the packet that carried the last fragment of the next state; a state no longer held is skipped. */
    markSent(packet: number): void {
        const index = this.completed++;
        const oldest = this.added - this.count;
        if (index >= oldest && index < this.added) this.packets[this.slot(index - oldest)] = packet;
    }

    /** The newest state carried completely by a packet up to the acknowledged one, with its distance, or undefined. */
    base(acknowledged: number, number: number): [number, Uint8Array] | undefined {
        for (let index = this.count - 1; index >= 0; index--) {
            const slot = this.slot(index);
            // -1: not completely sent; -2: confirmed by a resumption.
            const packet = this.packets[slot]!;
            if (packet === -1 || packet > acknowledged) continue;
            return [(number - this.numbers[slot]!) & 0xffff, this.records[slot]!];
        }
        return undefined;
    }

    /**
     * A resumed session (specs/Network.md#resuming): the peer holds every state but the newest unsent ones, which are
     * sent again and confirmed anew; the packets of the previous transport no longer count.
     */
    resume(unsent: number): void {
        for (let index = 0; index < this.count; index++) this.packets[this.slot(index)] = this.count - index <= unsent ? -1 : -2;
        this.completed = this.added - Math.min(unsent, this.added);
    }

    /** Empties the ring and restarts the numbering, as for a new session. */
    reset(): void {
        this.records.length = this.numbers.length = this.packets.length = 0;
        this.first = this.count = this.held = this.added = this.completed = 0;
        this.next = 0;
    }

    find(number: number): Uint8Array | undefined {
        for (let index = this.count - 1; index >= 0; index--) {
            const slot = this.slot(index);
            if (this.numbers[slot] === number) return this.records[slot];
        }
        return undefined;
    }
}
