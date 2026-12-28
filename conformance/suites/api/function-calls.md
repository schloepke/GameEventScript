---
formatVersion: 1
suiteId: api.function-calls
title: Exported functions: needs and calls
categories: [conformance]
tags: [functions, portable-api]
---

# Exported functions: needs and calls

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies what a program says about its [exported functions](../../../specs/ProgramModel.md#exported-functions) and how a
[caller without a host](../../../specs/HostRuntime.md#function-calls) runs them. Each line of an expectation is what one step gave,
in the form [functionApi](../../../specs/Conformance/MarkdownFormat.md#functionapi) defines.

---

## Test: a function computes

Arguments follow the labels in order, `_` for a positional one; the parameter types cast them as in a script call. The program keeps its plain functions beside the exported one, and it may come from a `.gesb` file.

### Case description

```yaml
gesBlock: case
id: call-computes
kind: functionApi
level: atomic
compile: {binaryRoundTrip: true}
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
    - {"prepare": {"name": "damage", "labels": ["amount", "_", "critical"]}}
    - {"prepare": {"name": "twice", "labels": ["_"]}}
    - {"call": {"function": "damage", "args": ["20", "8", "false"], "steps": true}}
    - {"call": {"function": "damage", "args": ["20", "\"8\"", "true"]}}
    - {"call": {"function": "damage", "args": ["20", "8", "nothing"]}}
    - {"call": {"function": "twice", "args": ["2.5m"]}}
    - {"call": {"function": "twice", "args": ["\"a\""]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
function reduce(amount, armor) be amount - armor * 0.5
export function damage(amount as :Number, _ armor as :Number, critical as :Boolean) {
  let reduced be reduce(amount: amount, armor: armor)
  if critical { return reduced * 2 }
  return reduced
}
export function twice(_ x) be x * 2
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "damage(amount,_,critical) needs Nothing"
  - "twice(_) needs Nothing"
  - "prepared damage(amount,_,critical)"
  - "prepared twice(_)"
  - "completed 16 after 14 steps"
  - "completed 32"
  - "completed 16"
  - "completed 5m"
  - "failed #invalidMath"
```

---

## Test: a failure is a status of its own

`fail` and the return of a failure do not differ; `nothing` is a value.

### Case description

```yaml
gesBlock: case
id: call-status-failed
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "failing", "labels": ["_"]}}
    - {"call": {"function": "failing", "args": ["1"]}}
    - {"call": {"function": "failing", "args": ["2"]}}
    - {"call": {"function": "failing", "args": ["3"]}}
    - {"call": {"function": "failing", "args": ["4"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function failing(_ x) {
  if x = 1 { fail #empty }
  if x = 2 { fail #low with [need: 3] }
  if x = 3 { return fail #given }
  let read be x + #low
  return read
}
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared failing(_)"
  - "failed #empty"
  - "failed #low [need: 3]"
  - "failed #given"
  - "failed #invalidMath"
```

---

## Test: typed parameters keep a failure

A failure given to a typed parameter stays one, whatever the type; a plain `nothing` is cast.

### Case description

```yaml
gesBlock: case
id: call-typed-parameters-keep-failures
kind: functionApi
level: atomic
compile: {binaryRoundTrip: true}
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "text", "labels": ["_"]}}
    - {"prepare": {"name": "flag", "labels": ["_"]}}
    - {"prepare": {"name": "list", "labels": ["_"]}}
    - {"prepare": {"name": "choice", "labels": ["_"]}}
    - {"call": {"function": "text", "args": [":Failure(#low, [need: 3])"]}}
    - {"call": {"function": "text", "args": ["nothing"]}}
    - {"call": {"function": "flag", "args": [":Failure(#low)"]}}
    - {"call": {"function": "flag", "args": ["nothing"]}}
    - {"call": {"function": "list", "args": [":Failure(#low)"]}}
    - {"call": {"function": "list", "args": ["nothing"]}}
    - {"call": {"function": "choice", "args": [":Failure(#low)"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function text(_ x as :Text) be x
export function flag(_ x as :Boolean) be x
export function list(_ x as :List) be x
export function choice(_ x as :Boolean) be 1 when x, otherwise 2
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared text(_)"
  - "prepared flag(_)"
  - "prepared list(_)"
  - "prepared choice(_)"
  - "failed #low [need: 3]"
  - "completed nothing"
  - "failed #low"
  - "completed false"
  - "failed #low"
  - "completed []"
  - "completed 2"
```

---

## Test: the number of arguments is checked

A wrong number is an error of the caller and no status; the function stays usable.

### Case description

```yaml
gesBlock: case
id: call-arguments-counted
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "pair", "labels": ["a", "b"]}}
    - {"prepare": {"name": "none", "labels": []}}
    - {"call": {"function": "pair", "args": ["1"]}}
    - {"call": {"function": "pair", "args": ["1", "2", "3"]}}
    - {"call": {"function": "none", "args": ["1"]}}
    - {"call": {"function": "pair", "args": ["1", "2"]}}
    - {"call": {"function": "none", "args": []}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function pair(a, b) be [a, b]
export function none() be 1
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared pair(a,b)"
  - "prepared none()"
  - "error argumentCount"
  - "error argumentCount"
  - "error argumentCount"
  - "completed [1, 2]"
  - "completed 1"
```

---

## Test: the argument buffer keeps its values

A caller changes only the places that differ; clearing sets every place to `nothing`.

### Case description

```yaml
gesBlock: case
id: call-buffer
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "all", "labels": ["a", "b", "c", "d", "f", "g", "h"]}}
    - {"call": {"function": "all", "set": [{"index": 0, "value": "1"}, {"index": 6, "value": "\"last\""}]}}
    - {"call": {"function": "all", "set": [{"index": 1, "value": "#two"}]}}
    - {"call": {"function": "all", "clear": true, "set": [{"index": 3, "value": "4"}]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function all(a, b, c, d, f, g, h) be [a, b, c, d, f, g, h]
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared all(a,b,c,d,f,g,h)"
  - "completed [1, nothing, nothing, nothing, nothing, nothing, \"last\"]"
  - "completed [1, #two, nothing, nothing, nothing, nothing, \"last\"]"
  - "completed [nothing, nothing, nothing, 4, nothing, nothing, nothing]"
```

---

## Test: preparing finds the function

Name and labels in order select it. A plain function, a handler and an unknown label are not exported functions, a step limit is positive.

### Case description

```yaml
gesBlock: case
id: call-prepare-errors
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "known", "labels": ["a", "_"]}}
    - {"prepare": {"name": "known", "labels": ["a", "b"]}}
    - {"prepare": {"name": "known", "labels": ["_", "a"]}}
    - {"prepare": {"name": "known", "labels": []}}
    - {"prepare": {"name": "plain", "labels": ["_"]}}
    - {"prepare": {"name": "Known", "labels": ["a"]}}
    - {"prepare": {"name": "known", "labels": ["a", "_"], "stepLimit": 0}}
    - {"prepare": {"name": "known", "labels": ["a", "_"], "stepLimit": -1}}
    - {"prepare": {"name": "known", "labels": ["a", "_"], "id": "limited", "stepLimit": 1000}}
    - {"call": {"function": "limited", "args": ["1", "2"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
function plain(_ x) be x
export function known(a, _ b) be a + b
on Known(a) { emit Done(plain(a)) }
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared known(a,_)"
  - "error link.missingExportedFunction known(a,b)"
  - "error link.missingExportedFunction known(_,a)"
  - "error link.missingExportedFunction known()"
  - "error link.missingExportedFunction plain(_)"
  - "error link.missingExportedFunction Known(a)"
  - "error stepLimit"
  - "error stepLimit"
  - "prepared known(a,_)"
  - "completed 3"
```

---

## Test: a function that needs a host is not prepared

The error names the function and the place of the first cause in the source.

### Case description

```yaml
gesBlock: case
id: call-needs-host
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "indirect", "labels": ["_"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
record :Slot as { count: :Number }
handle @Stock of :Slot with id :Number integer between 0 and 9
function read(_ key as @Stock) be key.count
export function indirect(_ key as @Stock) {
  let x be 1
  return x + read(key)
}
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "error link.functionNeedsHost indirect(_) at functions.ges:4:35"
```

---

## Test: handles are plain values without a host

A function makes the handles of the types its program declares, and reads what a handle itself says.

### Case description

```yaml
gesBlock: case
id: call-plain-handles
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "key", "labels": ["_"]}}
    - {"prepare": {"name": "part", "labels": ["_", "name"]}}
    - {"prepare": {"name": "told", "labels": ["_"]}}
    - {"prepare": {"name": "log", "labels": ["_"]}}
    - {"call": {"function": "key", "args": ["3"]}}
    - {"call": {"function": "key", "args": ["10"]}}
    - {"call": {"function": "part", "args": ["@Stock:3", "\"a\""]}}
    - {"call": {"function": "part", "args": ["@Stock:3", "\"abcde\""]}}
    - {"call": {"function": "told", "args": ["@Shelf:3/a"]}}
    - {"call": {"function": "told", "args": ["@Shelf:4/a"]}}
    - {"call": {"function": "log", "args": ["5"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
record :Slot as { count: :Number }
handle @Stock of :Slot with id :Number integer between 0 and 9
handle @Shelf of :Slot keyed by @Stock with part :Text max 4
export function key(_ id) be @Stock(id)
export function part(_ root as @Stock, name) be @Shelf(root, name)
export function told(_ shelf as @Shelf) be [shelf.@root, shelf.@root.@id, shelf.@part, shelf = @Shelf(@Stock(3), "a")]
export function log(_ id) be @Transaction(id)
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared key(_)"
  - "prepared part(_,name)"
  - "prepared told(_)"
  - "prepared log(_)"
  - "completed @Stock:3"
  - "completed nothing"
  - "completed @Shelf:3/a"
  - "completed nothing"
  - "completed [@Stock:3, 3, \"a\", true]"
  - "completed [@Stock:4, 4, \"a\", false]"
  - "completed @Transaction:5"
```

---

## Test: the step limit ends a call

It is the one of the call, else the one given when preparing, else the limit of the caller. A function may execute exactly as many steps as its limit, and the function stays usable.

### Case description

```yaml
gesBlock: case
id: call-step-limit
kind: functionApi
level: atomic
runtimeLimits: {"maxExecutionSteps": 300}
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "count", "labels": ["_"]}}
    - {"prepare": {"name": "count", "labels": ["_"], "id": "short", "stepLimit": 20}}
    - {"prepare": {"name": "one", "labels": []}}
    - {"call": {"function": "count", "args": ["10"]}}
    - {"call": {"function": "count", "args": ["1000"]}}
    - {"call": {"function": "short", "args": ["10"]}}
    - {"call": {"function": "short", "args": ["10"], "stepLimit": 200}}
    - {"call": {"function": "one", "args": [], "steps": true}}
    - {"call": {"function": "one", "args": [], "stepLimit": 1}}
    - {"call": {"function": "one", "args": [], "stepLimit": 2, "steps": true}}
    - {"call": {"function": "one", "args": [], "stepLimit": 3, "steps": true}}
    - {"call": {"function": "one", "args": [], "stepLimit": 0}}
    - {"call": {"function": "one", "args": []}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function count(_ n) be :Range(1, n)[:sum item => item]
export function one() be 1
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared count(_)"
  - "prepared count(_)"
  - "prepared one()"
  - "completed 55"
  - "limitReached runtime.functionLimitReached MaxExecutionSteps"
  - "limitReached runtime.functionLimitReached MaxExecutionSteps"
  - "completed 55"
  - "completed 1 after 3 steps"
  - "limitReached runtime.functionLimitReached MaxExecutionSteps"
  - "limitReached runtime.functionLimitReached MaxExecutionSteps after 2 steps"
  - "completed 1 after 3 steps"
  - "error stepLimit"
  - "completed 1"
```

---

## Test: the other limits hold too

Iterations, value nesting and random scopes count for a call as for a handler.

### Case description

```yaml
gesBlock: case
id: call-other-limits
kind: functionApi
level: atomic
runtimeLimits: {"maxLoopIterations": 20, "maxValueDepth": 4, "maxRandomScopeDepth": 2}
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "loop", "labels": ["_"]}}
    - {"prepare": {"name": "deep", "labels": ["_"]}}
    - {"prepare": {"name": "scopes", "labels": ["_"]}}
    - {"call": {"function": "loop", "args": ["5"]}}
    - {"call": {"function": "loop", "args": ["50"]}}
    - {"call": {"function": "deep", "args": ["1"]}}
    - {"call": {"function": "deep", "args": ["[1]"]}}
    - {"call": {"function": "scopes", "args": ["1"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function loop(_ n) be :Range(1, n)[:sum item => item]
export function deep(_ x) be [[[[x]]]]
export function scopes(_ x) be random with (1) (random with (2) (random with (3) (x)))
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared loop(_)"
  - "prepared deep(_)"
  - "prepared scopes(_)"
  - "completed 15"
  - "limitReached runtime.functionLimitReached MaxLoopIterations"
  - "completed [[[[1]]]]"
  - "limitReached runtime.functionLimitReached MaxValueDepth"
  - "limitReached runtime.functionLimitReached MaxRandomScopeDepth"
```

---

## Test: a function must fit the limits

Registers and call depth are checked when preparing, for the function alone.

### Case description

```yaml
gesBlock: case
id: call-registers
kind: functionApi
level: atomic
runtimeLimits: {"maxCallDepth": 1}
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "nested", "labels": ["_"]}}
    - {"prepare": {"name": "flat", "labels": ["_"]}}
    - {"call": {"function": "flat", "args": ["1"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
function inner(_ x) be x + 1
function outer(_ x) be inner(x) + 1
export function nested(_ x) be outer(x)
export function flat(_ x) be x
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "error link.requiredCallStackDepthExceeded nested(_)"
  - "prepared flat(_)"
  - "completed 1"
```

---

## Test: a function with too many registers is not prepared

The required registers of the function count, not those of the program.

### Case description

```yaml
gesBlock: case
id: call-registers-exceeded
kind: functionApi
level: atomic
runtimeLimits: {"maxRegisterValues": 8}
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "wide", "labels": ["a", "b", "c", "d", "f", "g", "h"]}}
    - {"prepare": {"name": "narrow", "labels": ["_"]}}
    - {"call": {"function": "narrow", "args": ["1"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function wide(a, b, c, d, f, g, h) {
  let i be a + b
  let j be c + d
  return [a, b, c, d, f, g, h, i, j]
}
export function narrow(_ x) be x
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "error link.requiredRegisterCountExceeded wide(a,b,c,d,f,g,h)"
  - "prepared narrow(_)"
  - "completed 1"
```

---

## Test: an error of an extension is a fault

The function stays usable, also when the extension left a random scope open.

### Case description

```yaml
gesBlock: case
id: call-faults
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
    - {"prepare": {"name": "fails", "labels": []}}
    - {"prepare": {"name": "declared", "labels": []}}
    - {"prepare": {"name": "scoped", "labels": []}}
    - {"prepare": {"name": "fine", "labels": ["_"]}}
    - {"call": {"function": "fails", "args": []}}
    - {"call": {"function": "declared", "args": []}}
    - {"call": {"function": "scoped", "args": []}}
    - {"call": {"function": "fine", "args": ["7"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function fails() be :test.fail()
export function declared() be :test.declaredFault()
export function scoped() be :test.failWithRandomScope()
export function fine(_ x) be :test.echo(x)
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "declared() needs Nothing calls test.declaredFault()"
  - "fails() needs Nothing calls test.fail()"
  - "fine(_) needs Nothing calls test.echo(_)"
  - "scoped() needs Nothing calls test.failWithRandomScope()"
  - "prepared fails()"
  - "prepared declared()"
  - "prepared scoped()"
  - "prepared fine(_)"
  - "faulted runtime.extensionCallFailed"
  - "faulted test.declaredFault"
  - "faulted runtime.extensionCallFailed"
  - "completed 7"
```

---

## Test: a missing import matters only to its functions

The caller of the program exists; a function that reaches the import, itself or through another, is not prepared, with one diagnostic per call site.

### Case description

```yaml
gesBlock: case
id: call-missing-imports
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "fine", "labels": ["_"]}}
    - {"call": {"function": "fine", "args": ["1"]}}
    - {"prepare": {"name": "direct", "labels": ["_"]}}
    - {"prepare": {"name": "through", "labels": ["_"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
function lost(_ x) be :gone.away(x)
export function direct(_ x) be :gone.away(x)
export function through(_ x) be lost(x)
export function fine(_ x) be x
on Go(x) { emit Done(:gone.away(x)) }
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared fine(_)"
  - "completed 1"
  - "error link.missingExtension gone.away(_) at functions.ges:2:23"
  - "error link.missingExtension gone.away(_) at functions.ges:3:32"
  - "error link.missingExtension gone.away(_) at functions.ges:6:22"
  - "error link.missingExtension gone.away(_) at functions.ges:2:23"
  - "error link.missingExtension gone.away(_) at functions.ges:3:32"
  - "error link.missingExtension gone.away(_) at functions.ges:6:22"
```

---

## Test: records and external types work without a host

A constructor runs as in a script, also when `parse` reads one.

### Case description

```yaml
gesBlock: case
id: call-records
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "make", "labels": ["_"]}}
    - {"prepare": {"name": "read", "labels": ["_"]}}
    - {"prepare": {"name": "cast", "labels": ["_"]}}
    - {"prepare": {"name": "field", "labels": ["_"]}}
    - {"call": {"function": "make", "args": ["1"]}}
    - {"call": {"function": "read", "args": ["\":Point2(x: 3, y: 4)\""]}}
    - {"call": {"function": "cast", "args": ["[x: 1, y: 1]"]}}
    - {"call": {"function": "field", "args": [":Record(\"Point2\", [x: 1, y: 2, sum: 3])"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
record :Point2 as { x: :Number, y: :Number, sum: :Number computed by x + y }
export function make(_ x) be :Point2(x: x, y: 2)
export function read(_ text) be parse text
export function cast(_ map) be map as :Point2
export function field(_ point as :Point2) be point.sum
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared make(_)"
  - "prepared read(_)"
  - "prepared cast(_)"
  - "prepared field(_)"
  - "completed :Record(\"Point2\", [sum: 3, x: 1, y: 2])"
  - "completed :Record(\"Point2\", [sum: 7, x: 3, y: 4])"
  - "completed :Record(\"Point2\", [sum: 2, x: 1, y: 1])"
  - "completed 3"
```

---

## Test: each prepared function has a random state of its own

It follows from the seed of the caller and the signature. Preparing a function twice gives two that draw alike, and calls of one do not move another. A call that does not complete has drawn all the same.

### Case description

```yaml
gesBlock: case
id: call-random
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  seed: 7
  steps:
    - {"prepare": {"name": "draw", "labels": []}}
    - {"prepare": {"name": "draw", "labels": [], "id": "again"}}
    - {"prepare": {"name": "other", "labels": []}}
    - {"call": {"function": "draw", "args": []}}
    - {"call": {"function": "draw", "args": []}}
    - {"call": {"function": "other", "args": []}}
    - {"call": {"function": "again", "args": []}}
    - {"call": {"function": "again", "args": []}}
    - {"call": {"function": "draw", "args": []}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function draw() be random from 1 to 1000000
export function other() be random from 1 to 1000000
export function failing() {
  if random from 1 to 1000000 > 0 { fail #drawn }
}
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared draw()"
  - "prepared draw()"
  - "prepared other()"
  - "completed 89142"
  - "completed 692078"
  - "completed 206949"
  - "completed 89142"
  - "completed 692078"
  - "completed 279873"
```

---

## Test: a negative seed is one like any other

The seed enters as its eight bytes, lowest first.

### Case description

```yaml
gesBlock: case
id: call-random-negative
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  seed: -2
  steps:
    - {"prepare": {"name": "draw", "labels": ["_", "high"]}}
    - {"call": {"function": "draw", "args": ["1", "1000000"]}}
    - {"call": {"function": "draw", "args": ["1", "1000000"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function draw(_ low, high) be random from low to high
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared draw(_,high)"
  - "completed 760872"
  - "completed 658381"
```

---

## Test: sends wait and arrive in order

A receiver gets the messages after the function has returned. A send yields true when it is held, whatever the receiver answers later.

### Case description

```yaml
gesBlock: case
id: sends-to-receiver
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
    - {"prepare": {"name": "announce", "labels": ["_"]}}
    - {"call": {"function": "announce", "args": ["1"], "receiver": true}}
    - {"call": {"function": "announce", "args": ["2"], "receiver": true}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function announce(_ x) {
  emit First(value: x)
  let accepted be publish Second(value: x) with #loud
  let again be emit Third(value: accepted)
  return [accepted, again]
}
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "announce(_) needs Context for Send First at functions.ges:3:3"
  - "prepared announce(_)"
  - "completed [true, true]"
  - "emit First(value: 1)"
  - "publish Second(value: 1)"
  - "emit Third(value: true)"
  - "completed [true, true]"
  - "emit First(value: 2)"
  - "publish Second(value: 2)"
  - "emit Third(value: true)"
```

---

## Test: a function that sends needs a context

Without one the call is refused before anything runs. One that sends nothing takes a context and ignores it.

### Case description

```yaml
gesBlock: case
id: sends-without-context
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "announce", "labels": ["_"]}}
    - {"prepare": {"name": "quiet", "labels": ["_"]}}
    - {"call": {"function": "announce", "args": ["1"], "steps": true}}
    - {"call": {"function": "announce", "args": ["1"], "receiver": true}}
    - {"call": {"function": "quiet", "args": ["1"], "receiver": true}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
function tell(_ x) be x
export function announce(_ x) {
  if x > 5 { emit First(value: x) }
  return tell(x)
}
export function quiet(_ x) be x
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared announce(_)"
  - "prepared quiet(_)"
  - "refused runtime.functionWithoutContext after 0 steps"
  - "completed 1"
  - "completed 1"
```

---

## Test: only a completed call sends

A failure, a limit and a fault drop what the call has sent. The next call starts without it.

### Case description

```yaml
gesBlock: case
id: sends-dropped
kind: functionApi
level: atomic
runtimeLimits: {"maxExecutionSteps": 200}
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "announce", "labels": ["_"]}}
    - {"call": {"function": "announce", "args": ["1"], "receiver": true}}
    - {"call": {"function": "announce", "args": ["2"], "receiver": true}}
    - {"call": {"function": "announce", "args": ["3"], "receiver": true}}
    - {"call": {"function": "announce", "args": ["4"], "receiver": true}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function announce(_ x) {
  emit First(value: x)
  if x = 1 { fail #no }
  if x = 2 { return :Range(1, 1000)[:sum item => item] }
  if x = 3 { return :test.fail() }
}
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared announce(_)"
  - "failed #no"
  - "limitReached runtime.functionLimitReached MaxExecutionSteps"
  - "faulted runtime.extensionCallFailed"
  - "completed nothing"
  - "emit First(value: 4)"
```

---

## Test: an extension sends with the function

Its messages take their place among those of the function. Without a context they go nowhere and its sends return false; `Needs` says nothing about them, `ExtensionCalls` names the extension.

### Case description

```yaml
gesBlock: case
id: sends-of-extension
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
    - {"prepare": {"name": "mixed", "labels": ["_"]}}
    - {"prepare": {"name": "native", "labels": ["_"]}}
    - {"prepare": {"name": "failing", "labels": ["_"]}}
    - {"call": {"function": "mixed", "args": ["1"], "receiver": true}}
    - {"call": {"function": "native", "args": ["2"]}}
    - {"call": {"function": "native", "args": ["3"], "receiver": true}}
    - {"call": {"function": "failing", "args": ["4"], "receiver": true}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function mixed(_ x) {
  emit First(value: x)
  let y be :test.notify(x)
  emit Second(value: y)
  return y
}
export function native(_ x) be :test.notify(x)
export function failing(_ x) {
  let y be :test.notify(x)
  fail #no
}
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "failing(_) needs Nothing calls test.notify(_)"
  - "mixed(_) needs Context for Send First at functions.ges:3:3 calls test.notify(_)"
  - "native(_) needs Nothing calls test.notify(_)"
  - "prepared mixed(_)"
  - "prepared native(_)"
  - "prepared failing(_)"
  - "completed 1"
  - "emit First(value: 1)"
  - "emit Effect(value: 1)"
  - "emit Second(value: 1)"
  - "completed 2"
  - "completed 3"
  - "emit Effect(value: 3)"
  - "failed #no"
```

---

## Test: a script lends its context

An extension passes the context it was given: the messages go into the queue of the script's host when the function has returned, before what the script sends next. A result-bearing send without a recipient succeeds, as in a handler.

### Case description

```yaml
gesBlock: case
id: sends-into-host
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "announce", "labels": ["_"]}}
    - {"host": {"function": "announce", "message": "Go", "value": "1", "publishSink": true}}
    - {"host": {"function": "announce", "message": "Go", "value": "-1"}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function announce(_ x) {
  emit First(value: x)
  let held be emit Second(value: x)
  publish Third(value: x)
  emit Nobody(value: x)
  let lost be emit Nobody(value: x)
  if x < 0 { fail #negative }
  return [held, lost]
}
on Go(value) { emit Done(value: :lent.call(value)) }
on First(value) { }
on Second(value) { }
on Third(value) { }
on Done(value) { }
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared announce(_)"
  - "emitted First(value: 1) queued"
  - "emitted Second(value: 1) queued"
  - "published Third(value: 1) queued outbound"
  - "emitted Nobody(value: 1) dropped"
  - "emitted Nobody(value: 1) dropped"
  - "completed [true, true]"
  - "emitted Done(value: [true, true]) queued"
  - "failed #negative"
  - "emitted Done(value: nothing) queued"
```

---

## Test: a send counts the queue and what the call holds

With room for one message the second result-bearing send meets the limit, so the call sends nothing. With room for two the publication finds no place, which the host reports as for every send.

### Case description

```yaml
gesBlock: case
id: sends-count-the-queue
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"prepare": {"name": "announce", "labels": ["_"]}}
    - {"host": {"function": "announce", "message": "Go", "value": "1", "queue": 1}}
    - {"host": {"function": "announce", "message": "Go", "value": "1", "queue": 2}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function announce(_ x) {
  emit First(value: x)
  let held be emit Second(value: x)
  publish Third(value: x)
  emit Nobody(value: x)
  let lost be emit Nobody(value: x)
  if x < 0 { fail #negative }
  return [held, lost]
}
on Go(value) { emit Done(value: :lent.call(value)) }
on First(value) { }
on Second(value) { }
on Third(value) { }
on Done(value) { }
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "prepared announce(_)"
  - "limitReached runtime.functionLimitReached MaxQueuedMessages"
  - "emitted Done(value: nothing) queued"
  - "emitted First(value: 1) queued"
  - "emitted Second(value: 1) queued"
  - "published Third(value: 1) dropped"
  - "emitted Nobody(value: 1) dropped"
  - "emitted Nobody(value: 1) dropped"
  - "completed [true, true]"
  - "emitted Done(value: [true, true]) dropped"
```

---

## Test: what needs nothing

Handles as plain values, their identity, comparing, passing and testing them, random draws and parsing need no host.

### Case description

```yaml
gesBlock: case
id: needs-nothing
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
record :Slot as { count: :Number }
handle @Stock of :Slot with id :Number integer between 0 and 99
export function make(_ key as :Number) be @Stock(key)
export function idOf(_ key as @Stock) be key.@id
export function same(_ left as @Stock, _ right as @Stock) be left = right
export function tested(_ key) be key is @Stock
export function listed(_ key as @Stock) be [key, [slot: key]]
export function drawn() be random from 1 to 6
export function parsed(_ text) be parse text
export function dynamic(_ any) be any.count
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "drawn() needs Nothing"
  - "dynamic(_) needs Nothing"
  - "idOf(_) needs Nothing"
  - "listed(_) needs Nothing"
  - "make(_) needs Nothing"
  - "parsed(_) needs Nothing"
  - "same(_,_) needs Nothing"
  - "tested(_) needs Nothing"
```

---

## Test: what needs a context

A send at once. The reason is the first send in the order of the code.

### Case description

```yaml
gesBlock: case
id: needs-context
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function emits() { emit Ping() }
export function publishes() { publish Ping() }
export function bears() be emit Ping()
export function dynamic(_ message as :Message) { emit message }
export function late(_ x) {
  if x { return 1 }
  let y be 2
  publish Pong(y)
  emit Ping()
}
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "bears() needs Context for Send Ping at functions.ges:4:28"
  - "dynamic(_) needs Context for Send at functions.ges:5:50"
  - "emits() needs Context for Send Ping at functions.ges:2:27"
  - "late(_) needs Context for Send Pong at functions.ges:9:3"
  - "publishes() needs Context for Send Ping at functions.ges:3:31"
```

---

## Test: what needs a host

A host cause wins over a send before it, and the reason names the first one in the order of the code, through calls.

### Case description

```yaml
gesBlock: case
id: needs-host
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
record :Slot as { count: :Number }
handle @Stock of :Slot with id :Number integer between 0 and 99
handle @Shelf of :Slot keyed by @Stock with part :Text max 4
export function transacts(_ key as @Stock) { transaction { add 1 to key.count } }
export function counts() be @Stock[:count]
export function keys() be @Stock[:keys]
export function reads(_ key as @Stock) be key.count
export function readsBound(_ id as :Number) {
  let key be @Stock(id)
  let same be key
  return same.count
}
export function readsTested(_ key) {
  if key is @Stock { return key.count }
  return 0
}
export function missing(_ key as @Stock) be key.@missing
export function readsRoot(_ key as @Shelf) be key.@root.count
export function delayed() { emit after 1s Ping() }
export function named() { emit after 1s named "x" Ping() }
export function deferred(_ key as @Stock) { emit on change of key Ping() }
export function cancels() be cancel "x"
export function subscribes() { subscribe @Stock }
export function clock() be :host.now()
function helper(_ key as @Stock) be key.count
export function indirect(_ key as @Stock) {
  emit Ping()
  let x be helper(key)
  subscribe @Stock
  return x
}
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "cancels() needs Host for Cancel at functions.ges:23:30"
  - "clock() needs Host for HostExtension host.now() at functions.ges:25:28 calls host.now()"
  - "counts() needs Host for StoreRead @Stock at functions.ges:6:29"
  - "deferred(_) needs Host for DeferredSend Ping at functions.ges:22:45"
  - "delayed() needs Host for DelayedSend Ping at functions.ges:20:29"
  - "indirect(_) needs Host for HandleRead count at functions.ges:26:37"
  - "keys() needs Host for StoreRead @Stock at functions.ges:7:27"
  - "missing(_) needs Host for HandleRead @missing at functions.ges:18:45"
  - "named() needs Host for NamedSend Ping at functions.ges:21:27"
  - "reads(_) needs Host for HandleRead count at functions.ges:8:43"
  - "readsBound(_) needs Host for HandleRead count at functions.ges:12:10"
  - "readsRoot(_) needs Host for HandleRead count at functions.ges:19:47"
  - "readsTested(_) needs Host for HandleRead count at functions.ges:15:29"
  - "subscribes() needs Host for Subscription at functions.ges:24:32"
  - "transacts(_) needs Host for Transaction at functions.ges:5:46"
```

---

## Test: handle types of schemas follow the same rules

The state of an imported type needs a host; id, part and root of an entry are its own, since the Program names the type of the root. Only where the code does not show the type of the entry does its root need a host.

### Case description

```yaml
gesBlock: case
id: needs-imported-types
kind: functionApi
level: atomic
handles:
  schemas: ["schema :Slot as { count: :Number integer between 0 and 99 }\nhandle @Target of :Slot with id :Number integer between 0 and 65535 versioned by revision max 1000\nhandle @Module of :Slot attached to @Target with part :Text max 8\n"]
  resolvers: []
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
    - {"prepare": {"name": "names", "labels": ["_"]}}
    - {"call": {"function": "names", "args": ["@Target:3"]}}
    - {"prepare": {"name": "root", "labels": ["_"]}}
    - {"call": {"function": "root", "args": ["@Module:3/gun"]}}
    - {"prepare": {"name": "unknown", "labels": ["_"]}}
    - {"call": {"function": "unknown", "args": ["@Module:3/gun"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function reads(_ key as @Target) be key.count
export function names(_ key as @Target) be [key.@id, key.@version]
export function part(_ key as @Module) be key.@part
export function root(_ key as @Module) be key.@root
export function unknown(_ key) be key.@root
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "names(_) needs Nothing"
  - "part(_) needs Nothing"
  - "reads(_) needs Host for HandleRead count at functions.ges:2:44"
  - "root(_) needs Nothing"
  - "unknown(_) needs Nothing"
  - "prepared names(_)"
  - "completed [3, nothing]"
  - "prepared root(_)"
  - "completed @Target:3"
  - "prepared unknown(_)"
  - "faulted runtime.functionNeedsHost"
```

---

## Test: a constructor is reached like a function

A computed field that reads through a handle makes every function that constructs the record need a host, and so every `parse`, which may construct any record.

### Case description

```yaml
gesBlock: case
id: needs-through-constructors
kind: functionApi
level: atomic
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
record :Slot as { count: :Number }
handle @Stock of :Slot with id :Number integer between 0 and 99
record :View as { key: @Stock, count: :Number computed by key.count }
export function makes(_ key as @Stock) be :View(key: key)
export function casts(_ map) be map as :View
export function parses(_ text) be parse text
export function other(_ x) be x
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "casts(_) needs Host for HandleRead count at functions.ges:4:59"
  - "makes(_) needs Host for HandleRead count at functions.ges:4:59"
  - "other(_) needs Nothing"
  - "parses(_) needs Host for HandleRead count at functions.ges:4:59"
```

---

## Test: needs do not depend on debug information

Without a SourceMap the reason has no place.

### Case description

```yaml
gesBlock: case
id: needs-without-source-map
kind: functionApi
level: atomic
compile: {debugInfo: [], binaryRoundTrip: true}
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
    - {"prepare": {"name": "delays", "labels": []}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function emits() { emit Ping() }
export function delays() { emit after 1s Ping() }
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "delays() needs Host for DelayedSend Ping"
  - "emits() needs Context for Send Ping"
  - "error link.functionNeedsHost delays()"
```

---

## Test: a read through an unknown handle faults

What the code does not know to be a handle is not seen in advance. Without a host such a read is a fault and never reads as missing.

### Case description

```yaml
gesBlock: case
id: needs-handle-at-run-time
kind: functionApi
level: atomic
handles:
  schemas: ["schema :Slot as { count: :Number integer between 0 and 99 }\nhandle @Target of :Slot with id :Number integer between 0 and 65535 versioned by revision max 1000\n"]
  resolvers: []
requires:
  optional: [function-calls]
functionApi:
  steps:
    - {"exports": true}
    - {"prepare": {"name": "dynamic", "labels": ["_"]}}
    - {"prepare": {"name": "identity", "labels": ["_"]}}
    - {"call": {"function": "dynamic", "args": ["[count: 3]"]}}
    - {"call": {"function": "dynamic", "args": ["@Target:3"]}}
    - {"call": {"function": "identity", "args": ["@Target:3"]}}
    - {"call": {"function": "dynamic", "args": ["5"]}}
sources:
  - name: functions.ges
    program: main
```

### Source code under test

```ges
module main
export function dynamic(_ any) be any.count
export function sent(_ any) {
  emit First(value: 1)
  return any.count
}
export function identity(_ any) be any.@id
```

### Expectation

```yaml
gesBlock: expect
functions:
  - "dynamic(_) needs Nothing"
  - "identity(_) needs Nothing"
  - "sent(_) needs Context for Send First at functions.ges:4:3"
  - "prepared dynamic(_)"
  - "prepared identity(_)"
  - "completed 3"
  - "faulted runtime.functionNeedsHost"
  - "completed 3"
  - "completed nothing"
```
