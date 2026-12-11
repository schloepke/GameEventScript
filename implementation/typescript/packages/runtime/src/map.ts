// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import type { GesHandle } from "./handle.js";
import { scalarCompare } from "./text.js";
import type { GesValue } from "./value.js";

/**
 * An immutable Map or Record body: Text keys in ascending Unicode scalar order with last-entry-wins duplicates, then
 * handle keys in handle order. Indexes run over both; a handle key's {@link key} is its text form.
 */
export class GesValueMap implements Iterable<[string, GesValue]> {
    private readonly keys: readonly string[];
    private readonly values: readonly GesValue[];
    private readonly handles: readonly GesHandle[];

    /** @internal Trusted canonical storage: unique Text keys in scalar order, then unique handles in handle order. */
    constructor(keys: readonly string[], values: readonly GesValue[], handles: readonly GesHandle[] = []) {
        this.keys = keys;
        this.values = values;
        this.handles = handles;
    }

    /** @internal Sorts Text-keyed entries into canonical order, keeping the last value of a repeated key. */
    static fromEntries(entries: ReadonlyArray<readonly [string, GesValue]>): GesValueMap {
        const order = entries.map((_, index) => index);
        order.sort((a, b) => scalarCompare(entries[a]![0], entries[b]![0]) || a - b);
        const keys: string[] = [];
        const values: GesValue[] = [];
        for (const index of order) {
            const [key, value] = entries[index]!;
            if (keys.length > 0 && keys[keys.length - 1] === key) values[values.length - 1] = value;
            else {
                keys.push(key);
                values.push(value);
            }
        }
        return new GesValueMap(keys, values);
    }

    /** The number of distinct keys. */
    get length(): number {
        return this.keys.length;
    }

    /** @internal The number of Text keys, which precede the handle keys. */
    get textCount(): number {
        return this.keys.length - this.handles.length;
    }

    /** The value of a Text key or a handle key, or undefined when the key is absent. */
    get(key: string | GesHandle): GesValue | undefined {
        const index = this.indexOf(key);
        return index < 0 ? undefined : this.values[index];
    }

    /** Whether the map holds the Text or handle key. */
    containsKey(key: string | GesHandle): boolean {
        return this.indexOf(key) >= 0;
    }

    /** The handle key at an index, or undefined for a Text key. */
    handleKey(index: number): GesHandle | undefined {
        const handle = index - this.textCount;
        return handle >= 0 ? this.handles[handle] : undefined;
    }

    /** The key at an index: a Text key, or the text form of a handle key. */
    key(index: number): string {
        return this.keys[index]!;
    }

    /** The value at an index. */
    value(index: number): GesValue {
        return this.values[index]!;
    }

    /** Iterates `[key, value]` pairs in canonical order. */
    *[Symbol.iterator](): Iterator<[string, GesValue]> {
        for (let i = 0; i < this.keys.length; i++) yield [this.keys[i]!, this.values[i]!];
    }

    /** Maps are equal with the same Text keys, handle keys and values in canonical order. */
    equals(other: GesValueMap): boolean {
        if (this === other) return true;
        if (this.keys.length !== other.keys.length || this.handles.length !== other.handles.length) return false;
        const texts = this.textCount;
        for (let i = 0; i < texts; i++) if (this.keys[i] !== other.keys[i]) return false;
        for (let i = 0; i < this.handles.length; i++) if (!this.handles[i]!.equals(other.handles[i]!)) return false;
        for (let i = 0; i < this.values.length; i++) if (!this.values[i]!.equals(other.values[i]!)) return false;
        return true;
    }

    private indexOf(key: string | GesHandle): number {
        if (typeof key !== "string") {
            const index = this.handles.findIndex((handle) => handle.equals(key));
            return index < 0 ? -1 : this.textCount + index;
        }
        let low = 0;
        let high = this.textCount - 1;
        while (low <= high) {
            const middle = (low + high) >> 1;
            const order = scalarCompare(this.keys[middle]!, key);
            if (order === 0) return middle;
            if (order < 0) low = middle + 1;
            else high = middle - 1;
        }
        return -1;
    }
}
