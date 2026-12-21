---
formatVersion: 1
suiteId: compile.date-time
title: "Date and time binding errors"
kind: compileError
level: atomic
categories: [conformance, compiler]
requires:
  optional: [temporal]
---

# Date and time binding errors

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

A [date and time](../../../specs/Semantics/Time.md#binding-errors) constructor or cast with constant arguments that make
no value, and a delay that is statically no exact Duration or time quantity, are `validate.invalidTypeConstructor`.

---

## Test: a constant date text out of range

A constant text that is no Date, here month 13.

### Case description

```yaml
gesBlock: case
id: month-thirteen
sources:
  - name: month-thirteen.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :Date("2026-13-01"))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: month-thirteen.ges, line: 3, column: 20 }
```

---

## Test: a constant text cast that is no Time

A constant cast whose text is not in the target's form.

### Case description

```yaml
gesBlock: case
id: text-cast
sources:
  - name: text-cast.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: 'x' as :Time)
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: text-cast.ges, line: 3, column: 20 }
```

---

## Test: constant numeric arguments that make no date

2026-02-30 does not exist.

### Case description

```yaml
gesBlock: case
id: february-thirty
sources:
  - name: february-thirty.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :Date(2026, 2, 30))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: february-thirty.ges, line: 3, column: 20 }
```

---

## Test: a fractional day

Numeric arguments must be integers.

### Case description

```yaml
gesBlock: case
id: fraction-argument
sources:
  - name: fraction-argument.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :Date(2026, 1, 1.5))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: fraction-argument.ges, line: 3, column: 20 }
```

---

## Test: a leap second

Seconds may not be 60.

### Case description

```yaml
gesBlock: case
id: leap-second
sources:
  - name: leap-second.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :Time(23, 59, 60))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: leap-second.ges, line: 3, column: 20 }
```

---

## Test: a constant offset of 25 hours

An offset must be whole minutes under 24 hours.

### Case description

```yaml
gesBlock: case
id: offset-out-of-range
sources:
  - name: offset-out-of-range.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :DateTime(:Instant("2026-12-16T10:00Z"), offset: '+25:00'))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: offset-out-of-range.ges, line: 3, column: 20 }
```

---

## Test: a Date with two numeric arguments

A shape outside the constructor forms.

### Case description

```yaml
gesBlock: case
id: missing-day
sources:
  - name: missing-day.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :Date(2026, 1))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: missing-day.ges, line: 3, column: 20 }
```

---

## Test: a Duration with an unknown label

The Duration labels are the part names.

### Case description

```yaml
gesBlock: case
id: unknown-label
sources:
  - name: unknown-label.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :Duration(years: 1, fortnights: 2))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: unknown-label.ges, line: 3, column: 20 }
```

---

## Test: constant Duration parts with mixed signs

All nonzero parts of a Duration have one sign.

### Case description

```yaml
gesBlock: case
id: mixed-signs
sources:
  - name: mixed-signs.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :Duration(days: 1, hours: -1))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: mixed-signs.ges, line: 3, column: 20 }
```

---

## Test: a day is not a moment

`:Instant` refuses a date without a time and offset.

### Case description

```yaml
gesBlock: case
id: day-as-instant
sources:
  - name: day-as-instant.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: :Instant("2026-12-16"))
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: day-as-instant.ges, line: 3, column: 20 }
```

---

## Test: a date-time without an offset is no Instant

The constant cast has no zone.

### Case description

```yaml
gesBlock: case
id: local-as-instant
sources:
  - name: local-as-instant.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Done(value: '2026-12-16T10:00' as :Instant)
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: local-as-instant.ges, line: 3, column: 20 }
```

---

## Test: a constant calendar Duration as a delay

A delay needs an exact Duration.

### Case description

```yaml
gesBlock: case
id: calendar-delay
sources:
  - name: calendar-delay.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit after :Duration("P1M") Ping()
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: calendar-delay.ges, line: 3, column: 14 }
```

---

## Test: a Date as a delay

A delay statically of another kind.

### Case description

```yaml
gesBlock: case
id: date-delay
sources:
  - name: date-delay.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit after :Date("2026-12-16") Ping()
}
on Ping {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidTypeConstructor, sourceName: date-delay.ges, line: 3, column: 14 }
```

---

## Test: scale on a date field

A transaction verb `scale` has no factor for a date or time field, while `add`, `subtract`, `raise` and `lower` apply.

### Case description

```yaml
gesBlock: case
id: scale-date-field
sources:
  - name: scale-date-field.ges
    program: main
```

### Source code under test

```ges
module main
record :Task as { due: :Date default :Date('2026-01-31'), span: :Duration }
handle @Task of :Task with id :Number integer between 1 and 99
on Go {
  transaction {
    add :Duration('P1D') to @Task(1).due
    raise @Task(1).due to at least :Date('2026-03-01')
    scale @Task(1).span by 2
  }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, symbol: "scale", sourceName: scale-date-field.ges, line: 8, column: 5 }
```

---

## Test: the host clock takes no argument

`:host.now()` of the standard host library has no parameters, so a call with an argument names no function of the library.

### Case description

```yaml
gesBlock: case
id: host-now-argument
sources:
  - name: host-now-argument.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  emit Out(now: :host.now(1))
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.missingCallable, symbol: "host.now", sourceName: host-now-argument.ges, line: 3, column: 17 }
```
