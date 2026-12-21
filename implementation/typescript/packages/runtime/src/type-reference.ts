// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import { GesApiError } from "./errors.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import { isUpperName, mixText } from "./text.js";
import { GesQuantityUnits } from "./units.js";

/** The namespace a {@link GesTypeReference} names. */
export type GesTypeReferenceKind = "builtIn" | "custom" | "handle" | "list";

const builtInNames = new Set(["Boolean", "Number", "Percentage", "Quantity", "Vector", "Point", "Series", "Range", "Message", "Handler", "HandlerSet", "Tag", "Text", "List", "Map", "Dice", "Bytes", "Type"]);

/** A record, schema or external type name: an upper name that names no built-in type and no form such as `Record`. */
function isCustomName(name: string): boolean {
    return isUpperName(name) && !builtInNames.has(name) && name !== "Nothing" && name !== "Record";
}

/** List types nest at most as deep as a schema's List types. */
const maximumListNesting = 32;

/**
 * An immutable reference to a type, the content of a `:Type` value: `:Number`, `:Quantity(m)`, `:Unit`, `@Drone`,
 * `@Drone(:DroneView)`, or a List type that documents and `parse` read, such as `:List(:Actor) max 3`. Two references are
 * equal when their canonical texts are equal.
 */
export class GesTypeReference {
    /** The namespace the reference names. */
    readonly kind: GesTypeReferenceKind;
    /** The type name without its `:` or `@`, such as `Number`, `Quantity`, `Unit` or `Drone`. */
    readonly name: string;
    /** The unit of a `:Quantity(unit)` reference; `none` otherwise, since `:Quantity(none)` is `:Number`. */
    readonly unit: GesQuantityUnit;
    /** The projection of a projected handle type, such as `DroneView` for `@Drone(:DroneView)`, otherwise undefined. */
    readonly projection: string | undefined;
    /** The canonical text, which {@link parse} reads back; a quantity writes its canonical unit symbol. */
    readonly text: string;
    /** The element type of a `list` reference, such as `:Actor` for `:List(:Actor) max 3`, otherwise undefined. */
    readonly element: GesTypeReference | undefined;
    /** The bound of a `list` reference, the `n` of `max n` or `exactly n`; undefined without one. */
    readonly max: number | undefined;
    /** Whether a `list` reference is fixed, written `exactly n`: it holds exactly {@link max} elements. */
    readonly isExact: boolean;

    private constructor(kind: GesTypeReferenceKind, name: string, unit: GesQuantityUnit, projection: string | undefined, element?: GesTypeReference, max?: number, exact = false) {
        this.kind = kind;
        this.name = name;
        this.unit = unit;
        this.projection = projection;
        this.element = element;
        this.max = max;
        this.isExact = exact;
        this.text =
            kind === "handle"
                ? "@" + name + (projection === undefined ? "" : "(:" + projection + ")")
                : kind === "list"
                  ? ":List(" + element!.text + ")" + (max === undefined ? "" : (exact ? " exactly " : " max ") + max)
                  : ":" + name + (name === "Quantity" ? "(" + GesQuantityUnits.toSuffix(unit) + ")" : "");
    }

    /**
     * Reads a type reference. Built-in names are case-sensitive; a quantity accepts every unit spelling of
     * `:Quantity(unit)`, and `:Quantity(none)` reads as `:Number`. Only a List type contains whitespace: spaces or tabs
     * inside its parentheses and around `max` or `exactly`, whose bound is a positive decimal integer below 10^12 without a
     * leading zero; List types nest at most 32 deep.
     * @throws {@link GesApiError} for text that is no type reference.
     */
    static parse(text: string): GesTypeReference {
        const reference = GesTypeReference.read(text);
        if (reference === undefined) throw new GesApiError("A type reference is ':Name', ':Quantity(unit)', '@Name', '@Name(:Projection)' or ':List(reference)' with an optional 'max n' or 'exactly n'.");
        return reference;
    }

    /** @internal Reads a complete reference, or undefined. */
    static read(text: string, nesting = 0): GesTypeReference | undefined {
        // A List type: `:List(element)`, then optionally `max n` or `exactly n`, with spaces or tabs between.
        const list = /^:List\([ \t]*(.*?)[ \t]*\)(?:[ \t]+(max|exactly)[ \t]+([1-9][0-9]{0,11}))?$/s.exec(text);
        if (list !== null) {
            const [, inner, bound, count] = list as unknown as [string, string, string | undefined, string | undefined];
            const element = nesting < maximumListNesting ? GesTypeReference.read(inner, nesting + 1) : undefined;
            return element === undefined ? undefined : new GesTypeReference("list", "List", GesQuantityUnit.none, undefined, element, count === undefined ? undefined : Number(count), bound === "exactly");
        }
        const match = /^([:@])([A-Za-z0-9_]+)(?:\((.*)\))?$/s.exec(text);
        if (match === null) return undefined;
        const [, sigil, name, inner] = match as unknown as [string, string, string, string | undefined];
        if (sigil === "@") {
            if (!isUpperName(name)) return undefined;
            if (inner === undefined) return new GesTypeReference("handle", name, GesQuantityUnit.none, undefined);
            const projection = /^:([A-Za-z0-9_]+)$/.exec(inner)?.[1];
            return projection !== undefined && isCustomName(projection) ? new GesTypeReference("handle", name, GesQuantityUnit.none, projection) : undefined;
        }
        if (name === "Quantity") {
            const unit = inner === undefined ? undefined : GesQuantityUnits.parseQuantityName(inner);
            if (unit === undefined) return undefined;
            return unit === GesQuantityUnit.none ? new GesTypeReference("builtIn", "Number", unit, undefined) : new GesTypeReference("builtIn", "Quantity", unit, undefined);
        }
        if (inner !== undefined) return undefined;
        if (builtInNames.has(name)) return new GesTypeReference("builtIn", name, GesQuantityUnit.none, undefined);
        return isCustomName(name) ? new GesTypeReference("custom", name, GesQuantityUnit.none, undefined) : undefined;
    }

    /** Whether both references have the same canonical text. */
    equals(other: GesTypeReference): boolean {
        return this.text === other.text;
    }

    /** A hash of the canonical text, consistent with {@link equals}. */
    hashCode(): number {
        return mixText(0x13, this.text) | 0;
    }

    /** The canonical text. */
    toString(): string {
        return this.text;
    }
}
