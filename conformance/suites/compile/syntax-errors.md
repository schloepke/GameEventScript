---
formatVersion: 1
suiteId: "compile.syntax-errors"
title: "CompileSyntaxErrors"
categories: [conformance]
---

# CompileSyntaxErrors

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies portable syntax diagnostics and recovery for malformed or deliberately unsupported source forms.

---

## Test: missing expression in let statement fails syntax analysis

This negative compiler case exercises “missing expression in let statement fails syntax analysis” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0001
kind: compileError
level: scenario
sources:
  - name: "missing expression in let statement fails syntax analysis.ges"
    program: main
```

### Source code under test

```ges
on Broken {
  let x be
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: malformed predicate parameter fails syntax analysis

This negative compiler case exercises “malformed predicate parameter fails syntax analysis” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0002
kind: compileError
level: scenario
sources:
  - name: "malformed predicate parameter fails syntax analysis.ges"
    program: main
```

### Source code under test

```ges
module brokencombat
predicate unitIsDead(un%it) be unit[hp] <= 0
on FireAtUnit(unit) {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: illegal token inside expression fails through compile interface

This negative compiler case exercises “illegal token inside expression fails through compile interface” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0003
kind: compileError
level: scenario
sources:
  - name: "illegal token inside expression fails through compile interface.ges"
    program: main
```

### Source code under test

```ges
on Broken {
  let value be hello%&some
  let other be @
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: percent modulo operator is rejected

This negative compiler case exercises “percent modulo operator is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0004
kind: compileError
level: scenario
sources:
  - name: "percent modulo operator is rejected.ges"
    program: main
```

### Source code under test

```ges
on Broken {
  let value be 10 % 3
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: type tags are case sensitive

This negative compiler case exercises “type tags are case sensitive” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0005
kind: compileError
level: scenario
sources:
  - name: "type tags are case sensitive.ges"
    program: main
```

### Source code under test

```ges
on Start(value) {
  let numberValue be value as :float
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: external handler syntax is rejected

This negative compiler case exercises “external handler syntax is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0006
kind: compileError
level: scenario
sources:
  - name: "external handler syntax is rejected.ges"
    program: main
```

### Source code under test

```ges
external on Notify(playerId, points)
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: sort selector requires explicit direction

This negative compiler case exercises “sort selector requires explicit direction” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0007
kind: compileError
level: scenario
sources:
  - name: "sort selector requires explicit direction.ges"
    program: main
```

### Source code under test

```ges
on Sorted(items) {
  let values be items[:sort]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: untagged type declaration is rejected

This negative compiler case exercises “untagged type declaration is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0008
kind: compileError
level: scenario
sources:
  - name: "untagged type declaration is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start(value) {
  let score as double be value
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: untagged unary form is rejected

This negative compiler case exercises “untagged unary form is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0009
kind: compileError
level: scenario
sources:
  - name: "untagged unary form is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start(values) {
  let size be len values
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: random tag operator is rejected

This negative compiler case exercises “random tag operator is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0010
kind: compileError
level: scenario
sources:
  - name: "random tag operator is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :random from 1 to 6
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: clamp tag operator is rejected

This negative compiler case exercises “clamp tag operator is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0011
kind: compileError
level: scenario
sources:
  - name: "clamp tag operator is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :clamp 5 between 1 and 10
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: min tag operator is rejected

This negative compiler case exercises “min tag operator is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0012
kind: compileError
level: scenario
sources:
  - name: "min tag operator is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :min of 1 and 2
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: max tag operator is rejected

This negative compiler case exercises “max tag operator is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0013
kind: compileError
level: scenario
sources:
  - name: "max tag operator is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :max of 1 and 2
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: zip tag operator is rejected

This negative compiler case exercises “zip tag operator is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0014
kind: compileError
level: scenario
sources:
  - name: "zip tag operator is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be [1] :zip [2]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: dice tag roll is rejected

This negative compiler case exercises “dice tag roll is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0015
kind: compileError
level: scenario
sources:
  - name: "dice tag roll is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :Dice 4d6
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: default tag operator is rejected

This negative compiler case exercises “default tag operator is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0016
kind: compileError
level: scenario
sources:
  - name: "default tag operator is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start(value) {
  let result be value :default 10
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: emit tag literal form is rejected

This negative compiler case exercises “emit tag literal form is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0017
kind: compileError
level: scenario
sources:
  - name: "emit tag literal form is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done with :radio
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: handler matching tag literal form is rejected

This negative compiler case exercises “handler matching tag literal form is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0018
kind: compileError
level: scenario
sources:
  - name: "handler matching tag literal form is rejected.ges"
    program: main
```

### Source code under test

```ges
on Ping matching :radio {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: handler without tag literal form is rejected

This negative compiler case exercises “handler without tag literal form is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0019
kind: compileError
level: scenario
sources:
  - name: "handler without tag literal form is rejected.ges"
    program: main
```

### Source code under test

```ges
on Ping without :blocked {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: floor prefix builtin is rejected

This negative compiler case exercises “floor prefix builtin is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0020
kind: compileError
level: scenario
sources:
  - name: "floor prefix builtin is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be #floor 10.4
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: wrapDegree prefix builtin is rejected

This negative compiler case exercises “wrapDegree prefix builtin is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0021
kind: compileError
level: scenario
sources:
  - name: "wrapDegree prefix builtin is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be #wrapDegree 370°
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: direct range is rejected after in for loops

This negative compiler case exercises “direct range is rejected after in for loops” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0022
kind: compileError
level: scenario
sources:
  - name: "direct range is rejected after in for loops.ges"
    program: main
```

### Source code under test

```ges
on Start {
  for item in from 1 to 10 emit Seen(value: item)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: direct range is rejected after in generated collections

This negative compiler case exercises “direct range is rejected after in generated collections” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0023
kind: compileError
level: scenario
sources:
  - name: "direct range is rejected after in generated collections.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let values be :List[:select item in from 1 to 5 => item]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: seeded random blocks cannot be value expressions

This negative compiler case exercises “seeded random blocks cannot be value expressions” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0024
kind: compileError
level: scenario
sources:
  - name: "seeded random blocks cannot be value expressions.ges"
    program: main
```

### Source code under test

```ges
on Start(seed) {
  let values be random with seed {
    emit Done
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: drop selector requires a supported scope

This negative compiler case exercises “drop selector requires a supported scope” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0025
kind: compileError
level: scenario
sources:
  - name: "drop selector requires a supported scope.ges"
    program: main
```

### Source code under test

```ges
on Broken {
  let x be roll dice 4d6[:drop middle 1]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: dice counts must be positive integers

This negative compiler case exercises “dice counts must be positive integers” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0026
kind: compileError
level: scenario
sources:
  - name: "dice counts must be positive integers.ges"
    program: main
```

### Source code under test

```ges
on Broken {
  let x be roll dice 0d6
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: handler headers reject handler tag prefix

This negative compiler case exercises “handler headers reject handler tag prefix” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0027
kind: compileError
level: scenario
sources:
  - name: "handler headers reject handler tag prefix.ges"
    program: main
```

### Source code under test

```ges
on :Handler Shoot(unit, target) {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: emit rejects incomplete labeled message arguments

This negative compiler case exercises “emit rejects incomplete labeled message arguments” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0028
kind: compileError
level: scenario
sources:
  - name: "emit rejects incomplete labeled message arguments.ges"
    program: main
```

### Source code under test

```ges
on Start(unit, target) {
  emit Shoot(unit:)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: prefix message and handler literals are rejected

This negative compiler case exercises “prefix message and handler literals are rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0029
kind: compileError
level: scenario
sources:
  - name: "prefix message and handler literals are rejected.ges"
    program: main
```

### Source code under test

```ges
on Start(unit, target) {
  let h be (:Handler Shoot(unit, target)) as :Handler
  let m be (:Message Shoot(unit: unit, target: target)) as :Message
  emit :Message Shoot(unit: unit, target: target)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: uppercase positional invocation requires identifier parameters

This negative compiler case exercises “uppercase positional invocation requires identifier parameters” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0030
kind: compileError
level: scenario
sources:
  - name: "uppercase positional invocation requires identifier parameters.ges"
    program: main
```

### Source code under test

```ges
on Start(unit) {
  let invalid be Shoot(unit + 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: quantity rejects percentage unit syntax

This negative compiler case exercises “quantity rejects percentage unit syntax” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0031
kind: compileError
level: scenario
sources:
  - name: "quantity rejects percentage unit syntax.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let x be 100 as :Quantity(%)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: set literal syntax is rejected

This negative compiler case exercises “set literal syntax is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0032
kind: compileError
level: scenario
sources:
  - name: "set literal syntax is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let x be #set[1, 2]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: generated set syntax is rejected

This negative compiler case exercises “generated set syntax is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0033
kind: compileError
level: scenario
sources:
  - name: "generated set syntax is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let x be #set[:select item from 1 to 3 => item]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: predicate function and handler identifiers enforce casing

This negative compiler case exercises “predicate function and handler identifiers enforce casing” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0034
kind: compileError
level: scenario
sources:
  - name: "predicate function and handler identifiers enforce casing.ges"
    program: main
```

### Source code under test

```ges
predicate Wounded(unit) be unit.hp < unit.maxHp
function filter(Units) be Units
on Start(Target) {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: take selector count must be positive

This negative compiler case exercises “take selector count must be positive” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0035
kind: compileError
level: scenario
sources:
  - name: "take selector count must be positive.ges"
    program: main
```

### Source code under test

```ges
on Start(values) {
  let result be values[:take first 0]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: drop selector count must be positive

This negative compiler case exercises “drop selector count must be positive” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0036
kind: compileError
level: scenario
sources:
  - name: "drop selector count must be positive.ges"
    program: main
```

### Source code under test

```ges
on Start(values) {
  let result be values[:drop first 0]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: unicode letters are rejected in identifiers

This negative compiler case exercises “unicode letters are rejected in identifiers” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0037
kind: compileError
level: scenario
sources:
  - name: "unicode letters are rejected in identifiers.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let naïve be 1
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: unicode whitespace is not portable trivia

This negative compiler case exercises “unicode whitespace is not portable trivia” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0038
kind: compileError
level: scenario
sources:
  - name: "unicode whitespace is not portable trivia.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: choose selector count must be positive

This negative compiler case exercises “choose selector count must be positive” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0039
kind: compileError
level: scenario
sources:
  - name: "choose selector count must be positive.ges"
    program: main
```

### Source code under test

```ges
on Start(values) {
  let result be values[:choose 0 at random]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: record type names reject variable subscript suffixes

This negative compiler case verifies that declared custom type names use the
portable type-name grammar and never the variable-only `_number` suffix.

### Case description

```yaml
gesBlock: case
id: case-0040
kind: compileError
level: atomic
sources:
  - name: "record type names reject variable subscript suffixes.ges"
    program: main
```

### Source code under test

```ges
record :Unit_2 as {
  value: :Number
}

on Start {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: bare of list syntax is rejected

This negative compiler case verifies that list literals use the single
canonical bracket syntax and that `of … and …` is not accepted as an expression.

### Case description

```yaml
gesBlock: case
id: case-0041
kind: compileError
level: atomic
sources:
  - name: "bare of list syntax is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let values be of 1 and 2
  emit Done(values: values)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: colon-prefixed names are not map keys

This negative compiler case verifies that `:` remains reserved for structured
selectors, type names, and extension namespaces. Map keys use member syntax,
text, or `#` tags; a colon-prefixed name is not a map-key expression.

### Case description

```yaml
gesBlock: case
id: case-0042
kind: compileError
level: atomic
sources:
  - name: "colon-prefixed names are not map keys.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let unit be [name: 'Ada']
  emit Done(name: unit[:name])
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: extension-space-before-dot

This case rejects an invalid qualified name or combined selector source count.

### Case description

```yaml
gesBlock: case
id: extension-space-before-dot
kind: compileError
level: atomic
sources:
  - name: extension-space-before-dot.ges
    program: main
```

### Source code under test

```ges
on Start { let value be :nav .shortestTurn(0, 0) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: extension-space-after-dot

This case rejects an invalid qualified name or combined selector source count.

### Case description

```yaml
gesBlock: case
id: extension-space-after-dot
kind: compileError
level: atomic
sources:
  - name: extension-space-after-dot.ges
    program: main
```

### Source code under test

```ges
on Start { let value be :nav. shortestTurn(0, 0) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: extension-newline

This case rejects an invalid qualified name or combined selector source count.

### Case description

```yaml
gesBlock: case
id: extension-newline
kind: compileError
level: atomic
sources:
  - name: extension-newline.ges
    program: main
```

### Source code under test

```ges
on Start { let value be :nav
.shortestTurn(0, 0) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: cartesian-one-source

This case rejects an invalid qualified name or combined selector source count.

### Case description

```yaml
gesBlock: case
id: cartesian-one-source
kind: compileError
level: atomic
sources:
  - name: cartesian-one-source.ges
    program: main
```

### Source code under test

```ges
on Start { let value be [:cartesian [1]] }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: cartesian-no-source

This case rejects an invalid qualified name or combined selector source count.

### Case description

```yaml
gesBlock: case
id: cartesian-no-source
kind: compileError
level: atomic
sources:
  - name: cartesian-no-source.ges
    program: main
```

### Source code under test

```ges
on Start { let value be [:cartesian] }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: parse strict requires an operand

This negative compiler case verifies that `strict` directly after `parse` is always the mode word, so a variable named `strict` cannot be the bare operand of `parse`.

### Case description

```yaml
gesBlock: case
id: parse-strict-without-operand
kind: compileError
level: scenario
sources:
  - name: "parse strict requires an operand.ges"
    program: main
```

### Source code under test

```ges
on Start(strict) {
  emit Done(value: parse strict)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: keyword message argument label is rejected

This negative compiler case verifies that a reserved keyword such as `empty` cannot be a message argument label.

### Case description

```yaml
gesBlock: case
id: keyword-message-argument-label
kind: compileError
level: scenario
sources:
  - name: "keyword message argument label is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(empty: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: keyword call argument label is rejected

This negative compiler case verifies that a reserved keyword such as `record` cannot be a call argument label.

### Case description

```yaml
gesBlock: case
id: keyword-call-argument-label
kind: compileError
level: scenario
sources:
  - name: "keyword call argument label is rejected.ges"
    program: main
```

### Source code under test

```ges
function pick(_ value) be value

on Start {
  emit Done(value: pick(record: 1))
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: cancel is reserved and cannot name a function

This negative compiler case verifies that `cancel` is a reserved keyword: like `if`, it cannot name a function.

### Case description

```yaml
gesBlock: case
id: cancel-reserved-function-name
kind: compileError
level: scenario
sources:
  - name: "cancel is reserved and cannot name a function.ges"
    program: main
```

### Source code under test

```ges
function cancel(_ value) be value

on Start {
  emit Done(value: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: keyword later argument label is rejected

This negative compiler case verifies that a reserved keyword cannot be a later argument label after an accepted one.

### Case description

```yaml
gesBlock: case
id: keyword-later-argument-label
kind: compileError
level: scenario
sources:
  - name: "keyword later argument label is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: 1, if: 2)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: keyword message value label is rejected

This negative compiler case verifies that a reserved keyword cannot label an argument of a Message value expression.

### Case description

```yaml
gesBlock: case
id: keyword-message-literal-label
kind: compileError
level: scenario
sources:
  - name: "keyword message value label is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let message be Done(empty: 1)
  emit Sent(value: message)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: keyword map literal key is rejected

This negative compiler case verifies that a map literal key is a plain name: even `to`, which is accepted as an argument label, cannot start a map entry.

### Case description

```yaml
gesBlock: case
id: keyword-map-literal-key
kind: compileError
level: scenario
sources:
  - name: "keyword map literal key is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [to: 1])
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: keyword extension function name is rejected

This negative compiler case verifies that a reserved keyword such as `empty` cannot be an extension function name; `:ns.empty(1)` does not start an extension call.

### Case description

```yaml
gesBlock: case
id: keyword-extension-function-name
kind: compileError
level: scenario
sources:
  - name: "keyword extension function name is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: :ns.empty(1))
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: keyword extension predicate name is rejected

This negative compiler case verifies that a reserved keyword cannot name an extension predicate after `is`.

### Case description

```yaml
gesBlock: case
id: keyword-extension-predicate-name
kind: compileError
level: scenario
sources:
  - name: "keyword extension predicate name is rejected.ges"
    program: main
```

### Source code under test

```ges
predicate ready(value) be value is :ns.empty

on Start {
  emit Done(value: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: vertical tab is not whitespace

This negative compiler case checks that a vertical tab (U+000B) is not source whitespace: only space, tab and the line breaks LF, CRLF and CR separate tokens.

### Case description

```yaml
gesBlock: case
id: vertical-tab-is-not-whitespace
kind: compileError
level: atomic
sources:
  - name: "vertical-tab-is-not-whitespace.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: form feed is not whitespace

This negative compiler case checks that a form feed (U+000C) is not source whitespace: only space, tab and the line breaks LF, CRLF and CR separate tokens.

### Case description

```yaml
gesBlock: case
id: form-feed-is-not-whitespace
kind: compileError
level: atomic
sources:
  - name: "form-feed-is-not-whitespace.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a type segment that starts with a digit

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-1
kind: compileError
level: atomic
sources:
  - name: "a type segment that starts with a digit.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let a be 1 is :Unit_1
  emit Done(a: a)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a type segment that starts lowercase

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-2
kind: compileError
level: atomic
sources:
  - name: "a type segment that starts lowercase.ges"
    program: main
```

### Source code under test

```ges
record :Unit_weapon as {
  value: :Number
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a doubled underscore in a type name

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-3
kind: compileError
level: atomic
sources:
  - name: "a doubled underscore in a type name.ges"
    program: main
```

### Source code under test

```ges
record :Unit__Weapon as {
  value: :Number
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a trailing underscore in a type name

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-4
kind: compileError
level: atomic
sources:
  - name: "a trailing underscore in a type name.ges"
    program: main
```

### Source code under test

```ges
record :Unit_ as {
  value: :Number
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a message segment that starts with a digit

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-5
kind: compileError
level: atomic
sources:
  - name: "a message segment that starts with a digit.ges"
    program: main
```

### Source code under test

```ges
on Unit_1 {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a message segment that starts lowercase

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-6
kind: compileError
level: atomic
sources:
  - name: "a message segment that starts lowercase.ges"
    program: main
```

### Source code under test

```ges
on Unit_fire {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a doubled underscore in a message name

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-7
kind: compileError
level: atomic
sources:
  - name: "a doubled underscore in a message name.ges"
    program: main
```

### Source code under test

```ges
on Unit__Fire {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a trailing underscore in a message name

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-8
kind: compileError
level: atomic
sources:
  - name: "a trailing underscore in a message name.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Unit_
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a leading underscore in a message name

A `_` in a type or message name joins two segments that each start uppercase.

### Case description

```yaml
gesBlock: case
id: underscore-name-9
kind: compileError
level: atomic
sources:
  - name: "a leading underscore in a message name.ges"
    program: main
```

### Source code under test

```ges
on _Unit {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: a power after a unary operation without parentheses

A power applies to a power base; a unary operator or an intrinsic without parentheses ends with its operand, so a second
power after `x²` has no base, as after `x²` alone.

### Case description

```yaml
gesBlock: case
id: power-after-unary-operation
kind: compileError
level: atomic
sources:
  - name: "a power after a unary operation without parentheses.ges"
    program: main
```

### Source code under test

```ges
on Start(x) {
  let y be floor x² ^ 2
  emit Done(value: y)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 2
  column: 21
```

---

## Test: a call's parenthesis on the next line

A line break outside brackets separates statements, so a parenthesis on the next line does not call the name before it:
`twice` stands alone and is no variable.

### Case description

```yaml
gesBlock: case
id: call-parenthesis-next-line
kind: compileError
level: atomic
sources:
  - name: "a call's parenthesis on the next line.ges"
    program: main
```

### Source code under test

```ges
function twice(x) be x * 2
on Start(x) {
  let y be twice
  (x)
  emit Done(value: y)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.unresolvedVariable"
  line: 3
  column: 12
```

---

## Test: a power after a negated square

As for an intrinsic without parentheses, unary minus ends with its operand `x²`, which takes no second power.

### Case description

```yaml
gesBlock: case
id: power-after-negated-square
kind: compileError
level: atomic
sources:
  - name: "a power after a negated square.ges"
    program: main
```

### Source code under test

```ges
on Start(x) {
  let y be -x² ^ 2
  emit Done(value: y)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 2
  column: 16
```

---

## Test: a hexadecimal literal without digits

A `0x` prefix requires at least one hexadecimal digit.

### Case description

```yaml
gesBlock: case
id: hex-literal-1
kind: compileError
level: atomic
sources:
  - name: "a hexadecimal literal without digits.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: 0x)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 2
  column: 20
```

---

## Test: a hexadecimal literal above the Int64 range

A hexadecimal literal denotes an exact integer of at most `0x7fff_ffff_ffff_ffff`.

### Case description

```yaml
gesBlock: case
id: hex-literal-2
kind: compileError
level: atomic
sources:
  - name: "a hexadecimal literal above the Int64 range.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: 0x8000_0000_0000_0000)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 2
  column: 20
```

---

## Test: a hexadecimal literal with a unit suffix

A hexadecimal literal has no unit suffix.

### Case description

```yaml
gesBlock: case
id: hex-literal-3
kind: compileError
level: atomic
sources:
  - name: "a hexadecimal literal with a unit suffix.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: 0x10m)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 2
  column: 20
```

---

## Test: a hexadecimal literal with a leading separator

An underscore may only separate adjacent hexadecimal digits.

### Case description

```yaml
gesBlock: case
id: hex-literal-4
kind: compileError
level: atomic
sources:
  - name: "a hexadecimal literal with a leading separator.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: 0x_1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 2
  column: 20
```

---

## Test: a hexadecimal literal with a non-hexadecimal letter

A letter after hexadecimal digits makes the whole word illegal.

### Case description

```yaml
gesBlock: case
id: hex-literal-5
kind: compileError
level: atomic
sources:
  - name: "a hexadecimal literal with a non-hexadecimal letter.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: 0x1g)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 2
  column: 20
```

---

## Test: a tag alternative without a right side

A `|` in a `matching` list needs a tag after it.

### Case description

```yaml
gesBlock: case
id: tag-alternatives-trailing
kind: compileError
level: atomic
sources:
  - name: "a tag alternative without a right side.ges"
    program: main
```

### Source code under test

```ges
on Start matching #a | {
  emit Done(value: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 1
  column: 24
```

---

## Test: a tag alternative without a left side

A `matching` list cannot start with `|`.

### Case description

```yaml
gesBlock: case
id: tag-alternatives-leading
kind: compileError
level: atomic
sources:
  - name: "a tag alternative without a left side.ges"
    program: main
```

### Source code under test

```ges
on Start matching | #a {
  emit Done(value: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 1
  column: 19
```

---

## Test: an empty tag alternative

Two `|` in a row leave an empty alternative.

### Case description

```yaml
gesBlock: case
id: tag-alternatives-empty
kind: compileError
level: atomic
sources:
  - name: "an empty tag alternative.ges"
    program: main
```

### Source code under test

```ges
on Start matching #a | | #b {
  emit Done(value: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 1
  column: 24
```

---

## Test: a computed record field takes no default

A computed field is no constructor parameter, so `default` before `computed by` fails syntax analysis.

### Case description

```yaml
gesBlock: case
id: computed-record-field-takes-no-default
kind: compileError
level: atomic
sources:
  - name: "computed record field takes no default.ges"
    program: main
```

### Source code under test

```ges
record :Wave as { origin: :Number, range: :Number default 1 computed by origin * 2 }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```


---

## Test: a list field bound is a positive whole number

`max` and `exactly` take a positive whole number of at most 12 digits; `0` fails syntax analysis at the bound.

### Case description

```yaml
gesBlock: case
id: list-field-bound-is-positive-whole
kind: compileError
level: atomic
sources:
  - name: "list field bound is positive whole.ges"
    program: main
```

### Source code under test

```ges
record :Grid as { cells: :List(:Number) exactly 0 }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 1
  column: 49
```

---

## Test: a list field bound has no fraction

A bound with a fraction fails syntax analysis at the bound.

### Case description

```yaml
gesBlock: case
id: list-field-bound-has-no-fraction
kind: compileError
level: atomic
sources:
  - name: "list field bound has no fraction.ges"
    program: main
```

### Source code under test

```ges
record :Grid as { cells: :List(:Number) max 2.5 }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 1
  column: 45
```

---

## Test: a list field with an element type is not clamped

`clamped` applies to scalar fields; on a `:List(T)` field it fails syntax analysis at `clamped`.

### Case description

```yaml
gesBlock: case
id: list-field-is-not-clamped
kind: compileError
level: atomic
sources:
  - name: "list field is not clamped.ges"
    program: main
```

### Source code under test

```ges
record :Grid as { cells: :List(:Number) max 3 clamped between 0 and 1 }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 1
  column: 47
```

---

## Test: a fixed list field takes no empty list default

The default of `exactly n` is its fill element, so `default []` fails syntax analysis at `default`.

### Case description

```yaml
gesBlock: case
id: fixed-list-field-takes-no-empty-default
kind: compileError
level: atomic
sources:
  - name: "fixed list field takes no empty default.ges"
    program: main
```

### Source code under test

```ges
record :Grid as { cells: :List(:Number) exactly 3 default [] }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
  line: 1
  column: 51
```

---

## Test: a keyword names no quantity unit in any type position

A unit starts with a name, so after `:Quantity` a keyword in parentheses leaves the parenthesis itself unexpected, in casts, checks,
parameter hints, record fields, constructors and type values alike, also across lines and inside a compound unit.

### Case description

```yaml
gesBlock: case
id: keyword-is-no-quantity-unit
kind: compileError
level: scenario
sources:
  - name: "keyword-is-no-quantity-unit.ges"
    program: main
```

### Source code under test

```ges
module m
record :R as { a: :Quantity(when) }
record :L as { a: :List(:Quantity(when)) }
on Hint(a as :Quantity(when)) {
  emit Out(value: a)
}
on Start(a) {
  let cast be a as :Quantity(when)
  let check be a is :Quantity(when)
  let negated be a is not :Quantity(when)
  let made be :Quantity(when)(5)
  let bare be :Quantity(when)
  let kind be :Type(:Quantity(when))
  let product be a as :Quantity(when*m)
  let quotient be a as :Quantity(m/when)
  let nested be a as :Quantity(J/(when))
  let lines be a as :Quantity(
    when
  )
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: "parse", code: "parse.syntax", line: 2, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 3, column: 34 }
  - { phase: "parse", code: "parse.syntax", line: 4, column: 23 }
  - { phase: "parse", code: "parse.syntax", line: 8, column: 29 }
  - { phase: "parse", code: "parse.syntax", line: 9, column: 30 }
  - { phase: "parse", code: "parse.syntax", line: 10, column: 36 }
  - { phase: "parse", code: "parse.syntax", line: 11, column: 29 }
  - { phase: "parse", code: "parse.syntax", line: 12, column: 29 }
  - { phase: "parse", code: "parse.syntax", line: 13, column: 30 }
  - { phase: "parse", code: "parse.syntax", line: 14, column: 32 }
  - { phase: "parse", code: "parse.syntax", line: 15, column: 33 }
  - { phase: "parse", code: "parse.syntax", line: 16, column: 31 }
  - { phase: "parse", code: "parse.syntax", line: 17, column: 30 }
```

---

## Test: no keyword names a quantity unit

Every keyword except `deg`, which names the degree, fails at the parenthesis after `:Quantity`.

### Case description

```yaml
gesBlock: case
id: no-keyword-names-a-quantity-unit
kind: compileError
level: scenario
sources:
  - name: "no-keyword-names-a-quantity-unit.ges"
    program: main
```

### Source code under test

```ges
module m
on Start(a) {
  let v0 be a as :Quantity(abs)
  let v1 be a as :Quantity(acos)
  let v2 be a as :Quantity(and)
  let v3 be a as :Quantity(angle)
  let v4 be a as :Quantity(as)
  let v5 be a as :Quantity(asin)
  let v6 be a as :Quantity(atan)
  let v7 be a as :Quantity(be)
  let v8 be a as :Quantity(cancel)
  let v9 be a as :Quantity(cbrt)
  let v10 be a as :Quantity(ceil)
  let v11 be a as :Quantity(chance)
  let v12 be a as :Quantity(clamp)
  let v13 be a as :Quantity(constant)
  let v14 be a as :Quantity(cos)
  let v15 be a as :Quantity(cross)
  let v16 be a as :Quantity(default)
  let v17 be a as :Quantity(distance)
  let v18 be a as :Quantity(div)
  let v19 be a as :Quantity(dot)
  let v20 be a as :Quantity(e)
  let v21 be a as :Quantity(else)
  let v22 be a as :Quantity(emit)
  let v23 be a as :Quantity(empty)
  let v24 be a as :Quantity(ends)
  let v25 be a as :Quantity(exp)
  let v26 be a as :Quantity(factorial)
  let v27 be a as :Quantity(false)
  let v28 be a as :Quantity(fibonacci)
  let v29 be a as :Quantity(floor)
  let v30 be a as :Quantity(for)
  let v31 be a as :Quantity(function)
  let v32 be a as :Quantity(has)
  let v33 be a as :Quantity(hypot)
  let v34 be a as :Quantity(if)
  let v35 be a as :Quantity(in)
  let v36 be a as :Quantity(infinity)
  let v37 be a as :Quantity(is)
  let v38 be a as :Quantity(length)
  let v39 be a as :Quantity(let)
  let v40 be a as :Quantity(ln)
  let v41 be a as :Quantity(matching)
  let v42 be a as :Quantity(max)
  let v43 be a as :Quantity(min)
  let v44 be a as :Quantity(mod)
  let v45 be a as :Quantity(module)
  let v46 be a as :Quantity(normalize)
  let v47 be a as :Quantity(not)
  let v48 be a as :Quantity(nothing)
  let v49 be a as :Quantity(numeric)
  let v50 be a as :Quantity(of)
  let v51 be a as :Quantity(on)
  let v52 be a as :Quantity(or)
  let v53 be a as :Quantity(otherwise)
  let v54 be a as :Quantity(parse)
  let v55 be a as :Quantity(pi)
  let v56 be a as :Quantity(predicate)
  let v57 be a as :Quantity(publish)
  let v58 be a as :Quantity(rad)
  let v59 be a as :Quantity(random)
  let v60 be a as :Quantity(record)
  let v61 be a as :Quantity(rem)
  let v62 be a as :Quantity(roll)
  let v63 be a as :Quantity(round)
  let v64 be a as :Quantity(series)
  let v65 be a as :Quantity(sin)
  let v66 be a as :Quantity(sqrt)
  let v67 be a as :Quantity(squared)
  let v68 be a as :Quantity(starts)
  let v69 be a as :Quantity(tan)
  let v70 be a as :Quantity(tau)
  let v71 be a as :Quantity(to)
  let v72 be a as :Quantity(transaction)
  let v73 be a as :Quantity(true)
  let v74 be a as :Quantity(truncate)
  let v75 be a as :Quantity(when)
  let v76 be a as :Quantity(with)
  let v77 be a as :Quantity(without)
  let v78 be a as :Quantity(wrap)
  let v79 be a as :Quantity(xor)
  let v80 be a as :Quantity(zip)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: "parse", code: "parse.syntax", line: 3, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 4, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 5, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 6, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 7, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 8, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 9, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 10, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 11, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 12, column: 27 }
  - { phase: "parse", code: "parse.syntax", line: 13, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 14, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 15, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 16, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 17, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 18, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 19, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 20, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 21, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 22, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 23, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 24, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 25, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 26, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 27, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 28, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 29, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 30, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 31, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 32, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 33, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 34, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 35, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 36, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 37, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 38, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 39, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 40, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 41, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 42, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 43, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 44, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 45, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 46, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 47, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 48, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 49, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 50, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 51, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 52, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 53, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 54, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 55, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 56, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 57, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 58, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 59, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 60, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 61, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 62, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 63, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 64, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 65, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 66, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 67, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 68, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 69, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 70, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 71, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 72, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 73, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 74, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 75, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 76, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 77, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 78, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 79, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 80, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 81, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 82, column: 28 }
  - { phase: "parse", code: "parse.syntax", line: 83, column: 28 }
```

---

## Test: tests refuse the namespaces of the math intrinsics

This case verifies that `is` refuses an extension of the namespaces `integer` and `degree`, as a call does.

### Case description

```yaml
gesBlock: case
id: math-namespace-test
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start(value) {
  let first be value is :integer.whole
  let second be value is not :degree.right
  emit Done(first, second)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, line: 2, column: 25 }
  - { phase: parse, code: parse.syntax, line: 3, column: 30 }
```

---

## Test: malformed nested extension names

This case verifies that the segments of an extension name are contiguous plain names, that other keywords need backticks and that the namespaces of the math intrinsics stay refused with more segments.

### Case description

```yaml
gesBlock: case
id: malformed-nested-extension-names
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start(y) { emit A(:a.b.if(1)) }
on Start(y) { emit A(:a.b.empty) }
on Start(y) { emit A(:a.b.to(1)) }
on Start(y) { emit A(:a.b .c) }
on Start(y) { emit A(:a.b. c) }
on Start(y) { emit A(:a. b.c) }
on Start(y) { emit A(:a.b..c) }
on Start(y) { emit A(:a.b.C) }
on Start(y) { emit A(:a.B.c) }
on Start(y) { emit A(:a.b.5) }
on Start(y) { emit A(:a.b.@id) }
on Start(y) { emit A(:a.b.) }
on Start(y) { emit A(:integer.a.b(1)) }
on Start(y) { emit A(y is :degree.a.b) }
on Start(y) { emit A(y is :a.b .c) }
on Start(y) { emit A(:a.b.
  c) }
on Start(y) { emit A(:a.b
  .c) }
on Start(y) { emit A(y[:count .f(1)]) }
on Start(y) { emit A(y[:zip. f(1)]) }
on Start(y) { emit A(:a.`b`.``) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, line: 1, column: 27 }
  - { phase: parse, code: parse.syntax, line: 2, column: 27 }
  - { phase: parse, code: parse.syntax, line: 3, column: 27 }
  - { phase: parse, code: parse.syntax, line: 4, column: 27 }
  - { phase: parse, code: parse.syntax, line: 5, column: 22 }
  - { phase: parse, code: parse.syntax, line: 6, column: 22 }
  - { phase: parse, code: parse.syntax, line: 7, column: 27 }
  - { phase: parse, code: parse.syntax, line: 8, column: 27 }
  - { phase: parse, code: parse.syntax, line: 9, column: 22 }
  - { phase: parse, code: parse.syntax, line: 10, column: 27 }
  - { phase: parse, code: parse.syntax, line: 11, column: 27 }
  - { phase: parse, code: parse.syntax, line: 12, column: 27 }
  - { phase: parse, code: parse.syntax, line: 13, column: 22 }
  - { phase: parse, code: parse.syntax, line: 14, column: 27 }
  - { phase: parse, code: parse.syntax, line: 15, column: 32 }
  - { phase: parse, code: parse.syntax, line: 16, column: 22 }
  - { phase: parse, code: parse.syntax, line: 19, column: 3 }
  - { phase: parse, code: parse.syntax, line: 20, column: 24 }
  - { phase: parse, code: parse.syntax, line: 21, column: 24 }
  - { phase: parse, code: parse.syntax, line: 22, column: 29 }
```

---

## Test: malformed object patterns

This case verifies that a pattern holds only entries with a value, and that nothing but the next entry or the end follows a nested pattern.

### Case description

```yaml
gesBlock: case
id: malformed-object-patterns
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start(x) { emit A(x[:has [:]]) }
on Start(x) { emit A(x[:has [k:]]) }
on Start(x) { emit A(x[:has [k: [a:]]]) }
on Start(x) { emit A(x[:has [k: [a: 1,]]]) }
on Start(x) { emit A(x[:has [k: [a: 1, 2]]]) }
on Start(x) { emit A(x[:has [k: [a: 1] | [b: 2]]]) }
on Start(x) { emit A(x[:has [k: [a: 1][:count]]]) }
on Start(x) { emit A(x[:has [k: [a: 1].a]]) }
on Start(x) { emit A(x[:has ([k: 1])]) }
on Start(x) { emit A(x[:has [:cartesian x, x]]) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, line: 1, column: 30 }
  - { phase: parse, code: parse.syntax, line: 2, column: 32 }
  - { phase: parse, code: parse.syntax, line: 3, column: 36 }
  - { phase: parse, code: parse.syntax, line: 4, column: 39 }
  - { phase: parse, code: parse.syntax, line: 5, column: 40 }
  - { phase: parse, code: parse.syntax, line: 6, column: 40 }
  - { phase: parse, code: parse.syntax, line: 7, column: 39 }
  - { phase: parse, code: parse.syntax, line: 8, column: 39 }
  - { phase: parse, code: parse.syntax, line: 9, column: 29 }
  - { phase: parse, code: parse.syntax, line: 10, column: 30 }
```
