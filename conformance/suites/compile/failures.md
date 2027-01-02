---
formatVersion: 1
suiteId: compile.failures
title: Failures: words and rules
categories: [conformance]
tags: [functions, failures, diagnostics]
---

# Failures: words and rules

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify where [`fail`](../../../specs/Language.md#fail) and [`try`](../../../specs/Language.md#try) stand, what they reject, and
that `fail`, `try` and `failure` stay ordinary names elsewhere.

---

## Test: the words stay names

A variable, a parameter, a field or a function may be named `fail`, `try` or `failure`, as before the words had a meaning.

### Case description

```yaml
gesBlock: case
id: names
kind: scriptApi
level: scenario
sources:
  - name: names.ges
    program: main
```

### Source code under test

```ges
module main
function twice(try) be try * 2
function failure(x) be x + 1
function details(reason) be reason
on Start { emit Run(fail: 1, failure: 3) }
on Run(fail, failure) {
  let try be fail + failure
  emit Handler(fail: fail, try: try, sum: fail + try, failure: failure)
  emit Fields(value: [fail: 1, try: 2, failure: 3].failure, call: twice(try: 4), failed: failure(x: 1), again: failure - 1)
  let list be [try, fail]
  emit Lists(value: list[1], choice: fail when try > 3 otherwise try, inline: details(reason: try))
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
      - {"name": "Run", "args": [{"name": "fail", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "failure", "value": {"type": ":Number.int64", "value": "3"}}]}
      - {"name": "Handler", "args": [{"name": "fail", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "try", "value": {"type": ":Number.int64", "value": "4"}}, {"name": "sum", "value": {"type": ":Number.int64", "value": "5"}}, {"name": "failure", "value": {"type": ":Number.int64", "value": "3"}}]}
      - {"name": "Fields", "args": [{"name": "value", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "call", "value": {"type": ":Number.int64", "value": "8"}}, {"name": "failed", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "again", "value": {"type": ":Number.int64", "value": "2"}}]}
      - {"name": "Lists", "args": [{"name": "value", "value": {"type": ":Number.int64", "value": "4"}}, {"name": "choice", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "inline", "value": {"type": ":Number.int64", "value": "4"}}]}
    diagnostics: []
```

---

## Test: a variable named fail in a function

Before a tag, a name, `(` or `when`, `fail` of a function is the statement or the expression; backticks name the variable. `try` starts a statement before `let` or an operand on its line.

### Case description

```yaml
gesBlock: case
id: names-in-function
kind: scriptApi
level: scenario
sources:
  - name: names-in-function.ges
    program: main
```

### Source code under test

```ges
module main
function named(fail) {
  let a be fail + 1
  let b be `fail`(x: a)
  let try be a
  return [a, try, fail]
}
function `fail`(x) be x * 3
function calls(x) be `fail`(x: x)
function lines(try) {
  let x be
    try
  return x
}
on Start { emit Done(named: named(fail: 1), calls: calls(x: 2), lines: lines(try: 5)) }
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
      - {"name": "Done", "args": [{"name": "named", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "1"}]}}, {"name": "calls", "value": {"type": ":Number.int64", "value": "6"}}, {"name": "lines", "value": {"type": ":Number.int64", "value": "5"}}]}
    diagnostics: []
```

---

## Test: is failure beside predicates

`is failure` asks for a failure while a predicate of another name keeps its meaning.

### Case description

```yaml
gesBlock: case
id: is-failure
kind: scriptApi
level: scenario
sources:
  - name: is-failure.ges
    program: main
```

### Source code under test

```ges
module main
predicate failed(x) be x is failure
on Start { emit Done(a: :Failure(#a) is failed, b: :Failure(#a) is not failed, c: 1 is not failure, d: (nothing is failure) or :Failure(#x) is failure) }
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
      - {"name": "Done", "args": [{"name": "a", "value": {"type": ":Boolean", "value": "true"}}, {"name": "b", "value": {"type": ":Boolean", "value": "false"}}, {"name": "c", "value": {"type": ":Boolean", "value": "true"}}, {"name": "d", "value": {"type": ":Boolean", "value": "true"}}]}
    diagnostics: []
```

---

## Test: fail outside a function

A handler has nobody to fail to, in a statement and in an expression.

### Case description

```yaml
gesBlock: case
id: fail-outside
kind: compileError
level: atomic
sources:
  - name: fail-outside.ges
    program: main
```

### Source code under test

```ges
module main
on Start(x) {
  fail #a
  let y be x default fail #b with [x: x]
  emit Done(y: y, z: x[:select item => fail #c])
  if x = 1 fail $reason
}
constant $reason be #d
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.failOutsideFunction", "line": 3, "column": 3}
  - {"phase": "validate", "code": "validate.failOutsideFunction", "line": 4, "column": 22}
  - {"phase": "validate", "code": "validate.failOutsideFunction", "line": 5, "column": 40}
  - {"phase": "validate", "code": "validate.failOutsideFunction", "line": 6, "column": 12}
```

---

## Test: fail in a record

A computed field, a default and a bound of a record are no function.

### Case description

```yaml
gesBlock: case
id: fail-outside-record
kind: compileError
level: atomic
sources:
  - name: fail-outside-record.ges
    program: main
```

### Source code under test

```ges
module main
record :Data as { a: :Number default fail #a, b: :Number computed by a default fail #b }
on Start { emit Done(x: :Data(a: 1)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.failOutsideFunction", "line": 2, "column": 38}
  - {"phase": "validate", "code": "validate.failOutsideFunction", "line": 2, "column": 80}
```

---

## Test: a statement after fail

Nothing runs behind a `fail` of the same block.

### Case description

```yaml
gesBlock: case
id: fail-unreachable
kind: compileError
level: atomic
sources:
  - name: fail-unreachable.ges
    program: main
```

### Source code under test

```ges
module main
function a(x) {
  fail #a
  let y be 1
}
function b(x) {
  if x { fail #b; return 1 }
  for item from 1 to 3 { fail #c; fail #d }
  return 2
}
on Start { emit Done(a: a(x: 1), b: b(x: true)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.unreachableStatement", "symbol": "fail", "line": 4, "column": 3}
  - {"phase": "validate", "code": "validate.unreachableStatement", "symbol": "fail", "line": 7, "column": 19}
  - {"phase": "validate", "code": "validate.unreachableStatement", "symbol": "fail", "line": 8, "column": 35}
```

---

## Test: details that are no Map or Record

Details of a known other kind are an error.

### Case description

```yaml
gesBlock: case
id: fail-details
kind: compileError
level: atomic
sources:
  - name: fail-details.ges
    program: main
```

### Source code under test

```ges
module main
function a() { fail #a with 3 }
function b() be fail #b with "text"
function c() be :Failure(#c, [1, 2])
function d() be :Failure(#d, nothing)
on Start { emit Done(a: a(), b: b(), c: c(), d: d()) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 2, "column": 29}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 3, "column": 30}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 4, "column": 30}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 5, "column": 30}
```

---

## Test: arguments of :Failure

The value form takes a tag and at most details.

### Case description

```yaml
gesBlock: case
id: failure-arguments
kind: compileError
level: atomic
sources:
  - name: failure-arguments.ges
    program: main
```

### Source code under test

```ges
module main
on Start {
  let a be :Failure()
  let b be :Failure(#a, [x: 1], 3)
  let c be :Failure(reason: #a)
  let d be :Failure(details: [x: 1])
  emit Done(a: a, b: b, c: c, d: d)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 3, "column": 12}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 4, "column": 12}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 5, "column": 12}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 6, "column": 12}
```

---

## Test: Failure as a type

`:Failure` is a value form. No cast, check, parameter or field takes it, and no record has its name; the check is `is failure`.

### Case description

```yaml
gesBlock: case
id: failure-type
kind: compileError
level: atomic
sources:
  - name: failure-type.ges
    program: main
```

### Source code under test

```ges
module main
record :Data as { a: :Failure }
on Start(x as :Failure) {
  emit Done(a: x as :Failure, b: x is :Failure)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 2, "column": 19}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 3, "column": 10}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 4, "column": 16}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 4, "column": 34}
```

---

## Test: Failure in casts and checks

Nothing is cast to `:Failure` and nothing is tested against it; `:Failure(...)` builds a failure and `is failure` asks for one. The cast that is the details of a failure is one error.

### Case description

```yaml
gesBlock: case
id: failure-casts
kind: compileError
level: atomic
sources:
  - name: failure-casts.ges
    program: main
```

### Source code under test

```ges
module main
predicate failed(x) be x is :Failure
function cast(x) be (x as :Failure) default 1
on Start(x, y) {
  let a be x as :Failure
  let b be parse x as :Failure
  let c be y[:filter item where item is not :Failure]
  let d be y[:select item => item as :Failure]
  if let found be x as :Failure; found is failure { emit Found(found: found) }
  let f be :Failure(#a, x as :Failure)
  emit Done(a: a, b: b, c: c, d: d, f: f, g: x is failed, h: cast(x: x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 2, "column": 24}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 3, "column": 22}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 5, "column": 12}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 6, "column": 12}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 7, "column": 33}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 8, "column": 30}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 9, "column": 19}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "failure", "line": 10, "column": 25}
```

---

## Test: a record of any type

`:Record` builds a Record of a name known at run time. It is no type of a field or an element, and no value is tested against it.

### Case description

```yaml
gesBlock: case
id: record-type
kind: compileError
level: atomic
sources:
  - name: record-type.ges
    program: main
```

### Source code under test

```ges
module main
record :Data as { a: :Record, b: :List(:Record) max 3, c: :Number, d: :Record computed by c }
on Start(x) {
  let a be :Record('Data', [a: 1])
  let b be a is :Data
  emit Done(a: x is :Record, b: x is not :Record, c: b, d: x[:count item where item is :Record])
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "record", "line": 2, "column": 19}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "record", "line": 2, "column": 31}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "record", "line": 2, "column": 68}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "record", "line": 6, "column": 16}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "record", "line": 6, "column": 33}
  - {"phase": "validate", "code": "validate.invalidTypeConstructor", "symbol": "record", "line": 6, "column": 80}
```

---

## Test: a record named like a quantity

`:Quantity(m)` is a built-in type, while `:Quantity` alone is a name like any other.

### Case description

```yaml
gesBlock: case
id: record-quantity
kind: compileError
level: atomic
sources:
  - name: record-quantity.ges
    program: main
```

### Source code under test

```ges
module main
record :Quantity(m) as { a: :Number }
record :Quantity as { a: :Number }
on Start(x) { emit Done(x: x, y: :Quantity(a: 1)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.duplicateType", "symbol": "Quantity", "line": 2, "column": 1}
```

---

## Test: a record named Failure

The name belongs to the value form.

### Case description

```yaml
gesBlock: case
id: failure-record
kind: compileError
level: atomic
sources:
  - name: failure-record.ges
    program: main
```

### Source code under test

```ges
module main
record :Failure as { a: :Number }
on Start { emit Done(x: 1) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.duplicateType", "symbol": "Failure", "line": 2, "column": 1}
```

---

## Test: a predicate named failure

`is failure` asks for a failure, so no predicate has this name.

### Case description

```yaml
gesBlock: case
id: failure-predicate
kind: compileError
level: atomic
sources:
  - name: failure-predicate.ges
    program: main
```

### Source code under test

```ges
module main
predicate failure(x) be x is nothing
on Start { emit Done(x: 1 is failure) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "failure", "line": 2, "column": 1}
```

---

## Test: try before an effect

A send and a transaction bring their results in a way of their own.

### Case description

```yaml
gesBlock: case
id: try-invalid
kind: compileError
level: atomic
sources:
  - name: try-invalid.ges
    program: main
```

### Source code under test

```ges
module main
handle @Unit of :Unit with id :Text max 8
record :Unit as { hp: :Number }
on Start {
  try emit Hit() on failure { emit Done() }
  try publish Hit() on failure as reason { emit Done(reason: reason) }
  try transaction { set @Unit('a') to :Unit(hp: 1) } on failure { emit Done() }
  try let t be transaction { set @Unit('a') to :Unit(hp: 1) } on failure { emit Done() }
  try let u be emit Hit() on failure { emit Done() }
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidTry", "line": 5, "column": 7}
  - {"phase": "validate", "code": "validate.invalidTry", "line": 6, "column": 7}
  - {"phase": "validate", "code": "validate.invalidTry", "line": 7, "column": 7}
  - {"phase": "validate", "code": "validate.invalidTry", "line": 8, "column": 16}
  - {"phase": "validate", "code": "validate.invalidTry", "line": 9, "column": 16}
```

---

## Test: parts of a try

`on failure` and its block are required, and the block names a reason before the details.

### Case description

```yaml
gesBlock: case
id: try-parts
kind: compileError
level: atomic
sources:
  - name: try-parts.ges
    program: main
```

### Source code under test

```ges
module main
function a(x) {
  try let y be x
  return y
}
function b(x) { try x on failure return 1 }
function c(x) { try x on failure as { return 1 } }
function d(x) { try x on failure as reason, { return 1 } }
function e(x) { try x on failure as reason, details, more { return 1 } }
on Start { emit Done(a: a(x: 1)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "parse", "code": "parse.syntax", "line": 4, "column": 3}
  - {"phase": "parse", "code": "parse.syntax", "line": 6, "column": 34}
  - {"phase": "parse", "code": "parse.syntax", "line": 7, "column": 37}
  - {"phase": "parse", "code": "parse.syntax", "line": 7, "column": 50}
  - {"phase": "parse", "code": "parse.syntax", "line": 8, "column": 45}
  - {"phase": "parse", "code": "parse.syntax", "line": 8, "column": 58}
  - {"phase": "parse", "code": "parse.syntax", "line": 9, "column": 10}
  - {"phase": "parse", "code": "parse.syntax", "line": 9, "column": 26}
```

---

## Test: names of a try

The reason and the details are bindings of the block alone and may not shadow another one.

### Case description

```yaml
gesBlock: case
id: try-scope
kind: compileError
level: atomic
sources:
  - name: try-scope.ges
    program: main
```

### Source code under test

```ges
module main
function a(x, reason) {
  try let y be x on failure as reason { return 1 }
  try let z be x on failure as same, same { return 1 }
  try let w be x on failure as why, more { return why }
  return more
}
on Start { emit Done(a: a(x: 1, reason: 2)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.shadowedVariable", "symbol": "reason", "line": 3, "column": 32}
  - {"phase": "validate", "code": "validate.duplicateVariable", "symbol": "same", "line": 4, "column": 38}
  - {"phase": "validate", "code": "validate.unresolvedVariable", "symbol": "more", "line": 6, "column": 10}
```

---

## Test: the instructions of a failure

`fail` makes the failure, pops the random scopes of its function and returns it. `try` binds its expression once and tests it; the reason and the details are read only where the block names them.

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
module failing
function find(xs) {
  for x in xs {
    random with 7 {
      if x > 3 { fail #tooMany with [x: x] }
    }
  }
  return xs[:count] default fail #none
}
on Start(xs) {
  try let n be find(xs: xs) on failure as reason { emit Done(reason: reason) }
  try find(xs: n) on failure as reason, details { emit Done(reason: details) }
  emit Done(reason: n is not failure)
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: failing
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "failing"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: lowering.ges"

.segment source "lowering.ges"

module failing
function find(xs) {
  for x in xs {
    random with 7 {
      if x > 3 { fail #tooMany with [x: x] }
    }
  }
  return xs[:count] default fail #none
}
on Start(xs) {
  try let n be find(xs: xs) on failure as reason { emit Done(reason: reason) }
  try find(xs: n) on failure as reason, details { emit Done(reason: details) }
  emit Done(reason: n is not failure)
}

.region-end "Source: lowering.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_xs:				.text "xs"
T_Start:			.text "Start"
T_find:				.text "find"
T_reason:			.text "reason"
T_Done:				.text "Done"
T_tooMany:			.text "tooMany"
T_x:				.text "x"
T_none:				.text "none"
T_failing:			.text "failing"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
U16_2:				.u16 [3]
Args_3:				.registers [r2]
Args_4:				.registers [r4]
Keys_5:				.registers [r6]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Start:		.bind MessageHandler id=0 name=T_Start args=[T_xs] entry=Start // "Start(xs)"
Function_find:		.bind Function id=0 name=T_find args=[T_xs] entry=function_find // "find(xs)"
Outbound_Done:		.bind OutboundMessage id=0 name=T_Done args=[T_reason] // "Done(reason)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "lowering.ges" 10 | on Start(xs) {
Start:				 // handler Start(xs)
					RegisterLocals #6

.source-line "lowering.ges" 11 |   try let n be find(xs: xs) on failure as reason { emit Done(reason: reason) }
					StageRegister r0(xs)
					Call r1(n), function_find // function find(xs)
					Failure r5, Test, r1(n)
					JumpIfNotTrue r5, Start_7
					Failure r2(reason), Tag, r1(n)
					EmitMessage Outbound_Done, Args_3 // "Done(reason)"

.source-line "lowering.ges" 12 |   try find(xs: n) on failure as reason, details { emit Done(reason: details) }
Start_7:			StageRegister r1(n)
					Call r5, function_find // function find(xs)
					Failure r6, Test, r5
					JumpIfNotTrue r6, Start_14
					Failure r3(reason), Tag, r5
					Failure r4(details), Details, r5
					EmitMessage Outbound_Done, Args_4 // "Done(reason)"

.source-line "lowering.ges" 13 |   emit Done(reason: n is not failure)
Start_14:			Failure r5, Test, r1(n)
					Not r6, r5
					EmitMessage Outbound_Done, Keys_5 // "Done(reason)"

.source-line "lowering.ges" 10 | on Start(xs) {
					ReturnVoid

.source-line "lowering.ges" 2 | function find(xs) {
function_find:		 // function find(xs)
					RegisterLocals #6

.source-line "lowering.ges" 3 |   for x in xs {
					IteratorCreate r2, r0(xs)

.source-line "lowering.ges" 5 |       if x > 3 { fail #tooMany with [x: x] }
					LoadInteger r3, #3
					LoadTag r4, T_tooMany // "tooMany"

.source-line "lowering.ges" 3 |   for x in xs {
function_find_22:	IteratorNext r1(x), r2, function_find_33

.source-line "lowering.ges" 4 |     random with 7 {
					RandomPushConstant #7

.source-line "lowering.ges" 5 |       if x > 3 { fail #tooMany with [x: x] }
					Greater r5, r1(x), r3
					JumpIfNotTrue r5, function_find_31
					StageRegister r1(x)
					CreateMap r5, Keys_5 // "x"
					Failure r6, CreateWithDetails, r4, r5
					RandomPop
					ReturnValue r6

.source-line "lowering.ges" 4 |     random with 7 {
function_find_31:	RandomPop

.source-line "lowering.ges" 3 |   for x in xs {
					Jump function_find_22
function_find_33:	IteratorClose r2

.source-line "lowering.ges" 8 |   return xs[:count] default fail #none
					Count r2, r0(xs)
					HasValue r3, r2
					Move r4, r2
					JumpIfTrue r3, function_find_41
					LoadTag r2, T_none // "none"
					Failure r3, Create, r2
					ReturnValue r3
function_find_41:	ReturnValue r4

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: failures in inline assembly

`Failure` makes a failure of a tag, with or without details, or reads one with `#test`, `#tag` and `#details`.

### Case description

```yaml
gesBlock: case
id: assembly
kind: scriptApi
level: scenario
sources:
  - name: assembly.ges
    program: main
```

### Source code under test

```ges
module main
function made(tag, details) be asm { Failure made, tag, details }
function plain(tag) be asm { Failure plain, tag }
function test(x) be asm { Failure test, #test, x }
function tagof(x) be asm { Failure tagof, #tag, x }
function detailsof(x) be asm { Failure detailsof, #details, x }
on Start {
  let a be made(tag: #a, details: [n: 1])
  let b be plain(tag: #b)
  emit Done(a: failure of a, details: detailsof(x: a), b: tagof(x: b), test: test(x: b), other: test(x: 1), none: detailsof(x: 3))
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
      - {"name": "Done", "args": [{"name": "a", "value": {"type": ":Tag", "value": "a"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "b", "value": {"type": ":Tag", "value": "b"}}, {"name": "test", "value": {"type": ":Boolean", "value": "true"}}, {"name": "other", "value": {"type": ":Boolean", "value": "false"}}, {"name": "none", "value": {"type": ":Nothing"}}]}
    diagnostics: []
```

---

## Test: an unknown failure mode

The assembler knows three ways to read a failure.

### Case description

```yaml
gesBlock: case
id: assembly-mode
kind: compileError
level: atomic
sources:
  - name: assembly-mode.ges
    program: main
```

### Source code under test

```ges
on Start(x) { let result be asm { Failure result, #reason, x } }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "compile", "code": "compile.invalidAssembly", "symbol": "reason", "line": 1, "column": 51}
```
