---
formatVersion: 1
suiteId: runtime.handler-sets
title: Handler sets
kind: scriptApi
level: atomic
categories: [conformance]
---

# Handler sets

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite specifies `:HandlerSet(...)` values: their form, membership, count, iteration, equality, order and text.

---

## Test: handler-set-operations

This case verifies the explicit form, `in`, `[:count]`, `for`, `type of`, `is` and `as` of a handler set.

### Case description

```yaml
gesBlock: case
id: handler-set-operations
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let actions be :HandlerSet(SetLevel(level), Stop())
  let level be SetLevel(level: 3)
  let names be actions[:select handler => handler as :Text]
  for handler in actions { emit Each(handler: handler as :Text) }
  emit Done(
    value: actions,
    count: actions[:count],
    members: type of level in actions and Stop() in actions and not (SetLevel(value) in actions) and not (level in actions),
    names: names,
    kind: (type of actions) as :Text,
    checks: actions is :HandlerSet and (actions as :HandlerSet) = actions and ("x" as :HandlerSet) is nothing,
    none: :HandlerSet()[:count])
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
      - name: Each
        args:
          - { name: handler, value: { type: ":Text", value: ":Handler(SetLevel(level))" } }
      - name: Each
        args:
          - { name: handler, value: { type: ":Text", value: ":Handler(Stop())" } }
      - name: Done
        args:
          - { name: value, value: { type: ":HandlerSet", value: ":HandlerSet(SetLevel(level), Stop())" } }
          - { name: count, value: { type: ":Number.int64", value: "2" } }
          - { name: members, value: { type: ":Boolean", value: true } }
          - name: names
            value:
              type: ":List"
              items:
                - { type: ":Text", value: ":Handler(SetLevel(level))" }
                - { type: ":Text", value: ":Handler(Stop())" }
          - { name: kind, value: { type: ":Text", value: ":Type(:HandlerSet)" } }
          - { name: checks, value: { type: ":Boolean", value: true } }
          - { name: none, value: { type: ":Number.int64", value: "0" } }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: handler-set-equality-and-order

This case verifies that equality takes the order of the signatures into account, that sorting orders handler sets by
their text and that a repeated or non-Handler argument at run time makes the form `nothing`.

### Case description

```yaml
gesBlock: case
id: handler-set-equality-and-order
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start {
  let stop be Stop()
  let sorted be [:HandlerSet(Go(x)), :HandlerSet(Back(), Go(x)), :HandlerSet()][:sort ascending]
  emit Done(
    equal: :HandlerSet(stop) = :HandlerSet(Stop()) and not (:HandlerSet(Stop(), Go(x)) = :HandlerSet(Go(x), Stop())),
    repeated: :HandlerSet(stop, Stop()) is nothing,
    other: :HandlerSet(stop, "Go") is nothing,
    order: sorted[:select set => set as :Text])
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
          - { name: repeated, value: { type: ":Boolean", value: true } }
          - { name: other, value: { type: ":Boolean", value: true } }
          - name: order
            value:
              type: ":List"
              items:
                - { type: ":Text", value: ":HandlerSet()" }
                - { type: ":Text", value: ":HandlerSet(Back(), Go(x))" }
                - { type: ":Text", value: ":HandlerSet(Go(x))" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: handler-set-parse

This case verifies that `parse` and `parse strict` read `:HandlerSet(...)`, and that a repeated signature is no
literal.

### Case description

```yaml
gesBlock: case
id: handler-set-parse
```

### Source code under test

```ges
on Start {
  emit Done(
    value: parse ":HandlerSet( Fire(target, _) , Stop() )",
    repeated: parse ":HandlerSet(Stop(), Stop())",
    strict: [parse strict ":HandlerSet(Stop(), Stop())", parse strict ":HandlerSet(Stop(x: 1))", parse strict ":HandlerSet(stop())"],
    blank: (parse ":HandlerSet()")[:count])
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
          - { name: value, value: { type: ":HandlerSet", value: ":HandlerSet(Fire(target, _), Stop())" } }
          - { name: repeated, value: { type: ":Text", value: ":HandlerSet(Stop(), Stop())" } }
          - name: strict
            value:
              type: ":List"
              items:
                - { type: ":Nothing" }
                - { type: ":Nothing" }
                - { type: ":Nothing" }
          - { name: blank, value: { type: ":Number.int64", value: "0" } }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: handler-set-repeated-literal

This negative case verifies that a handler literal may stand in a handler set only once.

### Case description

```yaml
gesBlock: case
id: handler-set-repeated-literal
kind: compileError
```

### Source code under test

```ges
on Start {
  emit Done(value: :HandlerSet(Stop(), Go(x), Stop()))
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

## Test: handler-set-message-literal

This negative case verifies that a handler set holds Handlers, not message literals.

### Case description

```yaml
gesBlock: case
id: handler-set-message-literal
kind: compileError
```

### Source code under test

```ges
on Start {
  emit Done(value: :HandlerSet(Go(x: 1)))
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

## Test: handler-set-labeled-argument

This negative case verifies that the arguments of a handler set take no labels.

### Case description

```yaml
gesBlock: case
id: handler-set-labeled-argument
kind: compileError
```

### Source code under test

```ges
on Start {
  emit Done(value: :HandlerSet(first: Stop()))
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
```
