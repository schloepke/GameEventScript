// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

import { GesQuantityUnit, quantityNames, unitSymbols } from "./quantity-units.generated.js";

const typeNames: readonly string[] = Object.keys(GesQuantityUnit);

/** Names and spellings of the closed set of quantity units, as C#'s `GesQuantityUnits`. */
export const GesQuantityUnits = {
    /** Whether the unit is a defined unit other than `none`. */
    isNumericUnit(unit: GesQuantityUnit): boolean {
        return unit > 0 && unit < unitSymbols.length;
    },

    /** The canonical symbol, such as `m/s` or `°`; the empty string for `none`. */
    toSuffix(unit: GesQuantityUnit): string {
        return unitSymbols[unit] ?? "";
    },

    /** The portable unit type name, such as `meterPerSecond`; `none` for a unitless value. */
    toTypeName(unit: GesQuantityUnit): string {
        return typeNames[unit] ?? "none";
    },

    /** The unit of a portable type name such as `meterPerSecond`, or undefined for an unknown name. */
    parseTypeName(name: string): GesQuantityUnit | undefined {
        const index = typeNames.indexOf(name);
        return index > 0 ? (index as GesQuantityUnit) : undefined;
    },

    /** The unit of a canonical symbol exactly as formatting writes it, such as `m/s`; the empty string is `none`. */
    parseSymbol(symbol: string): GesQuantityUnit | undefined {
        const index = unitSymbols.indexOf(symbol);
        return index >= 0 ? (index as GesQuantityUnit) : undefined;
    },

    /**
     * The unit of a `:Quantity(...)` spelling: `none`, a symbol, an ASCII spelling such as `m/s^2`, or one of the long
     * names `meter`, `second` and `degree`; undefined for anything else.
     */
    parseQuantityName(name: string): GesQuantityUnit | undefined {
        return Object.prototype.hasOwnProperty.call(quantityNames, name) ? quantityNames[name] : undefined;
    },
};
