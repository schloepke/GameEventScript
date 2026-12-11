// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import { GesApiError } from "./errors.js";
import { GesQuantityUnit } from "./quantity-units.generated.js";
import { isUpperName, mixText } from "./text.js";
import { GesQuantityUnits } from "./units.js";

/** The namespace a {@link GesTypeReference} names. */
export type GesTypeReferenceKind = "builtIn" | "custom" | "handle";

const builtInNames = new Set(["Boolean", "Number", "Percentage", "Quantity", "Vector", "Point", "Series", "Range", "Message", "Handler", "HandlerSet", "Tag", "Text", "List", "Map", "Dice", "Bytes", "Type"]);

/** A record, schema or external type name: an upper name that names no built-in type and no form such as `Record`. */
function isCustomName(name: string): boolean {
    return isUpperName(name) && !builtInNames.has(name) && name !== "Nothing" && name !== "Record";
}

/**
 * An immutable reference to a type, the content of a `:Type` value: `:Number`, `:Quantity(m)`, `:Unit`, `@Drone` or
 * `@Drone(:DroneView)`. Two references are equal when their canonical texts are equal.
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

    private constructor(kind: GesTypeReferenceKind, name: string, unit: GesQuantityUnit, projection: string | undefined) {
        this.kind = kind;
        this.name = name;
        this.unit = unit;
        this.projection = projection;
        this.text =
            kind === "handle"
                ? "@" + name + (projection === undefined ? "" : "(:" + projection + ")")
                : ":" + name + (name === "Quantity" ? "(" + GesQuantityUnits.toSuffix(unit) + ")" : "");
    }

    /**
     * Reads a type reference. Built-in names are case-sensitive; a quantity accepts every unit spelling of
     * `:Quantity(unit)`, and `:Quantity(none)` reads as `:Number`. The text contains no whitespace.
     * @throws {@link GesApiError} for text that is no type reference.
     */
    static parse(text: string): GesTypeReference {
        const reference = GesTypeReference.read(text);
        if (reference === undefined) throw new GesApiError("A type reference is ':Name', ':Quantity(unit)', '@Name' or '@Name(:Projection)'.");
        return reference;
    }

    /** @internal Reads a complete reference, or undefined. */
    static read(text: string): GesTypeReference | undefined {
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
