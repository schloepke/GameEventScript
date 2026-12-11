// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Deflate (RFC 1951) of transfers (specs/Network.md#deflate), an exact port of C# GesNetworkDeflate: the reference
// encoder writes one final block with the fixed Huffman code and greedy LZ77 matches over hash chains, so every port
// produces the same bytes, which the platform's CompressionStream does not promise; it is also asynchronous, while the
// session is synchronous. The decoder accepts every block type and rejects what zlib rejects.

const lengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
const lengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
const distanceBase = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
const distanceExtra = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];
// The order in which a dynamic block lists the lengths of the code length code.
const codeLengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

function reverse(code: number, length: number): number {
    let reversed = 0;
    for (let index = 0; index < length; index++) {
        reversed = (reversed << 1) | (code & 1);
        code >>>= 1;
    }
    return reversed;
}

const window = 32768;
const mask = window - 1;
const maximumChain = 32;
const minimumMatch = 3;
const maximumMatch = 258;

// The bit-reversed fixed codes and their lengths of the literal/length symbols 0-287, and the length symbol (minus 257)
// of each match length 3-258.
let literalCodes: Uint16Array | undefined;
let literalLengths: Uint8Array | undefined;
let lengthSymbols: Uint8Array | undefined;

function tables(): void {
    if (literalCodes !== undefined) return;
    literalCodes = new Uint16Array(288);
    literalLengths = new Uint8Array(288);
    lengthSymbols = new Uint8Array(maximumMatch + 1);
    for (let symbol = 0; symbol < 288; symbol++) {
        let code: number;
        let length: number;
        if (symbol < 144) [code, length] = [0x30 + symbol, 8];
        else if (symbol < 256) [code, length] = [0x190 + symbol - 144, 9];
        else if (symbol < 280) [code, length] = [symbol - 256, 7];
        else [code, length] = [0xc0 + symbol - 280, 8];
        literalCodes[symbol] = reverse(code, length);
        literalLengths[symbol] = length;
    }
    for (let symbol = 0; symbol < 29; symbol++) {
        const end = symbol === 28 ? maximumMatch : lengthBase[symbol + 1]! - 1;
        for (let length = lengthBase[symbol]!; length <= end; length++) lengthSymbols[length] = symbol;
    }
}

// Packs bits from the least significant end and stops writing once the output is full.
class BitWriter {
    private bits = 0;
    private count = 0;
    private position = 0;
    overflow = false;

    constructor(private readonly output: Uint8Array) {}

    write(value: number, length: number): void {
        this.bits |= value << this.count;
        this.count += length;
        while (this.count >= 8) {
            this.put(this.bits & 0xff);
            this.bits >>>= 8;
            this.count -= 8;
        }
    }

    finish(): number {
        if (this.count > 0) this.put(this.bits & 0xff);
        this.bits = 0;
        this.count = 0;
        return this.overflow ? -1 : this.position;
    }

    private put(value: number): void {
        if (this.position === this.output.length) {
            this.overflow = true;
            return;
        }
        this.output[this.position++] = value;
    }
}

/** @internal The reference Deflate encoder; the chain arrays are reused. */
export class GesNetworkDeflater {
    private readonly head = new Int32Array(window);
    private readonly previous = new Int32Array(window);

    /** Compresses the data into the output; the length written, or -1 when the stream does not fit the output. */
    compress(data: Uint8Array, output: Uint8Array): number {
        tables();
        this.head.fill(-1);
        const writer = new BitWriter(output);
        writer.write(1, 1);
        writer.write(1, 2);
        let position = 0;
        while (position < data.length && !writer.overflow) {
            let best = 0;
            let distance = 0;
            if (position + minimumMatch <= data.length) {
                const limit = Math.min(maximumMatch, data.length - position);
                let candidate = this.head[hash(data, position)]!;
                for (let chain = 0; candidate >= 0 && chain < maximumChain; chain++) {
                    const gap = position - candidate;
                    if (gap > window) break;
                    let length = 0;
                    while (length < limit && data[candidate + length] === data[position + length]) length++;
                    if (length > best) {
                        best = length;
                        distance = gap;
                        if (length === limit) break;
                    }
                    candidate = this.previous[candidate & mask]!;
                }
            }
            if (best >= minimumMatch) {
                writeMatch(writer, best, distance);
                const end = position + best;
                for (; position < end; position++) this.insert(data, position);
            } else {
                const literal = data[position]!;
                writer.write(literalCodes![literal]!, literalLengths![literal]!);
                this.insert(data, position);
                position++;
            }
        }
        writer.write(literalCodes![256]!, literalLengths![256]!);
        return writer.finish();
    }

    private insert(data: Uint8Array, position: number): void {
        if (position + minimumMatch > data.length) return;
        const key = hash(data, position);
        this.previous[position & mask] = this.head[key]!;
        this.head[key] = position;
    }
}

function hash(data: Uint8Array, position: number): number {
    return ((data[position]! << 10) ^ (data[position + 1]! << 5) ^ data[position + 2]!) & mask;
}

function writeMatch(writer: BitWriter, length: number, distance: number): void {
    const symbol = lengthSymbols![length]!;
    writer.write(literalCodes![257 + symbol]!, literalLengths![257 + symbol]!);
    writer.write(length - lengthBase[symbol]!, lengthExtra[symbol]!);
    let code = 0;
    while (code < 29 && distanceBase[code + 1]! <= distance) code++;
    writer.write(reverse(code, 5), 5);
    writer.write(distance - distanceBase[code]!, distanceExtra[code]!);
}

// Reads bits from the least significant end of each byte.
class BitReader {
    private position = 0;
    private bits = 0;
    private count = 0;

    constructor(private readonly input: Uint8Array) {}

    // The bytes read so far, not counting whole bytes still buffered.
    get consumed(): number {
        return this.position - (this.count >> 3);
    }

    // Reads up to 16 bits; -1 when the stream ends first.
    read(length: number): number {
        if (length === 0) return 0;
        this.fill(length);
        if (this.count < length) return -1;
        const value = this.bits & ((1 << length) - 1);
        this.bits >>>= length;
        this.count -= length;
        return value;
    }

    decode(table: Uint16Array, tableBits: number): number {
        if (tableBits === 0) return -1;
        this.fill(tableBits);
        const entry = table[this.bits & ((1 << tableBits) - 1)]!;
        const length = entry & 15;
        if (length === 0 || length > this.count) return -1;
        this.bits >>>= length;
        this.count -= length;
        return entry >> 4;
    }

    // Drops the bits up to the next byte boundary and returns buffered whole bytes to the input.
    align(): void {
        this.position -= this.count >> 3;
        this.bits = 0;
        this.count = 0;
    }

    copyBytes(target: Uint8Array): boolean {
        if (target.length > this.input.length - this.position) return false;
        target.set(this.input.subarray(this.position, this.position + target.length));
        this.position += target.length;
        return true;
    }

    private fill(length: number): void {
        while (this.count < length && this.position < this.input.length) {
            this.bits |= this.input[this.position++]! << this.count;
            this.count += 8;
        }
    }
}

const maximumBits = 15;

/** @internal A Deflate decoder for all block types; it accepts a stream only when it fills the output exactly. */
export class GesNetworkInflater {
    private readonly literals = new Uint16Array(1 << maximumBits);
    private readonly distances = new Uint16Array(1 << maximumBits);
    private readonly codes = new Uint16Array(1 << 7);
    private readonly lengths = new Uint8Array(286 + 30);
    private readonly codeLengths = new Uint8Array(19);
    private readonly counts = new Int32Array(maximumBits + 1);
    private readonly next = new Int32Array(maximumBits + 1);

    /** Decodes the stream into the output; true when it is valid and yields exactly the output's length. */
    inflate(input: Uint8Array, output: Uint8Array): boolean {
        const bits = new BitReader(input);
        const written = { count: 0 };
        for (;;) {
            const final = bits.read(1);
            const type = bits.read(2);
            if (final < 0 || type < 0) return false;
            if (type === 0) {
                if (!stored(bits, output, written)) return false;
            } else if (type === 1) {
                const fixed = this.fixed();
                if (fixed === undefined || !this.codesOf(bits, output, written, fixed[0], fixed[1])) return false;
            } else if (type === 2) {
                const dynamic = this.dynamic(bits);
                if (dynamic === undefined || !this.codesOf(bits, output, written, dynamic[0], dynamic[1])) return false;
            } else {
                return false;
            }
            if (final === 1) return written.count === output.length && bits.consumed === input.length;
        }
    }

    private fixed(): [number, number] | undefined {
        const lengths = this.lengths;
        lengths.fill(8, 0, 144);
        lengths.fill(9, 144, 256);
        lengths.fill(7, 256, 280);
        lengths.fill(8, 280, 288);
        const literalBits = this.build(lengths.subarray(0, 288), this.literals, false);
        // The fixed distance code has 32 codes; the last two are invalid when used.
        lengths.fill(5, 0, 32);
        const distanceBits = this.build(lengths.subarray(0, 32), this.distances, false);
        return literalBits < 0 || distanceBits < 0 ? undefined : [literalBits, distanceBits];
    }

    private dynamic(bits: BitReader): [number, number] | undefined {
        let literalCount = bits.read(5);
        let distanceCount = bits.read(5);
        let codeCount = bits.read(4);
        if (literalCount < 0 || distanceCount < 0 || codeCount < 0) return undefined;
        literalCount += 257;
        distanceCount += 1;
        codeCount += 4;
        if (literalCount > 286 || distanceCount > 30) return undefined;
        this.codeLengths.fill(0);
        for (let index = 0; index < codeCount; index++) {
            const length = bits.read(3);
            if (length < 0) return undefined;
            this.codeLengths[codeLengthOrder[index]!] = length;
        }
        const codeBits = this.build(this.codeLengths, this.codes, true);
        if (codeBits < 0) return undefined;
        const total = literalCount + distanceCount;
        const lengths = this.lengths.subarray(0, total);
        let filled = 0;
        while (filled < total) {
            const symbol = bits.decode(this.codes, codeBits);
            if (symbol < 0) return undefined;
            if (symbol < 16) {
                lengths[filled++] = symbol;
                continue;
            }
            let value = 0;
            let repeat: number;
            if (symbol === 16) {
                if (filled === 0) return undefined;
                value = lengths[filled - 1]!;
                repeat = bits.read(2);
                if (repeat < 0) return undefined;
                repeat += 3;
            } else if (symbol === 17) {
                repeat = bits.read(3);
                if (repeat < 0) return undefined;
                repeat += 3;
            } else {
                repeat = bits.read(7);
                if (repeat < 0) return undefined;
                repeat += 11;
            }
            if (repeat > total - filled) return undefined;
            lengths.fill(value, filled, filled + repeat);
            filled += repeat;
        }
        if (lengths[256] === 0) return undefined;
        const literalBits = this.build(lengths.subarray(0, literalCount), this.literals, false);
        if (literalBits < 0) return undefined;
        const distanceBits = this.build(lengths.subarray(literalCount, total), this.distances, false);
        return distanceBits < 0 ? undefined : [literalBits, distanceBits];
    }

    // Builds a lookup table indexed by the next bits of the stream; each entry holds symbol << 4 | length, 0 marks a code
    // that does not exist. Returns the table's bits, or -1 for over-subscribed lengths and for incomplete ones other than
    // a single code of length 1 in a literal or distance table; an empty table only fails when it is used.
    private build(lengths: Uint8Array, table: Uint16Array, codeLengthCode: boolean): number {
        const counts = this.counts;
        counts.fill(0);
        for (const length of lengths) counts[length]!++;
        counts[0] = 0;
        let tableBits = maximumBits;
        while (tableBits > 0 && counts[tableBits] === 0) tableBits--;
        if (tableBits === 0) return 0;
        let left = 1;
        for (let length = 1; length <= maximumBits; length++) {
            left = (left << 1) - counts[length]!;
            if (left < 0) return -1;
        }
        if (left > 0 && (codeLengthCode || tableBits !== 1)) return -1;
        let code = 0;
        for (let length = 1; length <= maximumBits; length++) {
            code = (code + counts[length - 1]!) << 1;
            this.next[length] = code;
        }
        const size = 1 << tableBits;
        table.fill(0, 0, size);
        for (let symbol = 0; symbol < lengths.length; symbol++) {
            const length = lengths[symbol]!;
            if (length === 0) continue;
            const start = reverse(this.next[length]!++, length);
            const entry = (symbol << 4) | length;
            for (let index = start; index < size; index += 1 << length) table[index] = entry;
        }
        return tableBits;
    }

    private codesOf(bits: BitReader, output: Uint8Array, written: { count: number }, literalBits: number, distanceBits: number): boolean {
        for (;;) {
            let symbol = bits.decode(this.literals, literalBits);
            if (symbol < 0) return false;
            if (symbol < 256) {
                if (written.count === output.length) return false;
                output[written.count++] = symbol;
                continue;
            }
            if (symbol === 256) return true;
            symbol -= 257;
            if (symbol >= 29) return false;
            let extra = bits.read(lengthExtra[symbol]!);
            if (extra < 0) return false;
            const length = lengthBase[symbol]! + extra;
            const code = bits.decode(this.distances, distanceBits);
            if (code < 0 || code >= 30) return false;
            extra = bits.read(distanceExtra[code]!);
            if (extra < 0) return false;
            const distance = distanceBase[code]! + extra;
            if (distance > written.count || length > output.length - written.count) return false;
            for (let index = 0; index < length; index++, written.count++) output[written.count] = output[written.count - distance]!;
        }
    }
}

function stored(bits: BitReader, output: Uint8Array, written: { count: number }): boolean {
    bits.align();
    const length = bits.read(16);
    const complement = bits.read(16);
    if (length < 0 || complement < 0 || (length ^ 0xffff) !== complement) return false;
    if (length > output.length - written.count) return false;
    if (!bits.copyBytes(output.subarray(written.count, written.count + length))) return false;
    written.count += length;
    return true;
}
