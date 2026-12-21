---
formatVersion: 1
suiteId: api.schema-temporal
title: GES date and time fields in schemas and documents
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
requires:
  optional: [temporal]
---

# GES date and time fields in schemas and documents

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies [date and time fields](../../../specs/Schemas.md#date-and-time): their declarations and refusals, the
canonical form and hash, the wire, which writes each value as an integer with a range, and documents checked against a
schema, which read a field's quoted ISO text.

---

## Test: the canonical form of every date and time type

Bounds and defaults write as the canonical text in quotes, and a Duration its form.

### Case description

```yaml
gesBlock: case
id: temporal-canonical
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time default '1700'\n  at: :Instant optional\n  local: :DateTime\n  week: :YearWeek\n  month: :YearMonth\n  span: :Duration\n  exact: :Duration exact between 'PT0S' and 'PT2H'\n  cal: :Duration calendar default 'P1Y'\n}\n"], "root": "Plan", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Plan\nfield due Date between \"2026-01-01\" \"2026-12-31\"\nfield start Time default \"17:00\"\nfield at Instant optional\nfield local DateTime\nfield week YearWeek\nfield month YearMonth\nfield span Duration\nfield exact Duration exact between \"PT0S\" \"PT2H\"\nfield cal Duration calendar default \"P1Y\"\n", "hash": "71ef817391725d5d"}
```

---

## Test: a respelled default hashes alike

`'17:00'` and the basic `'1700'` are one time, so the canonical form and hash do not change.

### Case description

```yaml
gesBlock: case
id: temporal-canonical-respelled
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time default '17:00'\n  at: :Instant optional\n  local: :DateTime\n  week: :YearWeek\n  month: :YearMonth\n  span: :Duration\n  exact: :Duration exact between 'PT0S' and 'PT2H'\n  cal: :Duration calendar default 'P12M'\n}\n"], "root": "Plan", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Plan\nfield due Date between \"2026-01-01\" \"2026-12-31\"\nfield start Time default \"17:00\"\nfield at Instant optional\nfield local DateTime\nfield week YearWeek\nfield month YearMonth\nfield span Duration\nfield exact Duration exact between \"PT0S\" \"PT2H\"\nfield cal Duration calendar default \"P1Y\"\n", "hash": "71ef817391725d5d"}
```

---

## Test: a bound that is a number

A bound of a date and time type is its ISO text in quotes.

### Case description

```yaml
gesBlock: case
id: temporal-bound-number
schemaApi: {"sources": ["schema :A as {\n  d: :Date between 1 and 2\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBound", "line": 2, "column": 20}}
```

---

## Test: a bound in no form of the type

A bound reads in the forms of its type only.

### Case description

```yaml
gesBlock: case
id: temporal-bound-form
schemaApi: {"sources": ["schema :A as {\n  d: :Date between '2026-13-01' and '2027-01-01'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBound", "line": 2, "column": 20}}
```

---

## Test: a time as the bound of a date

Each type reads its own forms.

### Case description

```yaml
gesBlock: case
id: temporal-bound-time-for-date
schemaApi: {"sources": ["schema :A as {\n  d: :Date between '17:00' and '2027-01-01'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBound", "line": 2, "column": 20}}
```

---

## Test: a lower bound after its upper bound

The lower bound lies below the upper one, as for numbers.

### Case description

```yaml
gesBlock: case
id: temporal-range-order
schemaApi: {"sources": ["schema :A as {\n  d: :Date between '2027-01-01' and '2026-01-01'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRange", "line": 2, "column": 20}}
```

---

## Test: a range of a Duration that is not exact

Only an exact Duration has a range.

### Case description

```yaml
gesBlock: case
id: temporal-range-duration
schemaApi: {"sources": ["schema :A as {\n  d: :Duration between 'PT1S' and 'PT2S'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRange", "line": 2, "column": 24}}
```

---

## Test: a range of a calendar Duration

Months and days have no order, so a calendar Duration has no range.

### Case description

```yaml
gesBlock: case
id: temporal-range-calendar
schemaApi: {"sources": ["schema :A as {\n  d: :Duration calendar between 'P1D' and 'P2D'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRange", "line": 2, "column": 33}}
```

---

## Test: exact after another type

Only a Duration is exact or calendar.

### Case description

```yaml
gesBlock: case
id: temporal-exact-date
schemaApi: {"sources": ["schema :A as {\n  d: :Date exact\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidConstraint", "line": 2, "column": 12}}
```

---

## Test: two forms of a Duration

A Duration takes one form.

### Case description

```yaml
gesBlock: case
id: temporal-exact-twice
schemaApi: {"sources": ["schema :A as {\n  d: :Duration exact calendar\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidConstraint", "line": 2, "column": 22}}
```

---

## Test: a number clause on a date

A date and time type takes no `integer`, `wrapping`, `step` or `delta`.

### Case description

```yaml
gesBlock: case
id: temporal-integer
schemaApi: {"sources": ["schema :A as {\n  d: :Date integer\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidConstraint", "line": 2, "column": 12}}
```

---

## Test: a step on a time

Steps on these types are not part of this step.

### Case description

```yaml
gesBlock: case
id: temporal-step
schemaApi: {"sources": ["schema :A as {\n  t: :Time step 1\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidConstraint", "line": 2, "column": 12}}
```

---

## Test: a default in no form of the type

A default reads in the forms of its type.

### Case description

```yaml
gesBlock: case
id: temporal-default-form
schemaApi: {"sources": ["schema :A as {\n  d: :Date default '2026-02-30'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidDefault", "line": 2, "column": 12}}
```

---

## Test: a default outside the range

A default lies within the range.

### Case description

```yaml
gesBlock: case
id: temporal-default-range
schemaApi: {"sources": ["schema :A as {\n  d: :Date between '2026-01-01' and '2026-12-31' default '2027-01-01'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidDefault", "line": 2, "column": 50}}
```

---

## Test: a calendar default of an exact Duration

An exact Duration holds no months or days.

### Case description

```yaml
gesBlock: case
id: temporal-default-exact
schemaApi: {"sources": ["schema :A as {\n  d: :Duration exact default 'P1D'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidDefault", "line": 2, "column": 22}}
```

---

## Test: a number as the default of a date

A default is the ISO text in quotes.

### Case description

```yaml
gesBlock: case
id: temporal-default-number
schemaApi: {"sources": ["schema :A as {\n  d: :Date default 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidDefault", "line": 2, "column": 12}}
```

---

## Test: a date as a key

Keys of these types are not part of this step.

### Case description

```yaml
gesBlock: case
id: temporal-key
schemaApi: {"sources": ["schema :A as {\n  d: :Date key\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidKey", "line": 2, "column": 3}}
```

---

## Test: a schema named like a date and time type

The seven names are built-in types.

### Case description

```yaml
gesBlock: case
id: temporal-reserved
schemaApi: {"sources": ["schema :Date as {\n  a: :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 1}}
```

---

## Test: a date with a range

The index above the lower bound takes the bits of the range: 365 days in 9 bits.

### Case description

```yaml
gesBlock: case
id: temporal-wire-range
schemaApi: {"sources": ["schema :Due as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n}\n"], "root": "Due", "encode": {"type": ":Due", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-12-16"}}]}, "decode": "5d01"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "5d01"}, "decoded": {"value": {"type": ":Due", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-12-16"}}]}, "byteCount": 2}}
```

---

## Test: the full ranges

Without a range each type takes its whole range: 22, 27, 19, 17, 49 and 49 bits.

### Case description

```yaml
gesBlock: case
id: temporal-wire-full
schemaApi: {"sources": ["schema :Full as {\n  d: :Date\n  t: :Time\n  w: :YearWeek\n  m: :YearMonth\n  i: :Instant\n  l: :DateTime\n}\n"], "root": "Full", "encode": {"type": ":Full", "entries": [{"key": "d", "value": {"type": ":Date", "value": "2026-12-16"}}, {"key": "i", "value": {"type": ":Instant", "value": "2026-12-16T09:30Z"}}, {"key": "l", "value": {"type": ":DateTime", "value": "2026-12-16T09:30:00.250"}}, {"key": "m", "value": {"type": ":YearMonth", "value": "2026-12"}}, {"key": "t", "value": {"type": ":Time", "value": "17:00"}}, {"key": "w", "value": {"type": ":YearWeek", "value": "2026-W51"}}]}, "decode": "7d4a0ba075e9da3973ef05b8980bb24487ae311764890e"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "7d4a0ba075e9da3973ef05b8980bb24487ae311764890e"}, "decoded": {"value": {"type": ":Full", "entries": [{"key": "d", "value": {"type": ":Date", "value": "2026-12-16"}}, {"key": "i", "value": {"type": ":Instant", "value": "2026-12-16T09:30Z"}}, {"key": "l", "value": {"type": ":DateTime", "value": "2026-12-16T09:30:00.250"}}, {"key": "m", "value": {"type": ":YearMonth", "value": "2026-12"}}, {"key": "t", "value": {"type": ":Time", "value": "17:00"}}, {"key": "w", "value": {"type": ":YearWeek", "value": "2026-W51"}}]}, "byteCount": 23}}
```

---

## Test: the parts of a Duration

A Duration writes months, days and milliseconds, each signed over its bound; an exact one only the milliseconds within its range, a calendar one months and days.

### Case description

```yaml
gesBlock: case
id: temporal-wire-durations
schemaApi: {"sources": ["schema :Spans as {\n  span: :Duration\n  exact: :Duration exact between 'PT0S' and 'PT2H'\n  cal: :Duration calendar\n}\n"], "root": "Spans", "encode": {"type": ":Spans", "entries": [{"key": "cal", "value": {"type": ":Duration", "value": "-P1Y2M3D"}}, {"key": "exact", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "span", "value": {"type": ":Duration", "value": "P1M2DT3S"}}]}, "decode": "b4d471e7de6e7f99c8f53d022e939652779d7b03"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "b4d471e7de6e7f99c8f53d022e939652779d7b03"}, "decoded": {"value": {"type": ":Spans", "entries": [{"key": "cal", "value": {"type": ":Duration", "value": "-P1Y2M3D"}}, {"key": "exact", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "span", "value": {"type": ":Duration", "value": "P1M2DT3S"}}]}, "byteCount": 20}}
```

---

## Test: a default and an absent value

A missing field takes its default; an optional one is absent.

### Case description

```yaml
gesBlock: case
id: temporal-wire-default
schemaApi: {"sources": ["schema :Shift as {\n  start: :Time default '1700'\n  at: :Instant optional\n}\n"], "root": "Shift", "encode": {"type": ":Shift", "entries": []}, "decode": "80d6a503"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "80d6a503"}, "decoded": {"value": {"type": ":Shift", "entries": [{"key": "at", "value": {"type": ":Nothing"}}, {"key": "start", "value": {"type": ":Time", "value": "17:00"}}]}, "byteCount": 4}}
```

---

## Test: date and time fields after a handle

Generated code holds the counts of date and time fields after a handle, whose id TypeScript holds as a bigint, as numbers too.

### Case description

```yaml
gesBlock: case
id: temporal-wire-after-handle
schemaApi: {"sources": ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nschema :Step as {\n  target: @Target\n  due: :Time default '12:00'\n  since: :Instant\n  day: :Date optional\n  week: :YearWeek\n  span: :Duration exact\n}\n"], "root": "Step", "encode": {"type": ":Step", "entries": [{"key": "day", "value": {"type": ":Date", "value": "2026-12-16"}}, {"key": "due", "value": {"type": ":Time", "value": "12:00"}}, {"key": "since", "value": {"type": ":Instant", "value": "2026-12-16T09:30Z"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "target", "value": {"type": ":Handle", "value": "@Target:7"}}, {"key": "week", "value": {"type": ":YearWeek", "value": "2026-W51"}}]}, "decode": "0700002e93022ee6822cd1b14f6969e7cc6fc627b9be47"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "0700002e93022ee6822cd1b14f6969e7cc6fc627b9be47"}, "decoded": {"value": {"type": ":Step", "entries": [{"key": "day", "value": {"type": ":Date", "value": "2026-12-16"}}, {"key": "due", "value": {"type": ":Time", "value": "12:00"}}, {"key": "since", "value": {"type": ":Instant", "value": "2026-12-16T09:30Z"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "target", "value": {"type": ":Handle", "value": "@Target:7"}}, {"key": "week", "value": {"type": ":YearWeek", "value": "2026-W51"}}]}, "byteCount": 23}}
```

---

## Test: a date outside the range

A value outside `between` is refused.

### Case description

```yaml
gesBlock: case
id: temporal-wire-out-of-range
schemaApi: {"sources": ["schema :Due as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n}\n"], "root": "Due", "encode": {"type": ":Due", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2027-01-01"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.outOfRange", "path": "due"}}}
```

---

## Test: a text for a date

A value of another kind is refused.

### Case description

```yaml
gesBlock: case
id: temporal-wire-mismatch
schemaApi: {"sources": ["schema :Due as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n}\n"], "root": "Due", "encode": {"type": ":Due", "entries": [{"key": "due", "value": {"type": ":Text", "value": "2026-12-16"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.typeMismatch", "path": "due"}}}
```

---

## Test: a time for a date

Each type takes values of its own kind.

### Case description

```yaml
gesBlock: case
id: temporal-wire-other-kind
schemaApi: {"sources": ["schema :Due as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n}\n"], "root": "Due", "encode": {"type": ":Due", "entries": [{"key": "due", "value": {"type": ":Time", "value": "17:00"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.typeMismatch", "path": "due"}}}
```

---

## Test: milliseconds in a calendar Duration

A part the form does not hold must be zero.

### Case description

```yaml
gesBlock: case
id: temporal-wire-calendar-time
schemaApi: {"sources": ["schema :Cal as {\n  cal: :Duration calendar\n}\n"], "root": "Cal", "encode": {"type": ":Cal", "entries": [{"key": "cal", "value": {"type": ":Duration", "value": "P1DT1S"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.outOfRange", "path": "cal"}}}
```

---

## Test: days in an exact Duration

An exact Duration holds no months or days.

### Case description

```yaml
gesBlock: case
id: temporal-wire-exact-days
schemaApi: {"sources": ["schema :Exa as {\n  exact: :Duration exact between 'PT0S' and 'PT2H'\n}\n"], "root": "Exa", "encode": {"type": ":Exa", "entries": [{"key": "exact", "value": {"type": ":Duration", "value": "P1D"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.outOfRange", "path": "exact"}}}
```

---

## Test: an exact Duration above its range

The milliseconds lie within `between`.

### Case description

```yaml
gesBlock: case
id: temporal-wire-exact-range
schemaApi: {"sources": ["schema :Exa as {\n  exact: :Duration exact between 'PT0S' and 'PT2H'\n}\n"], "root": "Exa", "encode": {"type": ":Exa", "entries": [{"key": "exact", "value": {"type": ":Duration", "value": "PT3H"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.outOfRange", "path": "exact.milliseconds"}}}
```

---

## Test: parts with mixed signs

No Duration has parts of different signs, so a decoder refuses them.

### Case description

```yaml
gesBlock: case
id: temporal-wire-mixed-signs
schemaApi: {"sources": ["schema :Cal as {\n  cal: :Duration calendar\n}\n"], "root": "Cal", "decode": "b4d465e7de00"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"error": {"code": "wire.outOfRange", "path": "cal"}}}
```

---

## Test: an index above the range

A decoder refuses an index above the range, as for every integer with a range.

### Case description

```yaml
gesBlock: case
id: temporal-wire-above
schemaApi: {"sources": ["schema :Due as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n}\n"], "root": "Due", "decode": "ff01"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"error": {"code": "wire.invalidIndex", "path": "due"}}}
```

---

## Test: the dump of date and time fields

A dump writes each count as its canonical text and the parts of a Duration as integers.

### Case description

```yaml
gesBlock: case
id: temporal-dump
schemaApi: {"sources": ["schema :Spans as {\n  span: :Duration\n  exact: :Duration exact between 'PT0S' and 'PT2H'\n  cal: :Duration calendar\n}\n"], "root": "Spans", "dump": "b4d471e7de6e7f99c8f53d022e939652779d7b03"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"dump": {"text": "span.months bit=0 width=18 value=1\nspan.days bit=18 width=23 value=2\nspan.milliseconds bit=41 width=50 value=3000\nexact.milliseconds bit=91 width=23 value=5400000\ncal.months bit=114 width=18 value=-14\ncal.days bit=132 width=23 value=-3\nbytes 20\n", "valid": true}}
```

---

## Test: the dump of a date

A count prints as the canonical text of its type.

### Case description

```yaml
gesBlock: case
id: temporal-dump-date
schemaApi: {"sources": ["schema :Due as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n}\n"], "root": "Due", "dump": "5d01"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"dump": {"text": "due bit=0 width=9 value=2026-12-16\nbytes 2\n", "valid": true}}
```

---

## Test: quoted ISO text in a checked document

A date and time field reads its quoted text in any form of the type.

### Case description

```yaml
gesBlock: case
id: temporal-document-text
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "document": ":Schema(:Task)\ndue: '2026-12-16'\nstart: '1700'\nspan: 'P1M'\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: the explicit form in a checked document

The form reads everywhere.

### Case description

```yaml
gesBlock: case
id: temporal-document-form
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "document": ":Schema(:Task)\ndue: :Date(\"2026-12-16\")\nstart: :Time(hour: 17, minute: 0)\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: text in no form of the type

A quoted text the type does not read is no valid literal.

### Case description

```yaml
gesBlock: case
id: temporal-document-invalid
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "document": ":Schema(:Task)\ndue: '2026-12-32'\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.invalidLiteral", "line": 2, "column": 6}}}
```

---

## Test: a date outside the range

A value outside `between` is out of range.

### Case description

```yaml
gesBlock: case
id: temporal-document-range
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "document": ":Schema(:Task)\ndue: '2027-01-01'\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.outOfRange", "line": 2, "column": 6}}}
```

---

## Test: a form outside the range

The form takes the same range.

### Case description

```yaml
gesBlock: case
id: temporal-document-form-range
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "document": ":Schema(:Task)\ndue: :Date(\"2025-12-31\")\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.outOfRange", "line": 2, "column": 6}}}
```

---

## Test: a number for a date

A value of another kind is the wrong type.

### Case description

```yaml
gesBlock: case
id: temporal-document-kind
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "document": ":Schema(:Task)\ndue: 3\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 6}}}
```

---

## Test: the form of another type

A Time form is no Date.

### Case description

```yaml
gesBlock: case
id: temporal-document-other-form
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "document": ":Schema(:Task)\ndue: :Time(\"17:00\")\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 6}}}
```

---

## Test: time in a calendar Duration

A calendar Duration holds no time.

### Case description

```yaml
gesBlock: case
id: temporal-document-calendar
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "document": ":Schema(:Task)\ndue: '2026-12-16'\nspan: 'PT1H'\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.outOfRange", "line": 3, "column": 7}}}
```

---

## Test: reading and printing a checked document

The value holds dates and times; printing writes their quoted canonical text.

### Case description

```yaml
gesBlock: case
id: temporal-document-read
schemaApi: {"sources": ["schema :Task as {\n  due: :Date between '2026-01-01' and '2026-12-31'\n  start: :Time optional\n  span: :Duration calendar optional\n}\n"], "readDocument": {"text": ":Schema(:Task)\ndue: '20261216'\nstart: :Time(\"17:00:00\")\n", "expected": ["Task"], "print": true}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "Task", "value": {"type": ":Task", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-12-16"}}, {"key": "start", "value": {"type": ":Time", "value": "17:00"}}]}, "printed": ":Schema(:Task)\ndue: \"2026-12-16\"\nstart: \"17:00\"\n"}}
```
