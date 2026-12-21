---
formatVersion: 1
suiteId: api.schema-computed-temporal
title: GES date and time values in computed fields
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
requires:
  optional: [temporal]
---

# GES date and time values in computed fields

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies [date and time values in computed fields](../../../specs/Schemas.md#computed-date-and-time): their
comparisons and numeric parts, `has value`, `default` and choices of them, and the refusals of everything else.

---

## Test: the parts and comparisons of every type

The numeric parts are whole numbers: 2025-12-29 is the Monday of week 1 of 2026. Two dates compare by their days, an exact Duration by its milliseconds, and a calendar Duration equals itself.

### Case description

```yaml
gesBlock: case
id: decode-computed-temporal
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date\n  start: :Date optional\n  shift: :Time\n  stamp: :Instant\n  local: :DateTime\n  week: :YearWeek\n  month: :YearMonth\n  span: :Duration exact between 'PT0S' and 'PT40H'\n  limit: :Duration exact optional\n  cal: :Duration calendar\n  dates: :List(:Date) max 3\n  year: :Number integer computed by due.year\n  monthDay: :Number integer computed by due.month * 100 + due.day\n  weekday: :Number integer computed by due.weekday\n  dayOfYear: :Number integer computed by due.dayOfYear\n  isoWeek: :Number integer computed by due.weekYear * 100 + due.week\n  minutes: :Number integer computed by shift.hour * 60 + shift.minute\n  seconds: :Number computed by shift.second + shift.millisecond / 1000\n  localParts: :Number integer computed by local.year * 10000 + local.month * 100 + local.day\n  localTime: :Number integer computed by local.hour * 3600000 + local.minute * 60000 + local.second * 1000 + local.millisecond\n  localWeek: :Number integer computed by local.weekYear * 1000 + local.week * 10 + local.weekday\n  epoch: :Number integer computed by stamp.epochMilliseconds\n  weekParts: :Number integer computed by week.weekYear * 100 + week.week\n  monthParts: :Number integer computed by month.year * 100 + month.month\n  monthDays: :Number integer computed by month.days\n  calParts: :Number integer computed by cal.months * 1000 + cal.days\n  spanHours: :Number computed by span.milliseconds / 3600000\n  startYear: :Number integer optional computed by start.year\n  fallbackYear: :Number integer computed by start.year default 0\n  early: :Boolean computed by start has value and due < start\n  notLater: :Boolean computed by (due <= start) default true\n  same: :Boolean computed by (due = start) default false\n  other: :Boolean computed by due <> (start default due)\n    pick: :Number integer computed by (start default due).dayOfYear\n  chosen: :Number integer computed by (start when start has value and start > due, otherwise due).month\n  longer: :Boolean computed by (span > limit) default false\n  noLonger: :Boolean computed by not (span <= limit) default false\n  sameCal: :Boolean computed by cal = cal\n  later: :Number integer computed by dates[:count d where d > due]\n  anyBefore: :Boolean computed by dates[:any d where d < due]\n}\n"], "root": "Plan", "encode": {"type": ":Plan", "entries": [{"key": "cal", "value": {"type": ":Duration", "value": "-P1Y2M3D"}}, {"key": "dates", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-01-01"}, {"type": ":Date", "value": "2025-12-29"}, {"type": ":Date", "value": "2024-02-29"}]}}, {"key": "due", "value": {"type": ":Date", "value": "2025-12-29"}}, {"key": "limit", "value": {"type": ":Duration", "value": "PT1H"}}, {"key": "local", "value": {"type": ":DateTime", "value": "2027-01-01T23:59:59.999"}}, {"key": "month", "value": {"type": ":YearMonth", "value": "2028-02"}}, {"key": "shift", "value": {"type": ":Time", "value": "17:45:30.250"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "stamp", "value": {"type": ":Instant", "value": "2026-12-16T09:30Z"}}, {"key": "start", "value": {"type": ":Date", "value": "2026-02-14"}}, {"key": "week", "value": {"type": ":YearWeek", "value": "2026-W01"}}]}, "decode": "1d494ba6a445f1ef79c0c55c90253afe0fbecb4b74ec72a6e00b709914fc131d24d7f7a894baebdcdb20494b47d20268b400"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "1d494ba6a445f1ef79c0c55c90253afe0fbecb4b74ec72a6e00b709914fc131d24d7f7a894baebdcdb20494b47d20268b400"}, "decoded": {"value": {"type": ":Plan", "entries": [{"key": "anyBefore", "value": {"type": ":Boolean", "value": "true"}}, {"key": "cal", "value": {"type": ":Duration", "value": "-P1Y2M3D"}}, {"key": "calParts", "value": {"type": ":Number.int64", "value": "-14003"}}, {"key": "chosen", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "dates", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-01-01"}, {"type": ":Date", "value": "2025-12-29"}, {"type": ":Date", "value": "2024-02-29"}]}}, {"key": "dayOfYear", "value": {"type": ":Number.int64", "value": "363"}}, {"key": "due", "value": {"type": ":Date", "value": "2025-12-29"}}, {"key": "early", "value": {"type": ":Boolean", "value": "true"}}, {"key": "epoch", "value": {"type": ":Number.int64", "value": "1797413400000"}}, {"key": "fallbackYear", "value": {"type": ":Number.int64", "value": "2026"}}, {"key": "isoWeek", "value": {"type": ":Number.int64", "value": "202601"}}, {"key": "later", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "limit", "value": {"type": ":Duration", "value": "PT1H"}}, {"key": "local", "value": {"type": ":DateTime", "value": "2027-01-01T23:59:59.999"}}, {"key": "localParts", "value": {"type": ":Number.int64", "value": "20270101"}}, {"key": "localTime", "value": {"type": ":Number.int64", "value": "86399999"}}, {"key": "localWeek", "value": {"type": ":Number.int64", "value": "2026535"}}, {"key": "longer", "value": {"type": ":Boolean", "value": "true"}}, {"key": "minutes", "value": {"type": ":Number.int64", "value": "1065"}}, {"key": "month", "value": {"type": ":YearMonth", "value": "2028-02"}}, {"key": "monthDay", "value": {"type": ":Number.int64", "value": "1229"}}, {"key": "monthDays", "value": {"type": ":Number.int64", "value": "29"}}, {"key": "monthParts", "value": {"type": ":Number.int64", "value": "202802"}}, {"key": "noLonger", "value": {"type": ":Boolean", "value": "true"}}, {"key": "notLater", "value": {"type": ":Boolean", "value": "true"}}, {"key": "other", "value": {"type": ":Boolean", "value": "true"}}, {"key": "pick", "value": {"type": ":Number.int64", "value": "45"}}, {"key": "same", "value": {"type": ":Boolean", "value": "false"}}, {"key": "sameCal", "value": {"type": ":Boolean", "value": "true"}}, {"key": "seconds", "value": {"type": ":Number.binary64", "value": "30.25"}}, {"key": "shift", "value": {"type": ":Time", "value": "17:45:30.250"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "spanHours", "value": {"type": ":Number.binary64", "value": "1.5"}}, {"key": "stamp", "value": {"type": ":Instant", "value": "2026-12-16T09:30Z"}}, {"key": "start", "value": {"type": ":Date", "value": "2026-02-14"}}, {"key": "startYear", "value": {"type": ":Number.int64", "value": "2026"}}, {"key": "week", "value": {"type": ":YearWeek", "value": "2026-W01"}}, {"key": "weekParts", "value": {"type": ":Number.int64", "value": "202601"}}, {"key": "weekday", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "year", "value": {"type": ":Number.int64", "value": "2025"}}]}, "byteCount": 50}}
```

---

## Test: absent values and the edges of the ranges

An absent date makes its comparisons and parts nothing, which `has value` and `default` catch; an optional computed field is then absent.

### Case description

```yaml
gesBlock: case
id: decode-computed-temporal-absent
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date\n  start: :Date optional\n  shift: :Time\n  stamp: :Instant\n  local: :DateTime\n  week: :YearWeek\n  month: :YearMonth\n  span: :Duration exact between 'PT0S' and 'PT40H'\n  limit: :Duration exact optional\n  cal: :Duration calendar\n  dates: :List(:Date) max 3\n  year: :Number integer computed by due.year\n  monthDay: :Number integer computed by due.month * 100 + due.day\n  weekday: :Number integer computed by due.weekday\n  dayOfYear: :Number integer computed by due.dayOfYear\n  isoWeek: :Number integer computed by due.weekYear * 100 + due.week\n  minutes: :Number integer computed by shift.hour * 60 + shift.minute\n  seconds: :Number computed by shift.second + shift.millisecond / 1000\n  localParts: :Number integer computed by local.year * 10000 + local.month * 100 + local.day\n  localTime: :Number integer computed by local.hour * 3600000 + local.minute * 60000 + local.second * 1000 + local.millisecond\n  localWeek: :Number integer computed by local.weekYear * 1000 + local.week * 10 + local.weekday\n  epoch: :Number integer computed by stamp.epochMilliseconds\n  weekParts: :Number integer computed by week.weekYear * 100 + week.week\n  monthParts: :Number integer computed by month.year * 100 + month.month\n  monthDays: :Number integer computed by month.days\n  calParts: :Number integer computed by cal.months * 1000 + cal.days\n  spanHours: :Number computed by span.milliseconds / 3600000\n  startYear: :Number integer optional computed by start.year\n  fallbackYear: :Number integer computed by start.year default 0\n  early: :Boolean computed by start has value and due < start\n  notLater: :Boolean computed by (due <= start) default true\n  same: :Boolean computed by (due = start) default false\n  other: :Boolean computed by due <> (start default due)\n    pick: :Number integer computed by (start default due).dayOfYear\n  chosen: :Number integer computed by (start when start has value and start > due, otherwise due).month\n  longer: :Boolean computed by (span > limit) default false\n  noLonger: :Boolean computed by not (span <= limit) default false\n  sameCal: :Boolean computed by cal = cal\n  later: :Number integer computed by dates[:count d where d > due]\n  anyBefore: :Boolean computed by dates[:any d where d < due]\n}\n"], "root": "Plan", "encode": {"type": ":Plan", "entries": [{"key": "cal", "value": {"type": ":Duration", "value": "P0D"}}, {"key": "dates", "value": {"type": ":List", "items": []}}, {"key": "due", "value": {"type": ":Date", "value": "0001-01-01"}}, {"key": "local", "value": {"type": ":DateTime", "value": "9999-12-31T00:00"}}, {"key": "month", "value": {"type": ":YearMonth", "value": "0001-01"}}, {"key": "shift", "value": {"type": ":Time", "value": "00:00"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT0S"}}, {"key": "stamp", "value": {"type": ":Instant", "value": "0001-01-01T00:00Z"}}, {"key": "week", "value": {"type": ":YearWeek", "value": "9999-W52"}}]}, "decode": "00000000000000000000000000c032f9d6f7a85f7f000000000060963aeddc1b"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "00000000000000000000000000c032f9d6f7a85f7f000000000060963aeddc1b"}, "decoded": {"value": {"type": ":Plan", "entries": [{"key": "anyBefore", "value": {"type": ":Boolean", "value": "false"}}, {"key": "cal", "value": {"type": ":Duration", "value": "PT0S"}}, {"key": "calParts", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "chosen", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "dates", "value": {"type": ":List", "items": []}}, {"key": "dayOfYear", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "due", "value": {"type": ":Date", "value": "0001-01-01"}}, {"key": "early", "value": {"type": ":Boolean", "value": "false"}}, {"key": "epoch", "value": {"type": ":Number.int64", "value": "-62135596800000"}}, {"key": "fallbackYear", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "isoWeek", "value": {"type": ":Number.int64", "value": "101"}}, {"key": "later", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "limit", "value": {"type": ":Nothing"}}, {"key": "local", "value": {"type": ":DateTime", "value": "9999-12-31T00:00"}}, {"key": "localParts", "value": {"type": ":Number.int64", "value": "99991231"}}, {"key": "localTime", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "localWeek", "value": {"type": ":Number.int64", "value": "9999525"}}, {"key": "longer", "value": {"type": ":Boolean", "value": "false"}}, {"key": "minutes", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "month", "value": {"type": ":YearMonth", "value": "0001-01"}}, {"key": "monthDay", "value": {"type": ":Number.int64", "value": "101"}}, {"key": "monthDays", "value": {"type": ":Number.int64", "value": "31"}}, {"key": "monthParts", "value": {"type": ":Number.int64", "value": "101"}}, {"key": "noLonger", "value": {"type": ":Boolean", "value": "false"}}, {"key": "notLater", "value": {"type": ":Boolean", "value": "true"}}, {"key": "other", "value": {"type": ":Boolean", "value": "false"}}, {"key": "pick", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "same", "value": {"type": ":Boolean", "value": "false"}}, {"key": "sameCal", "value": {"type": ":Boolean", "value": "true"}}, {"key": "seconds", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "shift", "value": {"type": ":Time", "value": "00:00"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT0S"}}, {"key": "spanHours", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "stamp", "value": {"type": ":Instant", "value": "0001-01-01T00:00Z"}}, {"key": "start", "value": {"type": ":Nothing"}}, {"key": "startYear", "value": {"type": ":Nothing"}}, {"key": "week", "value": {"type": ":YearWeek", "value": "9999-W52"}}, {"key": "weekParts", "value": {"type": ":Number.int64", "value": "999952"}}, {"key": "weekday", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "year", "value": {"type": ":Number.int64", "value": "1"}}]}, "byteCount": 32}}
```

---

## Test: equal values

Equal dates and Durations are neither earlier nor later.

### Case description

```yaml
gesBlock: case
id: decode-computed-temporal-equal
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date\n  start: :Date optional\n  shift: :Time\n  stamp: :Instant\n  local: :DateTime\n  week: :YearWeek\n  month: :YearMonth\n  span: :Duration exact between 'PT0S' and 'PT40H'\n  limit: :Duration exact optional\n  cal: :Duration calendar\n  dates: :List(:Date) max 3\n  year: :Number integer computed by due.year\n  monthDay: :Number integer computed by due.month * 100 + due.day\n  weekday: :Number integer computed by due.weekday\n  dayOfYear: :Number integer computed by due.dayOfYear\n  isoWeek: :Number integer computed by due.weekYear * 100 + due.week\n  minutes: :Number integer computed by shift.hour * 60 + shift.minute\n  seconds: :Number computed by shift.second + shift.millisecond / 1000\n  localParts: :Number integer computed by local.year * 10000 + local.month * 100 + local.day\n  localTime: :Number integer computed by local.hour * 3600000 + local.minute * 60000 + local.second * 1000 + local.millisecond\n  localWeek: :Number integer computed by local.weekYear * 1000 + local.week * 10 + local.weekday\n  epoch: :Number integer computed by stamp.epochMilliseconds\n  weekParts: :Number integer computed by week.weekYear * 100 + week.week\n  monthParts: :Number integer computed by month.year * 100 + month.month\n  monthDays: :Number integer computed by month.days\n  calParts: :Number integer computed by cal.months * 1000 + cal.days\n  spanHours: :Number computed by span.milliseconds / 3600000\n  startYear: :Number integer optional computed by start.year\n  fallbackYear: :Number integer computed by start.year default 0\n  early: :Boolean computed by start has value and due < start\n  notLater: :Boolean computed by (due <= start) default true\n  same: :Boolean computed by (due = start) default false\n  other: :Boolean computed by due <> (start default due)\n    pick: :Number integer computed by (start default due).dayOfYear\n  chosen: :Number integer computed by (start when start has value and start > due, otherwise due).month\n  longer: :Boolean computed by (span > limit) default false\n  noLonger: :Boolean computed by not (span <= limit) default false\n  sameCal: :Boolean computed by cal = cal\n  later: :Number integer computed by dates[:count d where d > due]\n  anyBefore: :Boolean computed by dates[:any d where d < due]\n}\n"], "root": "Plan", "encode": {"type": ":Plan", "entries": [{"key": "cal", "value": {"type": ":Duration", "value": "-P1Y2M3D"}}, {"key": "dates", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-01-01"}, {"type": ":Date", "value": "2025-12-29"}, {"type": ":Date", "value": "2024-02-29"}]}}, {"key": "due", "value": {"type": ":Date", "value": "2024-02-29"}}, {"key": "limit", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "local", "value": {"type": ":DateTime", "value": "2027-01-01T23:59:59.999"}}, {"key": "month", "value": {"type": ":YearMonth", "value": "2028-02"}}, {"key": "shift", "value": {"type": ":Time", "value": "17:45:30.250"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "stamp", "value": {"type": ":Instant", "value": "2026-12-16T09:30Z"}}, {"key": "start", "value": {"type": ":Date", "value": "2024-02-29"}}, {"key": "week", "value": {"type": ":YearWeek", "value": "2026-W01"}}]}, "decode": "80464b40a345f1ef79c0c55c90253afe0fbecb4b74ec72a6e00b709914fccdf824d7f7a894baebdcdb20494b47d20268b400"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "80464b40a345f1ef79c0c55c90253afe0fbecb4b74ec72a6e00b709914fccdf824d7f7a894baebdcdb20494b47d20268b400"}, "decoded": {"value": {"type": ":Plan", "entries": [{"key": "anyBefore", "value": {"type": ":Boolean", "value": "false"}}, {"key": "cal", "value": {"type": ":Duration", "value": "-P1Y2M3D"}}, {"key": "calParts", "value": {"type": ":Number.int64", "value": "-14003"}}, {"key": "chosen", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "dates", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-01-01"}, {"type": ":Date", "value": "2025-12-29"}, {"type": ":Date", "value": "2024-02-29"}]}}, {"key": "dayOfYear", "value": {"type": ":Number.int64", "value": "60"}}, {"key": "due", "value": {"type": ":Date", "value": "2024-02-29"}}, {"key": "early", "value": {"type": ":Boolean", "value": "false"}}, {"key": "epoch", "value": {"type": ":Number.int64", "value": "1797413400000"}}, {"key": "fallbackYear", "value": {"type": ":Number.int64", "value": "2024"}}, {"key": "isoWeek", "value": {"type": ":Number.int64", "value": "202409"}}, {"key": "later", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "limit", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "local", "value": {"type": ":DateTime", "value": "2027-01-01T23:59:59.999"}}, {"key": "localParts", "value": {"type": ":Number.int64", "value": "20270101"}}, {"key": "localTime", "value": {"type": ":Number.int64", "value": "86399999"}}, {"key": "localWeek", "value": {"type": ":Number.int64", "value": "2026535"}}, {"key": "longer", "value": {"type": ":Boolean", "value": "false"}}, {"key": "minutes", "value": {"type": ":Number.int64", "value": "1065"}}, {"key": "month", "value": {"type": ":YearMonth", "value": "2028-02"}}, {"key": "monthDay", "value": {"type": ":Number.int64", "value": "229"}}, {"key": "monthDays", "value": {"type": ":Number.int64", "value": "29"}}, {"key": "monthParts", "value": {"type": ":Number.int64", "value": "202802"}}, {"key": "noLonger", "value": {"type": ":Boolean", "value": "false"}}, {"key": "notLater", "value": {"type": ":Boolean", "value": "true"}}, {"key": "other", "value": {"type": ":Boolean", "value": "false"}}, {"key": "pick", "value": {"type": ":Number.int64", "value": "60"}}, {"key": "same", "value": {"type": ":Boolean", "value": "true"}}, {"key": "sameCal", "value": {"type": ":Boolean", "value": "true"}}, {"key": "seconds", "value": {"type": ":Number.binary64", "value": "30.25"}}, {"key": "shift", "value": {"type": ":Time", "value": "17:45:30.250"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1H30M"}}, {"key": "spanHours", "value": {"type": ":Number.binary64", "value": "1.5"}}, {"key": "stamp", "value": {"type": ":Instant", "value": "2026-12-16T09:30Z"}}, {"key": "start", "value": {"type": ":Date", "value": "2024-02-29"}}, {"key": "startYear", "value": {"type": ":Number.int64", "value": "2024"}}, {"key": "week", "value": {"type": ":YearWeek", "value": "2026-W01"}}, {"key": "weekParts", "value": {"type": ":Number.int64", "value": "202601"}}, {"key": "weekday", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "year", "value": {"type": ":Number.int64", "value": "2024"}}]}, "byteCount": 50}}
```

---

## Test: the canonical form of parts and comparisons

A part is `(part name operand)`, a comparison takes the prefix form of numbers.

### Case description

```yaml
gesBlock: case
id: canonical-computed-temporal
schemaApi: {"sources": ["schema :Shift as {\n  day: :Date\n  end: :Date optional\n  span: :Duration exact\n  year: :Number integer computed by day.year\n  open: :Boolean computed by (day < end) default true\n  long: :Boolean computed by span >= span\n}\n"], "root": "Shift", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Shift\nfield day Date\nfield end Date optional\nfield span Duration exact\ncomputed year Number integer (part year (field day))\ncomputed open Boolean (default (less (field day) (field end)) (true))\ncomputed long Boolean (greaterOrEqual (field span) (field span))\n", "hash": "e90378dd9e0d549e"}
```

---

## Test: arithmetic on a date

Arithmetic with dates and times waits for a later step.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-arithmetic
schemaApi: {"sources": ["schema :A as {\n  due: :Date\n  span: :Duration calendar\n  next: :Number computed by (due + span).day\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 4, "column": 30}}
```

---

## Test: a date compared with a time

Both sides of a comparison are of one type.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-types
schemaApi: {"sources": ["schema :A as {\n  due: :Date\n  at: :Time\n  late: :Boolean computed by due < at\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 4, "column": 36}}
```

---

## Test: a date compared with a number

A date is no number.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-number
schemaApi: {"sources": ["schema :A as {\n  due: :Date\n  late: :Boolean computed by due > 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 3, "column": 36}}
```

---

## Test: the order of Durations that are not exact

Months and days have no fixed length, so only exact Durations compare in order.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-duration-order
schemaApi: {"sources": ["schema :A as {\n  span: :Duration\n  limit: :Duration exact\n  long: :Boolean computed by span > limit\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 4, "column": 30}}
```

---

## Test: the text of a date

A computed field reads no text.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-iso
schemaApi: {"sources": ["schema :A as {\n  due: :Date\n  n: :Number computed by due.iso\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 3, "column": 30}}
```

---

## Test: a part the type does not have

A date has no hour.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-part
schemaApi: {"sources": ["schema :A as {\n  due: :Date\n  n: :Number computed by due.hour\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 3, "column": 30}}
```

---

## Test: a computed date

A computed field is no date or time yet.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-field
schemaApi: {"sources": ["schema :A as {\n  due: :Date\n  copy: :Date computed by due\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 3, "column": 3}}
```

---

## Test: the larger of two dates

`min of`, `max of` and `clamp` take numbers.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-max
schemaApi: {"sources": ["schema :A as {\n  due: :Date\n  start: :Date\n  n: :Number computed by (max of due and start).day\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 4, "column": 34}}
```

---

## Test: an optional date without a guard

A comparison with an absent date gives nothing.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-absent
schemaApi: {"sources": ["schema :A as {\n  due: :Date\n  start: :Date optional\n  late: :Boolean computed by due > start\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.computedMayBeAbsent", "line": 4, "column": 30}}
```

---

## Test: the wall clock

Computed fields never read the wall clock; `:host.now()` is no expression of a schema.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-now
schemaApi: {"sources": ["schema :A as {\n  at: :Instant\n  late: :Boolean computed by at < :host.now()\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax"}}
```

---

## Test: a sum of dates

A sum adds numbers.

### Case description

```yaml
gesBlock: case
id: error-computed-temporal-sum
schemaApi: {"sources": ["schema :A as {\n  dates: :List(:Date) max 3\n  n: :Number computed by dates[:sum d => d]\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 3, "column": 42}}
```
