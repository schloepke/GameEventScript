---
formatVersion: 1
suiteId: runtime.function-blocks
title: Function blocks and return
categories: [conformance]
tags: [functions]
---

# Function blocks and return

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify what functions and predicates with a [block body](../../../specs/Language.md#functions-and-predicates)
give, where [`return`](../../../specs/Language.md#return) ends them, and that the caller's random stream goes on as if no
`random with` had been open.

---

## Test: every path has its own result

A `return` ends the function at once, `return` alone and the end of the body give `nothing`.

### Case description

```yaml
gesBlock: case
id: returns-by-path
kind: scriptApi
level: scenario
sources:
  - name: returns-by-path.ges
    program: main
```

### Source code under test

```ges
function grade(points) {
  if not (points has value) { return }
  if points > 90 { return "best" }
  else if points > 50 {
    let half be points / 2
    if half > 40 return "good"
  } else return "poor"
}
on Start {
  emit Done(a: grade(points: nothing), b: grade(points: 95), c: grade(points: 85), d: grade(points: 60), e: grade(points: 10))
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":Nothing" } }
          - { name: b, value: { type: ":Text", value: "best" } }
          - { name: c, value: { type: ":Text", value: "good" } }
          - { name: d, value: { type: ":Nothing" } }
          - { name: e, value: { type: ":Text", value: "poor" } }
    diagnostics: []
```

---

## Test: a return leaves every loop

A `return` in nested loops ends all of them, and the caller goes on.

### Case description

```yaml
gesBlock: case
id: returns-from-loops
kind: scriptApi
level: scenario
sources:
  - name: returns-from-loops.ges
    program: main
```

### Source code under test

```ges
function firstPair(xs, sum) {
  for a in xs {
    for b in xs {
      if a + b = sum { return [a, b] }
    }
  }
  return "none"
}
function nameOf(items, id) {
  for item in items { if item.id = id return item.name }
}
function countTo(limit) {
  for n from 1 to 1000 { if n * n > limit return n }
}
on Start {
  let pairs be :List[:select n from 1 to 3 => firstPair(xs: [1, 2, 3, 4], sum: n + 5)]
  emit Done(a: firstPair(xs: [1, 2, 3, 4], sum: 7), b: firstPair(xs: [1, 2], sum: 9), c: nameOf(items: [[id: 1, name: "x"], [id: 2, name: "y"]], id: 2), d: countTo(limit: 50), e: pairs)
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":List", items: [{ type: ":Number.int64", value: "3" }, { type: ":Number.int64", value: "4" }] } }
          - { name: b, value: { type: ":Text", value: "none" } }
          - { name: c, value: { type: ":Text", value: "y" } }
          - { name: d, value: { type: ":Number.int64", value: "8" } }
          - { name: e, value: { type: ":List", items: [{ type: ":List", items: [{ type: ":Number.int64", value: "2" }, { type: ":Number.int64", value: "4" }] }, { type: ":List", items: [{ type: ":Number.int64", value: "3" }, { type: ":Number.int64", value: "4" }] }, { type: ":List", items: [{ type: ":Number.int64", value: "4" }, { type: ":Number.int64", value: "4" }] }] } }
    diagnostics: []
```

---

## Test: returns from loops with one instruction at a time

The same program gives the same result when the host pauses after every instruction.

### Case description

```yaml
gesBlock: case
id: returns-from-loops-sliced
kind: scriptApi
level: scenario
sources:
  - name: returns-from-loops-sliced.ges
    program: main
```

### Source code under test

```ges
function firstPair(xs, sum) {
  for a in xs {
    for b in xs {
      if a + b = sum { return [a, b] }
    }
  }
  return "none"
}
function nameOf(items, id) {
  for item in items { if item.id = id return item.name }
}
function countTo(limit) {
  for n from 1 to 1000 { if n * n > limit return n }
}
on Start {
  let pairs be :List[:select n from 1 to 3 => firstPair(xs: [1, 2, 3, 4], sum: n + 5)]
  emit Done(a: firstPair(xs: [1, 2, 3, 4], sum: 7), b: firstPair(xs: [1, 2], sum: 9), c: nameOf(items: [[id: 1, name: "x"], [id: 2, name: "y"]], id: 2), d: countTo(limit: 50), e: pairs)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | frames | 1 |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":List", items: [{ type: ":Number.int64", value: "3" }, { type: ":Number.int64", value: "4" }] } }
          - { name: b, value: { type: ":Text", value: "none" } }
          - { name: c, value: { type: ":Text", value: "y" } }
          - { name: d, value: { type: ":Number.int64", value: "8" } }
          - { name: e, value: { type: ":List", items: [{ type: ":List", items: [{ type: ":Number.int64", value: "2" }, { type: ":Number.int64", value: "4" }] }, { type: ":List", items: [{ type: ":Number.int64", value: "3" }, { type: ":Number.int64", value: "4" }] }, { type: ":List", items: [{ type: ":Number.int64", value: "4" }, { type: ":Number.int64", value: "4" }] }] } }
    diagnostics: []
```

---

## Test: a return restores the random stream

A `return` inside `random with`, nested ones and loops too, ends every scope of its function and none of the caller.

### Case description

```yaml
gesBlock: case
id: random-scopes-restored
kind: scriptApi
level: scenario
sources:
  - name: random-scopes-restored.ges
    program: main
```

### Source code under test

```ges
function one(seed as :Number) { random with seed { return random from 1 to 1000000 } }
function deep(seed as :Number) {
  random with seed {
    for n from 1 to 3 {
      let skipped be random from 1 to 1000000
      random with (seed + n) as :Number {
        if n = 2 { return random from 1 to 1000000 }
      }
    }
  }
}
function bare() { random with 3 { return } }
function openEnd() { random with 4 { let n be random from 1 to 6 } }
on Start {
  let expected be random with 77 ([random from 1 to 1000000, random from 1 to 1000000, random from 1 to 1000000, random from 1 to 1000000, random from 1 to 1000000])
  let nested be random with 12 (random from 1 to 1000000)
  random with 77 {
    let a be random from 1 to 1000000
    let x be one(seed: 5)
    let b be random from 1 to 1000000
    let y be deep(seed: 10)
    let c be random from 1 to 1000000
    let z be bare()
    let d be random from 1 to 1000000
    let w be openEnd()
    let f be random from 1 to 1000000
    emit Done(stream: [a, b, c, d, f] = expected, one: x = random with 5 (random from 1 to 1000000), deep: y = nested, bare: z, end: w)
  }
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
    local:
      - name: Done
        args:
          - { name: stream, value: { type: ":Boolean", value: true } }
          - { name: one, value: { type: ":Boolean", value: true } }
          - { name: deep, value: { type: ":Boolean", value: true } }
          - { name: bare, value: { type: ":Nothing" } }
          - { name: end, value: { type: ":Nothing" } }
    diagnostics: []
```

---

## Test: a draw outside a scope advances the stream of the caller

A function without a scope of its own draws from the stream of its caller.

### Case description

```yaml
gesBlock: case
id: caller-stream-continues
kind: scriptApi
level: scenario
sources:
  - name: caller-stream-continues.ges
    program: main
```

### Source code under test

```ges
function draw(skip) {
  if skip return 0
  return random from 1 to 1000000
}
on Start {
  let expected be random with 9 ([random from 1 to 1000000, random from 1 to 1000000])
  random with 9 {
    let a be draw(skip: false)
    let none be draw(skip: true)
    let b be draw(skip: false)
    emit Done(same: [a, b] = expected, none: none)
  }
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
    local:
      - name: Done
        args:
          - { name: same, value: { type: ":Boolean", value: true } }
          - { name: none, value: { type: ":Number.int64", value: "0" } }
    diagnostics: []
```

---

## Test: returns in if let

Header bindings are visible in the body; `else` has its own scope.

### Case description

```yaml
gesBlock: case
id: if-let-returns
kind: scriptApi
level: scenario
sources:
  - name: if-let-returns.ges
    program: main
```

### Source code under test

```ges
function pick(map, name) {
  if let found be map[name]; found > 1 { let twice be found * 2; return twice } else { let twice be "no"; return twice }
}
on Start { emit Done(a: pick(map: [x: 4], name: "x"), b: pick(map: [x: 1], name: "x"), c: pick(map: [x: 1], name: "z")) }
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":Number.int64", value: "8" } }
          - { name: b, value: { type: ":Text", value: "no" } }
          - { name: c, value: { type: ":Text", value: "no" } }
    diagnostics: []
```

---

## Test: a predicate gives true, false or nothing

`return` alone and the end of the body give `nothing`.

### Case description

```yaml
gesBlock: case
id: predicate-blocks
kind: scriptApi
level: scenario
sources:
  - name: predicate-blocks.ges
    program: main
```

### Source code under test

```ges
predicate ready(x) {
  if x = 1 { return true }
  if x = 2 { return x > 5 }
  if x = 3 { return }
}
on Start {
  emit Done(a: ready(x: 1), b: ready(x: 2), c: ready(x: 3), d: ready(x: 4), g: ready(x: 1) and not ready(x: 2))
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":Boolean", value: true } }
          - { name: b, value: { type: ":Boolean", value: false } }
          - { name: c, value: { type: ":Nothing" } }
          - { name: d, value: { type: ":Nothing" } }
          - { name: g, value: { type: ":Boolean", value: true } }
    diagnostics: []
```

---

## Test: blocks keep the rules of calls

Labels choose the overload, parameter types cast, and functions call each other in any order and nesting.

### Case description

```yaml
gesBlock: case
id: calls-and-overloads
kind: scriptApi
level: scenario
sources:
  - name: calls-and-overloads.ges
    program: main
```

### Source code under test

```ges
function area(_ side as :Number) { return area(side, by: side) }
function area(_ width as :Number, by as :Number) {
  let result be width * by
  return result
}
function chain(x) { return area(x) when x > 2 otherwise area(x, by: 10) }
record :Room as {
  _ side: :Number,
  floor: :Number computed by area(side),
  door: :Number default chain(x: 1),
  level: :Number clamped between chain(x: 1) and chain(x: 5)
}
on Start {
  let room be :Room(3, level: 99)
  emit Done(a: area("4"), b: area(2, by: "3"), c: chain(x: 1), d: chain(x: 5), e: room.floor, f: room.door, g: room.level)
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":Number.int64", value: "16" } }
          - { name: b, value: { type: ":Number.int64", value: "6" } }
          - { name: c, value: { type: ":Number.int64", value: "10" } }
          - { name: d, value: { type: ":Number.int64", value: "25" } }
          - { name: e, value: { type: ":Number.int64", value: "9" } }
          - { name: f, value: { type: ":Number.int64", value: "10" } }
          - { name: g, value: { type: ":Number.int64", value: "25" } }
    diagnostics: []
```

---

## Test: return is a word only at the start of a statement

Elsewhere it is an ordinary name of a label, a parameter, a binding or a field.

### Case description

```yaml
gesBlock: case
id: return-as-a-name
kind: scriptApi
level: scenario
sources:
  - name: return-as-a-name.ges
    program: main
```

### Source code under test

```ges
function twice(return) {
  let result be return * 2
  return return + result
}
on Start {
  let return be 5
  let map be [return: return]
  emit Done(return: twice(return: 1), a: map.return, b: return)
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
    local:
      - name: Done
        args:
          - { name: return, value: { type: ":Number.int64", value: "3" } }
          - { name: a, value: { type: ":Number.int64", value: "5" } }
          - { name: b, value: { type: ":Number.int64", value: "5" } }
    diagnostics: []
```

---

## Test: a return ends with its line

`return` before a line break, `;`, `}` or `else` has no value, and an expression may go on inside brackets.

### Case description

```yaml
gesBlock: case
id: line-ends
kind: scriptApi
level: scenario
sources:
  - name: line-ends.ges
    program: main
```

### Source code under test

```ges
function a(x) {
  if x = 1 return
  if x = 2 { return; }
  if x = 3 return else if x = 4 return 4
  return [
    x,
    1
  ]
}
function b()
{
  return 7
}
on Start { emit Done(a: a(x: 1), b: a(x: 2), c: a(x: 3), d: a(x: 4), e: a(x: 5), f: b()) }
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":Nothing" } }
          - { name: b, value: { type: ":Nothing" } }
          - { name: c, value: { type: ":Nothing" } }
          - { name: d, value: { type: ":Number.int64", value: "4" } }
          - { name: e, value: { type: ":List", items: [{ type: ":Number.int64", value: "5" }, { type: ":Number.int64", value: "1" }] } }
          - { name: f, value: { type: ":Number.int64", value: "7" } }
    diagnostics: []
```

---

## Test: statements without a use in a function

Extension calls stay allowed and run in order; a value nobody uses is dropped.

### Case description

```yaml
gesBlock: case
id: expression-statements
kind: scriptApi
level: scenario
sources:
  - name: expression-statements.ges
    program: main
```

### Source code under test

```ges
function act(x) {
  :test.notify(x)
  random from 1 to 6
  for n from 1 to 2 { :test.notify(x + n) }
  return "done"
}
on Start { emit Done(a: act(x: 1)) }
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
    local:
      - name: Effect
        args:
          - { name: value, value: { type: ":Number.int64", value: "1" } }
      - name: Effect
        args:
          - { name: value, value: { type: ":Number.int64", value: "2" } }
      - name: Effect
        args:
          - { name: value, value: { type: ":Number.int64", value: "3" } }
      - name: Done
        args:
          - { name: a, value: { type: ":Text", value: "done" } }
    diagnostics: []
```

---

## Test: inline assembly in a block

An assembly block may compute a binding or stand as a statement; the result still comes from `return`.

### Case description

```yaml
gesBlock: case
id: assembly-in-blocks
kind: scriptApi
level: scenario
sources:
  - name: assembly-in-blocks.ges
    program: main
```

### Source code under test

```ges
function answer(x) {
  let base be asm { LoadInteger base, 40 }
  if x return base + 2
  asm { Nop }
  return base
}
on Start { emit Done(a: answer(x: true), b: answer(x: false)) }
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":Number.int64", value: "42" } }
          - { name: b, value: { type: ":Number.int64", value: "40" } }
    diagnostics: []
```

---

## Test: loop-invariant operands stay right after an early return

Operands moved in front of a loop have their values on every exit of it.

### Case description

```yaml
gesBlock: case
id: invariant-operands
kind: scriptApi
level: scenario
sources:
  - name: invariant-operands.ges
    program: main
```

### Source code under test

```ges
function search(xs, base as :Number) {
  for x in xs {
    if x = base * 3 + 1 { return base * 3 + 1 }
    if x < 0 { return x }
  }
  return base * 3
}
on Start { emit Done(a: search(xs: [1, 7, 9], base: 2), b: search(xs: [1, -5], base: 2), c: search(xs: [], base: 2), d: search(xs: nothing, base: 2)) }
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":Number.int64", value: "7" } }
          - { name: b, value: { type: ":Number.int64", value: "-5" } }
          - { name: c, value: { type: ":Number.int64", value: "6" } }
          - { name: d, value: { type: ":Number.int64", value: "6" } }
    diagnostics: []
```

---

## Test: returns with many live bindings

The registers of a wide function are right at each of its ends.

### Case description

```yaml
gesBlock: case
id: many-bindings
kind: scriptApi
level: scenario
sources:
  - name: many-bindings.ges
    program: main
```

### Source code under test

```ges
function wide(x as :Number) {
  let v1 be x + 1; let v2 be x + 2; let v3 be x + 3; let v4 be x + 4; let v5 be x + 5; let v6 be x + 6; let v7 be x + 7; let v8 be x + 8; let v9 be x + 9; let v10 be x + 10; let v11 be x + 11; let v12 be x + 12; let v13 be x + 13; let v14 be x + 14; let v15 be x + 15; let v16 be x + 16; let v17 be x + 17; let v18 be x + 18; let v19 be x + 19; let v20 be x + 20; let v21 be x + 21; let v22 be x + 22; let v23 be x + 23; let v24 be x + 24; let v25 be x + 25; let v26 be x + 26; let v27 be x + 27; let v28 be x + 28; let v29 be x + 29; let v30 be x + 30; let v31 be x + 31; let v32 be x + 32; let v33 be x + 33; let v34 be x + 34; let v35 be x + 35; let v36 be x + 36; let v37 be x + 37; let v38 be x + 38; let v39 be x + 39; let v40 be x + 40;
  for n from 1 to 3 {
    let w be n * x
    if w > 5 { return v1 + v40 + w }
  }
  let left be v1 + v2 + v3 + v4 + v5 + v6 + v7 + v8 + v9 + v10 + v11 + v12 + v13 + v14 + v15 + v16 + v17 + v18 + v19 + v20
  return left + (v21 + v22 + v23 + v24 + v25 + v26 + v27 + v28 + v29 + v30 + v31 + v32 + v33 + v34 + v35 + v36 + v37 + v38 + v39 + v40)
}
on Start { emit Done(a: wide(x: 3), b: wide(x: 1)) }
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
    local:
      - name: Done
        args:
          - { name: a, value: { type: ":Number.int64", value: "53" } }
          - { name: b, value: { type: ":Number.int64", value: "860" } }
    diagnostics: []
```
