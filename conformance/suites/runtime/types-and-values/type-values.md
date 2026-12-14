---
formatVersion: 1
suiteId: runtime.type-values
title: Type values and signature checks
kind: scriptApi
level: atomic
categories: [conformance]
---

# Type values and signature checks

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite specifies `:Type(...)` values, `type of` and `is Name(labels)` signature checks.

---

## Test: type-value-text

This case verifies the explicit form, the canonical unit text and the runtime type of each value kind.

### Case description

```yaml
gesBlock: case
id: type-value-text
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Unit as { name: :Text }

on Start {
  let speed be :Type(:Quantity(m/s))
  let kinds be [type of 5, type of 2.5km, type of 10%, type of true, type of "a", type of #b, type of [1], type of [a: 1],
    type of :Unit(name: "u"), type of (from 1 to 3), type of Done(value), type of speed, type of :Bytes[1]]
  emit Done(value: [speed as :Text, (type of Hit(target: 1, 2)) as :Text, kinds[:select item => item as :Text]])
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
      args: []
    local:
      - name: Done
        args:
          - name: value
            value:
              type: ":List"
              items:
                - type: ":Text"
                  value: ":Type(:Quantity(m/s))"
                - type: ":Text"
                  value: ":Handler(Hit(target, _))"
                - type: ":List"
                  items:
                    - { type: ":Text", value: ":Type(:Number)" }
                    - { type: ":Text", value: ":Type(:Quantity(m))" }
                    - { type: ":Text", value: ":Type(:Percentage)" }
                    - { type: ":Text", value: ":Type(:Boolean)" }
                    - { type: ":Text", value: ":Type(:Text)" }
                    - { type: ":Text", value: ":Type(:Tag)" }
                    - { type: ":Text", value: ":Type(:List)" }
                    - { type: ":Text", value: ":Type(:Map)" }
                    - { type: ":Text", value: ":Type(:Unit)" }
                    - { type: ":Text", value: ":Type(:Range)" }
                    - { type: ":Text", value: ":Type(:Handler)" }
                    - { type: ":Text", value: ":Type(:Type)" }
                    - { type: ":Text", value: ":Type(:Bytes)" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: type-value-comparison

This case verifies equality, `nothing`, casts, checks and the order of type values.

### Case description

```yaml
gesBlock: case
id: type-value-comparison
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Unit as { hp: :Number default 1 }
handle @Unit of :Unit with id :Number integer between 1 and 9

on Start {
  let meters be :Type(:Quantity(m))
  let sorted be [:Type(:Text), :Type(@Unit), :Type(:Number), :Type(:Bytes)][:sort ascending]
  emit Done(
    equal: type of 3m = meters and type of 3 = :Type(:Quantity(none)) and not (type of 3s = meters),
    absent: type of nothing is nothing,
    cast: (meters as :Type) = meters and ("x" as :Type) is nothing and meters is :Type and not ("x" is :Type),
    order: sorted[:select item => item as :Text])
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
      args: []
    local:
      - name: Done
        args:
          - { name: equal, value: { type: ":Boolean", value: true } }
          - { name: absent, value: { type: ":Boolean", value: true } }
          - { name: cast, value: { type: ":Boolean", value: true } }
          - name: order
            value:
              type: ":List"
              items:
                - { type: ":Text", value: ":Type(:Bytes)" }
                - { type: ":Text", value: ":Type(:Number)" }
                - { type: ":Text", value: ":Type(:Text)" }
                - { type: ":Text", value: ":Type(@Unit)" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: type-value-parse

This case verifies that `parse` and `parse strict` read `:Type(...)` without resolving its name, write the
canonical unit and leave a unit spelling that `:Quantity(...)` does not accept as Text.

### Case description

```yaml
gesBlock: case
id: type-value-parse
```

### Source code under test

```ges
on Start {
  emit Done(
    unit: (parse ":Type(:Quantity(m/s^2))") as :Text,
    spelled: (parse ":Type(:Quantity(meter/second))") as :Text,
    custom: (parse ":Type(:Unknown_Thing)") = :Type(:Unknown_Thing),
    handle: (parse ":Type(@Drone(:View))") as :Text,
    none: parse ":Type(:Quantity(none))" = :Type(:Number),
    invalid: [parse strict ":Type(:Nothing)", parse strict ":Type(:Number, :Text)", parse strict ":Type(Number)", parse strict ":Type(@Drone~)"])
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
      args: []
    local:
      - name: Done
        args:
          - { name: unit, value: { type: ":Text", value: ":Type(:Quantity(m/s²))" } }
          - { name: spelled, value: { type: ":Text", value: ":Type(:Quantity(meter/second))" } }
          - { name: custom, value: { type: ":Boolean", value: true } }
          - { name: handle, value: { type: ":Text", value: ":Type(@Drone(:View))" } }
          - { name: none, value: { type: ":Boolean", value: true } }
          - name: invalid
            value:
              type: ":List"
              items:
                - { type: ":Nothing" }
                - { type: ":Nothing" }
                - { type: ":Nothing" }
                - { type: ":Nothing" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: type-value-list-parse

This case verifies that `parse` reads a List type in `:Type(...)`, with spaces or tabs inside its parentheses and around
its bound, writes it canonically and compares it by that text; a bound that is no positive decimal integer below 10^12,
an element that is no type reference and List types nested deeper than 32 levels are no type value. A List type is not a
runtime type: `type of` a parsed one is `:Type(:Type)`.

### Case description

```yaml
gesBlock: case
id: type-value-list-parse
```

### Source code under test

```ges
on Start {
  let deep be parse ":Type(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:List(:A)))))))))))))))))))))))))))))))))"
  emit Done(
    bounded: (parse ":Type(:List(:Actor) max 3)") as :Text,
    spaced: (parse ":Type( :List( :List(@Drone(:View))  exactly 2 ) )") as :Text,
    equal: parse ":Type(:List(:Actor) max 3)" = parse ":Type(:List( :Actor )   max 3)",
    unbounded: parse ":Type(:List(:Actor))" = parse ":Type(:List(:Actor) max 3)",
    plain: parse ":Type(:List)" = :Type(:List),
    kind: type of parse ":Type(:List(:Actor))",
    deep: deep is :Type,
    invalid: [parse strict ":Type(:List(:Actor) max 0)", parse strict ":Type(:List(:Actor) max 012)", parse strict ":Type(:List(:Actor) max 1000000000000)",
      parse strict ":Type(:List(:Nothing))", parse strict ":Type(:List())", parse strict ":Type(:List(:Actor) max)", parse strict ":Type(:List(" + (deep as :Text) + "))"])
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
      args: []
    local:
      - name: Done
        args:
          - { name: bounded, value: { type: ":Text", value: ":Type(:List(:Actor) max 3)" } }
          - { name: spaced, value: { type: ":Text", value: ":Type(:List(:List(@Drone(:View)) exactly 2))" } }
          - { name: equal, value: { type: ":Boolean", value: true } }
          - { name: unbounded, value: { type: ":Boolean", value: false } }
          - { name: plain, value: { type: ":Boolean", value: true } }
          - { name: kind, value: { type: ":Type", value: ":Type" } }
          - { name: deep, value: { type: ":Boolean", value: true } }
          - name: invalid
            value:
              type: ":List"
              items:
                - { type: ":Nothing" }
                - { type: ":Nothing" }
                - { type: ":Nothing" }
                - { type: ":Nothing" }
                - { type: ":Nothing" }
                - { type: ":Nothing" }
                - { type: ":Nothing" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: signature-checks

This case verifies `is Name` and `is Name(labels)` on Messages, Handlers and other values, and that a labeled argument
list still compares with a Message.

### Case description

```yaml
gesBlock: case
id: signature-checks
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let hit be Hit(target: 1, 2)
  let ready be Ready()
  emit Done(
    message: hit is Hit(target, _) and not (hit is Hit(target)) and not (hit is Hit) and hit is not Hit(_, target),
    nullary: ready is Ready and ready is Ready() and not (ready is Hit),
    handler: Hit(target, _ amount) is Hit(target, _) and Ready() is Ready,
    other: not ("Hit" is Hit) and not (nothing is Hit) and not (type of hit is Hit),
    typed: type of hit is Hit(target, _),
    literal: hit is Hit(target: 1, 2) and not (hit is Hit(target: 2, 2)))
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
      args: []
    local:
      - name: Done
        args:
          - { name: message, value: { type: ":Boolean", value: true } }
          - { name: nullary, value: { type: ":Boolean", value: true } }
          - { name: handler, value: { type: ":Boolean", value: true } }
          - { name: other, value: { type: ":Boolean", value: true } }
          - { name: typed, value: { type: ":Boolean", value: true } }
          - { name: literal, value: { type: ":Boolean", value: true } }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: type-value-invalid-reference

This negative case verifies that `:Type(...)` holds no `:Nothing`.

### Case description

```yaml
gesBlock: case
id: type-value-invalid-reference
kind: compileError
```

### Source code under test

```ges
on Start {
  emit Done(value: :Type(:Nothing))
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
```

---

## Test: type-value-unknown-handle-type

This negative case verifies that a handle type in a type value must be declared.

### Case description

```yaml
gesBlock: case
id: type-value-unknown-handle-type
kind: compileError
```

### Source code under test

```ges
on Start {
  emit Done(value: :Type(@Drone))
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.unknownHandleType"
```
