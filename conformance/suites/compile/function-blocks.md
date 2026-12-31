---
formatVersion: 1
suiteId: compile.function-blocks
title: Function blocks and effects
categories: [conformance]
tags: [functions]
---

# Function blocks and effects

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the compile-time rules of [functions and predicates](../../../specs/Language.md#functions-and-predicates):
a body is `be expression` or a block of statements with [`return`](../../../specs/Language.md#return), and neither a
function, a predicate nor a record has an effect.

---

## Test: a function block has no effects

Every send, `cancel`, `subscribe` and `unsubscribe` in a function is `validate.functionEffect` at its own position.

### Case description

```yaml
gesBlock: case
id: effects-in-function-block
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: effects-in-function-block.ges
    program: main
```

### Source code under test

```ges
module main
function act() {
  emit Hit(a: 1)
  publish Hit(a: 2) with #loud
  let a be emit Hit(a: 3)
  let b be publish after 1s Hit(a: 4)
  emit every 2s named "beat" Hit(a: 5)
  emit on change of @Target(1) Hit(a: 6)
  publish on removal of @Target(1) Hit(a: 7)
  let c be cancel "beat"
  let d be subscribe @Target
  unsubscribe @Target
  return 1
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 3
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 10
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 11
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 12
    column: 3
```

---

## Test: a predicate block has no effects

The same effects are errors in a predicate.

### Case description

```yaml
gesBlock: case
id: effects-in-predicate-block
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: effects-in-predicate-block.ges
    program: main
```

### Source code under test

```ges
module main
predicate act() {
  emit Hit(a: 1)
  publish Hit(a: 2) with #loud
  let a be emit Hit(a: 3)
  let b be publish after 1s Hit(a: 4)
  emit every 2s named "beat" Hit(a: 5)
  emit on change of @Target(1) Hit(a: 6)
  publish on removal of @Target(1) Hit(a: 7)
  let c be cancel "beat"
  let d be subscribe @Target
  unsubscribe @Target
  return true
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 3
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 10
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 11
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 12
    column: 3
```

---

## Test: an expression body has no effects

`be` follows the same rule as a block.

### Case description

```yaml
gesBlock: case
id: effects-in-be
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: effects-in-be.ges
    program: main
```

### Source code under test

```ges
module main
function emitCall() be emit Hit(a: 1)
function publishCall() be publish Hit(a: 1)
function delayCall() be emit after 1s Hit(a: 1)
function repeatCall() be publish every 2s named "beat" Hit(a: 1)
function watchCall() be emit on change of @Target(1) Hit(a: 1)
function cancelCall() be cancel "beat"
function subscribeCall() be subscribe @Target
function unsubscribeCall() be unsubscribe @Target
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 2
    column: 24
  - phase: validate
    code: validate.functionEffect
    line: 3
    column: 27
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 25
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 26
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 25
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 26
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 29
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 31
```

---

## Test: an expression body of a predicate has no effects

`be` of a predicate follows the same rule.

### Case description

```yaml
gesBlock: case
id: effects-in-predicate-be
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: effects-in-predicate-be.ges
    program: main
```

### Source code under test

```ges
module main
predicate emitCall() be emit Hit(a: 1)
predicate publishCall() be publish Hit(a: 1)
predicate delayCall() be emit after 1s Hit(a: 1)
predicate repeatCall() be publish every 2s named "beat" Hit(a: 1)
predicate watchCall() be emit on change of @Target(1) Hit(a: 1)
predicate cancelCall() be cancel "beat"
predicate subscribeCall() be subscribe @Target
predicate unsubscribeCall() be unsubscribe @Target
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 2
    column: 25
  - phase: validate
    code: validate.functionEffect
    line: 3
    column: 28
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 26
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 27
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 26
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 27
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 30
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 32
```

---

## Test: a computed field has no effects

A record is built wherever a value is cast or parsed, so its expressions follow the rule of functions.

### Case description

```yaml
gesBlock: case
id: effects-in-computed
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: effects-in-computed.ges
    program: main
```

### Source code under test

```ges
module main
record :Probe as {
  emitValue: :Boolean computed by (emit Hit(a: 1)),
  publishValue: :Boolean computed by (publish Hit(a: 1)),
  delayValue: :Boolean computed by (emit after 1s Hit(a: 1)),
  repeatValue: :Boolean computed by (publish every 2s named "beat" Hit(a: 1)),
  watchValue: :Boolean computed by (emit on change of @Target(1) Hit(a: 1)),
  cancelValue: :Boolean computed by (cancel "beat"),
  subscribeValue: :Boolean computed by (subscribe @Target),
  unsubscribeValue: :Boolean computed by (unsubscribe @Target)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 3
    column: 36
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 39
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 37
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 38
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 37
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 38
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 41
  - phase: validate
    code: validate.functionEffect
    line: 10
    column: 43
```

---

## Test: a default has no effects

A record is built wherever a value is cast or parsed, so its expressions follow the rule of functions.

### Case description

```yaml
gesBlock: case
id: effects-in-default
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: effects-in-default.ges
    program: main
```

### Source code under test

```ges
module main
record :Probe as {
  emitValue: :Boolean default (emit Hit(a: 1)),
  publishValue: :Boolean default (publish Hit(a: 1)),
  delayValue: :Boolean default (emit after 1s Hit(a: 1)),
  repeatValue: :Boolean default (publish every 2s named "beat" Hit(a: 1)),
  watchValue: :Boolean default (emit on change of @Target(1) Hit(a: 1)),
  cancelValue: :Boolean default (cancel "beat"),
  subscribeValue: :Boolean default (subscribe @Target),
  unsubscribeValue: :Boolean default (unsubscribe @Target)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 3
    column: 32
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 35
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 33
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 34
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 33
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 34
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 37
  - phase: validate
    code: validate.functionEffect
    line: 10
    column: 39
```

---

## Test: a lower bound has no effects

A record is built wherever a value is cast or parsed, so its expressions follow the rule of functions.

### Case description

```yaml
gesBlock: case
id: effects-in-lower-bound
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: effects-in-lower-bound.ges
    program: main
```

### Source code under test

```ges
module main
record :Probe as {
  emitValue: :Number clamped between (emit Hit(a: 1)) and 9,
  publishValue: :Number clamped between (publish Hit(a: 1)) and 9,
  delayValue: :Number clamped between (emit after 1s Hit(a: 1)) and 9,
  repeatValue: :Number clamped between (publish every 2s named "beat" Hit(a: 1)) and 9,
  watchValue: :Number clamped between (emit on change of @Target(1) Hit(a: 1)) and 9,
  cancelValue: :Number clamped between (cancel "beat") and 9,
  subscribeValue: :Number clamped between (subscribe @Target) and 9,
  unsubscribeValue: :Number clamped between (unsubscribe @Target) and 9
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 3
    column: 39
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 42
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 40
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 41
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 40
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 41
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 44
  - phase: validate
    code: validate.functionEffect
    line: 10
    column: 46
```

---

## Test: an upper bound has no effects

A record is built wherever a value is cast or parsed, so its expressions follow the rule of functions.

### Case description

```yaml
gesBlock: case
id: effects-in-upper-bound
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: effects-in-upper-bound.ges
    program: main
```

### Source code under test

```ges
module main
record :Probe as {
  emitValue: :Number clamped between 0 and (emit Hit(a: 1)),
  publishValue: :Number clamped between 0 and (publish Hit(a: 1)),
  delayValue: :Number clamped between 0 and (emit after 1s Hit(a: 1)),
  repeatValue: :Number clamped between 0 and (publish every 2s named "beat" Hit(a: 1)),
  watchValue: :Number clamped between 0 and (emit on change of @Target(1) Hit(a: 1)),
  cancelValue: :Number clamped between 0 and (cancel "beat"),
  subscribeValue: :Number clamped between 0 and (subscribe @Target),
  unsubscribeValue: :Number clamped between 0 and (unsubscribe @Target)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 3
    column: 45
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 48
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 46
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 47
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 46
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 47
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 50
  - phase: validate
    code: validate.functionEffect
    line: 10
    column: 52
```

---

## Test: a function cannot write stores

A `transaction` block is one error in a function, whatever it contains; so is a verb outside a block.

### Case description

```yaml
gesBlock: case
id: transactions-in-functions
kind: compileError
level: atomic
sources:
  - name: transactions-in-functions.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number }
handle @Unit of :Unit with id :Number integer between 0 and 9
function save(hp) {
  transaction { set @Unit(1).hp to hp }
  return hp
}
function log(hp) {
  let entry be transaction overwrite keyed by "a" { add hp to @Unit(1).hp }
  return entry
}
predicate cleared() {
  transaction {
    remove @Unit(1)
    emit Cleared()
    transaction { remove @Unit(2) }
  }
}
function verb(hp) {
  set @Unit(1).hp to hp
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 9
    column: 16
  - phase: validate
    code: validate.functionEffect
    line: 13
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 20
    column: 3
```

---

## Test: effects are found in nested bodies and expressions

The rule holds at every depth of a body.

### Case description

```yaml
gesBlock: case
id: effects-in-nested-statements
kind: compileError
level: atomic
sources:
  - name: effects-in-nested-statements.ges
    program: main
```

### Source code under test

```ges
module main
function pick(items) {
  for item in items {
    if item > 1 {
      random with 7 { emit Hit(a: item) }
    } else publish Miss()
  }
  return [cancel all][1] default items[:select item => emit Hit(a: item)]
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 23
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 12
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 11
  - phase: validate
    code: validate.functionEffect
    line: 8
    column: 56
```

---

## Test: inline assembly in a function has no effects

An instruction with an effect is an error at its name.

### Case description

```yaml
gesBlock: case
id: effects-in-assembly
kind: compileError
level: atomic
sources:
  - name: effects-in-assembly.ges
    program: main
```

### Source code under test

```ges
module main
function send(value) be asm {
  LoadInteger send, 1
  emit Done(value: value)
  publish Done(value: value)
  EmitMessage Done(value: value)
  PublishInstant send, Done(value: value)
}
record :Probe as {
  stopped: :Boolean computed by asm { CancelTimers stopped, "beat" }
}
predicate nested() {
  let ok be asm { EmitInstant ok, Done() }
  return ok = true
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.functionEffect
    line: 4
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 5
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 6
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 7
    column: 3
  - phase: validate
    code: validate.functionEffect
    line: 10
    column: 39
  - phase: validate
    code: validate.functionEffect
    line: 13
    column: 19
```

---

## Test: a handler has no return

`return` at the start of a statement in a handler is `validate.returnOutsideFunction`.

### Case description

```yaml
gesBlock: case
id: return-in-handler
kind: compileError
level: atomic
sources:
  - name: return-in-handler.ges
    program: main
```

### Source code under test

```ges
module main
on Start(value) {
  if value > 1 return
  for item from 1 to 3 { return item }
  transaction { return }
  return value
}
on initialization { return }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.returnOutsideFunction
    line: 3
    column: 16
  - phase: validate
    code: validate.returnOutsideFunction
    line: 4
    column: 26
  - phase: validate
    code: validate.returnOutsideFunction
    line: 5
    column: 17
  - phase: validate
    code: validate.returnOutsideFunction
    line: 6
    column: 3
  - phase: validate
    code: validate.returnOutsideFunction
    line: 8
    column: 21
```

---

## Test: a change request handler decides instead of returning

`accept` and `reject` end a change request handler, not `return`.

### Case description

```yaml
gesBlock: case
id: return-in-change-request
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: return-in-change-request.ges
    program: main
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  if request.author = 3 { return false }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.returnOutsideFunction
    line: 3
    column: 27
```

---

## Test: a statement after return is unreachable

The first statement behind a `return` in the same block is an error, one for each block.

### Case description

```yaml
gesBlock: case
id: unreachable-after-return
kind: compileError
level: atomic
sources:
  - name: unreachable-after-return.ges
    program: main
```

### Source code under test

```ges
module main
function a(x) {
  return x
  let y be 1
  let z be 2
}
function b(x) {
  if x { return 1; return 2 }
  for item from 1 to 3 {
    return
    let c be 1
  }
  random with 1 { return; return }
  return nothing; return 3
}
predicate c() { return true; return false }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unreachableStatement
    symbol: return
    line: 4
    column: 3
  - phase: validate
    code: validate.unreachableStatement
    symbol: return
    line: 8
    column: 20
  - phase: validate
    code: validate.unreachableStatement
    symbol: return
    line: 11
    column: 5
  - phase: validate
    code: validate.unreachableStatement
    symbol: return
    line: 13
    column: 27
  - phase: validate
    code: validate.unreachableStatement
    symbol: return
    line: 14
    column: 19
  - phase: validate
    code: validate.unreachableStatement
    symbol: return
    line: 16
    column: 30
```

---

## Test: every return of a predicate must be Boolean or nothing

Each `return` of a predicate is checked as its `be` is, with the static types of the bindings visible there.

### Case description

```yaml
gesBlock: case
id: predicate-returns
kind: compileError
level: atomic
sources:
  - name: predicate-returns.ges
    program: main
```

### Source code under test

```ges
module main
function count(_ xs) be 1
predicate mixed(x) {
  if x = 1 return 5
  if x = 2 return x
  let flag be x > 3
  let text be "no"
  if x = 3 return flag
  if x = 4 return text
  if let other be x > 7 return other
  for item from 1 to 3 { return count(x) }
  random with 1 { return random from 1 to 6 }
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: mixed
    line: 4
    column: 19
  - phase: validate
    code: validate.invalidPredicate
    symbol: mixed
    line: 5
    column: 19
  - phase: validate
    code: validate.invalidPredicate
    symbol: mixed
    line: 9
    column: 19
  - phase: validate
    code: validate.invalidPredicate
    symbol: mixed
    line: 11
    column: 33
  - phase: validate
    code: validate.invalidPredicate
    symbol: mixed
    line: 12
    column: 26
```

---

## Test: a function has the type its returns agree on

`same` always returns an integer and is a seed; `mixed` returns different types and `open` may reach its end, which gives `nothing`.

### Case description

```yaml
gesBlock: case
id: function-result-type
kind: compileError
level: atomic
sources:
  - name: function-result-type.ges
    program: main
```

### Source code under test

```ges
module main
function mixed(x) {
  if x { return 1 }
  return "one"
}
function open(x) { if x return 1 }
function same(x) {
  if x { return 1 } else { return 2 }
}
on Start(x) {
  random with same(x: x) { emit Same() }
  random with mixed(x: x) { emit Mixed() }
  random with open(x: x) { emit Open() }
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: Number
    line: 12
    column: 15
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: Number
    line: 13
    column: 15
```

---

## Test: a function block has the scopes of a handler

Bindings end with their block, cannot repeat in it and cannot shadow a visible one.

### Case description

```yaml
gesBlock: case
id: block-scopes
kind: compileError
level: atomic
sources:
  - name: block-scopes.ges
    program: main
```

### Source code under test

```ges
module main
function scoped(x) {
  let y be x
  let y be 2
  if true { let inner be 1; let x be 2 }
  return inner
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.duplicateVariable
    symbol: y
    line: 4
    column: 3
  - phase: validate
    code: validate.shadowedVariable
    symbol: x
    line: 5
    column: 29
  - phase: validate
    code: validate.unresolvedVariable
    symbol: inner
    line: 6
    column: 10
```

---

## Test: calls in blocks are acyclic

A cycle through statements is `validate.cyclicCallGraph` as one through expressions.

### Case description

```yaml
gesBlock: case
id: acyclic-calls
kind: compileError
level: atomic
sources:
  - name: acyclic-calls.ges
    program: main
```

### Source code under test

```ges
module main
function first(x) { return second(x: x) }
function second(x) {
  for item from 1 to 2 { if item > 1 return first(x: x) }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.cyclicCallGraph
```

---

## Test: syntax of return on next line

The result starts on the line of its `return`.

### Case description

```yaml
gesBlock: case
id: return-on-next-line
kind: compileError
level: atomic
sources:
  - name: return-on-next-line.ges
    program: main
```

### Source code under test

```ges
module main
function f(x) {
  return
  + x
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
  line: 4
  column: 3
```

---

## Test: syntax of missing body

A body is `be expression` or a block in braces.

### Case description

```yaml
gesBlock: case
id: missing-body
kind: compileError
level: atomic
sources:
  - name: missing-body.ges
    program: main
```

### Source code under test

```ges
module main
function f(x)
  return x
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
  line: 2
  column: 14
```

---

## Test: a change request handler sees the random draws of a block

The check of what a handler reaches walks into function blocks.

### Case description

```yaml
gesBlock: case
id: change-request-calls-block
kind: compileError
level: atomic
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
sources:
  - name: change-request-calls-block.ges
    program: main
```

### Source code under test

```ges
module main
function throwOne(x) {
  for n from 1 to 3 { if n = x { return random from 1 to 6 } }
}
function plain(x) { if x > 1 { return 1 } }
on changeRequest(request) for @Target {
  if throwOne(x: request.author) = 6 { reject }
  if plain(x: request.author) = 1 { reject }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.forbiddenInChangeRequest
    symbol: throwOne
    line: 3
    column: 41
```

---

## Test: an expression body and a block with one return give the same code

`direct` and `block` have equal instructions. A `return` inside `random with` pops the random scopes of its function before the frame ends; `return` without a value and the end of a body are `ReturnVoid`.

### Case description

```yaml
gesBlock: case
id: lowering
kind: bytecodeSnapshot
level: atomic
sources:
  - name: lowering.ges
    program: main
```

### Source code under test

```ges
module functionblocks

function direct(x) be x + 1
function block(x) { return x + 1 }

function find(xs, limit) {
  for x in xs {
    random with 7 {
      if x > limit { return x * random from 1 to 6 }
    }
  }
}

function pick(x) {
  if x > 1 { return "many" } else { return }
}

on Start(xs) {
  emit Done(a: direct(x: 1), b: block(x: 1), c: find(xs: xs, limit: 3), d: pick(x: 2))
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: functionblocks
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "functionblocks"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: lowering.ges"

.segment source "lowering.ges"

module functionblocks

function direct(x) be x + 1
function block(x) { return x + 1 }

function find(xs, limit) {
  for x in xs {
    random with 7 {
      if x > limit { return x * random from 1 to 6 }
    }
  }
}

function pick(x) {
  if x > 1 { return "many" } else { return }
}

on Start(xs) {
  emit Done(a: direct(x: 1), b: block(x: 1), c: find(xs: xs, limit: 3), d: pick(x: 2))
}

.region-end "Source: lowering.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_xs:				.text "xs"
T_Start:			.text "Start"
T_x:				.text "x"
T_block:			.text "block"
T_direct:			.text "direct"
T_limit:			.text "limit"
T_find:				.text "find"
T_pick:				.text "pick"
T_a:				.text "a"
T_b:				.text "b"
T_c:				.text "c"
T_d:				.text "d"
T_Done:				.text "Done"
T_many:				.text "many"
T_functionblocks:	.text "functionblocks"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [2]
U16_3:				.u16 [0, 5]
U16_4:				.u16 [8, 9, 10, 11]
Args_5:				.registers [r1, r2, r3, r4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_xs] entry=Start // "Start(xs)"
Function_block:		.bind Function id=0 name=T_block args=[T_x] entry=function_block // "block(x)"
Function_direct:	.bind Function id=1 name=T_direct args=[T_x] entry=function_direct // "direct(x)"
Function_find:		.bind Function id=2 name=T_find args=[T_xs, T_limit] entry=function_find // "find(xs, limit)"
Function_pick:		.bind Function id=3 name=T_pick args=[T_x] entry=function_pick // "pick(x)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_a, T_b, T_c, T_d] // "Done(a, b, c, d)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "lowering.ges" 18 | on Start(xs) {
Start:				 // handler Start(xs)
					RegisterLocals #4

.source-line "lowering.ges" 19 |   emit Done(a: direct(x: 1), b: block(x: 1), c: find(xs: xs, limit: 3), d: pick(x: 2))
					StageInteger #1
					Call r1, function_direct // function direct(x)
					StageInteger #1
					Call r2, function_block // function block(x)
					StageRegister r0(xs)
					StageInteger #3
					Call r3, function_find // function find(xs, limit)
					StageInteger #2
					Call r4, function_pick // function pick(x)
					EmitMessage Outbound_Done, Args_5 // "Done(a, b, c, d)"

.source-line "lowering.ges" 18 | on Start(xs) {
					ReturnVoid

.source-line "lowering.ges" 4 | function block(x) { return x + 1 }
function_block:		 // function block(x)
					RegisterLocals #2
					LoadInteger r1, #1
					Add r2, r0(x), r1
					ReturnValue r2

.source-line "lowering.ges" 3 | function direct(x) be x + 1
function_direct:	 // function direct(x)
					RegisterLocals #2
					LoadInteger r1, #1
					Add r2, r0(x), r1
					ReturnValue r2

.source-line "lowering.ges" 6 | function find(xs, limit) {
function_find:		 // function find(xs, limit)
					RegisterLocals #6

.source-line "lowering.ges" 7 |   for x in xs {
					IteratorCreate r3, r0(xs)

.source-line "lowering.ges" 9 |       if x > limit { return x * random from 1 to 6 }
					LoadInteger r4, #1
					LoadInteger r5, #6

.source-line "lowering.ges" 7 |   for x in xs {
function_find_24:	IteratorNext r2(x), r3, function_find_40

.source-line "lowering.ges" 8 |     random with 7 {
					RandomPushConstant #7

.source-line "lowering.ges" 9 |       if x > limit { return x * random from 1 to 6 }
					Greater r6, r2(x), r1(limit)
					JumpIfNotTrue r6, function_find_38
					RandomTake r6, r4, r5
					CheckType r7, r2(x), List
					JumpIfNotTrue r7, function_find_35
					CheckType r7, r6, List
					JumpIfNotTrue r7, function_find_35
					Cartesian r7, r2(x), r6
					Jump function_find_36
function_find_35:	Multiply r7, r2(x), r6
function_find_36:	RandomPop
					ReturnValue r7

.source-line "lowering.ges" 8 |     random with 7 {
function_find_38:	RandomPop

.source-line "lowering.ges" 7 |   for x in xs {
					Jump function_find_24
function_find_40:	IteratorClose r3

.source-line "lowering.ges" 6 | function find(xs, limit) {
					ReturnVoid

.source-line "lowering.ges" 14 | function pick(x) {
function_pick:		 // function pick(x)
					RegisterLocals #2

.source-line "lowering.ges" 15 |   if x > 1 { return "many" } else { return }
					LoadInteger r1, #1
					Greater r2, r0(x), r1
					JumpIfNotTrue r2, function_pick_48
					LoadText r1, T_many // "many"
					ReturnValue r1
function_pick_48:	ReturnVoid

.source-line "lowering.ges" 14 | function pick(x) {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```
