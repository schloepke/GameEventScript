---
formatVersion: 1
suiteId: runtime.date-time
title: "Date and time values"
kind: scriptApi
level: atomic
categories: [conformance]
requires:
  optional: [temporal]
---

# Date and time values

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: 0.7.0**

These cases define the seven [date and time types](../../../../specs/Semantics/Time.md): their text forms, offsets,
constructors, parts, casts, arithmetic, comparison, sorting and transport. Most cases emit `as :Text` of a List, the
constructor form of each value.

---

## Test: each type reads its extended and basic forms

Every type reads its own extended and basic forms, week and ordinal dates and either decimal sign, and always writes the extended form (R3, R4).

### Case description

```yaml
gesBlock: case
id: text-forms
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  emit Done(dates: ["2026-12-16", "20261216", "2026-W51-3", "2026W513", "2026-350", "2026350", "2026-W53-1", "0001-01-01", "9999-12-31", "2024-02-29"][:select t => t as :Date] as :Text, times: ["17:30", "1730", "17:30:15", "173015", "17:30:15.25", "173015,250", "17:30:15.007", "00:00", "23:59:59.999"][:select t => t as :Time] as :Text, dateTimes: ["2026-12-16T10:30", "20261216T1030", "2026-W51-3T10:30:00", "2026-350T10:30:00.5", "2026350T103000,5"][:select t => t as :DateTime] as :Text, instants: ["2026-12-16T10:30Z", "2026-12-16T10:30+01:00", "20261216T1030+0100", "2026-12-16T10:30-05", "2026-12-16T00:30+05:30", "2026-12-16T23:30:00.250-01:00"][:select t => t as :Instant] as :Text, yearWeeks: ["2026-W21", "2026W21", "2026-W53"][:select t => t as :YearWeek] as :Text, yearMonths: ["2026-05", "0001-01", "9999-12"][:select t => t as :YearMonth] as :Text, durations: ["P1Y2M3W4DT5H6M7.5S", "PT36H", "P14M", "P2W", "-P1D", "PT0S", "P0D", "PT1,25S", "PT0.010S", "P1W1D", "PT90M"][:select t => t as :Duration] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: dates, value: { type: ":Text", value: "[:Date(\"2026-12-16\"), :Date(\"2026-12-16\"), :Date(\"2026-12-16\"), :Date(\"2026-12-16\"), :Date(\"2026-12-16\"), :Date(\"2026-12-16\"), :Date(\"2026-12-28\"), :Date(\"0001-01-01\"), :Date(\"9999-12-31\"), :Date(\"2024-02-29\")]" } }
          - { name: times, value: { type: ":Text", value: "[:Time(\"17:30\"), :Time(\"17:30\"), :Time(\"17:30:15\"), :Time(\"17:30:15\"), :Time(\"17:30:15.250\"), :Time(\"17:30:15.250\"), :Time(\"17:30:15.007\"), :Time(\"00:00\"), :Time(\"23:59:59.999\")]" } }
          - { name: dateTimes, value: { type: ":Text", value: "[:DateTime(\"2026-12-16T10:30\"), :DateTime(\"2026-12-16T10:30\"), :DateTime(\"2026-12-16T10:30\"), :DateTime(\"2026-12-16T10:30:00.500\"), :DateTime(\"2026-12-16T10:30:00.500\")]" } }
          - { name: instants, value: { type: ":Text", value: "[:Instant(\"2026-12-16T10:30Z\"), :Instant(\"2026-12-16T09:30Z\"), :Instant(\"2026-12-16T09:30Z\"), :Instant(\"2026-12-16T15:30Z\"), :Instant(\"2026-12-15T19:00Z\"), :Instant(\"2026-12-17T00:30:00.250Z\")]" } }
          - { name: yearWeeks, value: { type: ":Text", value: "[:YearWeek(\"2026-W21\"), :YearWeek(\"2026-W21\"), :YearWeek(\"2026-W53\")]" } }
          - { name: yearMonths, value: { type: ":Text", value: "[:YearMonth(\"2026-05\"), :YearMonth(\"0001-01\"), :YearMonth(\"9999-12\")]" } }
          - { name: durations, value: { type: ":Text", value: "[:Duration(\"P1Y2M25DT5H6M7.5S\"), :Duration(\"PT36H\"), :Duration(\"P1Y2M\"), :Duration(\"P14D\"), :Duration(\"-P1D\"), :Duration(\"PT0S\"), :Duration(\"PT0S\"), :Duration(\"PT1.25S\"), :Duration(\"PT0.01S\"), :Duration(\"P8D\"), :Duration(\"PT1H30M\")]" } }
```

---

## Test: each type refuses the forms of the other types

A type reads only its own forms: a day is not a moment, a date-time is not a date, and so on. Each list casts the canonical text of every type in the order Instant, DateTime, Date, Time, YearWeek, YearMonth, Duration.

### Case description

```yaml
gesBlock: case
id: cross-type-refusal
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let samples be ["2026-12-16T10:30Z", "2026-12-16T10:30", "2026-12-16", "10:30", "2026-W51", "2026-12", "P1D"]
  emit Done(instant: samples[:select t => t as :Instant] as :Text, dateTime: samples[:select t => t as :DateTime] as :Text, date: samples[:select t => t as :Date] as :Text, time: samples[:select t => t as :Time] as :Text, yearWeek: samples[:select t => t as :YearWeek] as :Text, yearMonth: samples[:select t => t as :YearMonth] as :Text, duration: samples[:select t => t as :Duration] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: instant, value: { type: ":Text", value: "[:Instant(\"2026-12-16T10:30Z\"), nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: dateTime, value: { type: ":Text", value: "[nothing, :DateTime(\"2026-12-16T10:30\"), nothing, nothing, nothing, nothing, nothing]" } }
          - { name: date, value: { type: ":Text", value: "[nothing, nothing, :Date(\"2026-12-16\"), nothing, nothing, nothing, nothing]" } }
          - { name: time, value: { type: ":Text", value: "[nothing, nothing, nothing, :Time(\"10:30\"), nothing, nothing, nothing]" } }
          - { name: yearWeek, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, :YearWeek(\"2026-W51\"), nothing, nothing]" } }
          - { name: yearMonth, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, :YearMonth(\"2026-12\"), nothing]" } }
          - { name: duration, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, :Duration(\"P1D\")]" } }
```

---

## Test: invalid texts give nothing

Out-of-range parts, mixed extended and basic forms, lowercase designators, a space for `T`, `24:00`, `-00:00`, leap seconds, more than three fraction digits, surrounding white space and mixed Duration signs give `nothing` (R3).

### Case description

```yaml
gesBlock: case
id: text-refusals
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  emit Done(date: ["26-12-16", "2026-1216", "202612-16", "2026-02-29", "2025-W53-1", "2026-366", "2024-367", "0000-12-31", "2026-13-01", " 2026-12-16", "2026-12-16 ", "2026-W00-1", "2026-W01-8"][:select t => t as :Date] as :Text, time: ["24:00", "17", "17:3", "17:30:60", "17:60", "1730:15", "17:3015", "17:30:15.1234", "17:30:15.", "17:30Z", "17:30:15.5Z"][:select t => t as :Time] as :Text, dateTime: ["2026-12-16t10:30", "2026-12-16 10:30", "2026-12-16T100000", "20261216T10:30", "2026-12-16T24:00", "2026-12-16T10"][:select t => t as :DateTime] as :Text, instant: ["2026-12-16T10:30z", "2026-12-16T10:30-00:00", "2026-12-16T10:30-00", "2026-12-16T10:30+24:00", "2026-12-16T10:30+01:60", "2026-12-16T10:30+0100", "20261216T1030+01:00", "2026-12-16T10:30+1", "0001-01-01T00:30+01:00", "9999-12-31T23:30-01:00"][:select t => t as :Instant] as :Text, yearWeek: ["2026-W54", "2025-W53", "2026-W00", "2026-W5", "2026W5"][:select t => t as :YearWeek] as :Text, yearMonth: ["202605", "2026-5", "2026-13", "2026-00", "0000-12"][:select t => t as :YearMonth] as :Text, duration: ["P", "PT", "1D", "P1D2D", "P1DT", "P1.5D", "PT1.5H", "PT1.2345S", "P1M1Y", "PT1S1M", "p1d", "P-1D", "P1DT-1H", "+P1D", "PT1.S", "P999999Y"][:select t => t as :Duration] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: date, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: time, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: dateTime, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: instant, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: yearWeek, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing]" } }
          - { name: yearMonth, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing]" } }
          - { name: duration, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
```

---

## Test: offsets normalise instants and convert to local values

An Instant always writes `Z`; `:DateTime(at, offset:)` adds the offset and `:Instant(dt, offset:)` subtracts it. Offsets are ISO Text, an exact Duration or a seconds Quantity of whole minutes under 24 hours (R6, R7).

### Case description

```yaml
gesBlock: case
id: offset-normalisation
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let at be :Instant("2026-12-16T22:30Z")
  let y be 2026
  let p1d be :Duration("P1D")
  let fullDay be 86400s * (y - 2025)
  let negativeZero be "-00:00"
  let halfMinute be 30s * (y - 2025)
  emit Done(normalised: [:Instant("2026-12-16T10:30+01:00"), :Instant("2026-12-16T10:30-05"), :Instant("2026-12-16T00:30+05:30"), :Instant("2026-12-31T23:30-01:00")] as :Text, local: [:DateTime(at, offset: "+01:00"), :Date(at, offset: "+01:30"), :Time(at, offset: "-0530"), :Date(at, offset: "Z"), :DateTime(at, offset: 3600s), :DateTime(at, offset: :Duration("-PT5H30M")), :Instant(:DateTime("2026-12-16T10:00"), offset: "+01"), :Instant(:DateTime("2026-12-16T10:00"), offset: -7200s), :Instant(:Date("2026-12-16"), :Time("10:00"), offset: "+02:00")] as :Text, refused: [:DateTime(at, offset: halfMinute), :DateTime(at, offset: p1d), :DateTime(at, offset: fullDay), :DateTime(at, offset: negativeZero), :DateTime(at, offset: y)] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: normalised, value: { type: ":Text", value: "[:Instant(\"2026-12-16T09:30Z\"), :Instant(\"2026-12-16T15:30Z\"), :Instant(\"2026-12-15T19:00Z\"), :Instant(\"2027-01-01T00:30Z\")]" } }
          - { name: local, value: { type: ":Text", value: "[:DateTime(\"2026-12-16T23:30\"), :Date(\"2026-12-17\"), :Time(\"17:00\"), :Date(\"2026-12-16\"), :DateTime(\"2026-12-16T23:30\"), :DateTime(\"2026-12-16T17:00\"), :Instant(\"2026-12-16T09:00Z\"), :Instant(\"2026-12-16T12:00Z\"), :Instant(\"2026-12-16T08:00Z\")]" } }
          - { name: refused, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing]" } }
```

---

## Test: ISO week-numbering years

The week-numbering year differs from the calendar year at its edges: 2025-12-29 is 2026-W01-1 and 2027-01-03 is 2026-W53-7 (R5).

### Case description

```yaml
gesBlock: case
id: week-year-edges
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let edge be :Date("2025-12-29")
  emit Done(edge: [edge.week, edge.weekYear, edge.year, edge.weekday, :Date("2026-W01-1"), :YearWeek(edge)] as :Text, last: [:Date("2027-01-03").week, :Date("2027-01-03").weekYear, :Date("2027-01-03").weekday, :YearWeek("2026-W53").start, :YearWeek("2026-W53").end, :Date("2021-01-03").weekYear, :Date("2021-01-03").week] as :Text, ordinal: [:Date("2024-12-31").dayOfYear, :Date("2026-12-31").dayOfYear, :Date("2024-366"), :Date("2026-W01-1") - :Date("2025-W52-7")] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: edge, value: { type: ":Text", value: "[1, 2026, 2025, 1, :Date(\"2025-12-29\"), :YearWeek(\"2026-W01\")]" } }
          - { name: last, value: { type: ":Text", value: "[53, 2026, 7, :Date(\"2026-12-28\"), :Date(\"2027-01-03\"), 2020, 53]" } }
          - { name: ordinal, value: { type: ":Text", value: "[366, 365, :Date(\"2024-12-31\"), :Duration(\"P1D\")]" } }
```

---

## Test: months clamp to the end of the month

Months are added first and clamp to the month's end, then days, then milliseconds; `x + P1M + P1M` may differ from `x + P2M`, and subtraction adds the negated Duration (R10).

### Case description

```yaml
gesBlock: case
id: month-end-clamping
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let jan31 be :Date("2026-01-31")
  let month be :Duration("P1M")
  emit Done(clamped: [jan31 + month, :Date("2024-01-31") + month, :Date("2026-03-31") - month, jan31 + month + month, jan31 + :Duration("P2M"), :Date("2024-02-29") + :Duration("P1Y"), jan31 + :Duration("P1M1D"), :DateTime("2026-01-31T23:00") + :Duration("P1MT2H"), :YearMonth("2026-11") + :Duration("P3M")] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: clamped, value: { type: ":Text", value: "[:Date(\"2026-02-28\"), :Date(\"2024-02-29\"), :Date(\"2026-02-28\"), :Date(\"2026-03-28\"), :Date(\"2026-03-31\"), :Date(\"2025-02-28\"), :Date(\"2026-03-01\"), :DateTime(\"2026-03-01T01:00\"), :YearMonth(\"2027-02\")]" } }
```

---

## Test: P1D and PT24H are different Durations

A day is a calendar part and 24 hours an exact part: they are not equal, do not compare and add separately; a DateTime without a zone gives the same result for both, an Instant takes only the exact one and a Date only the calendar one (R2, R10, R11).

### Case description

```yaml
gesBlock: case
id: day-against-hours
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let day be :Duration("P1D")
  let hours be :Duration("PT24H")
  emit Done(compare: [day = hours, day <> hours, day < hours, :Duration("P1Y") = :Duration("P12M"), :Duration("P2W") = :Duration("P14D"), :Duration("PT0S") < day] as :Text, add: [:DateTime("2026-03-28T12:00") + day, :DateTime("2026-03-28T12:00") + hours, :Instant("2026-03-28T12:00Z") + day, :Instant("2026-03-28T12:00Z") + hours, :Date("2026-03-28") + day, :Date("2026-03-28") + hours, day + hours] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: compare, value: { type: ":Text", value: "[false, true, nothing, true, true, true]" } }
          - { name: add, value: { type: ":Text", value: "[:DateTime(\"2026-03-29T12:00\"), :DateTime(\"2026-03-29T12:00\"), nothing, :Instant(\"2026-03-29T12:00Z\"), :Date(\"2026-03-29\"), nothing, :Duration(\"P1DT24H\")]" } }
```

---

## Test: arithmetic results

The defined operations of R10: Date and Time join, differences give Durations with one sign, Time wraps around midnight, a seconds Quantity counts as an exact Duration and a DateTime carries into the date.

### Case description

```yaml
gesBlock: case
id: arithmetic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let date be :Date("2026-12-16")
  let instant be :Instant("2026-12-16T09:00Z")
  emit Done(joins: [date + :Time("09:15"), :Time("09:15") + date] as :Text, differences: [date - :Date("2026-01-01"), :Date("2026-01-01") - date, :DateTime("2026-12-16T10:00") - :DateTime("2026-12-14T12:30"), :DateTime("2026-12-14T12:30") - :DateTime("2026-12-16T10:00"), instant - :Instant("2026-12-16T08:59:59.500Z"), :Time("10:00") - :Time("23:00"), :YearMonth("2026-12") - :YearMonth("2025-10"), :YearWeek("2026-W03") - :YearWeek("2026-W01")] as :Text, steps: [:YearWeek("2026-W52") + :Duration("P2W"), :Time("23:30") + :Duration("PT1H"), :Time("00:30") - 3600s, instant + 1.5s, :DateTime("2026-12-31T23:59:59.999") + :Duration("PT0.001S")] as :Text, durations: [:Duration("P1D") + :Duration("PT2H"), :Duration("PT2H") + 30s, 30s + :Duration("PT2H"), :Duration("PT1H30M") * 2, 3 * :Duration("P1M2D"), :Duration("P1D") * 2.0, :Duration("PT1H") * -1, -:Duration("P1M"), abs :Duration("-PT5M"), abs :Duration("P1D"), :Duration("P1M") - :Duration("P1M")] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: joins, value: { type: ":Text", value: "[:DateTime(\"2026-12-16T09:15\"), :DateTime(\"2026-12-16T09:15\")]" } }
          - { name: differences, value: { type: ":Text", value: "[:Duration(\"P349D\"), :Duration(\"-P349D\"), :Duration(\"P1DT21H30M\"), :Duration(\"-P1DT21H30M\"), :Duration(\"PT0.5S\"), :Duration(\"-PT13H\"), :Duration(\"P1Y2M\"), :Duration(\"P14D\")]" } }
          - { name: steps, value: { type: ":Text", value: "[:YearWeek(\"2027-W01\"), :Time(\"00:30\"), :Time(\"23:30\"), :Instant(\"2026-12-16T09:00:01.500Z\"), :DateTime(\"2027-01-01T00:00\")]" } }
          - { name: durations, value: { type: ":Text", value: "[:Duration(\"P1DT2H\"), :Duration(\"PT2H30S\"), :Duration(\"PT2H30S\"), :Duration(\"PT3H\"), :Duration(\"P3M6D\"), :Duration(\"P2D\"), :Duration(\"-PT1H\"), :Duration(\"-P1M\"), :Duration(\"PT5M\"), :Duration(\"P1D\"), :Duration(\"PT0S\")]" } }
```

---

## Test: every other operation gives nothing

Each `nothing` cell of R10: a seconds Quantity on a Date, a calendar Duration on an Instant or a Time, a YearWeek step that is not whole weeks, a YearMonth step that is not whole months, a Duration with mixed signs, a result out of range, a factor that is not a unitless integer, Duration division, unsupported pairs and `nothing` operands.

### Case description

```yaml
gesBlock: case
id: arithmetic-nothing
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let date be :Date("2026-12-16")
  let time be :Time("09:00")
  let instant be :Instant("2026-12-16T09:00Z")
  let day be :Duration("P1D")
  emit Done(calendar: [date + 20s, date + :Duration("PT1H"), instant + :Duration("P1M"), instant + day, time + day, :YearWeek("2026-W01") + :Duration("P3D"), :YearMonth("2026-01") + day] as :Text, signs: [day - :Duration("PT1H"), :Duration("P1M") + :Duration("-P1D")] as :Text, range: [:Date("9999-12-31") + day, :Date("0001-01-01") - day, :Duration("P9000Y") * 2, :Instant("9999-12-31T23:59:59.999Z") + 0.001s] as :Text, factors: [day * 1.5, day * 2m, :Duration("PT2H") / 2, date * 2] as :Text, pairs: [date + date, day + date, date - time, instant - date, time + time, -date, abs time, :Duration("P1M") + 2m, date + 1, :Duration("PT1S") + 0.0005s] as :Text, absent: [nothing + date, date + nothing, day * nothing, nothing - day] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: calendar, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: signs, value: { type: ":Text", value: "[nothing, nothing]" } }
          - { name: range, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing]" } }
          - { name: factors, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing]" } }
          - { name: pairs, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: absent, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing]" } }
```

---

## Test: comparison and order

Values of one type compare by their count; two Durations compare only when at most one part is nonzero; other pairs give `nothing`, and equality never crosses kinds (R9, R11). `min of`, `max of` and `clamp` use the same order.

### Case description

```yaml
gesBlock: case
id: comparison
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let date be :Date("2026-12-16")
  let time be :Time("09:00")
  let instant be :Instant("2026-12-16T09:00Z")
  emit Done(ordered: [date < :Date("2026-12-17"), date >= :Date("2026-12-17"), time > :Time("08:59:59.999"), instant <= instant, :YearWeek("2026-W21") < :YearWeek("2026-W22"), :Duration("PT1H") < :Duration("PT2H"), :Duration("P1M") < :Duration("P2M")] as :Text, unordered: [date < time, date < 5, 5 > date, date < "2026", :Duration("P1M") < :Duration("P30D"), :Duration("P1M") < 30s, :Duration("PT30S") < 31s] as :Text, equality: [date = date, date = :DateTime("2026-12-16T00:00"), :Duration("PT2S") = 2s, :Duration("PT2S") <> 2s, :Instant("2026-12-16T10:00+01:00") = instant] as :Text, picks: [min of date and :Date("2026-01-01"), max of time and :Time("10:00"), clamp :Date("2027-05-01") between date and :Date("2026-12-31"), min of :Duration("PT1H") and :Duration("PT30M"), min of date and time, max of :Duration("P1M") and :Duration("P30D"), clamp time between :Time("10:00") and date] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: ordered, value: { type: ":Text", value: "[true, false, true, true, true, true, true]" } }
          - { name: unordered, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: equality, value: { type: ":Text", value: "[true, false, false, true, true]" } }
          - { name: picks, value: { type: ":Text", value: "[:Date(\"2026-01-01\"), :Time(\"10:00\"), :Date(\"2026-12-31\"), :Duration(\"PT30M\"), nothing, nothing, nothing]" } }
```

---

## Test: parts of each type

Parts are Int64 numbers apart from `date`, `time`, `start`, `end` and `iso`; an unknown part is `nothing`; `iso` gives the bare extended text (R4, R5).

### Case description

```yaml
gesBlock: case
id: parts
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let dt be :DateTime("2027-01-03T17:30:15.250")
  emit Done(dateTime: [dt.date, dt.time, dt.year, dt.month, dt.day, dt.weekday, dt.dayOfYear, dt.week, dt.weekYear, dt.hour, dt.minute, dt.second, dt.millisecond, dt.iso, dt.zone, dt["year"]] as :Text, yearMonth: [:YearMonth("2024-02").days, :YearMonth("2026-02").days, :YearMonth("2026-02").start, :YearMonth("2026-02").end, :YearMonth("2026-02").year, :YearMonth("2026-02").month, :YearMonth("2026-02").iso] as :Text, yearWeek: [:YearWeek("2026-W05").weekYear, :YearWeek("2026-W05").week, :YearWeek("2026-W05").start, :YearWeek("2026-W05").end, :YearWeek("2026-W05").iso] as :Text, others: [:Instant("2026-12-16T09:00Z").epochMilliseconds, :Instant("1969-12-31T23:59:59.999Z").epochMilliseconds, :Instant("2026-12-16T10:00+01:00").iso, :Duration("-P1Y2M3DT4H").months, :Duration("-P1Y2M3DT4H").days, :Duration("-P1Y2M3DT4H").milliseconds, :Duration("P1D").iso, :Time("09:00").iso, :Time("09:00").hour] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: dateTime, value: { type: ":Text", value: "[:Date(\"2027-01-03\"), :Time(\"17:30:15.250\"), 2027, 1, 3, 7, 3, 53, 2026, 17, 30, 15, 250, \"2027-01-03T17:30:15.250\", nothing, 2027]" } }
          - { name: yearMonth, value: { type: ":Text", value: "[29, 28, :Date(\"2026-02-01\"), :Date(\"2026-02-28\"), 2026, 2, \"2026-02\"]" } }
          - { name: yearWeek, value: { type: ":Text", value: "[2026, 5, :Date(\"2026-01-26\"), :Date(\"2026-02-01\"), \"2026-W05\"]" } }
          - { name: others, value: { type: ":Text", value: "[1797411600000, -1, \"2026-12-16T09:00Z\", -14, -3, -14400000, \"P1D\", \"09:00\", 9]" } }
```

---

## Test: constructor forms

Positional and labeled numeric forms, the combining forms and the Duration labels; numeric arguments must be unitless integers within their calendar ranges, so other runtime values give `nothing` (R5).

### Case description

```yaml
gesBlock: case
id: constructors
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let y be 2026
  emit Done(built: [:Date(2026, 12, 16), :Date(year: 2026, month: 2, day: 28), :Time(9, 30), :Time(hour: 23, minute: 59, second: 59, millisecond: 999), :DateTime(2026, 12, 16, 10, 30), :DateTime(2026, 12, 16, 10, 30, 15, 250), :DateTime(:Date("2026-12-16"), :Time("10:30")), :YearWeek(2026, 53), :YearMonth(2026, 5), :Instant(epochMilliseconds: 0), :YearWeek(:Date("2025-12-29")), :YearMonth(:Date("2026-12-16"))] as :Text, durations: [:Duration(), :Duration(weeks: 2, hours: 36), :Duration(years: -1, months: -2), :Duration(90s), :Duration(seconds: 1, milliseconds: 500), :Duration(:Duration("P1D"))] as :Text, refused: [:Date(y, 2, 29), :Time(y, 0), :YearWeek(2025, y - 1973), :Duration(days: y - 2025, hours: -1), :Duration(days: 1.5 + y - y), :Date(y * 1m, 1, 1), :DateTime(:Date("2026-12-16"), y), :Instant(epochMilliseconds: y * 1000000000000), :Time(23, 59, 60 + y - y)] as :Text, integral: [:Date(y, 1, 1.0)] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: built, value: { type: ":Text", value: "[:Date(\"2026-12-16\"), :Date(\"2026-02-28\"), :Time(\"09:30\"), :Time(\"23:59:59.999\"), :DateTime(\"2026-12-16T10:30\"), :DateTime(\"2026-12-16T10:30:15.250\"), :DateTime(\"2026-12-16T10:30\"), :YearWeek(\"2026-W53\"), :YearMonth(\"2026-05\"), :Instant(\"1970-01-01T00:00Z\"), :YearWeek(\"2026-W01\"), :YearMonth(\"2026-12\")]" } }
          - { name: durations, value: { type: ":Text", value: "[:Duration(\"PT0S\"), :Duration(\"P14DT36H\"), :Duration(\"-P1Y2M\"), :Duration(\"PT1M30S\"), :Duration(\"PT1.5S\"), :Duration(\"P1D\")]" } }
          - { name: refused, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: integral, value: { type: ":Text", value: "[:Date(\"2026-01-01\")]" } }
```

---

## Test: casts, checks and type values

The casts of R8, `is`, `type of` and type values. Nothing converts by itself: a Date has no time and an Instant no zone.

### Case description

```yaml
gesBlock: case
id: casts-and-checks
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let date be :Date("2026-12-16")
  let dt be :DateTime("2026-12-16T22:45:30")
  let exact be :Duration("PT1M30.5S")
  let instant be :Instant("2026-12-16T09:00Z")
  let tiny be 0.0005s
  let meters be 2m
  let plain be 90
  emit Done(converted: [dt as :Date, dt as :Time, date as :YearWeek, date as :YearMonth, 1.5s as :Duration, 90s as :Duration, exact as :Quantity(s), :Duration("PT2M") as :Quantity(s)] as :Text, refused: [date as :DateTime, dt as :Instant, instant as :Date, date as :Time, tiny as :Duration, meters as :Duration, plain as :Duration, :Duration("P1D") as :Quantity(s), exact as :Quantity(m), date as :Number, exact as :Number, date as :Tag, date as :Vector, date as :Duration] as :Text, scalars: [date as :Boolean, date as :List, date as :Map] as :Text, checks: [date is :Date, date is :DateTime, date is :Number, exact is :Duration, 90s is :Duration, date is nothing] as :Text, types: [type of exact, type of dt, type of :YearMonth("2026-05"), :Type(:Instant), :Type(:Time) = type of :Time("10:00")] as :Text, texts: [date as :Text, exact as :Text, "Due " + date.iso, "Due " + date] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: converted, value: { type: ":Text", value: "[:Date(\"2026-12-16\"), :Time(\"22:45:30\"), :YearWeek(\"2026-W51\"), :YearMonth(\"2026-12\"), :Duration(\"PT1.5S\"), :Duration(\"PT1M30S\"), 90.5s, 120s]" } }
          - { name: refused, value: { type: ":Text", value: "[nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing, nothing]" } }
          - { name: scalars, value: { type: ":Text", value: "[false, [], [:]]" } }
          - { name: checks, value: { type: ":Text", value: "[true, false, false, true, false, false]" } }
          - { name: types, value: { type: ":Text", value: "[:Type(:Duration), :Type(:DateTime), :Type(:YearMonth), :Type(:Instant), true]" } }
          - { name: texts, value: { type: ":Text", value: "[\":Date(\"\"2026-12-16\"\")\", \":Duration(\"\"PT1M30.5S\"\")\", \"Due 2026-12-16\", \"Due :Date(\"\"2026-12-16\"\")\"]" } }
```

---

## Test: parse rebuilds every value

`parse (v as :Text)` rebuilds the value, also inside Lists; `parse` reads the basic format and the constructor forms but writes only the extended form; `parse strict` gives `nothing` for an invalid form (R4).

### Case description

```yaml
gesBlock: case
id: parse-roundtrip
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let values be [:Date("2026-12-16"), :DateTime("2026-12-16T22:45:30"), :Time("09:00"), :Instant("2026-12-16T09:00Z"), :YearWeek("2026-W21"), :YearMonth("2026-05"), :Duration("-P1Y2M3DT4H5M6.789S")]
  emit Done(roundtrip: [parse (values as :Text) = values, parse strict (values as :Text) = values] as :Text, basic: [parse ':Date("20261216")', parse ':Time("173015,5")', parse ':Instant("20261216T1030+0100")', parse ':Duration("P2W")'] as :Text, forms: [parse ':Duration(weeks: 2)', parse ':Instant(epochMilliseconds: 1000)', parse ':DateTime(:Date("2026-12-16"), :Time("10:00"))'] as :Text, invalid: [parse strict ':Date(2026, 2, 30)', parse strict ':Date("2026-12-16T10:00Z")', parse ':Date("2026-12-16T10:00Z")'] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: roundtrip, value: { type: ":Text", value: "[true, true]" } }
          - { name: basic, value: { type: ":Text", value: "[:Date(\"2026-12-16\"), :Time(\"17:30:15.500\"), :Instant(\"2026-12-16T09:30Z\"), :Duration(\"P14D\")]" } }
          - { name: forms, value: { type: ":Text", value: "[:Duration(\"P14D\"), :Instant(\"1970-01-01T00:00:01Z\"), :DateTime(\"2026-12-16T10:00\")]" } }
          - { name: invalid, value: { type: ":Text", value: "[nothing, nothing, nothing]" } }
```

---

## Test: sorting, grouping and aggregates

All seven kinds sort at rank 15 after Bytes, by kind byte and then by count, Durations by months, days and milliseconds; `[:sum]` and `[:average]` give `nothing`, `[:min]` and `[:max]` use the order, and equal values are distinct only by kind and parts (R12).

### Case description

```yaml
gesBlock: case
id: sorting-and-aggregates
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let date be :Date("2026-12-16")
  emit Done(sorted: [:Duration("P1M"), :Time("09:00"), :Date("2026-01-01"), "text", :Duration("PT1H"), :Date("2025-01-01"), :Duration("P1D"), 5, :Instant("2026-01-01T00:00Z"), :DateTime("2026-01-01T00:00"), :YearMonth("2026-01"), :YearWeek("2026-W01"), :Duration("-PT1S"), :Bytes("ff")][:sort ascending] as :Text, aggregates: [[date, :Date("2026-01-01")][:min v => v], [date, :Date("2026-01-01")][:max v => v], [:Duration("PT1H"), :Duration("PT30M")][:min v => v], [:Duration("PT1H")][:sum v => v], [date][:average v => v]] as :Text, distinct: [[date, :Date("2026-12-16"), :DateTime("2026-12-16T00:00")][:distinct], [:Duration("P1D"), :Duration("PT24H"), :Duration("P1D")][:distinct], date in [:Date("2026-12-16")]] as :Text, grouped: [date, :Date("2026-12-17"), date][:group by d => d] as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: sorted, value: { type: ":Text", value: "[5, \"text\", :Bytes(\"ff\"), :Instant(\"2026-01-01T00:00Z\"), :DateTime(\"2026-01-01T00:00\"), :Date(\"2025-01-01\"), :Date(\"2026-01-01\"), :Time(\"09:00\"), :YearWeek(\"2026-W01\"), :YearMonth(\"2026-01\"), :Duration(\"-PT1S\"), :Duration(\"PT1H\"), :Duration(\"P1D\"), :Duration(\"P1M\")]" } }
          - { name: aggregates, value: { type: ":Text", value: "[:Date(\"2026-01-01\"), :Date(\"2026-12-16\"), :Duration(\"PT30M\"), nothing, nothing]" } }
          - { name: distinct, value: { type: ":Text", value: "[[:Date(\"2026-12-16\"), :DateTime(\"2026-12-16T00:00\")], [:Duration(\"P1D\"), :Duration(\"PT24H\")], true]" } }
          - { name: grouped, value: { type: ":Text", value: "[\":Date(\"\"2026-12-16\"\")\": [:Date(\"2026-12-16\"), :Date(\"2026-12-16\")], \":Date(\"\"2026-12-17\"\")\": [:Date(\"2026-12-17\")]]" } }
```

---

## Test: values in messages

Each type travels as its own value kind with the extended text; an Instant arrives in `Z` (R4).

### Case description

```yaml
gesBlock: case
id: typed-values
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  emit Done(instant: :Instant("2026-12-16T10:30+01:00"), dateTime: :DateTime("2026-12-16T10:30:15.250"), date: :Date("20261216"), time: :Time("09:00:00"), yearWeek: :YearWeek("2026-W51"), yearMonth: :YearMonth("2026-12"), duration: :Duration("-P1Y2M3DT4H5M6.789S"), exact: :Duration("PT90M"), zero: :Duration())
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: instant, value: { type: ":Instant", value: "2026-12-16T09:30Z" } }
          - { name: dateTime, value: { type: ":DateTime", value: "2026-12-16T10:30:15.250" } }
          - { name: date, value: { type: ":Date", value: "2026-12-16" } }
          - { name: time, value: { type: ":Time", value: "09:00" } }
          - { name: yearWeek, value: { type: ":YearWeek", value: "2026-W51" } }
          - { name: yearMonth, value: { type: ":YearMonth", value: "2026-12" } }
          - { name: duration, value: { type: ":Duration", value: "-P1Y2M3DT4H5M6.789S" } }
          - { name: exact, value: { type: ":Duration", value: "PT1H30M" } }
          - { name: zero, value: { type: ":Duration", value: "PT0S" } }
```

---

## Test: an exact Duration as a delay

`after` takes an exact Duration like a seconds Quantity, rounded up to whole microseconds; a calendar Duration known only at run time is refused and the send gives false (R9).

### Case description

```yaml
gesBlock: case
id: duration-delay
sources:
  - name: delay.ges
    program: main
stepActions:
  early:
    - advanceMicroseconds: "499000"
  due:
    - advanceMicroseconds: "1000"
```

### Source code under test

```ges
module main
on Start {
  let calendar be parse ':Duration("P1D")'
  let accepted be emit after :Duration("PT0.5S") Ping(n: 1)
  let refused be emit after calendar Ping(n: 2)
  emit Sent(accepted: accepted, refused: refused)
}
on Ping(n) { emit Seen(n: n) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| begin | Start | completion | |
| early | Unknown | completion | |
| due | Unknown | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  begin:
    waiting: true
    local:
      - { name: Ping, args: [{ name: n, value: { type: ":Number.int64", value: "1" } }] }
      - name: Sent
        args:
          - { name: accepted, value: { type: ":Boolean", value: true } }
          - { name: refused, value: { type: ":Boolean", value: false } }
  early:
    accepted: false
    waiting: true
    local: []
  due:
    accepted: false
    waiting: false
    local:
      - { name: Seen, args: [{ name: n, value: { type: ":Number.int64", value: "1" } }] }
```

---

## Test: the least Int64 seconds are no Duration

A seconds Quantity beyond the bound of a Duration is none: the cast, a sum and a move by the least Int64 give nothing, like every other Quantity out of bounds.

### Case description

```yaml
gesBlock: case
id: least-seconds
level: scenario
sources:
  - name: least-seconds.ges
    program: main
```

### Source code under test

```ges
module main
on Start(none) {
  let seconds be none * 0s - 9223372036854775807s - 1s
  emit Done(
    cast: seconds as :Duration,
    sum: :Duration("PT1S") + seconds,
    moved: :DateTime("2026-12-16T10:30") + seconds,
    earlier: :DateTime("2026-12-16T10:30") - seconds,
    equal: :Duration("PT1S") = seconds,
    offset: :DateTime(:Instant("2026-12-16T10:30Z"), offset: seconds)
  )
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input: { args: [{ name: none, value: { type: ":Number.int64", value: "1" } }] }
    local:
      - name: Done
        args:
          - { name: cast, value: { type: ":Nothing" } }
          - { name: sum, value: { type: ":Nothing" } }
          - { name: moved, value: { type: ":Nothing" } }
          - { name: earlier, value: { type: ":Nothing" } }
          - { name: equal, value: { type: ":Boolean", value: false } }
          - { name: offset, value: { type: ":Nothing" } }
```
