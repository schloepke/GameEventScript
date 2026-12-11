// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// Int64 and binary64 rules of specs/Semantics/Numbers.md: exact integer recognition, the canonical number spelling of
// specs/MessageFormat.md#number-writing and the reading of numeric Text without a suffix.

/** The smallest Int64. */
export const int64Min = -(2n ** 63n);
/** The largest Int64. */
export const int64Max = 2n ** 63n - 1n;

/** Whether a bigint lies in the Int64 range. */
export function isInt64(value: bigint): boolean {
    return value >= int64Min && value <= int64Max;
}

/** The exact Int64 of a finite, integral binary64 in [-2^63, 2^63), otherwise undefined. */
export function exactInteger(value: number): bigint | undefined {
    return Number.isInteger(value) && value >= -9223372036854775808 && value < 9223372036854775808 ? BigInt(value) : undefined;
}

/**
 * The canonical spelling of a binary64: the shortest round-trip digits, plain for decimal exponents -4 to 16 and
 * otherwise with one integer digit and `e`; `0` for both zeroes, `Infinity`, `-Infinity` and `NaN`.
 */
export function formatFloat(value: number): string {
    if (value !== value) return "NaN";
    if (value === Infinity) return "Infinity";
    if (value === -Infinity) return "-Infinity";
    if (value === 0) return "0";
    // Number.prototype.toString gives the shortest digits that read back to the same bits, the closest of them.
    let text = String(value < 0 ? -value : value);
    let exponent = 0;
    const marker = text.indexOf("e");
    if (marker >= 0) {
        exponent = +text.slice(marker + 1);
        text = text.slice(0, marker);
    }
    const point = text.indexOf(".");
    let digits = point < 0 ? text : text.slice(0, point) + text.slice(point + 1);
    let position = (point < 0 ? text.length : point) + exponent;
    let start = 0;
    while (digits.charCodeAt(start) === 48) start++;
    position -= start;
    digits = digits.slice(start).replace(/0+$/, "");
    const scientific = position - 1;
    let result: string;
    if (scientific <= -5 || scientific >= 17) {
        result = digits[0] + (digits.length > 1 ? "." + digits.slice(1) : "") + "e" + scientific;
    } else if (position <= 0) {
        result = "0." + "0".repeat(-position) + digits;
    } else if (digits.length <= position) {
        result = digits + "0".repeat(position - digits.length);
    } else {
        result = digits.slice(0, position) + "." + digits.slice(position);
    }
    return value < 0 ? "-" + result : result;
}

/**
 * Reads numeric Text without a unit or percent suffix, as product JSON does: optional ASCII space or tab padding, a
 * signed decimal with single `_` between digits, an optional fraction and exponent, `Infinity`, or a hexadecimal Int64.
 * Returns the exact Int64 when the decimal value is an integer in range, otherwise the correctly rounded binary64, and
 * undefined for anything else, `NaN` included.
 */
export function readNumberText(text: string): bigint | number | undefined {
    const match = /^[ \t]*([+-]?)(?:(Infinity)|0x([0-9A-Fa-f](?:_?[0-9A-Fa-f])*)|(\d(?:_?\d)*)(?:\.(\d(?:_?\d)*))?(?:[eE]([+-]?\d(?:_?\d)*))?)[ \t]*$/.exec(text);
    if (match === null) return undefined;
    const negative = match[1] === "-";
    if (match[2] !== undefined) return negative ? -Infinity : Infinity;
    if (match[3] !== undefined) {
        const magnitude = BigInt("0x" + match[3].replace(/_/g, ""));
        return magnitude > int64Max ? undefined : negative ? -magnitude : magnitude;
    }
    const integer = match[4]!.replace(/_/g, "");
    const fraction = (match[5] ?? "").replace(/_/g, "");
    const exponentText = (match[6] ?? "0").replace(/_/g, "");
    // Exponents beyond any representable magnitude only need their sign; clamp them like the other ports.
    const exponent = exponentText.replace(/^[+-]?0*/, "").length > 15 ? (exponentText[0] === "-" ? -1e15 : 1e15) : +exponentText;
    const digits = (integer + fraction).replace(/^0+/, "");
    const significant = digits.replace(/0+$/, "");
    if (significant.length === 0) return 0n;
    // The decimal value is significant × 10^power.
    const power = exponent - fraction.length + (digits.length - significant.length);
    if (power >= 0 && significant.length + power <= 19) {
        const magnitude = BigInt(significant) * 10n ** BigInt(power);
        if (magnitude <= (negative ? -int64Min : int64Max)) return negative ? -magnitude : magnitude;
    }
    // The platform conversion rounds the decimal once to the nearest binary64, halfway cases to even.
    const result = Number((negative ? "-" : "") + significant + "e" + power);
    return result;
}

const bitsView = new DataView(new ArrayBuffer(8));

/** Mixes the exact bits of a binary64 into a running hash. */
export function floatWords(value: number): [number, number] {
    bitsView.setFloat64(0, value);
    return [bitsView.getInt32(0), bitsView.getInt32(4)];
}
