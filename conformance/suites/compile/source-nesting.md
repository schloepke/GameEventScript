---
formatVersion: 1
suiteId: "compile.source-nesting"
title: "Source nesting limits"
categories: [conformance]
---

# Source nesting limits

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite checks portable source nesting before optimization: expression depth 32 and nested statement-body depth 32 are accepted, while the next level yields a structured parse diagnostic at the first expression, pattern or body that [exceeds the limit](../../../specs/Diagnostics.md#places). Each source spells out its complete input so every implementation can run these cases without a generator or a new runner operation.

---

## Test: parentheses reaches expression depth 32

This runtime case verifies parentheses reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: parentheses-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be (((((((((((((((((((((((((((((((1)))))))))))))))))))))))))))))))
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: parentheses exceeds expression depth 32

This negative compiler case verifies parentheses exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: parentheses-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be ((((((((((((((((((((((((((((((((1))))))))))))))))))))))))))))))))
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 48
```

---

## Test: unary reaches expression depth 32

This runtime case verifies unary reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: unary-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not true
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: unary exceeds expression depth 32

This negative compiler case verifies unary exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: unary-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not true
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 144
```

---

## Test: a send in an expression counts its message

The message of a send is a level of its own, so a send adds two levels to what it stands in.

### Case description

```yaml
gesBlock: case
id: send-in-expression-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not emit Next()
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 16
```

---

## Test: a constructed message counts its message

The message in `:Message(...)` is a level of its own.

### Case description

```yaml
gesBlock: case
id: message-value-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not not :Message(Next())
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 16
```

---

## Test: power reaches expression depth 32

This runtime case verifies power reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: power-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: power exceeds expression depth 32

This negative compiler case verifies power exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: power-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1 ^ 1
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 144
```

---

## Test: implication reaches expression depth 32

This runtime case verifies implication reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: implication-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: implication exceeds expression depth 32

This negative compiler case verifies implication exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: implication-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true -> true
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 272
```

---

## Test: addition reaches expression depth 32

This runtime case verifies addition reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: addition-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: addition exceeds expression depth 32

This negative compiler case verifies addition exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: addition-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 16
```

---

## Test: member access reaches expression depth 32

This runtime case verifies member access reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: member-access-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be input.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: member access exceeds expression depth 32

This negative compiler case verifies member access exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: member-access-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be input.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value.value
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 16
```

---

## Test: list reaches expression depth 32

This runtime case verifies list reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: list-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: list exceeds expression depth 32

This negative compiler case verifies list exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: list-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 48
```

---

## Test: map reaches expression depth 32

This runtime case verifies map reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: map-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: 1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: map exceeds expression depth 32

This negative compiler case verifies map exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: map-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: 1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 272
```

---

## Test: type cast reaches expression depth 32

This runtime case verifies type cast reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: type-cast-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be input as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: type cast exceeds expression depth 32

This negative compiler case verifies type cast exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: type-cast-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be input as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number as :Number
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 16
```

---

## Test: call reaches expression depth 32

This runtime case verifies call reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: call-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
function ident(_ item) be item

on Start(input) {
  let value be ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(1)))))))))))))))))))))))))))))))
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: call exceeds expression depth 32

This negative compiler case verifies call exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: call-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
function ident(_ item) be item

on Start(input) {
  let value be ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(ident(1))))))))))))))))))))))))))))))))
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 4
  column: 208
```

---

## Test: object pattern reaches expression depth 32

This runtime case verifies object pattern reaches expression depth 32.

### Case description

```yaml
gesBlock: case
id: object-pattern-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be input[:has [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: 1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: object pattern exceeds expression depth 32

This negative compiler case verifies object pattern exceeds expression depth 32.

### Case description

```yaml
gesBlock: case
id: object-pattern-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be input[:has [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: [value: 1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 275
```

---

## Test: block bodies reach statement depth 32

This runtime case verifies block bodies reach statement depth 32.

### Case description

```yaml
gesBlock: case
id: block-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { emit Done()}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: block bodies exceed statement depth 32

This negative compiler case verifies block bodies exceed statement depth 32.

### Case description

```yaml
gesBlock: case
id: block-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { emit Done()}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 331
```

---

## Test: single-statement bodies reach statement depth 32

This runtime case verifies single-statement bodies reach statement depth 32.

### Case description

```yaml
gesBlock: case
id: single-statement-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: single-statement bodies exceed statement depth 32

This negative compiler case verifies single-statement bodies exceed statement depth 32.

### Case description

```yaml
gesBlock: case
id: single-statement-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true if true emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 267
```

---

## Test: Both independent nesting boundaries may be reached together

This runtime case verifies both independent nesting boundaries may be reached together.

### Case description

```yaml
gesBlock: case
id: combined-boundaries
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { let value be (((((((((((((((((((((((((((((((1)))))))))))))))))))))))))))))))
  emit Done()}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: Grouping and operator depth reach the shared expression boundary

This runtime case verifies grouping and operator depth reach the shared expression boundary.

### Case description

```yaml
gesBlock: case
id: mixed-expression-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be ((((((((((((((((1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1))))))))))))))))
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: Grouping and operator depth exceed the shared expression boundary

This negative compiler case verifies grouping and operator depth exceed the shared expression boundary.

### Case description

```yaml
gesBlock: case
id: mixed-expression-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be ((((((((((((((((1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1))))))))))))))))
  emit Done()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.sourceNestingExceeded
  sourceName: nesting.ges
  line: 2
  column: 32
```

---

## Test: an operand behind an operator exceeds expression depth 32

The operand, not the operation around it, is the first expression that exceeds the limit inside 31 parentheses.

### Case description

```yaml
gesBlock: case
id: operand-behind-operator-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start {
  let value be (((((((((((((((((((((((((((((((1 + 1)))))))))))))))))))))))))))))))
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 2, column: 51, endLine: 2, endColumn: 52 }
```

---

## Test: a part of a choice exceeds expression depth 32

The condition, not the choice around it, is the first expression that exceeds the limit inside 31 parentheses.

### Case description

```yaml
gesBlock: case
id: choice-part-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start {
  let value be (((((((((((((((((((((((((((((((when true then 1, otherwise 2)))))))))))))))))))))))))))))))
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 2, column: 52, endLine: 2, endColumn: 56 }
```

---

## Test: Sibling expressions and bodies reset their nesting depth

This runtime case verifies sibling expressions and bodies reset their nesting depth.

### Case description

```yaml
gesBlock: case
id: sibling-reset
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { let item0 be (((((((((((((((((((((((((((((((1)))))))))))))))))))))))))))))))
  emit Done()}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}
  if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { if true { let item1 be (((((((((((((((((((((((((((((((1)))))))))))))))))))))))))))))))
  emit Done()}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}}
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: Wide collections do not consume nesting per sibling

This runtime case verifies wide collections do not consume nesting per sibling.

### Case description

```yaml
gesBlock: case
id: wide-collection
kind: scriptApi
level: scenario
runtimeLimits:
  maxRegisterValues: 2048
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1]
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: Text contents and comments do not add source nesting

This runtime case verifies text contents and comments do not add source nesting.

### Case description

```yaml
gesBlock: case
id: text-and-comments
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(input) {
  let value be '(((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((())))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))'
  // ((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((
  emit Done()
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
    input:
      args:
        - name: input
          value: { type: ":Nothing" }
    local:
      - name: Done
    runtimeLimits:
      exclude: [{ any: true }]
```

---

## Test: choice-value-first-condition-boundary

This case verifies that both choice spellings count every condition and branch toward the expression depth limit before optimization.

### Case description

```yaml
gesBlock: case
id: choice-value-first-condition-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start() {
  let value be 1 when true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true otherwise 0
  emit Done(value: value)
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
    input: { args: [] }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Number.int64", value: "1" }
```

---

## Test: choice-value-first-condition-exceeded

This case verifies that both choice spellings count every condition and branch toward the expression depth limit before optimization.

### Case description

```yaml
gesBlock: case
id: choice-value-first-condition-exceeded
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start() {
  let value be 1 when true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true otherwise 0
  emit Done(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 2, column: 16 }
```

---

## Test: choice-value-first-later-result-exceeded

This case verifies that both choice spellings count every condition and branch toward the expression depth limit before optimization.

### Case description

```yaml
gesBlock: case
id: choice-value-first-later-result-exceeded
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start() {
  let value be 1 when false, 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 when false otherwise 0
  emit Done(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 2, column: 16 }
```

---

## Test: choice-condition-first-condition-boundary

This case verifies that both choice spellings count every condition and branch toward the expression depth limit before optimization.

### Case description

```yaml
gesBlock: case
id: choice-condition-first-condition-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start() {
  let value be when true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true then 1 otherwise 0
  emit Done(value: value)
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
    input: { args: [] }
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Number.int64", value: "1" }
```

---

## Test: choice-condition-first-condition-exceeded

This case verifies that both choice spellings count every condition and branch toward the expression depth limit before optimization.

### Case description

```yaml
gesBlock: case
id: choice-condition-first-condition-exceeded
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start() {
  let value be when true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true and true then 1 otherwise 0
  emit Done(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 2, column: 16 }
```

---

## Test: choice-condition-first-later-result-exceeded

This case verifies that both choice spellings count every condition and branch toward the expression depth limit before optimization.

### Case description

```yaml
gesBlock: case
id: choice-condition-first-later-result-exceeded
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start() {
  let value be when false then 1, when false then 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 + 1 otherwise 0
  emit Done(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 2, column: 16 }
```

---

## Test: selectors in selector clauses reach expression depth 32

A selector access is one level deeper than the deepest expression of its clauses. 30 nested lambdas, their literal and the message argument around them make 32 levels.

### Case description

```yaml
gesBlock: case
id: selector-clause-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(a) { emit Out(a[:select xa => a[:select xb => a[:select xc => a[:select xd => a[:select xe => a[:select xf => a[:select xg => a[:select xh => a[:select xi => a[:select xj => a[:select xk => a[:select xl => a[:select xm => a[:select xn => a[:select xo => a[:select xp => a[:select xq => a[:select xr => a[:select xs => a[:select xt => a[:select xu => a[:select xv => a[:select xw => a[:select xx => a[:select xy => a[:select xz => a[:select xax => a[:select xbx => a[:select xcx => a[:select xdx => 1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]) }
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
    input: { args: [{ name: a, value: { type: ":List", items: [] } }] }
    local:
      - name: Out
        args:
          - { name: _, value: { type: ":List", items: [] } }
```

---

## Test: selectors in selector clauses exceed expression depth 32

One lambda more than the boundary exceeds the limit, although every selector stands in a clause and not in the source of another one.

### Case description

```yaml
gesBlock: case
id: selector-clause-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(a) { emit Out(a[:select xa => a[:select xb => a[:select xc => a[:select xd => a[:select xe => a[:select xf => a[:select xg => a[:select xh => a[:select xi => a[:select xj => a[:select xk => a[:select xl => a[:select xm => a[:select xn => a[:select xo => a[:select xp => a[:select xq => a[:select xr => a[:select xs => a[:select xt => a[:select xu => a[:select xv => a[:select xw => a[:select xx => a[:select xy => a[:select xz => a[:select xax => a[:select xbx => a[:select xcx => a[:select xdx => a[:select xex => 1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 1, column: 20 }
```

---

## Test: ranges of generated collections reach expression depth 32

A generated collection and its range are one level each: 15 of them around a list with a literal make 32 levels.

### Case description

```yaml
gesBlock: case
id: generated-range-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(a) { let value be :List[:select xa from 1 to :List[:select xb from 1 to :List[:select xc from 1 to :List[:select xd from 1 to :List[:select xe from 1 to :List[:select xf from 1 to :List[:select xg from 1 to :List[:select xh from 1 to :List[:select xi from 1 to :List[:select xj from 1 to :List[:select xk from 1 to :List[:select xl from 1 to :List[:select xm from 1 to :List[:select xn from 1 to :List[:select xo from 1 to [1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1]; emit Out(count: value[:count]) }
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
    input: { args: [{ name: a, value: { type: ":List", items: [] } }] }
    local:
      - name: Out
        args:
          - { name: count, value: { type: ":Number.int64", value: "0" } }
```

---

## Test: ranges of generated collections exceed expression depth 32

A list more around the innermost literal exceeds the limit.

### Case description

```yaml
gesBlock: case
id: generated-range-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start(a) { let value be :List[:select xa from 1 to :List[:select xb from 1 to :List[:select xc from 1 to :List[:select xd from 1 to :List[:select xe from 1 to :List[:select xf from 1 to :List[:select xg from 1 to :List[:select xh from 1 to :List[:select xi from 1 to :List[:select xj from 1 to :List[:select xk from 1 to :List[:select xl from 1 to :List[:select xm from 1 to :List[:select xn from 1 to :List[:select xo from 1 to [[1]] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1] => 1]; emit Out(count: value[:count]) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 1 }
```

---

## Test: the tags of a constructed message reach expression depth 32

The tags of a `:Message(...)` are contained expressions: 30 lists around a Tag and the constructor make 32 levels.

### Case description

```yaml
gesBlock: case
id: message-tags-boundary
kind: scriptApi
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start { let value be :Message(Hit(x: 1) with [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[#a]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]); emit Out(valid: value is :Message) }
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: valid, value: { type: ":Boolean", value: true } }
```

---

## Test: the tags of a constructed message exceed expression depth 32

A list more exceeds the limit.

### Case description

```yaml
gesBlock: case
id: message-tags-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start { let value be :Message(Hit(x: 1) with [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[#a]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]); emit Out(valid: value is :Message) }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 1, column: 80 }
```

---

## Test: operands of an assembly block reach expression depth 32

The operands stand in instructions of the block and not in an expression, so the block adds no level: 30 lists around a literal and the message make 32
levels. The source parses, and only the assembler refuses the list.

### Case description

```yaml
gesBlock: case
id: assembly-operand-boundary
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start { let v be asm { LoadInteger v, 1; emit Hit(x: [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]) } }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: compile, code: compile.invalidAssembly }
```

---

## Test: operands of an assembly block exceed expression depth 32

A list more exceeds the limit.

### Case description

```yaml
gesBlock: case
id: assembly-operand-above
kind: compileError
level: scenario
sources:
  - name: nesting.ges
    program: main
```

### Source code under test

```ges
on Start { let v be asm { LoadInteger v, 1; emit Hit(x: [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]) } }
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.sourceNestingExceeded, line: 1, column: 50 }
```
