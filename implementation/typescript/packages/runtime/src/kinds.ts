// Copyright 2026 Stephan Schlöpke
// SPDX-License-Identifier: Apache-2.0

/**
 * Portable value kinds with the numeric type kinds of the bytecode (specs/Bytecode.md), the kinds C#'s and Swift's
 * `GesBytecodeTypeKind` give a value. Integer and binary64 Ranges are both `range`; Records are `custom`.
 */
export const GesBytecodeTypeKind = {
    /** Absence of a value. */
    nothing: 0x00,
    /** A Boolean. */
    boolean: 0x02,
    /** A Number with exact Int64 storage. */
    integer: 0x03,
    /** A Number with binary64 storage. */
    float: 0x04,
    /** A Percentage, stored as its binary64 ratio. */
    percentage: 0x05,
    /** A Tag. */
    tag: 0x06,
    /** A Text. */
    text: 0x07,
    /** A Vector. */
    vector: 0x08,
    /** A Point. */
    point: 0x09,
    /** A lazy Range. */
    range: 0x0a,
    /** Immutable Bytes. */
    bytes: 0x0b,
    /** A Handler: a message signature. */
    handler: 0x10,
    /** A Message. */
    message: 0x11,
    /** A handle to an object outside the host. */
    handle: 0x12,
    /** A type value. */
    type: 0x13,
    /** A handler set. */
    handlerSet: 0x14,
    /** A List. */
    list: 0x20,
    /** Dice rolls. */
    dice: 0x21,
    /** A Map. */
    map: 0x22,
    /** A built-in Series. */
    series: 0x31,
    /** An Instant. */
    instant: 0x40,
    /** A DateTime. */
    dateTime: 0x41,
    /** A Date. */
    date: 0x42,
    /** A Time. */
    time: 0x43,
    /** A YearWeek. */
    yearWeek: 0x44,
    /** A YearMonth. */
    yearMonth: 0x45,
    /** A Duration. */
    duration: 0x46,
    /** A Record. */
    custom: 0xff,
} as const;

/** A portable value kind: one of the values of {@link GesBytecodeTypeKind}. */
export type GesBytecodeTypeKind = (typeof GesBytecodeTypeKind)[keyof typeof GesBytecodeTypeKind];

/**
 * The storage kinds of a value: the bytecode type kinds, with binary64 Ranges told apart from integer ones.
 * @internal
 */
export const enum Kind {
    Nothing = 0x00,
    Boolean = 0x02,
    Integer = 0x03,
    Float = 0x04,
    Percentage = 0x05,
    Tag = 0x06,
    Text = 0x07,
    Vector = 0x08,
    Point = 0x09,
    IntegerRange = 0x0a,
    Bytes = 0x0b,
    Handler = 0x10,
    Message = 0x11,
    Handle = 0x12,
    Type = 0x13,
    HandlerSet = 0x14,
    List = 0x20,
    Dice = 0x21,
    Map = 0x22,
    Series = 0x31,
    Instant = 0x40,
    DateTime = 0x41,
    Date = 0x42,
    Time = 0x43,
    YearWeek = 0x44,
    YearMonth = 0x45,
    Duration = 0x46,
    Record = 0xff,
    FloatRange = 0x10a,
}
