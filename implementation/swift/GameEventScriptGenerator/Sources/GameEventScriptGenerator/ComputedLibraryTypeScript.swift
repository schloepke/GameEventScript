// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

// The helpers of computed fields in TypeScript: the rules of the C# and Swift templates in one exported class. TypeScript has
// no overloads, so a helper of the dynamic form that shares its name with a binary64 one carries the suffix `Value`, and the
// exact values are the exported class `<Helper>Value`, which precedes the helper that creates them. Int64 values are bigints.
// Generated code never names the global Math, which a record of that name would hide; the helper reaches it through
// globalThis. An operand that the helper evaluates only when it chooses it is a function.
extension GesComputedLibrary {
    static func writeTypeScript(_ code: inout GesSchemaPlanner.Code, _ helper: String, _ values: Bool, _ math: Bool, _ spatial: Bool, _ integers: Bool, _ gesValues: Bool = false, temporal: Bool = false) {
        var text = ""
        if values { text += typeScriptValue + "\n" }
        text += typeScriptHead
        text += typeScriptStatic
        if math { text += "\n" + typeScriptMath }
        if values { text += "\n" + typeScriptValues }
        if values && integers { text += "\n" + typeScriptIntegerValues }
        if values && math { text += "\n" + typeScriptMathValues }
        if spatial { text += "\n" + typeScriptSpatial }
        if values && gesValues { text += "\n" + typeScriptGesValues }
        if values && temporal { text += "\n" + typeScriptTemporal }
        text += "}"
        for line in GesComputedEmitter.replace(text, "@HELPER@", helper).split(separator: "\n", omittingEmptySubsequences: false) { code.line(String(line)) }
    }

    private static let typeScriptValue = #"""
        /** A GES scalar of a computed field, as the virtual machine holds it. */
        export class @HELPER@Value {
            /** The kind: 0 nothing, 1 an Int64, 2 a binary64, 3 a percentage ratio, 4 false, 5 true. */
            readonly kind: number;
            /** The Int64 of kind 1. */
            readonly whole: bigint;
            /** The binary64 of kind 2 and the ratio of kind 3. */
            readonly number: number;

            /** Creates a value of a kind. */
            constructor(kind: number, whole: bigint, number: number) {
                this.kind = kind;
                this.whole = whole;
                this.number = number;
            }

            /** The number as binary64. */
            get numeric(): number {
                return this.kind === 1 ? Number(this.whole) : this.number;
            }
        }

        """#

    private static let typeScriptIntegerValues = #"""
            /** The integer of an integer field, held within Int64 where a record holds values outside their ranges. */
            static wholeNumber(value: @HELPER@Value): bigint {
                if (value.kind === 1) return value.whole;
                const number = @HELPER@.math.trunc(value.number);
                return number >= 9223372036854775808 ? @HELPER@.maximum : number < -9223372036854775808 ? @HELPER@.minimum : BigInt(number);
            }

            /** The integer of an optional integer field, absent where the expression gives nothing. */
            static optionalWholeNumber(value: @HELPER@Value): bigint | undefined {
                return value.kind === 0 ? undefined : @HELPER@.wholeNumber(value);
            }

        """#

    private static let typeScriptHead = #"""
        /** The rules of computed fields that plain binary64 and Boolean code does not have. */
        export class @HELPER@ {
            private static readonly math = globalThis.Math;

        """#

    private static let typeScriptStatic = #"""
            /** GES has no negative zero. */
            static positiveZero(value: number): number {
                return value === 0 ? 0 : value;
            }

            /** The number of an optional field, absent where the expression gives nothing. */
            static optional(value: number): number | undefined {
                return Number.isNaN(value) ? undefined : value === 0 ? 0 : value;
            }

            /** The ratio of a Percentage field, NaN where the ratio is not finite, which is no percentage. */
            static ratio(value: number): number {
                return value === Infinity || value === -Infinity ? NaN : value === 0 ? 0 : value;
            }

            /** The ratio of an optional Percentage field, absent where the expression gives nothing or no finite ratio. */
            static optionalRatio(value: number): number | undefined {
                return Number.isNaN(value) || value === Infinity || value === -Infinity ? undefined : value === 0 ? 0 : value;
            }

            static addPercentage(value: number, ratio: number): number {
                return value + value * ratio;
            }

            static subtractPercentage(value: number, ratio: number): number {
                return value - value * ratio;
            }

            /** The smaller of two numbers, the left one on a tie, and nothing where either is. */
            static min(a: number, b: number): number {
                return Number.isNaN(a) || Number.isNaN(b) ? NaN : b < a ? b : a;
            }

            /** The larger of two numbers, the left one on a tie, and nothing where either is. */
            static max(a: number, b: number): number {
                return Number.isNaN(a) || Number.isNaN(b) ? NaN : b > a ? b : a;
            }

            static clamp(value: number, first: number, second: number): number {
                if (Number.isNaN(value) || Number.isNaN(first) || Number.isNaN(second)) return NaN;
                const lower = first <= second ? first : second;
                const upper = first <= second ? second : first;
                return value < lower ? lower : value > upper ? upper : value;
            }

            /** A number, or the fallback where it is nothing. */
            static otherwise(value: number, fallback: () => number): number {
                return Number.isNaN(value) ? fallback() : value;
            }

            /** The magnitude of a number. */
            static abs(value: number): number {
                return @HELPER@.math.abs(value);
            }

            /** Three-valued not: nothing stays nothing. */
            static not(value: boolean | undefined): boolean | undefined {
                return value === undefined ? undefined : !value;
            }

            private static whole(value: number): boolean {
                return value >= -9223372036854775808 && value < 9223372036854775808 && value === @HELPER@.math.trunc(value);
            }

            private static ordered(value: number): bigint {
                const bits = GesWireRules.binary64Bits(value);
                return (bits & 0x8000000000000000n) !== 0n ? bits ^ 0xffffffffffffffffn : bits | 0x8000000000000000n;
            }

            private static close(left: number, right: number): boolean {
                if (Number.isNaN(left) || Number.isNaN(right)) return false;
                if (!Number.isFinite(left) || !Number.isFinite(right)) return left === right;
                if (left === right) return true;
                const a = @HELPER@.ordered(left);
                const b = @HELPER@.ordered(right);
                return (a >= b ? a - b : b - a) <= 2n;
            }

            /** Whole numbers are equal when they are the same, others within two units in the last place; nothing is unequal. */
            static equal(a: number, b: number): boolean {
                return @HELPER@.whole(a) && @HELPER@.whole(b) ? a === b : @HELPER@.close(a, b);
            }

            static equalOrNothing(a: number, b: number): boolean | undefined {
                return Number.isNaN(a) || Number.isNaN(b) ? undefined : @HELPER@.equal(a, b);
            }

            /** Percentages are equal within two units in the last place of their ratios. */
            static equalRatios(a: number, b: number): boolean {
                return @HELPER@.close(a, b);
            }

            static equalRatiosOrNothing(a: number, b: number): boolean | undefined {
                return Number.isNaN(a) || Number.isNaN(b) ? undefined : @HELPER@.close(a, b);
            }

            static lessOrNothing(a: number, b: number): boolean | undefined {
                return Number.isNaN(a) || Number.isNaN(b) ? undefined : a < b;
            }

            static lessOrEqualOrNothing(a: number, b: number): boolean | undefined {
                return Number.isNaN(a) || Number.isNaN(b) ? undefined : a <= b;
            }

            static greaterOrNothing(a: number, b: number): boolean | undefined {
                return Number.isNaN(a) || Number.isNaN(b) ? undefined : a > b;
            }

            static greaterOrEqualOrNothing(a: number, b: number): boolean | undefined {
                return Number.isNaN(a) || Number.isNaN(b) ? undefined : a >= b;
            }

            /** Whether two Booleans are equal, nothing where either is. */
            static same(a: boolean | undefined, b: boolean | undefined): boolean | undefined {
                return a === undefined || b === undefined ? undefined : a === b;
            }

            /** Three-valued and: false wins over nothing. */
            static and(a: boolean | undefined, b: () => boolean | undefined): boolean | undefined {
                if (a === false) return false;
                const second = b();
                return second === false ? false : a === true && second === true ? true : undefined;
            }

            /** Three-valued or: true wins over nothing. */
            static or(a: boolean | undefined, b: () => boolean | undefined): boolean | undefined {
                if (a === true) return true;
                const second = b();
                return second === true ? true : a === false && second === false ? false : undefined;
            }

        """#

    private static let typeScriptMath = #"""
            /** A power, nothing where either operand is: the platform's pow, and the correctly rounded square root for the exponent 0.5. */
            static power(a: number, b: number): number {
                if (Number.isNaN(a) || Number.isNaN(b)) return NaN;
                if (b === 0.5) return @HELPER@.squareRoot(a);
                // The C library gives 1 for ±1 to an infinite power, ECMAScript NaN.
                if ((a === 1 || a === -1) && !Number.isFinite(b)) return 1;
                return @HELPER@.math.pow(a, b);
            }

            /** The correctly rounded square root, and infinity for negative infinity, as the power with the exponent 0.5 gives. */
            static squareRoot(value: number): number {
                return value === -Infinity ? Infinity : @HELPER@.math.sqrt(value);
            }

            /** The power with the exponent 1/3 that a cube root is; a negative number has none. */
            static cubeRoot(value: number): number {
                return @HELPER@.math.pow(value, 1 / 3);
            }

            static sine(radians: number): number {
                return @HELPER@.math.sin(radians);
            }

            static cosine(radians: number): number {
                return @HELPER@.math.cos(radians);
            }

            static tangent(radians: number): number {
                return @HELPER@.math.tan(radians);
            }

            static arcsine(value: number): number {
                return @HELPER@.math.asin(value);
            }

            static arccosine(value: number): number {
                return @HELPER@.math.acos(value);
            }

            /** The arctangent of a value, or with two the angle of the direction (x, y) in radians, 0 for (0, 0). */
            static arctangent(y: number, x?: number): number {
                if (x === undefined) return @HELPER@.math.atan(y);
                return y === 0 && x === 0 ? 0 : @HELPER@.math.atan2(y, x);
            }

            static hypotenuse(a: number, b: number, c?: number): number {
                return @HELPER@.math.sqrt(c === undefined ? a * a + b * b : a * a + b * b + c * c);
            }

            static exponential(value: number): number {
                return @HELPER@.math.exp(value);
            }

            static logarithm(value: number): number {
                return @HELPER@.math.log(value);
            }

            static floor(value: number): number {
                return @HELPER@.math.floor(value);
            }

            static ceiling(value: number): number {
                return @HELPER@.math.ceil(value);
            }

            static truncate(value: number): number {
                return @HELPER@.math.trunc(value);
            }

            /** Rounds to the nearest integer and a half to the even one. */
            static roundHalfEven(value: number): number {
                const rounded = @HELPER@.math.round(value);
                return rounded - value === 0.5 && rounded % 2 !== 0 ? rounded - 1 : rounded;
            }

            /** Rounds to the nearest integer and a half away from zero. */
            static roundHalfUp(value: number): number {
                return value < 0 ? -@HELPER@.math.round(-value) : @HELPER@.math.round(value);
            }

            /** Rounds to the nearest integer and a half toward zero. */
            static roundHalfDown(value: number): number {
                const absolute = @HELPER@.math.abs(value);
                const floor = @HELPER@.math.floor(absolute);
                const rounded = absolute - floor > 0.5 ? floor + 1 : floor;
                return value < 0 ? -rounded : rounded;
            }

            /** Degrees in radians, NaN for an infinite angle. */
            static radians(degrees: number): number {
                return degrees === Infinity || degrees === -Infinity ? NaN : (degrees / 180) * @HELPER@.math.PI;
            }

            /** Radians in degrees, NaN for an infinite angle. */
            static degrees(radians: number): number {
                return radians === Infinity || radians === -Infinity ? NaN : (radians / @HELPER@.math.PI) * 180;
            }

        """#

    private static let typeScriptGesValues = #"""
            /** The GES value of an exact value, with the unit of its field. */
            static gesValue(value: @HELPER@Value, unit: GesQuantityUnit): GesValue {
                switch (value.kind) {
                    case 1:
                        return GesValue.integer(value.whole, unit);
                    case 2:
                        return GesValue.float(value.number, unit);
                    case 3:
                        return GesValue.percentage(value.number);
                    case 4:
                    case 5:
                        return GesValue.boolean(value.kind === 5);
                    default:
                        return GesValue.nothing;
                }
            }

        """#

    private static let typeScriptValues = #"""
            static readonly nothing = new @HELPER@Value(0, 0n, 0);

            private static readonly minimum = -9223372036854775808n;

            private static readonly maximum = 9223372036854775807n;

            static integer(value: bigint): @HELPER@Value {
                return new @HELPER@Value(1, value, 0);
            }

            static float(value: number): @HELPER@Value {
                if (Number.isNaN(value)) return @HELPER@.nothing;
                if (Number.isFinite(value) && value >= -9223372036854775808 && value < 9223372036854775808 && value === @HELPER@.math.trunc(value)) {
                    return @HELPER@.integer(BigInt(value));
                }
                return new @HELPER@Value(2, 0n, value);
            }

            static percentage(ratio: number): @HELPER@Value {
                if (Number.isNaN(ratio)) return @HELPER@.nothing;
                const canonical = ratio === 0 ? 0 : ratio;
                return new @HELPER@Value(Number.isFinite(canonical) ? 3 : 2, 0n, canonical);
            }

            static boolean(value: boolean): @HELPER@Value {
                return new @HELPER@Value(value ? 5 : 4, 0n, 0);
            }

            /** The value of a field or property: an integer, a number, a Boolean or an exact value, nothing where it is absent. */
            static read(value: number | bigint | boolean | @HELPER@Value | undefined): @HELPER@Value {
                if (value === undefined) return @HELPER@.nothing;
                if (typeof value === "number") return @HELPER@.float(value);
                if (typeof value === "bigint") return @HELPER@.integer(value);
                if (typeof value === "boolean") return @HELPER@.boolean(value);
                return value;
            }

            static readPercentage(value: number | undefined): @HELPER@Value {
                return value === undefined ? @HELPER@.nothing : @HELPER@.percentage(value);
            }

            /** An Int64 result, undefined where it overflows. */
            private static exact(value: bigint): bigint | undefined {
                return value < @HELPER@.minimum || value > @HELPER@.maximum ? undefined : value;
            }

            static add(a: @HELPER@Value, b: @HELPER@Value, sameUnit: boolean, percentage: boolean): @HELPER@Value {
                return @HELPER@.sum(a, b, sameUnit, percentage, false);
            }

            static subtract(a: @HELPER@Value, b: @HELPER@Value, sameUnit: boolean, percentage: boolean): @HELPER@Value {
                return @HELPER@.sum(a, b, sameUnit, percentage, true);
            }

            private static sum(a: @HELPER@Value, b: @HELPER@Value, sameUnit: boolean, percent: boolean, subtract: boolean): @HELPER@Value {
                if (a.kind === 0 || b.kind === 0) return @HELPER@.nothing;
                if (a.kind === 1 && b.kind === 1) {
                    if (!sameUnit) return @HELPER@.nothing;
                    const exact = @HELPER@.exact(subtract ? a.whole - b.whole : a.whole + b.whole);
                    if (exact !== undefined) return @HELPER@.integer(exact);
                    return @HELPER@.float(subtract ? Number(a.whole) - Number(b.whole) : Number(a.whole) + Number(b.whole));
                }
                const left = a.kind === 1 || a.kind === 2;
                const right = b.kind === 1 || b.kind === 2;
                if (left && right) return sameUnit ? @HELPER@.float(subtract ? a.numeric - b.numeric : a.numeric + b.numeric) : @HELPER@.nothing;
                if (left && b.kind === 3) {
                    if (!percent) return @HELPER@.nothing;
                    const x = a.numeric;
                    return @HELPER@.float(subtract ? x - x * b.number : x + x * b.number);
                }
                return a.kind === 3 && b.kind === 3 ? @HELPER@.percentage(subtract ? a.number - b.number : a.number + b.number) : @HELPER@.nothing;
            }

            static multiply(a: @HELPER@Value, b: @HELPER@Value, product: boolean, leftPercentage: boolean, rightPercentage: boolean): @HELPER@Value {
                if (a.kind === 0 || b.kind === 0) return @HELPER@.nothing;
                if (a.kind === 1 && b.kind === 1) {
                    if (!product) return @HELPER@.nothing;
                    const exact = @HELPER@.exact(a.whole * b.whole);
                    return exact !== undefined ? @HELPER@.integer(exact) : @HELPER@.float(Number(a.whole) * Number(b.whole));
                }
                const left = a.kind === 1 || a.kind === 2;
                const right = b.kind === 1 || b.kind === 2;
                if (left && right) return product ? @HELPER@.float(a.numeric * b.numeric) : @HELPER@.nothing;
                if (left && b.kind === 3) return leftPercentage ? @HELPER@.float(a.numeric * b.number) : @HELPER@.nothing;
                if (a.kind === 3 && b.kind === 3) return @HELPER@.percentage(a.number * b.number);
                if (a.kind === 3 && right) return rightPercentage ? @HELPER@.float(a.number * b.numeric) : @HELPER@.nothing;
                return @HELPER@.nothing;
            }

            static divide(a: @HELPER@Value, b: @HELPER@Value, quotient: boolean, leftPercentage: boolean, rightUnitless: boolean): @HELPER@Value {
                if (a.kind === 0 || b.kind === 0) return @HELPER@.nothing;
                const left = a.kind === 1 || a.kind === 2;
                const right = b.kind === 1 || b.kind === 2;
                if (left && right) return quotient ? @HELPER@.float(a.numeric / b.numeric) : @HELPER@.nothing;
                if (a.kind === 3 && b.kind === 3) return @HELPER@.float(a.number / b.number);
                if (a.kind === 3 && right) return rightUnitless ? @HELPER@.percentage(a.number / b.numeric) : @HELPER@.nothing;
                if (left && b.kind === 3) return leftPercentage ? @HELPER@.float(a.numeric / b.number) : @HELPER@.nothing;
                return @HELPER@.nothing;
            }

            static negate(a: @HELPER@Value): @HELPER@Value {
                switch (a.kind) {
                    case 1:
                        return a.whole === @HELPER@.minimum ? @HELPER@.float(-Number(a.whole)) : @HELPER@.integer(-a.whole);
                    case 2:
                        return @HELPER@.float(-a.number);
                    case 3:
                        return @HELPER@.percentage(-a.number);
                    default:
                        return @HELPER@.nothing;
                }
            }

            static absValue(a: @HELPER@Value): @HELPER@Value {
                switch (a.kind) {
                    case 1:
                        return a.whole === @HELPER@.minimum ? @HELPER@.float(-Number(a.whole)) : @HELPER@.integer(a.whole < 0n ? -a.whole : a.whole);
                    case 2:
                        return @HELPER@.float(@HELPER@.math.abs(a.number));
                    case 3:
                        return @HELPER@.percentage(@HELPER@.math.abs(a.number));
                    default:
                        return @HELPER@.nothing;
                }
            }

            static compare(a: @HELPER@Value, b: @HELPER@Value, sameUnit: boolean, relation: number): @HELPER@Value {
                if (a.kind === 0 || b.kind === 0) return @HELPER@.nothing;
                if (!sameUnit) return @HELPER@.boolean(false);
                if (a.kind === 1 && b.kind === 1) {
                    const x = a.whole;
                    const y = b.whole;
                    return @HELPER@.boolean(relation === 0 ? x < y : relation === 1 ? x <= y : relation === 2 ? x > y : x >= y);
                }
                const x = a.numeric;
                const y = b.numeric;
                return @HELPER@.boolean(relation === 0 ? x < y : relation === 1 ? x <= y : relation === 2 ? x > y : x >= y);
            }

            static equalValue(a: @HELPER@Value, b: @HELPER@Value, sameUnit: boolean, negate: boolean): @HELPER@Value {
                if (a.kind === 0 || b.kind === 0) return @HELPER@.nothing;
                let equal: boolean;
                if (a.kind > 3 || b.kind > 3) equal = a.kind === b.kind;
                else if (a.kind === 1 && b.kind === 1) equal = sameUnit && a.whole === b.whole;
                else equal = sameUnit && @HELPER@.close(a.numeric, b.numeric);
                return @HELPER@.boolean(equal !== negate);
            }

            static notValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 5 ? @HELPER@.boolean(false) : a.kind === 4 ? @HELPER@.boolean(true) : @HELPER@.nothing;
            }

            static andValue(a: @HELPER@Value, b: () => @HELPER@Value): @HELPER@Value {
                if (a.kind === 4) return @HELPER@.boolean(false);
                const second = b();
                if (second.kind === 4) return @HELPER@.boolean(false);
                return a.kind === 5 && second.kind === 5 ? @HELPER@.boolean(true) : @HELPER@.nothing;
            }

            static orValue(a: @HELPER@Value, b: () => @HELPER@Value): @HELPER@Value {
                if (a.kind === 5) return @HELPER@.boolean(true);
                const second = b();
                if (second.kind === 5) return @HELPER@.boolean(true);
                return a.kind === 4 && second.kind === 4 ? @HELPER@.boolean(false) : @HELPER@.nothing;
            }

            static extreme(a: @HELPER@Value, b: @HELPER@Value, sameUnit: boolean, maximum: boolean): @HELPER@Value {
                if (a.kind === 0 || b.kind === 0 || !sameUnit) return @HELPER@.nothing;
                const right =
                    a.kind === 1 && b.kind === 1
                        ? maximum ? b.whole > a.whole : b.whole < a.whole
                        : maximum ? b.numeric > a.numeric : b.numeric < a.numeric;
                return right ? b : a;
            }

            static clampValue(value: @HELPER@Value, first: @HELPER@Value, second: @HELPER@Value, sameUnit: boolean): @HELPER@Value {
                if (value.kind === 0 || first.kind === 0 || second.kind === 0 || !sameUnit) return @HELPER@.nothing;
                if (value.kind === 1 && first.kind === 1 && second.kind === 1) {
                    const low = first.whole <= second.whole ? first.whole : second.whole;
                    const high = first.whole <= second.whole ? second.whole : first.whole;
                    return @HELPER@.integer(value.whole < low ? low : value.whole > high ? high : value.whole);
                }
                const x = value.numeric;
                const a = first.numeric;
                const b = second.numeric;
                const lower = a <= b ? a : b;
                const upper = a <= b ? b : a;
                return @HELPER@.float(x < lower ? lower : x > upper ? upper : x);
            }

            static fallback(value: @HELPER@Value, fallback: () => @HELPER@Value): @HELPER@Value {
                return value.kind === 0 ? fallback() : value;
            }

            static has(value: @HELPER@Value): @HELPER@Value {
                return @HELPER@.boolean(value.kind !== 0);
            }

            static castPercentage(value: @HELPER@Value): @HELPER@Value {
                if (value.kind !== 1 && value.kind !== 2) return value;
                const ratio = value.numeric;
                return Number.isFinite(ratio) ? @HELPER@.percentage(ratio) : @HELPER@.nothing;
            }

            static castBoolean(value: @HELPER@Value): @HELPER@Value {
                return @HELPER@.boolean(value.kind === 5);
            }

            static number(value: @HELPER@Value): number {
                return value.kind === 0 ? NaN : value.numeric;
            }

            static optionalNumber(value: @HELPER@Value): number | undefined {
                return value.kind === 0 ? undefined : value.numeric;
            }

            static isTrue(value: @HELPER@Value): boolean {
                return value.kind === 5;
            }

        """#

    private static let typeScriptMathValues = #"""
            static powerValue(a: @HELPER@Value, b: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 || b.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.power(a.numeric, b.numeric));
            }

            static squareRootValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.squareRoot(a.numeric));
            }

            static cubeRootValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.cubeRoot(a.numeric));
            }

            static sineValue(a: @HELPER@Value, degrees: boolean): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.sine(degrees ? @HELPER@.radians(a.numeric) : a.numeric));
            }

            static cosineValue(a: @HELPER@Value, degrees: boolean): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.cosine(degrees ? @HELPER@.radians(a.numeric) : a.numeric));
            }

            static tangentValue(a: @HELPER@Value, degrees: boolean): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.tangent(degrees ? @HELPER@.radians(a.numeric) : a.numeric));
            }

            static arcsineValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.arcsine(a.numeric));
            }

            static arccosineValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.arccosine(a.numeric));
            }

            static arctangentValue(y: @HELPER@Value, x?: @HELPER@Value): @HELPER@Value {
                if (x === undefined) return y.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.arctangent(y.numeric));
                return y.kind === 0 || x.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.arctangent(y.numeric, x.numeric));
            }

            static hypotenuseValue(a: @HELPER@Value, b: @HELPER@Value, c?: @HELPER@Value): @HELPER@Value {
                if (c === undefined) return a.kind === 0 || b.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.hypotenuse(a.numeric, b.numeric));
                return a.kind === 0 || b.kind === 0 || c.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.hypotenuse(a.numeric, b.numeric, c.numeric));
            }

            static exponentialValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.exponential(a.numeric));
            }

            static logarithmValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.logarithm(a.numeric));
            }

            /** A rounded number is an Int64, saturated at its bounds. */
            private static saturated(value: number): @HELPER@Value {
                return @HELPER@.integer(value >= 9223372036854775808 ? @HELPER@.maximum : value < -9223372036854775808 ? @HELPER@.minimum : BigInt(value));
            }

            static floorValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.saturated(@HELPER@.math.floor(a.numeric));
            }

            static ceilingValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.saturated(@HELPER@.math.ceil(a.numeric));
            }

            static truncateValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.saturated(@HELPER@.math.trunc(a.numeric));
            }

            static roundHalfEvenValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.saturated(@HELPER@.roundHalfEven(a.numeric));
            }

            static roundHalfUpValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.saturated(@HELPER@.roundHalfUp(a.numeric));
            }

            static roundHalfDownValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.saturated(@HELPER@.roundHalfDown(a.numeric));
            }

            static radiansValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.radians(a.numeric));
            }

            static degreesValue(a: @HELPER@Value): @HELPER@Value {
                return a.kind === 0 ? @HELPER@.nothing : @HELPER@.float(@HELPER@.degrees(a.numeric));
            }

        """#

    private static let typeScriptSpatial = #"""
            /** A Vector of three components, nothing where one is nothing or NaN. */
            static vector(x: @HELPER@Value, y: @HELPER@Value, z: @HELPER@Value): GesVector | undefined {
                return x.kind === 0 || y.kind === 0 || z.kind === 0 ? undefined : @HELPER@.makeVector(x.numeric, y.numeric, z.numeric);
            }

            /** A Point of three components, nothing where one is nothing or NaN. */
            static point(x: @HELPER@Value, y: @HELPER@Value, z: @HELPER@Value): GesPoint | undefined {
                return x.kind === 0 || y.kind === 0 || z.kind === 0 ? undefined : @HELPER@.makePoint(x.numeric, y.numeric, z.numeric);
            }

            private static makeVector(x: number, y: number, z: number): GesVector | undefined {
                if (Number.isNaN(x) || Number.isNaN(y) || Number.isNaN(z)) return undefined;
                return new GesVector(@HELPER@.positiveZero(x), @HELPER@.positiveZero(y), @HELPER@.positiveZero(z));
            }

            private static makePoint(x: number, y: number, z: number): GesPoint | undefined {
                if (Number.isNaN(x) || Number.isNaN(y) || Number.isNaN(z)) return undefined;
                return new GesPoint(@HELPER@.positiveZero(x), @HELPER@.positiveZero(y), @HELPER@.positiveZero(z));
            }

            static addVectors(a: GesVector | undefined, b: GesVector | undefined): GesVector | undefined {
                return a === undefined || b === undefined ? undefined : @HELPER@.makeVector(a.x + b.x, a.y + b.y, a.z + b.z);
            }

            static subtractVectors(a: GesVector | undefined, b: GesVector | undefined): GesVector | undefined {
                return a === undefined || b === undefined ? undefined : @HELPER@.makeVector(a.x - b.x, a.y - b.y, a.z - b.z);
            }

            /** A point moved by a vector. */
            static movePoint(point: GesPoint | undefined, by: GesVector | undefined): GesPoint | undefined {
                return point === undefined || by === undefined ? undefined : @HELPER@.makePoint(point.x + by.x, point.y + by.y, point.z + by.z);
            }

            /** A point moved back by a vector. */
            static movePointBack(point: GesPoint | undefined, by: GesVector | undefined): GesPoint | undefined {
                return point === undefined || by === undefined ? undefined : @HELPER@.makePoint(point.x - by.x, point.y - by.y, point.z - by.z);
            }

            /** The vector from the second point to the first. */
            static pointDifference(a: GesPoint | undefined, b: GesPoint | undefined): GesVector | undefined {
                return a === undefined || b === undefined ? undefined : @HELPER@.makeVector(a.x - b.x, a.y - b.y, a.z - b.z);
            }

            /** A vector times a finite number or a percentage's ratio. */
            static scale(vector: GesVector | undefined, scalar: @HELPER@Value): GesVector | undefined {
                if (vector === undefined || scalar.kind === 0) return undefined;
                const s = scalar.numeric;
                return s === Infinity || s === -Infinity ? undefined : @HELPER@.makeVector(vector.x * s, vector.y * s, vector.z * s);
            }

            /** A vector divided by a finite number or percentage ratio other than zero. */
            static scaleDown(vector: GesVector | undefined, scalar: @HELPER@Value): GesVector | undefined {
                if (vector === undefined || scalar.kind === 0) return undefined;
                const s = scalar.numeric;
                return s === Infinity || s === -Infinity || s === 0 ? undefined : @HELPER@.makeVector(vector.x / s, vector.y / s, vector.z / s);
            }

            static negateVector(vector: GesVector | undefined): GesVector | undefined {
                return vector === undefined ? undefined : @HELPER@.makeVector(-vector.x, -vector.y, -vector.z);
            }

            /** The length of a vector: the correctly rounded square root of its summed squares. */
            static vectorLength(vector: GesVector | undefined): @HELPER@Value {
                if (vector === undefined) return @HELPER@.nothing;
                return @HELPER@.float(@HELPER@.math.sqrt(vector.x * vector.x + vector.y * vector.y + vector.z * vector.z));
            }

            /** An axis of a vector or point: 0 x, 1 y, 2 z. */
            static axis(value: GesVector | GesPoint | undefined, axis: number): @HELPER@Value {
                if (value === undefined) return @HELPER@.nothing;
                return @HELPER@.float(axis === 0 ? value.x : axis === 1 ? value.y : value.z);
            }

            /** The box between two corners, which it orders. */
            static box(corner: GesPoint | undefined, opposite: GesPoint | undefined): GesBox | undefined {
                return corner === undefined || opposite === undefined ? undefined : new GesBox(corner, opposite);
            }

            /** The box around a centre with a size. */
            static boxAround(center: GesPoint | undefined, size: GesVector | undefined): GesBox | undefined {
                if (center === undefined || size === undefined) return undefined;
                const x = size.x * 0.5;
                const y = size.y * 0.5;
                const z = size.z * 0.5;
                return new GesBox(new GesPoint(center.x - x, center.y - y, center.z - z), new GesPoint(center.x + x, center.y + y, center.z + z));
            }

            static boxLower(box: GesBox | undefined): GesPoint | undefined {
                return box === undefined ? undefined : @HELPER@.makePoint(box.min.x, box.min.y, box.min.z);
            }

            static boxUpper(box: GesBox | undefined): GesPoint | undefined {
                return box === undefined ? undefined : @HELPER@.makePoint(box.max.x, box.max.y, box.max.z);
            }

            static boxCenter(box: GesBox | undefined): GesPoint | undefined {
                if (box === undefined) return undefined;
                return @HELPER@.makePoint((box.min.x + box.max.x) * 0.5, (box.min.y + box.max.y) * 0.5, (box.min.z + box.max.z) * 0.5);
            }

            static boxSize(box: GesBox | undefined): GesVector | undefined {
                return box === undefined ? undefined : @HELPER@.makeVector(box.max.x - box.min.x, box.max.y - box.min.y, box.max.z - box.min.z);
            }

            /** The disc around a centre, with the radius's magnitude. */
            static disc(center: GesPoint | undefined, radius: @HELPER@Value): GesDisc | undefined {
                return center === undefined || radius.kind === 0 ? undefined : new GesDisc(center, radius.numeric);
            }

            /** The disc around the origin, with the radius's magnitude. */
            static discAround(radius: @HELPER@Value): GesDisc | undefined {
                return radius.kind === 0 ? undefined : new GesDisc(new GesPoint(), radius.numeric);
            }

            static discCenter(disc: GesDisc | undefined): GesPoint | undefined {
                return disc === undefined ? undefined : @HELPER@.makePoint(disc.center.x, disc.center.y, disc.center.z);
            }

            static radius(disc: GesDisc | undefined): @HELPER@Value {
                return disc === undefined ? @HELPER@.nothing : @HELPER@.float(disc.radius);
            }

            /** The polygon of the points in order, nothing where one is. */
            static poly(...points: (GesPoint | undefined)[]): GesPoly | undefined {
                const list: GesPoint[] = [];
                for (const point of points) {
                    if (point === undefined) return undefined;
                    list.push(point);
                }
                return new GesPoly(list);
            }

            static pointCount(poly: GesPoly | undefined): @HELPER@Value {
                return poly === undefined ? @HELPER@.nothing : @HELPER@.integer(BigInt(poly.points.length));
            }

            /** The polygon of a wire record's points, or a polygon as it is. */
            static readPoly(value: readonly GesPoint[] | GesPoly | undefined): GesPoly | undefined {
                return value === undefined || value instanceof GesPoly ? value : new GesPoly(value);
            }

            /** A required Vector, with NaN axes where the expression gives nothing. */
            static requiredVector(vector: GesVector | undefined): GesVector {
                return vector ?? new GesVector(NaN, NaN, NaN);
            }

            /** A required Point, with NaN axes where the expression gives nothing. */
            static requiredPoint(point: GesPoint | undefined): GesPoint {
                return point ?? new GesPoint(NaN, NaN, NaN);
            }

            /** A required Box, with NaN corners where the expression gives nothing. */
            static requiredBox(box: GesBox | undefined): GesBox {
                return box ?? new GesBox(new GesPoint(NaN, NaN, NaN), new GesPoint(NaN, NaN, NaN));
            }

            /** A required Disc, with a NaN centre and radius where the expression gives nothing. */
            static requiredDisc(disc: GesDisc | undefined): GesDisc {
                return disc ?? new GesDisc(new GesPoint(NaN, NaN, NaN), NaN);
            }

            /** A required Poly, without points where the expression gives nothing. */
            static requiredPoly(poly: GesPoly | undefined): GesPoly {
                return poly ?? new GesPoly([]);
            }

        """#

    // Date and time values of computed fields in the dynamic form: the runtime's types, undefined where a value is absent.
    private static let typeScriptTemporal = #"""
            /** The order of two date and time values of one type: 0 less, 1 less or equal, 2 greater, 3 greater or equal; nothing where either is absent. */
            static compareTemporal<T extends { compareTo(other: T): number } | GesDuration>(a: T | undefined, b: T | undefined, relation: number): @HELPER@Value {
                if (a === undefined || b === undefined) return @HELPER@.nothing;
                // An exact Duration, the only one binding lets compare in order, orders by its milliseconds.
                const order = a instanceof GesDuration ? @HELPER@.order(a.milliseconds, (b as GesDuration).milliseconds) : (a as { compareTo(other: T): number }).compareTo(b);
                return @HELPER@.boolean(relation === 0 ? order < 0 : relation === 1 ? order <= 0 : relation === 2 ? order > 0 : order >= 0);
            }

            private static order(a: number, b: number): number {
                return a < b ? -1 : a > b ? 1 : 0;
            }

            /** `=`, or `<>` where negated, of two date and time values of one type; nothing where either is absent. */
            static equalTemporal<T extends { equals(other: unknown): boolean }>(a: T | undefined, b: T | undefined, negate: boolean): @HELPER@Value {
                return a === undefined || b === undefined ? @HELPER@.nothing : @HELPER@.boolean(a.equals(b) !== negate);
            }

            /** A numeric part that a function of the entry point time reads, nothing where the value is absent. */
            static readPart<T>(value: T | undefined, part: (value: T) => number): @HELPER@Value {
                return value === undefined ? @HELPER@.nothing : @HELPER@.float(part(value));
            }

        """#
}
