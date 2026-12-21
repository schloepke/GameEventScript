---
formatVersion: 1
suiteId: runtime.lazy-records
title: Lazy Records in scripts
kind: scriptApi
level: scenario
categories: [conformance]
tags: [values, host]
---

# Lazy Records in scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

A lazy Record reaches a handler like any Record: scripts read its fields, test and compare it, and convert it exactly as
the eager Record of the same fields ([lazy Records](../../../specs/PublicApi.md#lazy-records)). Reading a field costs
no extra step; building the whole Record once costs the handler one step per declared field
([HostRuntime](../../../specs/HostRuntime.md#lazy-records)). The adapter builds the lazy form over a source of the given
entries; `absent` names declared fields without a value.

---

## Test: a lazy Record reads, tests and converts like the eager one

### Case description

```yaml
gesBlock: case
id: lazy-like-eager
requires:
  optional: [lazy-records]
sources:
  - name: lazy-like-eager.ges
    program: main
```

### Source code under test

```ges
module main
on Seen(lazy, eager) {
  emit Out(label: lazy.label, strength: lazy.strength, range: lazy.range, missing: lazy.missing, isContact: lazy is :Contact, isOther: lazy is :Other, type: type of lazy, count: lazy[:count], equal: lazy = eager, unequal: lazy = :Contact_Like(label: "rock"), text: lazy as :Text, sameText: (lazy as :Text) = (eager as :Text), map: lazy as :Map, keys: lazy[:keys], values: lazy[:values])
}
record :Contact_Like as {
  label: :Text
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: lazy
          value:
            type: ":Contact"
            form: lazy
            entries:
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
              - { key: label, value: { type: ":Text", value: "rock" } }
            absent: [range]
        - name: eager
          value:
            type: ":Contact"
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
    local:
      - name: Out
        args:
          - { name: label, value: { type: ":Text", value: "rock" } }
          - { name: strength, value: { type: ":Number.int64", value: "7" } }
          - { name: range, value: { type: ":Nothing" } }
          - { name: missing, value: { type: ":Nothing" } }
          - { name: isContact, value: { type: ":Boolean", value: true } }
          - { name: isOther, value: { type: ":Boolean", value: false } }
          - { name: type, value: { type: ":Type", value: ":Contact" } }
          - { name: count, value: { type: ":Number.int64", value: "2" } }
          - { name: equal, value: { type: ":Boolean", value: true } }
          - { name: unequal, value: { type: ":Boolean", value: false } }
          - { name: text, value: { type: ":Text", value: ":Record(\"Contact\", [label: \"rock\", strength: 7])" } }
          - { name: sameText, value: { type: ":Boolean", value: true } }
          - name: map
            value:
              type: ":Map"
              entries:
                - { key: label, value: { type: ":Text", value: "rock" } }
                - { key: strength, value: { type: ":Number.int64", value: "7" } }
          - name: keys
            value: { type: ":List", items: [{ type: ":Text", value: "label" }, { type: ":Text", value: "strength" }] }
          - name: values
            value: { type: ":List", items: [{ type: ":Text", value: "rock" }, { type: ":Number.int64", value: "7" }] }
```

---

## Test: building a lazy Record charges one step per declared field

`Show` executes four instructions. With the eager Record it fits a budget of 4; the lazy Record of two present fields and
one absent one adds three steps when `as :Text` builds it, which exceeds the budget at that instruction, so the handler
stops with `MaxExecutionSteps` before it emits.

### Case description

```yaml
gesBlock: case
id: build-exceeds-budget
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 4
sources:
  - name: build-exceeds-budget.ges
    program: main
```

### Source code under test

```ges
module main
on Show(contact) {
  emit Out(text: contact as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| eager | Show | completion | |
| lazy | Show | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  eager:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Contact\", [label: \"rock\", strength: 7])" }
    runtimeLimits:
      exclude:
        - any: true
  lazy:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: lazy
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
            absent: [range]
    local: []
    runtimeLimits:
      include:
        - name: "MaxExecutionSteps"
```

---

## Test: the charge is exactly the declared field count

With a budget of 7, the four instructions of `Show` and the three fields of the lazy Record fit exactly.

### Case description

```yaml
gesBlock: case
id: build-fits-budget
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 7
sources:
  - name: build-fits-budget.ges
    program: main
```

### Source code under test

```ges
module main
on Show(contact) {
  emit Out(text: contact as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| lazy | Show | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  lazy:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: lazy
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
            absent: [range]
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Contact\", [label: \"rock\", strength: 7])" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: one step short of the charge stops after the next instruction

With a budget of 6, the charge after `as :Text` leaves room for the emit, and the handler stops before its last
instruction.

### Case description

```yaml
gesBlock: case
id: build-one-short
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 6
sources:
  - name: build-one-short.ges
    program: main
```

### Source code under test

```ges
module main
on Show(contact) {
  emit Out(text: contact as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| lazy | Show | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  lazy:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: lazy
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
            absent: [range]
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Contact\", [label: \"rock\", strength: 7])" }
    runtimeLimits:
      include:
        - name: "MaxExecutionSteps"
```

---

## Test: a lazy Record is charged once

`Both` builds the Record for `as :Text` and uses the built map for `as :Map`: its five instructions and one charge of
three fields fit a budget of 8. Field reads (`Read`, five instructions) cost no steps.

### Case description

```yaml
gesBlock: case
id: charged-once
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 8
sources:
  - name: charged-once.ges
    program: main
```

### Source code under test

```ges
module main
on Both(contact) {
  emit Out(text: contact as :Text, map: contact as :Map)
}
on Read(contact) {
  emit Out(label: contact.label, strength: contact.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| both | Both | completion | |
| read | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  both:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: lazy
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
            absent: [range]
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Contact\", [label: \"rock\", strength: 7])" }
          - name: map
            value:
              type: ":Map"
              entries:
                - { key: label, value: { type: ":Text", value: "rock" } }
                - { key: strength, value: { type: ":Number.int64", value: "7" } }
    runtimeLimits:
      exclude:
        - any: true
  read:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: lazy
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
            absent: [range]
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "rock" }
          - name: strength
            value: { type: ":Number.int64", value: "7" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: a nested lazy Record is charged once to the Record that holds it

A lazy Record that holds lazy Records, as a generated model holds its nested records
([lazy model values](../../../specs/Schemas.md#lazy-model-values)): `Whole` executes seven instructions and builds the
nested `latest` once for `as :Text`, which charges its three declared fields; `as :Map` uses the built map. Ten steps fit.
`Read` executes ten instructions: reading a nested field, the count of a List of lazy Records and a field of its first element
cost no step, so it fits the same budget.

### Case description

```yaml
gesBlock: case
id: nested-charged-once
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 10
sources:
  - name: nested-charged-once.ges
    program: main
```

### Source code under test

```ges
module main
on Whole(readings) {
  emit Out(text: readings.latest as :Text, map: readings.latest as :Map)
}
on Read(readings) {
  emit Out(range: readings.latest.range, count: readings.signals[:count], bearing: readings.signals[1].bearing)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| whole | Whole | completion | |
| read | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  whole:
    input:
      args:
        - name: readings
          value:
            type: ":Readings"
            form: lazy
            entries:
              - key: latest
                value:
                  type: ":Contact"
                  form: lazy
                  entries:
                    - { key: label, value: { type: ":Text", value: "rock" } }
                    - { key: strength, value: { type: ":Number.int64", value: "7" } }
                  absent: [range]
              - key: signals
                value:
                  type: ":List"
                  items:
                    - { type: ":Signal", form: lazy, entries: [{ key: bearing, value: { type: ":Number.int64", value: "10" } }], absent: [kind] }
                    - { type: ":Signal", form: lazy, entries: [{ key: bearing, value: { type: ":Number.int64", value: "20" } }], absent: [kind] }
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Contact\", [label: \"rock\", strength: 7])" }
          - name: map
            value:
              type: ":Map"
              entries:
                - { key: label, value: { type: ":Text", value: "rock" } }
                - { key: strength, value: { type: ":Number.int64", value: "7" } }
    runtimeLimits:
      exclude:
        - any: true
  read:
    input:
      args:
        - name: readings
          value:
            type: ":Readings"
            form: lazy
            entries:
              - key: latest
                value:
                  type: ":Contact"
                  form: lazy
                  entries:
                    - { key: label, value: { type: ":Text", value: "rock" } }
                    - { key: strength, value: { type: ":Number.int64", value: "7" } }
                  absent: [range]
              - key: signals
                value:
                  type: ":List"
                  items:
                    - { type: ":Signal", form: lazy, entries: [{ key: bearing, value: { type: ":Number.int64", value: "10" } }], absent: [kind] }
                    - { type: ":Signal", form: lazy, entries: [{ key: bearing, value: { type: ":Number.int64", value: "20" } }], absent: [kind] }
    local:
      - name: Out
        args:
          - name: range
            value: { type: ":Nothing" }
          - name: count
            value: { type: ":Number.int64", value: "2" }
          - name: bearing
            value: { type: ":Number.int64", value: "10" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: building a nested lazy Record charges its fields

With a budget of 8 the seven instructions of `Whole` and the three fields of the nested `latest` do not fit: the handler
stops with `MaxExecutionSteps` before it emits. Eager nested Records would cost nothing and fit.

### Case description

```yaml
gesBlock: case
id: nested-build-exceeds-budget
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 8
sources:
  - name: nested-build-exceeds-budget.ges
    program: main
```

### Source code under test

```ges
module main
on Whole(readings) {
  emit Out(text: readings.latest as :Text, map: readings.latest as :Map)
}
on Read(readings) {
  emit Out(range: readings.latest.range, count: readings.signals[:count], bearing: readings.signals[1].bearing)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| whole | Whole | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  whole:
    input:
      args:
        - name: readings
          value:
            type: ":Readings"
            form: lazy
            entries:
              - key: latest
                value:
                  type: ":Contact"
                  form: lazy
                  entries:
                    - { key: label, value: { type: ":Text", value: "rock" } }
                    - { key: strength, value: { type: ":Number.int64", value: "7" } }
                  absent: [range]
              - key: signals
                value:
                  type: ":List"
                  items:
                    - { type: ":Signal", form: lazy, entries: [{ key: bearing, value: { type: ":Number.int64", value: "10" } }], absent: [kind] }
                    - { type: ":Signal", form: lazy, entries: [{ key: bearing, value: { type: ":Number.int64", value: "20" } }], absent: [kind] }
    local: []
    runtimeLimits:
      include:
        - name: "MaxExecutionSteps"
```

---

## Test: Receive rejects a lazy Record that holds a ref

The ref scan reads a lazy Record's handle fields through its source, so a handle with a ref fails `wire.unresolvedRef`
before the message is enqueued, as it does in an eager Record.

### Case description

```yaml
gesBlock: case
id: lazy-ref-rejected
requires:
  optional: [lazy-records]
sources:
  - name: lazy-ref-rejected.ges
    program: main
```

### Source code under test

```ges
module main
on Seen(contact) {
  emit Out(label: contact.label)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| ref | Seen | completion | |
| plain | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  ref:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: lazy
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: target, value: { type: ":Handle", value: "@Target:7~#live" } }
    accepted: false
    rejection: { phase: wire, code: wire.unresolvedRef, path: Seen.contact }
  plain:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: lazy
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: target, value: { type: ":Handle", value: "@Target:7" } }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "rock" }
```

---

## Test: an external value named like a schema type is not that type

A known schema type takes Records alone ([Schemas](../../../specs/Schemas.md#schema-types-in-scripts)): an external
value whose definition carries the name `Contact` gives `nothing` for `as :Contact` and a parameter hint, and `is
:Contact` is false, while the eager Record passes.

### Case description

```yaml
gesBlock: case
id: external-not-schema-type
requires:
  optional: [external-values]
sources:
  - name: external-not-schema-type.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
on Seen(contact) {
  emit Out(cast: contact as :Contact, matches: contact is :Contact)
}
on Hinted(contact as :Contact) {
  emit Out(cast: contact, matches: contact is :Contact)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| external | Seen | completion | |
| record | Seen | completion | |
| hinted | Hinted | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  external:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: external
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
    local:
      - name: Out
        args:
          - name: cast
            value: { type: ":Nothing" }
          - name: matches
            value: { type: ":Boolean", value: false }
  record:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
    local:
      - name: Out
        args:
          - name: cast
            value:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "rock" } }
          - name: matches
            value: { type: ":Boolean", value: true }
  hinted:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: external
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
    local:
      - name: Out
        args:
          - name: cast
            value: { type: ":Nothing" }
          - name: matches
            value: { type: ":Boolean", value: false }
```
