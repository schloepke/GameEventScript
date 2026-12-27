<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# Date and time semantics

> **Since: 0.7.0**

This document is the normative cross-language contract for the seven date and time types `:Instant`, `:DateTime`,
`:Date`, `:Time`, `:YearWeek`, `:YearMonth` and `:Duration`: their values, text forms, constructors, parts, offsets,
casts, arithmetic and comparison. Computed schema fields read their comparisons and numeric parts as defined here, with
the restrictions of [Schemas](../Schemas.md#computed-date-and-time). Their sort order and hashing belong to [Determinism](Determinism.md#date-and-time-values),
their product JSON to [MessageFormat](../MessageFormat.md#date-and-time-values), their type kinds to
[Bytecode](../Bytecode.md#registers-and-coercion) and their native types to [PublicApi](../PublicApi.md#date-and-time-values).

## Values

Each value is a count in one unit. The types are unitless, cover the years 0001 to 9999 of the proleptic Gregorian
calendar in milliseconds, and have no time zone:

| Type | Count | Range |
|---|---|---|
| `:Instant` | milliseconds since 1970-01-01T00:00Z | −62,135,596,800,000 … 253,402,300,799,999 |
| `:DateTime` | milliseconds since 1970-01-01T00:00, no zone | the same |
| `:Date` | days since 1970-01-01 | −719,162 … 2,932,896 |
| `:Time` | milliseconds since midnight | 0 … 86,399,999 |
| `:YearWeek` | ISO weeks since the week of 1970-01-01, which starts on Monday 1969-12-29 | −102,737 … 418,985 |
| `:YearMonth` | months since 1970-01 | −23,628 … 96,359 |
| `:Duration` | months, days and milliseconds (see below) | see below |

- Leap seconds and `24:00` do not exist. A value outside its range is `nothing`, wherever it would arise.
- In a script such a `nothing` has a [reason](../Language.md#reasons-of-ges): `#invalidText` for a Text and `#invalidCast` for another
  value that a cast does not take, `#invalidCast` for a constructor with parts, and `#invalidMath` for arithmetic. Comparisons,
  part reads and formats give a plain one. *Since: Unreleased.*
- Every count fits in ±2^53.
- These values are neither true nor false, never empty, and have no numeric view: `is :Number` is false.

### Durations

A Duration has three parts: months, days and milliseconds.

- Years fold into months (×12), weeks into days (×7), and hours, minutes and seconds into milliseconds.
- Equality compares the parts, so `P1Y = P12M` and `P2W = P14D`, while `P1D <> PT24H`.
- **All nonzero parts have one sign.** A Duration with mixed signs does not exist: an input or a result with mixed signs
  is `nothing`.
- The parts are bounded so that the difference of any two values fits: |months| ≤ 119,987, |days| ≤ 3,652,058 and
  |milliseconds| ≤ 315,537,897,599,999.
- A Duration is *exact* when months and days are both 0 and *calendar* when its milliseconds are 0. The zero Duration is
  both.

## Text forms

### Reading

These forms are read by the cast, by `:T("…")`, by `parse` and by documents. Each type reads only its own forms:

| Type | Extended | Basic |
|---|---|---|
| `:Date` | `2026-12-16`, `2026-W51-3`, `2026-350` | `20261216`, `2026W513`, `2026350` |
| `:Time` | `17:30`, `17:30:15`, `17:30:15.250` | `1730`, `173015`, `173015.250` |
| `:DateTime` | date `T` time, both extended | date `T` time, both basic |
| `:Instant` | an extended date-time followed by `Z`, `±hh:mm` or `±hh` | a basic date-time followed by `Z`, `±hhmm` or `±hh` |
| `:YearWeek` | `2026-W21` | `2026W21` |
| `:YearMonth` | `2026-05` | none |
| `:Duration` | `[-]P[nY][nM][nW][nD][T[nH][nM][n[.f]S]]` with at least one part | the same |

- A year has exactly four digits, from 0001 to 9999; the other fields have two digits, an ordinal day three and a weekday
  one (1 = Monday).
- A time has at least hours and minutes. Seconds may follow, and then a fraction of 1 to 3 digits after `.` or `,`.
- The week date `2026-W51-3` and the ordinal date `2026-350` name days of the ISO week-numbering and calendar year.
  A week or day the year lacks is invalid.
- A text that mixes the extended and the basic form (`2026-12-16T100000`) is invalid, and so is an Instant whose offset
  has the other form. A lowercase `t` or `z`, a space instead of `T`, `-00:00`, `-00` and an offset of 24 hours or more
  are invalid; offset minutes are below 60.
- In a Duration the parts keep the order shown, each at most once; only the seconds may have a fraction (1 to 3 digits),
  the numbers have no sign, and weeks may be combined with the other parts. `P` alone, a `T` without a following part and a
  Duration out of the bounds above are invalid.
- Leading or trailing white space, other designators and every other text are invalid.
- `:Date` does not read `2026-10-01T18:20Z`, and `:Instant("2026-10-01")` is `nothing`: a day is not a moment.

### Writing

Every output writes the extended form, always the same one:

| Type | Form |
|---|---|
| `:Date` | `2026-12-16` |
| `:Time` | `09:00`, `09:00:15` or `09:00:15.250`: seconds only when not zero, and then three fraction digits only when not zero |
| `:DateTime` | `2026-12-16T10:30`, with the time written as for `:Time` |
| `:Instant` | `2026-12-16T09:00Z`, the UTC date-time with `Z` |
| `:YearWeek` | `2026-W21` |
| `:YearMonth` | `2026-05` |
| `:Duration` | `[-]P[nY][nM][nD][T[nH][nM][n[.f]S]]` |

A Duration writes months of 12 or more as years and months, days never as weeks, hours never as days (`PT36H`), and the
seconds' fraction without trailing zeros; zero is `PT0S`. The text of a negative Duration starts with `-`.

- **`as :Text`** writes the constructor form `:Date("2026-12-16")`, as for Bytes and Ranges, so `parse (v as :Text)`
  rebuilds `v`, also inside Lists and Maps (see [Text](Text.md#text-output-of-data-values)).
- **The part `iso`** gives the bare text, `2026-12-16`.
- **Text + value** concatenates the `as :Text` form, so `"Due " + d.iso` is the display form.

## Constructors

A single unlabeled argument is the [cast](#casts-and-checks). Every other shape constructs a value; positional arguments
take the order shown, and labels are the part names:

| Type | Forms |
|---|---|
| `:Instant` | `("…")`, `(dateTime, offset: o)`, `(date, time, offset: o)`, `(epochMilliseconds: n)` |
| `:DateTime` | `("…")`, `(year, month, day, hour, minute[, second[, millisecond]])`, `(date, time)`, `(instant, offset: o)` |
| `:Date` | `("…")`, `(year, month, day)`, `(dateTime)`, `(instant, offset: o)` |
| `:Time` | `("…")`, `(hour, minute[, second[, millisecond]])`, `(dateTime)`, `(instant, offset: o)` |
| `:YearWeek` | `("…")`, `(weekYear, week)`, `(date)` |
| `:YearMonth` | `("…")`, `(year, month)`, `(date)` |
| `:Duration` | `("…")`, `(years:, months:, weeks:, days:, hours:, minutes:, seconds:, milliseconds:)` with every label optional, `()`, `(90s)` |

- Numeric arguments are unitless integers, Int64 or integral binary64, within their calendar ranges: months 1 to 12,
  days within the month, hours 0 to 23, minutes and seconds 0 to 59, milliseconds 0 to 999, weeks within the week year.
  Seconds may not be 60.
- Duration labels take unitless integers of any sign; a fraction of a second is written with `milliseconds`. The sum must
  keep [one sign](#durations) and the bounds.
- An argument of another kind, out of range or a shape outside the table gives `nothing` at run time; with constant
  arguments it is a [binding error](#binding-errors).

## Parts

`MemberAccess` and `PropertyAccess` read the parts. Parts are Int64 numbers apart from `date`, `time`, `start`, `end` and
`iso`; an unknown part is `nothing`.

| Type | Parts |
|---|---|
| `:Instant` | `epochMilliseconds`, `iso` |
| `:DateTime` | `date`, `time`, every part of Date and Time, `iso` |
| `:Date` | `year`, `month`, `day`, `weekday` (1 = Monday), `dayOfYear`, `week`, `weekYear`, `iso` |
| `:Time` | `hour`, `minute`, `second`, `millisecond`, `iso` |
| `:YearWeek` | `weekYear`, `week`, `start` and `end` (its Monday and Sunday as `:Date`), `iso` |
| `:YearMonth` | `year`, `month`, `start` and `end` (its first and last day as `:Date`), `days`, `iso` |
| `:Duration` | `months`, `days`, `milliseconds`, `iso` |

The ISO week-numbering year is `weekYear`: week 1 is the week with the year's first Thursday, so 2025-12-29 is
`2026-W01-1` and 2027-01-03 is `2026-W53-7`.

## Offsets

`offset:` takes three forms:

- ISO offset Text: `"Z"`, `"+01:00"`, `"-0530"` or `"+01"`
- an exact Duration (`:Duration("PT1H")`, `:Duration("-PT5H30M")`)
- a seconds Quantity (`3600s`)

The offset must be a whole number of minutes under 24 hours, otherwise the result is `nothing`. An offset is a number,
not a zone.

- `:Instant(dt, offset: o)` is `dt − o`, and `:DateTime(at, offset: o)` is `at + o`.
- `:Date(at, offset: o)` and `:Time(at, offset: o)` take the date and the time of that local date-time.

## Casts and checks

`x as :T` and `:T(x)` share one cast:

| Target | From |
|---|---|
| `:Date` | Text in a Date form, a Date, a DateTime |
| `:Time` | Text in a Time form, a Time, a DateTime |
| `:DateTime` | Text in a DateTime form, a DateTime |
| `:Instant` | Text in an Instant form, an Instant |
| `:YearWeek`, `:YearMonth` | Text in its form, the same type, a Date |
| `:Duration` | Text in a Duration form, a Duration, a seconds Quantity that is [whole milliseconds](#exact-durations-and-time-quantities) |
| `:Quantity(s)` | an exact Duration, as integer seconds when whole and binary64 otherwise; a calendar Duration gives `nothing` |
| `:Text` | the [constructor form](#writing) |
| `:Boolean`, `:List`, `:Map`, `:Number` | the rules for other unsupported values: false, `[]`, `[:]` and `nothing` |

Every other source gives `nothing`. Nothing converts by itself: `date as :DateTime` and `instant as :Date` are `nothing`.

- `x is :Date` checks the kind; `type of x` is `:Date`, and the type values `:Type(:Date)` and so on exist for all seven
  types.

## Exact Durations and time quantities

An exact Duration and a seconds Quantity are two kinds.

- **A seconds Quantity counts as an exact Duration** wherever an operation takes one, provided it is a whole number of
  milliseconds: the nearest integer *m* to q·1000 must satisfy m/1000 = q within the two ULPs of
  [numeric equality](Numbers.md). Otherwise the result is `nothing`.
- **A delay** of `emit after`, `publish after`, named timers and `every` may be an exact Duration as well as a seconds
  Quantity; its milliseconds give whole microseconds. A calendar or negative Duration makes the send give false.
- **Equality and order never cross kinds**: `:Duration("PT2S") = 2s` is false and `:Duration("PT2S") < 3s` is `nothing`.

## Arithmetic

If either operand is `nothing`, the result is `nothing`. Every result is range-checked; a result outside its range or
with mixed Duration signs is `nothing`.

| Expression | Result |
|---|---|
| `Date ± Duration` calendar | `Date`: months first, clamped to the month's end (2026-01-31 + P1M = 2026-02-28), then days |
| `DateTime ± Duration` | `DateTime`: months (clamped), then days, then milliseconds, which carry into the date |
| `Instant ± Duration` exact | `Instant` |
| `Time ± Duration` exact | `Time`, wrapping around midnight |
| `YearWeek ± Duration` whose only part is days, a multiple of 7 | `YearWeek` |
| `YearMonth ± Duration` whose only part is months | `YearMonth` |
| `Date + Time`, `Time + Date` | `DateTime` |
| `Date − Date` | `Duration` in days |
| `DateTime − DateTime` | `Duration` of days and milliseconds with one sign and \|milliseconds\| below one day |
| `Instant − Instant`, `Time − Time` | exact `Duration`; Time does not wrap |
| `YearMonth − YearMonth` | `Duration` in months |
| `YearWeek − YearWeek` | `Duration` in days, a multiple of 7 |
| `Duration ± Duration` | `Duration`, part by part |
| `Duration * n`, `n * Duration` | `Duration` with each part times n, for n a unitless integer (Int64 or integral binary64) |
| `-Duration`, `abs Duration` | `Duration` |
| anything else, such as `Date + 20s`, `Instant + P1M`, `Instant + P1D`, `Time + P1D`, `Date + Date` or `Duration / 2` | `nothing` |

- **Subtraction** of a Duration adds the negated Duration, so 2026-03-31 − P1M = 2026-02-28.
- **Clamping** means that `x + P1M + P1M` may differ from `x + P2M`.
- `min of`, `max of` and `clamp … between` take values of one type that [compare](#comparison); otherwise they give
  `nothing`.
- The transaction verbs `add`, `subtract`, `raise` and `lower` on a date or time field use these rules, `set` and `append`
  cast to the field's type; [Language](../Language.md#date-and-time-verbs) owns what they reject. `:host.now()` gives the
  `Instant` of the host's [wall clock](../HostRuntime.md#wall-clock).

## Comparison

- `<`, `<=`, `>` and `>=` compare two values of one type by their count.
- Two Durations compare only when, taken together, at most one of the three parts is nonzero: `P1M < P2M` and
  `PT1H < PT2H` hold, the zero Duration compares with every Duration, and `P1M` against `P30D` is `nothing`.
- Values of different kinds, or a date or time value against any other value, give `nothing`.
- `=` and `<>` compare kind and count, and all three parts of a Duration.

## Binding errors

- A constructor or cast of one of these types whose arguments are all constants and make no value is
  `validate.invalidTypeConstructor`, for example `:Date("2026-13-01")`, `"x" as :Time`, `:Date(2026, 2, 30)`,
  `:Date(2026, 1)` and `offset: "+25:00"`.
- A delay that is statically neither a time quantity nor a Duration, and a constant calendar Duration as a delay, are the
  same error.
- Operators stay dynamic: a script operator on these values never fails to bind.
- Compilers do not fold date and time constants, and `constant $name be` takes no date or time value.
