---
formatVersion: 1
suiteId: "runtime.predicates-functions"
title: "RuntimePredicatesFunctions"
categories: [conformance]
---

# RuntimePredicatesFunctions

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies function and predicate calls, cross-source definitions, frames, and returned values.

---

## Test: predicates and functions are reusable in expressions and collections

This runtime case exercises “predicates and functions are reusable in expressions and collections” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0001
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "predicates and functions are reusable in expressions and collections.ges"
    program: main
```

### Source code under test

```ges
predicate wounded(_ unit) be unit.hp < unit.maxHp
function woundedUnits(_ units) be units[:filter unit where unit is wounded]

on Start(unit, units) {
  let byCall be wounded(unit)
  let byPredicate be unit is wounded
  let woundedList be woundedUnits(units)
  emit Done(byCall: byCall, byPredicate: byPredicate, woundedCount: woundedList[:count], first: woundedList[1].name, second: woundedList[2].name)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "unit"
          value:
            type: ":Map"
            entries:
              - key: "name"
                value:
                  type: ":Text"
                  value: "Ada"
              - key: "hp"
                value:
                  type: ":Number.int64"
                  value: "2"
              - key: "maxHp"
                value:
                  type: ":Number.int64"
                  value: "5"
        - name: "units"
          value:
            type: ":List"
            items:
              - type: ":Map"
                entries:
                  - key: "name"
                    value:
                      type: ":Text"
                      value: "Ada"
                  - key: "hp"
                    value:
                      type: ":Number.int64"
                      value: "2"
                  - key: "maxHp"
                    value:
                      type: ":Number.int64"
                      value: "5"
              - type: ":Map"
                entries:
                  - key: "name"
                    value:
                      type: ":Text"
                      value: "Bert"
                  - key: "hp"
                    value:
                      type: ":Number.int64"
                      value: "4"
                  - key: "maxHp"
                    value:
                      type: ":Number.int64"
                      value: "4"
              - type: ":Map"
                entries:
                  - key: "name"
                    value:
                      type: ":Text"
                      value: "Cara"
                  - key: "hp"
                    value:
                      type: ":Number.int64"
                      value: "1"
                  - key: "maxHp"
                    value:
                      type: ":Number.int64"
                      value: "3"
    local:
      - name: "Done"
        args:
          - name: "byCall"
            value:
              type: ":Boolean"
              value: true
          - name: "byPredicate"
            value:
              type: ":Boolean"
              value: true
          - name: "woundedCount"
            value:
              type: ":Number.int64"
              value: "2"
          - name: "first"
            value:
              type: ":Text"
              value: "Ada"
          - name: "second"
            value:
              type: ":Text"
              value: "Cara"
```

---

## Test: predicates and functions are lenient when expected keys are missing

This runtime case exercises “predicates and functions are lenient when expected keys are missing” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0002
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "predicates and functions are lenient when expected keys are missing.ges"
    program: main
```

### Source code under test

```ges
predicate wounded(_ unit) be unit.hp < unit.maxHp
function woundedUnits(_ units) be units[:filter unit where unit is wounded]

on Start(unit, units) {
  let byCall be wounded(unit)
  let byPredicate be unit is wounded
  let woundedList be woundedUnits(units)
  emit Done(byCall: byCall, byPredicate: byPredicate, woundedCount: woundedList[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "unit"
          value:
            type: ":Map"
            entries:
              - key: "name"
                value:
                  type: ":Text"
                  value: "NoHp"
        - name: "units"
          value:
            type: ":List"
            items:
              - type: ":Map"
                entries:
                  - key: "name"
                    value:
                      type: ":Text"
                      value: "NoHp"
              - type: ":Map"
                entries:
                  - key: "name"
                    value:
                      type: ":Text"
                      value: "Healthy"
                  - key: "hp"
                    value:
                      type: ":Number.int64"
                      value: "5"
                  - key: "maxHp"
                    value:
                      type: ":Number.int64"
                      value: "5"
    local:
      - name: "Done"
        args:
          - name: "byCall"
            value:
              type: ":Nothing"
          - name: "byPredicate"
            value:
              type: ":Nothing"
          - name: "woundedCount"
            value:
              type: ":Number.int64"
              value: "0"
```

---

## Test: is operations support inline negation

This runtime case exercises “is operations support inline negation” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0003
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "is operations support inline negation.ges"
    program: main
```

### Source code under test

```ges
predicate high(_ value) be value > 3

on Start(value) {
  emit Done(byWord: value is not high, byBang: value is !high, byType: value is not :Text, byEmpty: value is not empty, byCompare: value is not 3 or less)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "2"
    local:
      - name: "Done"
        args:
          - name: "byWord"
            value:
              type: ":Boolean"
              value: true
          - name: "byBang"
            value:
              type: ":Boolean"
              value: true
          - name: "byType"
            value:
              type: ":Boolean"
              value: true
          - name: "byEmpty"
            value:
              type: ":Boolean"
              value: true
          - name: "byCompare"
            value:
              type: ":Boolean"
              value: false
```

---

## Test: a test ends at its line unless the next line continues it

This case verifies that the line break after `is value` separates it from the next statement, declaration and record field, and that `or less`, `or more`, an operator, a comma and a labeled argument on the next line still continue it.

### Case description

```yaml
gesBlock: case
id: test-line-end
kind: scriptApi
level: scenario
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
function two(value) be value is 2
predicate isTwo(_ value) be value is 2
constant $two be 2
record :Probe as {
  size: :Number default :test.echo 2
  two: :Boolean computed by size is 2
  clamped: :Number default 1
  computed: :Number clamped between 0 and 5
    default 9
  truth: :Boolean default :test.truth
  last: :Boolean computed by size is not 2
}
handle @Box of :Content with id :Number integer between 0 and 9
record :Content as { count: :Number, two: :Boolean }

on Start(size) {
  let plain be size is 2
  let negated be size is not $two // a comment

  let set be size is 2
  transaction {
    let inner be size is 2
    set @Box(1) to :Content(count: 3, two: inner)
    let other be size is 2
    add 1 to @Box(1).count
  }
  let emitted be size is 2
  emit Step(emitted)
  let looped be size is 2
  for i in [1] { emit Step(i) }
  let tested be size is 2
  if tested { emit Step(2) }
  if size is 2
    emit Step(3)
  if let first be size is 2
    ; first
  {
    emit Step(4)
  }
  let orLess be size is 3
    or less
  let orMore be size is 3 or
    more
  let joined be size is 2

    // a comment
    and size is 2
    and negated is false
  let chosen be 1 when size is 3
    , 2 when size is 2
    , otherwise 3
  let compared be size is 2
    = true
  let text be size is 2
    as :Text
  let least be size is at
    least 2
  let less be size is less
    than 2
  let listed be :test.echo size is 2
  let last be size is 2
  emit Done(
    separate: [plain, negated, set, emitted, looped, tested, last, two(value: 2), 2 is isTwo],
    continued: [orLess, orMore, joined, chosen, compared, text, least, less, listed],
    inBrackets: (size is 2
      or less),
    stored: @Box(1).count,
    probe: :Probe()
  )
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
    input:
      args:
        - { name: size, value: { type: ":Number.int64", value: "2" } }
    local:
      - { name: Step, args: [{ name: "_", value: { type: ":Boolean", value: true } }] }
      - { name: Step, args: [{ name: "_", value: { type: ":Number.int64", value: "1" } }] }
      - { name: Step, args: [{ name: "_", value: { type: ":Number.int64", value: "2" } }] }
      - { name: Step, args: [{ name: "_", value: { type: ":Number.int64", value: "3" } }] }
      - { name: Step, args: [{ name: "_", value: { type: ":Number.int64", value: "4" } }] }
      - name: Done
        args:
          - { name: separate, value: { type: ":List", items: [{ type: ":Boolean", value: true }, { type: ":Boolean", value: false }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }] } }
          - { name: continued, value: { type: ":List", items: [{ type: ":Boolean", value: true }, { type: ":Boolean", value: false }, { type: ":Boolean", value: true }, { type: ":Number.int64", value: "2" }, { type: ":Boolean", value: true }, { type: ":Text", value: "true" }, { type: ":Boolean", value: true }, { type: ":Boolean", value: false }, { type: ":Boolean", value: true }] } }
          - { name: inBrackets, value: { type: ":Boolean", value: true } }
          - { name: stored, value: { type: ":Number.int64", value: "4" } }
          - { name: probe, value: { type: ":Probe", entries: [{ key: size, value: { type: ":Number.int64", value: "2" } }, { key: two, value: { type: ":Boolean", value: true } }, { key: clamped, value: { type: ":Number.int64", value: "1" } }, { key: computed, value: { type: ":Number.int64", value: "5" } }, { key: truth, value: { type: ":Boolean", value: true } }, { key: last, value: { type: ":Boolean", value: false } }] } }
```

---

## Test: comparison phrases cover strict and inclusive bounds

This runtime case exercises “comparison phrases cover strict and inclusive bounds” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0004
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "comparison phrases cover strict and inclusive bounds.ges"
    program: main
```

### Source code under test

```ges
on Start(value) {
  emit Done(lessThan: value is less than 10, moreThan: value is more than 10, orLess: value is 9 or less, orMore: value is 9 or more, atMost: value is at most 9, atLeast: value is at least 9)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "9"
    local:
      - name: "Done"
        args:
          - name: "lessThan"
            value:
              type: ":Boolean"
              value: true
          - name: "moreThan"
            value:
              type: ":Boolean"
              value: false
          - name: "orLess"
            value:
              type: ":Boolean"
              value: true
          - name: "orMore"
            value:
              type: ":Boolean"
              value: true
          - name: "atMost"
            value:
              type: ":Boolean"
              value: true
          - name: "atLeast"
            value:
              type: ":Boolean"
              value: true
```

---

## Test: predicates accept typed boolean record fields

This runtime case exercises “predicates accept typed boolean record fields” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0005
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "predicates accept typed boolean record fields.ges"
    program: main
```

### Source code under test

```ges
record :Unit as {
  alive: :Boolean,
  hidden: :Boolean
}

predicate targetable(_ unit as :Unit) be unit.alive and not unit.hidden

on Start(unit) {
  emit Done(targetable: unit is targetable)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "unit"
          value:
            type: ":Map"
            entries:
              - key: "alive"
                value:
                  type: ":Boolean"
                  value: true
              - key: "hidden"
                value:
                  type: ":Boolean"
                  value: false
    local:
      - name: "Done"
        args:
          - name: "targetable"
            value:
              type: ":Boolean"
              value: true
```

---

## Test: predicates allow explicit boolean coercion while functions keep original value

This runtime case exercises “predicates allow explicit boolean coercion while functions keep original value” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0006
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "predicates allow explicit boolean coercion while functions keep original value.ges"
    program: main
```

### Source code under test

```ges
predicate numericPredicate(_ value) be value * 2 as :Boolean
function numericSelect(_ value) be value * 2

on Start {
  let byPredicateCallTwo be numericPredicate(2)
  let byPredicateCallZero be numericPredicate(0)
  let byFunction be numericSelect(2)
  let byPredicateOperator be 2 is numericPredicate
  emit Done(byPredicateCallTwo: byPredicateCallTwo, byPredicateCallZero: byPredicateCallZero, byFunction: byFunction, byPredicateOperator: byPredicateOperator)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args: []
    local:
      - name: "Done"
        args:
          - name: "byPredicateCallTwo"
            value:
              type: ":Boolean"
              value: true
          - name: "byPredicateCallZero"
            value:
              type: ":Boolean"
              value: false
          - name: "byFunction"
            value:
              type: ":Number.int64"
              value: "4"
          - name: "byPredicateOperator"
            value:
              type: ":Boolean"
              value: true
```

---

## Test: multi argument predicates can be called directly

This runtime case exercises “multi argument predicates can be called directly” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0007
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "multi argument predicates can be called directly.ges"
    program: main
```

### Source code under test

```ges
predicate higher(left, right) be left > right

on Start(left, right) {
  emit Done(ok: higher(left: left, right: right), reversed: higher(left: right, right: left))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "left"
          value:
            type: ":Number.int64"
            value: "7"
        - name: "right"
          value:
            type: ":Number.int64"
            value: "4"
    local:
      - name: "Done"
        args:
          - name: "ok"
            value:
              type: ":Boolean"
              value: true
          - name: "reversed"
            value:
              type: ":Boolean"
              value: false
```

---

## Test: typed handler callable and record parameters coerce inputs

This runtime case exercises “typed handler callable and record parameters coerce inputs” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0008
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "typed handler callable and record parameters coerce inputs.ges"
    program: main
```

### Source code under test

```ges
record :Gauge as {
  current: :Number
}

predicate high(value as :Number) be value > 2
function boosted(_ value as :Number) be value + 1

on Start(value as :Number, hp as :Gauge) {
  emit Done(handlerValue: value + 1, ok: value is high, boosted: boosted(value), current: hp.current)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "value"
          value:
            type: ":Number.binary64"
            value: "2"
        - name: "hp"
          value:
            type: ":Map"
            entries:
              - key: "current"
                value:
                  type: ":Number.binary64"
                  value: "4"
    local:
      - name: "Done"
        args:
          - name: "handlerValue"
            value:
              type: ":Number.int64"
              value: "3"
          - name: "ok"
            value:
              type: ":Boolean"
              value: false
          - name: "boosted"
            value:
              type: ":Number.int64"
              value: "3"
          - name: "current"
            value:
              type: ":Number.int64"
              value: "4"
```

---

## Test: multiple modules share predicate function and type definitions

This runtime case exercises “multiple modules share predicate function and type definitions” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0009
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "shared.ges"
    program: main
  - name: "runtime.ges"
    program: main
```

### Source code under test

```ges
module runtime
record :Gauge as {
  current: :Number,
  maximum: :Number
}

predicate wounded(_ unit) be unit.hp < unit.maxHp
function woundedUnits(_ units) be units[:filter unit where unit is wounded]
```

```ges
module runtime
on Start(unit, units) {
  let hp be ([current: unit.hp, maximum: unit.maxHp]) as :Gauge
  let anyWounded be wounded(unit)
  let candidates be woundedUnits(units)
  emit Done(anyWounded: anyWounded, candidateCount: candidates[:count], maximum: hp.maximum)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "unit"
          value:
            type: ":Map"
            entries:
              - key: "hp"
                value:
                  type: ":Number.int64"
                  value: "2"
              - key: "maxHp"
                value:
                  type: ":Number.int64"
                  value: "5"
        - name: "units"
          value:
            type: ":List"
            items:
              - type: ":Map"
                entries:
                  - key: "hp"
                    value:
                      type: ":Number.int64"
                      value: "2"
                  - key: "maxHp"
                    value:
                      type: ":Number.int64"
                      value: "5"
              - type: ":Map"
                entries:
                  - key: "hp"
                    value:
                      type: ":Number.int64"
                      value: "5"
                  - key: "maxHp"
                    value:
                      type: ":Number.int64"
                      value: "5"
    local:
      - name: "Done"
        args:
          - name: "anyWounded"
            value:
              type: ":Boolean"
              value: true
          - name: "candidateCount"
            value:
              type: ":Number.int64"
              value: "1"
          - name: "maximum"
            value:
              type: ":Number.int64"
              value: "5"
```

---

## Test: callable overloads resolve by ordered argument labels

This runtime case verifies that functions with the same name and arity remain distinct when their ordered external argument labels differ, and that each call selects the matching signature without type-based dispatch.

### Case description

```yaml
gesBlock: case
id: case-0010
kind: scriptApi
level: atomic
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "callable overloads resolve by ordered argument labels.ges"
    program: main
```

### Source code under test

```ges
module callablesignatureoverloads

function takeDamage(unit, enemy) be unit + enemy
function takeDamage(unit, collision) be unit * collision

on Start {
  let fromEnemy be takeDamage(unit: 5, enemy: 3)
  let fromCollision be takeDamage(unit: 5, collision: 3)
  emit Done(fromEnemy: fromEnemy, fromCollision: fromCollision)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args: []
    local:
      - name: "Done"
        args:
          - name: "fromEnemy"
            value:
              type: ":Number.int64"
              value: "8"
          - name: "fromCollision"
            value:
              type: ":Number.int64"
              value: "15"
```

---

## Test: r21-forward-call-chain

This case verifies that declaration references resolve independently of source and alphabetical order.

### Case description

```yaml
gesBlock: case
id: r21-forward-call-chain
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
function a(value) be middle(value: value)
function middle(value) be z(value: value)
function z(value) be value
on Start(value) { emit Done(value: a(value: value)) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r21-reversed-source-order

This case verifies that declaration references resolve independently of source and alphabetical order.

### Case description

```yaml
gesBlock: case
id: r21-reversed-source-order
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
function z(value) be value
function a(value) be z(value: value)
on Start(value) { emit Done(value: a(value: value)) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r21-forward-predicate-call

This case verifies that declaration references resolve independently of source and alphabetical order.

### Case description

```yaml
gesBlock: case
id: r21-forward-predicate-call
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
predicate a(value) be z(value: value)
predicate z(value) be value > 0
on Start(value) { emit Done(value: a(value: value)) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Boolean"
              value: true
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r21-function-record-constructor

This case verifies that declaration references resolve independently of source and alphabetical order.

### Case description

```yaml
gesBlock: case
id: r21-function-record-constructor
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
function a(value) be :Pair(first: value, second: value).first
record :Pair as { first: :Number, second: :Number }
on Start(value) { emit Done(value: a(value: value)) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r21-forward-record-constructor

This case verifies that declaration references resolve independently of source and alphabetical order.

### Case description

```yaml
gesBlock: case
id: r21-forward-record-constructor
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Alpha as { input: :Number, value: :Number computed by :Zulu(value: input).value }
record :Zulu as { value: :Number }
on Start(value) { emit Done(value: :Alpha(input: value).value) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r24-unused-function

This case accepts an unused routine with a larger frame than any reachable handler and retains valid debug and binary data.

### Case description

```yaml
gesBlock: case
id: r24-unused-function
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
  debugInfo: [debugSymbols, sourceMap, sourceArchive]
```

### Source code under test

```ges
function unused(first, second) be first + second
on Start(value) { emit Done(value: value) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r24-unused-record

This case accepts an unused routine with a larger frame than any reachable handler and retains valid debug and binary data.

### Case description

```yaml
gesBlock: case
id: r24-unused-record
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
  debugInfo: [debugSymbols, sourceMap, sourceArchive]
```

### Source code under test

```ges
record :Unused as { first: :Number, second: :Number }
on Start(value) { emit Done(value: value) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r24-unused-predicate

This case accepts an unused routine with a larger frame than any reachable handler and retains valid debug and binary data.

### Case description

```yaml
gesBlock: case
id: r24-unused-predicate
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
  debugInfo: [debugSymbols, sourceMap, sourceArchive]
```

### Source code under test

```ges
predicate unused(first, second) be first > second
on Start(value) { emit Done(value: value) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r24-unused-helper

This case accepts an unused routine with a larger frame than any reachable handler and retains valid debug and binary data.

### Case description

```yaml
gesBlock: case
id: r24-unused-helper
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
  debugInfo: [debugSymbols, sourceMap, sourceArchive]
```

### Source code under test

```ges
function unused(first, second) be first[:map x by x => x + second]
on Start(value) { emit Done(value: value) }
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
    input:
      args:
        - name: "value"
          value:
            type: ":Number.int64"
            value: "42"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: parameterless predicate shorthand composes with expressions

This case verifies parameterless predicate calls, negation aliases, Nothing, overload selection, local-name independence, expression precedence and binary round trips.

### Case description

```yaml
gesBlock: case
id: nullary-predicate-shorthand
kind: scriptApi
level: scenario
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
predicate ready() be true
predicate ready(value) be value > 0
predicate blocked() be false
predicate unknown() be nothing
predicate composite() be is ready and is not blocked
function choose() be 7 when is composite otherwise 0
function identity(value) be value
on Start() {
  let blocked be true
  let prefix be is ready
  let multiline be is
    not
    blocked
  if is ready and 2 is ready {
    emit Done(value: [prefix, not blocked, multiline, is ! blocked, is ~ blocked, is ¬ blocked,
      not is blocked, is unknown, is not unknown, is blocked or is composite,
      choose(), identity(value: is ready), [1, 2][:filter x where is ready][:count],
      is ready = ready(), is ready is :Boolean])
  }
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
          - name: value
            value:
              type: ":List"
              items:
                - type: ":Boolean"
                  value: true
                - type: ":Boolean"
                  value: false
                - type: ":Boolean"
                  value: true
                - type: ":Boolean"
                  value: true
                - type: ":Boolean"
                  value: true
                - type: ":Boolean"
                  value: true
                - type: ":Boolean"
                  value: true
                - type: ":Nothing"
                - type: ":Nothing"
                - type: ":Boolean"
                  value: true
                - type: ":Number.int64"
                  value: "7"
                - type: ":Boolean"
                  value: true
                - type: ":Number.int64"
                  value: "2"
                - type: ":Boolean"
                  value: true
                - type: ":Boolean"
                  value: true
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: a call resolves a function before a local binding of the same name

A call resolves in the program-wide callable namespace, so `pulse()` in the value of `let pulse` calls the function
`pulse` instead of binding the new local as a Handler.

### Case description

```yaml
gesBlock: case
id: call-resolves-callable-before-local
kind: scriptApi
level: scenario
sources:
  - name: "call-resolves-callable-before-local.ges"
    program: main
```

### Source code under test

```ges
function pulse() be 5

on Start {
  let pulse be pulse()
  emit Done(value: pulse, again: pulse())
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args: []
    local:
      - name: "Done"
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "5"
          - name: "again"
            value:
              type: ":Number.int64"
              value: "5"
```
