---
formatVersion: 1
suiteId: "compile.build-errors"
title: "CompileBuildErrors"
categories: [conformance]
---

# CompileBuildErrors

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies semantic build diagnostics for programs that parse successfully but violate compiler rules.

---

## Test: direct recursive function call is rejected

This negative compiler case exercises “direct recursive function call is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0001
kind: compileError
level: scenario
sources:
  - name: "direct recursive function call is rejected.ges"
    program: main
```

### Source code under test

```ges
function repeat(value) be repeat(value: value)

on Start {
  let result be repeat(value: 1)
}

```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.cyclicCallGraph"
```

---

## Test: missing predicate call fails module build

This negative compiler case exercises “missing predicate call fails module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0002
kind: compileError
level: scenario
sources:
  - name: "missing predicate call fails module build.ges"
    program: main
```

### Source code under test

```ges
on Start(unit) {
  let x be missingRule(unit)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.missingCallable"
  symbol: "missingRule"
```

---

## Test: missing function call fails module build

This negative compiler case exercises “missing function call fails module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0003
kind: compileError
level: scenario
sources:
  - name: "missing function call fails module build.ges"
    program: main
```

### Source code under test

```ges
on Start(units) {
  let x be missingSelect(units)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.missingCallable"
  symbol: "missingSelect"
```

---

## Test: unknown identifier fails compilation

This negative compiler case exercises “unknown identifier fails compilation” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0004
kind: compileError
level: scenario
sources:
  - name: "unknown identifier fails compilation.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let x be missing
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.unresolvedVariable"
    symbol: "missing"
    line: 2
    column: 12
```

---

## Test: block scopes do not leak variables

This negative compiler case exercises “block scopes do not leak variables” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0005
kind: compileError
level: scenario
sources:
  - name: "block scopes do not leak variables.ges"
    program: main
```

### Source code under test

```ges
on Start(items, seed as :Number) {
  if true {
    let fromIf be 10
  }

  for item in items {
    let fromLoop be item
  }

  random with seed {
    let fromRandom be random from 1 to 6
    emit Inner(valuePresent: fromRandom has value)
  }

  if fromIf has value emit IfLeak
  if fromLoop has value emit LoopLeak
  if fromRandom has value emit RandomLeak
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.unresolvedVariable"
    symbol: "fromIf"
    line: 15
    column: 6
  - phase: "validate"
    code: "validate.unresolvedVariable"
    symbol: "fromLoop"
    line: 16
    column: 6
  - phase: "validate"
    code: "validate.unresolvedVariable"
    symbol: "fromRandom"
    line: 17
    column: 6
```

---

## Test: quantity rejects unknown unit names

This negative compiler case exercises “quantity rejects unknown unit names” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0006
kind: compileError
level: scenario
sources:
  - name: "quantity rejects unknown unit names.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let x be 100 as :Quantity(foo)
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

## Test: guarded choice rejects tag otherwise

This negative compiler case exercises “guarded choice rejects tag otherwise” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0007
kind: compileError
level: scenario
sources:
  - name: "guarded choice rejects tag otherwise.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let x be 1 when true, #otherwise 0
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

## Test: invalid predicate predicate requires unary predicate

This negative compiler case exercises “invalid predicate predicate requires unary predicate” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0008
kind: compileError
level: scenario
sources:
  - name: "invalid predicate predicate requires unary predicate.ges"
    program: main
```

### Source code under test

```ges
function wounded(_ unit) be unit.hp < unit.maxHp

on Start(unit) {
  let x be unit is wounded
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidPredicate"
  symbol: "wounded"
  symbolKind: "predicate"
```

---

## Test: predicate result rejects implicit numeric coercion

This negative compiler case exercises “predicate result rejects implicit numeric coercion” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0009
kind: compileError
level: scenario
sources:
  - name: "predicate result rejects implicit numeric coercion.ges"
    program: main
```

### Source code under test

```ges
predicate numericResult(_ value) be value * 2

on Start {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidPredicate"
  symbol: "numericResult"
  symbolKind: "predicate"
```

---

## Test: predicate result rejects unknown member truthiness

This negative compiler case exercises “predicate result rejects unknown member truthiness” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0010
kind: compileError
level: scenario
sources:
  - name: "predicate result rejects unknown member truthiness.ges"
    program: main
```

### Source code under test

```ges
predicate alive(_ unit) be unit.alive

on Start {
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidPredicate"
  symbol: "alive"
  symbolKind: "predicate"
```

---

## Test: wrong predicate arity fails module build

This negative compiler case exercises “wrong predicate arity fails module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0011
kind: compileError
level: scenario
sources:
  - name: "wrong predicate arity fails module build.ges"
    program: main
```

### Source code under test

```ges
predicate wounded(_ unit) be unit.hp < unit.maxHp

on Start(unit) {
  let x be wounded(unit, unit)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.wrongPredicateArity"
  symbol: "wounded"
  symbolKind: "predicate"
```

---

## Test: wrong function arity fails module build

This negative compiler case exercises “wrong function arity fails module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0012
kind: compileError
level: scenario
sources:
  - name: "wrong function arity fails module build.ges"
    program: main
```

### Source code under test

```ges
function woundedUnits(_ units) be units[:filter unit where unit.hp < unit.maxHp]

on Start(units) {
  let x be woundedUnits()
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.wrongFunctionArity"
  symbol: "woundedUnits"
  symbolKind: "function"
```

---

## Test: duplicate local variable fails module build

This negative compiler case exercises “duplicate local variable fails module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0013
kind: compileError
level: scenario
sources:
  - name: "duplicate local variable fails module build.ges"
    program: main
```

### Source code under test

```ges
module duplicatevariables
on Start {
  let x be 10
  let x be 20
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicateVariable"
  symbol: "x"
  symbolKind: "variable"
  programName: "duplicatevariables"
```

---

## Test: module build errors preserve parser source range

This negative compiler case exercises “module build errors preserve parser source range” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0014
kind: compileError
level: scenario
sources:
  - name: "location.ges"
    program: main
```

### Source code under test

```ges
module location

on Start {
  let value be 1
  let value be 2
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicateVariable"
  symbol: "value"
  symbolKind: "variable"
  programName: "location"
  sourceName: "location.ges"
  line: 5
  column: 3
```

---

## Test: handler parameter cannot be redeclared as local variable

This negative compiler case exercises “handler parameter cannot be redeclared as local variable” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0015
kind: compileError
level: scenario
sources:
  - name: "handler parameter cannot be redeclared as local variable.ges"
    program: main
```

### Source code under test

```ges
module duplicateparametervariable
on Start(value) {
  let value be 10
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicateVariable"
  symbol: "value"
  symbolKind: "variable"
  programName: "duplicateparametervariable"
```

---

## Test: duplicate variable inside block fails module build

This negative compiler case exercises “duplicate variable inside block fails module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0016
kind: compileError
level: scenario
sources:
  - name: "duplicate variable inside block fails module build.ges"
    program: main
```

### Source code under test

```ges
module duplicateblockvariables
on Start {
  if true {
    let x be 10
    let x be 20
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicateVariable"
  symbol: "x"
  symbolKind: "variable"
  programName: "duplicateblockvariables"
```

---

## Test: duplicate predicate parameters fail module build

This negative compiler case exercises “duplicate predicate parameters fail module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0017
kind: compileError
level: scenario
sources:
  - name: "duplicate predicate parameters fail module build.ges"
    program: main
```

### Source code under test

```ges
module duplicatepredicateparameters
predicate wounded(unit, unit) be unit.hp < unit.maxHp
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicateDefinitionParameter"
  symbol: "wounded"
  symbolKind: "predicate"
  programName: "duplicatepredicateparameters"
```

---

## Test: duplicate function parameters fail module build

This negative compiler case exercises “duplicate function parameters fail module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0018
kind: compileError
level: scenario
sources:
  - name: "duplicate function parameters fail module build.ges"
    program: main
```

### Source code under test

```ges
module duplicatefunctionparameters
function wounded(units, units) be units[:filter unit where unit.hp < unit.maxHp]
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicateDefinitionParameter"
  symbol: "wounded"
  symbolKind: "function"
  programName: "duplicatefunctionparameters"
```

---

## Test: duplicate handler bind arguments fail module build

This negative compiler case exercises “duplicate handler bind arguments fail module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0019
kind: compileError
level: scenario
sources:
  - name: "duplicate handler bind arguments fail module build.ges"
    program: main
```

### Source code under test

```ges
module duplicatehandlerbindargs
on Start(unit, target, myHandler) {
  emit myHandler(unit: unit, unit: target)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicatePublishArgument"
  symbol: "myHandler"
  programName: "duplicatehandlerbindargs"
```

---

## Test: duplicate handler literal parameters fail module build

This negative compiler case exercises “duplicate handler literal parameters fail module build” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0020
kind: compileError
level: scenario
sources:
  - name: "duplicate handler literal parameters fail module build.ges"
    program: main
```

### Source code under test

```ges
module duplicatehandlerliteralparams
on Start(unit, target) {
  let shoot be (Shoot(unit, unit)) as :Handler
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicateHandlerParameter"
  symbol: "Shoot"
  symbolKind: "handler"
  programName: "duplicatehandlerliteralparams"
```

---

## Test: predicate and function definitions cannot share a name

This negative compiler case exercises “predicate and function definitions cannot share a name” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0021
kind: compileError
level: scenario
sources:
  - name: "a.ges"
    program: main
  - name: "b.ges"
    program: main
```

### Source code under test

```ges
module a
predicate wounded(_ unit) be unit.hp < unit.maxHp
```

```ges
module b
function wounded(unit, amount) be amount
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.predicateFunctionConflict"
  symbol: "wounded"
```

---

## Test: vector constructor requires positional label order

This negative compiler case exercises “vector constructor requires positional label order” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0022
kind: compileError
level: scenario
sources:
  - name: "vector constructor requires positional label order.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let position be :Vector(y: 2, x: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "vector"
  symbolKind: "type"
```

---

## Test: vector constructor rejects too many components

This negative compiler case exercises “vector constructor rejects too many components” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0023
kind: compileError
level: scenario
sources:
  - name: "vector constructor rejects too many components.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let position be :Vector(1, 2, 3, 4)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "vector"
  symbolKind: "type"
```

---

## Test: vector constructor rejects component labels out of order

This negative compiler case exercises “vector constructor rejects component labels out of order” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0024
kind: compileError
level: scenario
sources:
  - name: "vector constructor rejects component labels out of order.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let point be :Vector(z: 1, y: 2)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "vector"
  symbolKind: "type"
```

---

## Test: ref type is unsupported

This negative compiler case verifies that `:Ref` is not a supported source type and produces the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0025
kind: compileError
level: scenario
sources:
  - name: "ref type is unsupported.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let unitRef be :Ref(id: 'unit-42')
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "Ref"
  symbolKind: "type"
```

---

## Test: point constructor requires positional label order

This negative compiler case exercises “point constructor requires positional label order” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0026
kind: compileError
level: scenario
sources:
  - name: "point constructor requires positional label order.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let position be :Point(y: 2, x: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "point"
  symbolKind: "type"
```

---

## Test: callable names reject variable subscript suffixes

This negative compiler case verifies that the `_number` suffix is reserved for variable bindings and cannot name a callable.

### Case description

```yaml
gesBlock: case
id: case-0027
kind: compileError
level: scenario
sources:
  - name: "callable names reject variable subscript suffixes.ges"
    program: main
```

### Source code under test

```ges
function compute_2(value) be value
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidIdentifierCase"
  symbol: "compute_2"
```

---

## Test: duplicate callable signatures ignore local names and types

This negative compiler case verifies that callable overload identity consists only of the callable name and ordered external labels; local parameter names and declared types cannot create a distinct overload.

### Case description

```yaml
gesBlock: case
id: case-0049
kind: compileError
level: atomic
sources:
  - name: "duplicate callable signatures ignore local names and types.ges"
    program: main
```

### Source code under test

```ges
function convert(_ numberValue as :Number) be numberValue
function convert(_ textValue as :Text) be textValue
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.duplicateFunction"
  symbol: "convert"
```

---

## Test: predicate shorthand rejects ambiguous unary overloads

This negative compiler case verifies that `value is predicateName` cannot choose between multiple unary predicate signatures because the shorthand supplies no external argument label.

### Case description

```yaml
gesBlock: case
id: case-0050
kind: compileError
level: atomic
sources:
  - name: "predicate shorthand rejects ambiguous unary overloads.ges"
    program: main
```

### Source code under test

```ges
predicate acceptable(value) be value > 0
predicate acceptable(amount) be amount < 100

on Start(value) {
  let result be value is acceptable
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidPredicate"
  symbol: "acceptable"
```

---

## Test: nested local bindings cannot shadow enclosing locals

This negative compiler case verifies that a local declared in a nested block cannot reuse the name of a still-visible local from an enclosing lexical scope.

### Case description

```yaml
gesBlock: case
id: case-0051
kind: compileError
level: atomic
sources:
  - name: "nested local bindings cannot shadow enclosing locals.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let result be 10
  if true {
    let result be 20
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.shadowedVariable"
  symbol: "result"
```

---

## Test: loop variables cannot shadow routine parameters

This negative compiler case verifies that loop binders cannot hide a parameter that remains visible in the enclosing routine scope.

### Case description

```yaml
gesBlock: case
id: case-0052
kind: compileError
level: atomic
sources:
  - name: "loop variables cannot shadow routine parameters.ges"
    program: main
```

### Source code under test

```ges
on Start(item, items) {
  for item in items {
    emit Seen(value: item)
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.shadowedVariable"
  symbol: "item"
```

---

## Test: collection binders cannot shadow visible locals

This negative compiler case verifies that identifiers introduced by collection selectors follow the same no-shadowing rule as statement-level bindings.

### Case description

```yaml
gesBlock: case
id: case-0053
kind: compileError
level: atomic
sources:
  - name: "collection binders cannot shadow visible locals.ges"
    program: main
```

### Source code under test

```ges
on Start(values) {
  let item be 10
  let selected be values[:filter item where item > 0]
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.shadowedVariable"
  symbol: "item"
```

---

## Test: record fields reject variable subscript suffixes

This negative compiler case verifies that record field names cannot use the variable-only `_number` suffix.

### Case description

```yaml
gesBlock: case
id: case-0028
kind: compileError
level: scenario
sources:
  - name: "record fields reject variable subscript suffixes.ges"
    program: main
```

### Source code under test

```ges
record :Unit as {
  health_2: :Number
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidIdentifierCase"
  symbol: "health_2"
```

---

## Test: message labels reject variable subscript suffixes

This negative compiler case verifies that message argument labels cannot use the variable-only `_number` suffix.

### Case description

```yaml
gesBlock: case
id: case-0029
kind: compileError
level: scenario
sources:
  - name: "message labels reject variable subscript suffixes.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value_2: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidIdentifierCase"
  symbol: "Done"
```

---

## Test: identifier suffix requires digits

This negative compiler case exercises “identifier suffix requires digits” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0030
kind: compileError
level: scenario
sources:
  - name: "identifier suffix requires digits.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let player_ be 1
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

## Test: identifier suffix rejects leading zero

This negative compiler case exercises “identifier suffix rejects leading zero” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0031
kind: compileError
level: scenario
sources:
  - name: "identifier suffix rejects leading zero.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let player_01 be 1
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

## Test: identifier suffix must end after digits

This negative compiler case exercises “identifier suffix must end after digits” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0032
kind: compileError
level: scenario
sources:
  - name: "identifier suffix must end after digits.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let player_1a be 1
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

## Test: message rejects variable subscript suffix

This negative compiler case verifies that message names may contain digits but never the variable-only `_number` suffix.

### Case description

```yaml
gesBlock: case
id: case-0033
kind: compileError
level: scenario
sources:
  - name: "message rejects variable subscript suffix.ges"
    program: main
```

### Source code under test

```ges
on Fire_1 {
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

## Test: tags reject variable subscript suffixes

This negative compiler case verifies that tags allow digits but do not accept the variable-only `_number` suffix.

### Case description

```yaml
gesBlock: case
id: case-0034
kind: compileError
level: scenario
sources:
  - name: "tags reject variable subscript suffixes.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done with #tag_1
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

## Test: vector dimension tag is not valid syntax

This negative compiler case exercises “vector dimension tag is not valid syntax” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0035
kind: compileError
level: scenario
sources:
  - name: "vector dimension tag is not valid syntax.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :vector2(1, 2)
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

## Test: custom type constructor requires labels

This negative compiler case exercises “custom type constructor requires labels” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0036
kind: compileError
level: scenario
sources:
  - name: "custom type constructor requires labels.ges"
    program: main
```

### Source code under test

```ges
record :Gauge as {
  current: :Number,
  maximum: :Number
}

on Start {
  let hp be :Gauge(10, 20)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "Gauge"
  symbolKind: "type"
```

---

## Test: custom type constructor rejects unknown fields

This negative compiler case exercises “custom type constructor rejects unknown fields” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0037
kind: compileError
level: scenario
sources:
  - name: "custom type constructor rejects unknown fields.ges"
    program: main
```

### Source code under test

```ges
record :Gauge as {
  current: :Number,
  maximum: :Number
}

on Start {
  let hp be :Gauge(current: 10, unknown: 20)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "Gauge"
  symbolKind: "type"
```

---

## Test: seeded random rejects a unit-bearing seed

This compiler case verifies that a unit-bearing seed is rejected unless the script explicitly removes or converts its unit before using it as a random seed.

### Case description

```yaml
gesBlock: case
id: case-0038
kind: compileError
level: scenario
sources:
  - name: "seeded random rejects a unit-bearing seed.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be random with 5m 1
  emit Done(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "Number"
  symbolKind: "type"
```

---

## Test: seeded random requires an explicit conversion for an unknown seed

This compiler case verifies that an externally supplied or otherwise statically unknown seed must explicitly state the intended numeric conversion.

### Case description

```yaml
gesBlock: case
id: case-0039
kind: compileError
level: scenario
sources:
  - name: "seeded random requires an explicit conversion for an unknown seed.ges"
    program: main
```

### Source code under test

```ges
on Start(seed) {
  let value be random with seed 1
  emit Done(value: value)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "Number"
  symbolKind: "type"
```

---

## Test: typed let declarations are rejected

This negative compiler case verifies that a type conversion belongs to the value expression and that `let name as :Type be value` is not part of the language.

### Case description

```yaml
gesBlock: case
id: case-0040
kind: compileError
level: scenario
sources:
  - name: "typed let declarations are rejected.ges"
    program: main
```

### Source code under test

```ges
on Start(value) {
  let invalid as :Number be value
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

## Test: lowercase cast types are rejected

This negative compiler case verifies that every source-level type reference starts with an uppercase ASCII letter.

### Case description

```yaml
gesBlock: case
id: case-0041
kind: compileError
level: scenario
sources:
  - name: "lowercase cast types are rejected.ges"
    program: main
```

### Source code under test

```ges
on Start(value) {
  let invalid be value as :number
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

## Test: lowercase checked types are rejected

This negative compiler case verifies that type checks use PascalCase type references.

### Case description

```yaml
gesBlock: case
id: case-0042
kind: compileError
level: scenario
sources:
  - name: "lowercase checked types are rejected.ges"
    program: main
```

### Source code under test

```ges
on Start(value) {
  let invalid be value is :text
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

## Test: module identifiers reject uppercase letters

This negative compiler case verifies that module path components must begin with lowercase ASCII letters.

### Case description

```yaml
gesBlock: case
id: case-0043
kind: compileError
level: scenario
sources:
  - name: "module identifiers reject uppercase letters.ges"
    program: main
```

### Source code under test

```ges
module Invalid
on Start { }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: undeliverable endpoint rejects normal parameter syntax

This negative compiler case exercises “undeliverable endpoint rejects normal parameter syntax” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0044
kind: compileError
level: scenario
sources:
  - name: "undeliverable endpoint rejects normal parameter syntax.ges"
    program: main
```

### Source code under test

```ges
on undeliverable(message as :Message) {
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidMessageCase"
  symbol: "undeliverable"
  symbolKind: "handler"
```

---

## Test: prefix tag math operator is rejected

This negative compiler case exercises “prefix tag math operator is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0045
kind: compileError
level: scenario
sources:
  - name: "prefix tag math operator is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let x be :abs -5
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

## Test: numeric tag constant is rejected

This negative compiler case exercises “numeric tag constant is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0046
kind: compileError
level: scenario
sources:
  - name: "numeric tag constant is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let x be :pi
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

## Test: integer standard extension is rejected

This negative compiler case exercises “integer standard extension is rejected” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0047
kind: compileError
level: scenario
sources:
  - name: "integer standard extension is rejected.ges"
    program: main
```

### Source code under test

```ges
on Start(value) {
  let x be :integer.floor value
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

## Test: illegal token recovery continues at next handler

This negative compiler case exercises “illegal token recovery continues at next handler” and verifies the required portable diagnostic.

### Case description

```yaml
gesBlock: case
id: case-0048
kind: compileError
level: scenario
sources:
  - name: "illegal token recovery continues at next handler.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let first be player_01
}

on Done {
  let second be value_01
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

## Test: duplicate typed parameters are rejected in forward calls

This case requires a validation diagnostic for duplicate local parameter names even when a call triggers return-type inference.

### Case description

```yaml
gesBlock: case
id: duplicate-typed-parameters-forward
kind: compileError
level: scenario
sources:
  - name: duplicate-typed-parameters-forward-0.ges
    program: main
```

### Source code under test

```ges
on Start {
  let result be f(1, 2)
  emit Done(value: result)
}

function f(_ x as :Number, _ x as :Number) be x
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.duplicateDefinitionParameter }
```

---

## Test: duplicate typed parameters are rejected in backward calls

This case requires a validation diagnostic for duplicate local parameter names even when a call triggers return-type inference.

### Case description

```yaml
gesBlock: case
id: duplicate-typed-parameters-backward
kind: compileError
level: scenario
sources:
  - name: duplicate-typed-parameters-backward-0.ges
    program: main
```

### Source code under test

```ges
function f(_ x as :Number, _ x as :Number) be x

on Start {
  let result be f(1, 2)
  emit Done(value: result)
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.duplicateDefinitionParameter }
```

---

## Test: duplicate typed parameters are rejected in cross-source calls

This case requires a validation diagnostic for duplicate local parameter names even when a call triggers return-type inference.

### Case description

```yaml
gesBlock: case
id: duplicate-typed-parameters-cross-source
kind: compileError
level: scenario
sources:
  - name: duplicate-typed-parameters-cross-source-0.ges
    program: main
  - name: duplicate-typed-parameters-cross-source-1.ges
    program: main
```

### Source code under test

```ges
on Start {
  let result be f(1, 2)
  emit Done(value: result)
}
```

```ges
function f(_ x as :Number, _ x as :Number) be x
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.duplicateDefinitionParameter }
```

---

## Test: choose first rejects count 32768

This case rejects an unrepresentable choice count before it can wrap into a negative or smaller positive immediate.

### Case description

```yaml
gesBlock: case
id: choose-count-first-32768
kind: compileError
level: scenario
sources:
  - name: choose-count-first-32768-0.ges
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [1, 2, 3][:choose 32768])
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.numericLimitExceeded }
```

---

## Test: choose random rejects count 32768

This case rejects an unrepresentable choice count before it can wrap into a negative or smaller positive immediate.

### Case description

```yaml
gesBlock: case
id: choose-count-random-32768
kind: compileError
level: scenario
sources:
  - name: choose-count-random-32768-0.ges
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [1, 2, 3][:choose 32768 at random])
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.numericLimitExceeded }
```

---

## Test: choose weighted rejects count 32768

This case rejects an unrepresentable choice count before it can wrap into a negative or smaller positive immediate.

### Case description

```yaml
gesBlock: case
id: choose-count-weighted-32768
kind: compileError
level: scenario
sources:
  - name: choose-count-weighted-32768-0.ges
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [1, 2, 3][:choose 32768 item where item > 0 weighted by item => item])
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.numericLimitExceeded }
```

---

## Test: choose first rejects count 65537

This case rejects an unrepresentable choice count before it can wrap into a negative or smaller positive immediate.

### Case description

```yaml
gesBlock: case
id: choose-count-first-65537
kind: compileError
level: scenario
sources:
  - name: choose-count-first-65537-0.ges
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [1, 2, 3][:choose 65537])
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.numericLimitExceeded }
```

---

## Test: choose random rejects count 65537

This case rejects an unrepresentable choice count before it can wrap into a negative or smaller positive immediate.

### Case description

```yaml
gesBlock: case
id: choose-count-random-65537
kind: compileError
level: scenario
sources:
  - name: choose-count-random-65537-0.ges
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [1, 2, 3][:choose 65537 at random])
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.numericLimitExceeded }
```

---

## Test: choose weighted rejects count 65537

This case rejects an unrepresentable choice count before it can wrap into a negative or smaller positive immediate.

### Case description

```yaml
gesBlock: case
id: choose-count-weighted-65537
kind: compileError
level: scenario
sources:
  - name: choose-count-weighted-65537-0.ges
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [1, 2, 3][:choose 65537 item where item > 0 weighted by item => item])
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.numericLimitExceeded }
```

---

## Test: choose predicate cannot read the weight binding

This case rejects a reference to the other sibling expression's binding in a weighted choice.

### Case description

```yaml
gesBlock: case
id: choose-sibling-scope-predicate
kind: compileError
level: scenario
sources:
  - name: choose-sibling-scope-predicate.ges
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [1, 2][:choose 1 item where weight > 0 weighted by weight => weight])
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.unresolvedVariable"
    symbol: "weight"
    line: 2
    column: 48
```

---

## Test: choose weight cannot read the predicate binding

This case rejects a reference to the other sibling expression's binding in a weighted choice.

### Case description

```yaml
gesBlock: case
id: choose-sibling-scope-weight
kind: compileError
level: scenario
sources:
  - name: choose-sibling-scope-weight.ges
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(value: [1, 2][:choose 1 item where item > 0 weighted by weight => item])
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.unresolvedVariable"
    symbol: "item"
    line: 2
    column: 79
```

---

## Test: nullary-is-rejects-function

This negative compiler case verifies the portable diagnostic for “nullary-is-rejects-function”.

### Case description

```yaml
gesBlock: case
id: nullary-is-rejects-function
kind: compileError
level: atomic
```

### Source code under test

```ges
function ready() be true
on Start() { if is ready { emit Done() } }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidPredicate"
  symbol: "ready"
  symbolKind: "predicate"
```

---

## Test: nullary-is-rejects-arguments

This negative compiler case verifies the portable diagnostic for “nullary-is-rejects-arguments”.

### Case description

```yaml
gesBlock: case
id: nullary-is-rejects-arguments
kind: compileError
level: atomic
```

### Source code under test

```ges
predicate ready(value) be value > 0
on Start() { let value be is ready }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidPredicate"
  symbol: "ready"
  symbolKind: "predicate"
```

---

## Test: nullary-is-rejects-local

This negative compiler case verifies the portable diagnostic for “nullary-is-rejects-local”.

### Case description

```yaml
gesBlock: case
id: nullary-is-rejects-local
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start() { let ready be true; if is ready { emit Done() } }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidPredicate"
  symbol: "ready"
  symbolKind: "predicate"
```

---

## Test: nullary-is-rejects-missing

This negative compiler case verifies the portable diagnostic for “nullary-is-rejects-missing”.

### Case description

```yaml
gesBlock: case
id: nullary-is-rejects-missing
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start() { emit Done(value: is missing) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidPredicate"
  symbol: "missing"
  symbolKind: "predicate"
```

---

## Test: nullary-is-cycle

This negative compiler case verifies the portable diagnostic for “nullary-is-cycle”.

### Case description

```yaml
gesBlock: case
id: nullary-is-cycle
kind: compileError
level: atomic
```

### Source code under test

```ges
predicate ready() be is ready
on Start() { emit Done(value: is ready) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.cyclicCallGraph"
```

---

## Test: nullary-is-indirect-cycle

This negative compiler case verifies the portable diagnostic for “nullary-is-indirect-cycle”.

### Case description

```yaml
gesBlock: case
id: nullary-is-indirect-cycle
kind: compileError
level: atomic
```

### Source code under test

```ges
predicate ready() be is blocked
predicate blocked() be ready()
on Start() { emit Done(value: is ready) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.cyclicCallGraph"
```

---

## Test: nullary-is-rejects-empty

This negative compiler case verifies the portable diagnostic for “nullary-is-rejects-empty”.

### Case description

```yaml
gesBlock: case
id: nullary-is-rejects-empty
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start() { if is { emit Done() } }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: nullary-is-rejects-extension

This negative compiler case verifies the portable diagnostic for “nullary-is-rejects-extension”.

### Case description

```yaml
gesBlock: case
id: nullary-is-rejects-extension
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start() { let value be is :math.abs }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: nullary-is-rejects-parentheses

This negative compiler case verifies the portable diagnostic for “nullary-is-rejects-parentheses”.

### Case description

```yaml
gesBlock: case
id: nullary-is-rejects-parentheses
kind: compileError
level: atomic
```

### Source code under test

```ges
predicate ready() be true
on Start() { let value be is ready() }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: between-requires-separator

This case verifies that incomplete range comparisons are rejected while parsing.

### Case description

```yaml
gesBlock: case
id: between-requires-separator
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start { let result be 5 is between 1 10 }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: between-requires-upper-bound

This case verifies that incomplete range comparisons are rejected while parsing.

### Case description

```yaml
gesBlock: case
id: between-requires-upper-bound
kind: compileError
level: atomic
```

### Source code under test

```ges
on Start { let result be 5 is between 1 and }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "parse"
  code: "parse.syntax"
```

---

## Test: record-duplicate-field

This case verifies that a record cannot declare the same field name twice.

### Case description

```yaml
gesBlock: case
id: record-duplicate-field
kind: compileError
level: atomic
```

### Source code under test

```ges
record :Pair as { left: :Number, left: :Text }
on Start {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateVariable"
    symbol: "left"
```

---

## Test: record-unknown-field-type

This case verifies that a field type must be a built-in type, a record of the program or a configured external type.

### Case description

```yaml
gesBlock: case
id: record-unknown-field-type
kind: compileError
level: atomic
```

### Source code under test

```ges
record :Holder as { value: :Missing }
on Start {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    symbol: "Missing"
```

---

## Test: integer-and-float-are-not-types

This case verifies that `:Integer` and `:Float` are rejected as a record name, a check and a cast; numeric checks use `is integer` or `is fractional` and casts use `as :Number`.

### Case description

```yaml
gesBlock: case
id: integer-and-float-are-not-types
kind: compileError
level: atomic
```

### Source code under test

```ges
record :Integer as { value: :Number }
on Start {
  let checked be 1 is :Float
  let cast be 1 as :Integer
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    symbol: "Integer"
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    symbol: "Float"
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    symbol: "Integer"
```

---

## Test: vector constructor rejects labels with a gap

Labeled components are a run without gaps, so `x` and `z` need `y` between them.

### Case description

```yaml
gesBlock: case
id: vector-labels-with-gap
kind: compileError
level: atomic
sources:
  - name: "vector constructor rejects labels with a gap.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let position be :Vector(x: 1, z: 2)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "vector"
  symbolKind: "type"
```

---

## Test: point constructor rejects labels with a gap

Labeled components are a run without gaps, so `x` and `z` need `y` between them.

### Case description

```yaml
gesBlock: case
id: point-labels-with-gap
kind: compileError
level: atomic
sources:
  - name: "point constructor rejects labels with a gap.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let position be :Point(x: 1m, z: 2m)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "point"
  symbolKind: "type"
```

---

## Test: vector-boolean-literals

A component cannot be the literal `true` or `false`; only a Boolean value in a variable counts as 0 or 1.

### Case description

```yaml
gesBlock: case
id: vector-boolean-literals
kind: compileError
level: atomic
sources:
  - name: "vector-boolean-literals.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let position be :Vector(true, false, true)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "vector"
  symbolKind: "type"
```

---

## Test: point-labeled-boolean-literal

A component cannot be the literal `true` or `false`; only a Boolean value in a variable counts as 0 or 1.

### Case description

```yaml
gesBlock: case
id: point-labeled-boolean-literal
kind: compileError
level: atomic
sources:
  - name: "point-labeled-boolean-literal.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let position be :Point(x: true, y: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "point"
  symbolKind: "type"
```

---

## Test: vector-single-boolean-literal

A component cannot be the literal `true` or `false`; only a Boolean value in a variable counts as 0 or 1.

### Case description

```yaml
gesBlock: case
id: vector-single-boolean-literal
kind: compileError
level: atomic
sources:
  - name: "vector-single-boolean-literal.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let position be :Vector(false)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  symbol: "vector"
  symbolKind: "type"
```

---

## Test: message-value-label

A constructor form outside the language contract is a validation error.

### Case description

```yaml
gesBlock: case
id: message-value-label
kind: compileError
level: atomic
sources:
  - name: "message-value-label.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be :Message(value: Foo())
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

## Test: message-tags-label

A constructor form outside the language contract is a validation error.

### Case description

```yaml
gesBlock: case
id: message-tags-label
kind: compileError
level: atomic
sources:
  - name: "message-tags-label.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be [:Message(m, tags: #a)]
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

## Test: record-cast

A constructor form outside the language contract is a validation error.

### Case description

```yaml
gesBlock: case
id: record-cast
kind: compileError
level: atomic
sources:
  - name: "record-cast.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be 1 as :Record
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

## Test: range-from-only

A constructor form outside the language contract is a validation error.

### Case description

```yaml
gesBlock: case
id: range-from-only
kind: compileError
level: atomic
sources:
  - name: "range-from-only.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be :Range(from: 1)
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

## Test: range-to-only

A constructor form outside the language contract is a validation error.

### Case description

```yaml
gesBlock: case
id: range-to-only
kind: compileError
level: atomic
sources:
  - name: "range-to-only.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be :Range(to: 3)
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

## Test: quantity-prefixed-constructor

A constructor form outside the language contract is a validation error.

### Case description

```yaml
gesBlock: case
id: quantity-prefixed-constructor
kind: compileError
level: atomic
sources:
  - name: "quantity-prefixed-constructor.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be :Quantity(km)(1)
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

## Test: tag-literal-nothing-form

A constructor form outside the language contract is a validation error.

### Case description

```yaml
gesBlock: case
id: tag-literal-nothing-form
kind: compileError
level: atomic
sources:
  - name: "tag-literal-nothing-form.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be :Message(Foo() with nothing)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTag"
```

---

## Test: tag-literal-nothing-send

The literal `nothing` is no tag in a send either.

### Case description

```yaml
gesBlock: case
id: tag-literal-nothing-send
kind: compileError
level: atomic
sources:
  - name: "tag-literal-nothing-send.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done with nothing
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTag"
```

---

## Test: quantity-type-without-value

A `:Quantity(m)` that starts no constructor is itself the unexpected token.

### Case description

```yaml
gesBlock: case
id: quantity-type-without-value
kind: compileError
level: atomic
sources:
  - name: "quantity-type-without-value.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :Quantity(m)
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

## Test: message-form-lowercase

A lowercase name in a message or handler form is a function call, also for a system endpoint.

### Case description

```yaml
gesBlock: case
id: message-form-lowercase
kind: compileError
level: atomic
sources:
  - name: "message-form-lowercase.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :Message(initialization())
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.missingCallable"
```


---

## Test: handler-form-lowercase

A lowercase name in a message or handler form is a function call, also for a system endpoint.

### Case description

```yaml
gesBlock: case
id: handler-form-lowercase
kind: compileError
level: atomic
sources:
  - name: "handler-form-lowercase.ges"
    program: main
```

### Source code under test

```ges
on Start {
  let value be :Handler(undeliverable())
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.missingCallable"
```

---

## Test: tag-literal-nothing-list

The literal `nothing` is no tag inside a list literal or as the tag argument either.

### Case description

```yaml
gesBlock: case
id: tag-literal-nothing-list
kind: compileError
level: atomic
sources:
  - name: "tag-literal-nothing-list.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be :Message(m, [#a, nothing])
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTag"
```

---

## Test: tag-literal-nothing-argument

The literal `nothing` is no tag as the tag argument of a Message value either.

### Case description

```yaml
gesBlock: case
id: tag-literal-nothing-argument
kind: compileError
level: atomic
sources:
  - name: "tag-literal-nothing-argument.ges"
    program: main
```

### Source code under test

```ges
on Start(m) {
  let value be :Message(m, nothing)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTag"
```

---

## Test: series-kind-after-parse-error

A bare series kind stays limited to `:Series` after a syntax error in its arguments.

### Case description

```yaml
gesBlock: case
id: series-kind-after-parse-error
kind: compileError
level: atomic
sources:
  - name: "series-kind-after-parse-error.ges"
    program: main
```

### Source code under test

```ges
on First {
  let value be :Series(1 2)
}

on Second {
  emit Foo(kind: fibonacci)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
  - phase: "parse"
    code: "parse.syntax"
```

---

## Test: tag-constant-nothing

A constant with the value `nothing` is no tag.

### Case description

```yaml
gesBlock: case
id: tag-constant-nothing
kind: compileError
level: atomic
sources:
  - name: "tag-constant-nothing.ges"
    program: main
```

### Source code under test

```ges
constant $none be nothing

on Start {
  emit Done with $none
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTag"
```

---

## Test: tag alternatives inside without

`without` already rejects any listed tag, so `|` inside it is an invalid tag filter.

### Case description

```yaml
gesBlock: case
id: tag-alternatives-without
kind: compileError
level: atomic
sources:
  - name: "tag alternatives inside without.ges"
    program: main
```

### Source code under test

```ges
on Start without #a | #b {
  emit Done(value: 1)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTagFilter"
  line: 1
  column: 21
```

---

## Test: a list field element type must be known

The element type of a `:List(T)` record field must be a known type; an unknown one is `validate.invalidTypeConstructor`.

### Case description

```yaml
gesBlock: case
id: list-field-element-type-must-be-known
kind: compileError
level: atomic
sources:
  - name: "list field element type must be known.ges"
    program: main
```

### Source code under test

```ges
record :Grid as { cells: :List(:Cell) max 3 }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.invalidTypeConstructor"
  line: 1
  column: 19
```

---

## Test: append refuses a List bound of 65536

The operand of `append` holds the bound of its List in 16 bits, so a verb refuses a greater bound at its statement.

### Case description

```yaml
gesBlock: case
id: append-list-bound-65536
kind: compileError
level: scenario
sources:
  - name: "append-list-bound-65536.ges"
    program: main
```

### Source code under test

```ges
record :S as { items: :List(:Number) max 65536 }
handle @X of :S with id :Number integer between 1 and 10

on A(x) {
  transaction {
    append x to @X(1).items
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.numericLimitExceeded"
  line: 6
  column: 5
```

---

## Test: a verb refuses a List bound of 65536 at the end of its path

A verb at a place inside a field records the bound of the List at its end in 16 bits, so it refuses a greater bound at its statement.

### Case description

```yaml
gesBlock: case
id: nested-path-list-bound-65536
kind: compileError
level: scenario
sources:
  - name: "nested-path-list-bound-65536.ges"
    program: main
```

### Source code under test

```ges
record :T as { items: :List(:Number) max 65536 }
record :S as { t: :T }
handle @X of :S with id :Number integer between 1 and 10

on A(x) {
  transaction {
    set @X(1).t.items to x
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.numericLimitExceeded"
  line: 7
  column: 5
```

---

## Test: a deferred send refuses its entry behind 255 arguments

The watch word of a deferred send names the argument that takes the entry with eight bits, so the 256th argument cannot take it.

### Case description

```yaml
gesBlock: case
id: deferred-send-bound-argument-256
kind: compileError
level: scenario
sources:
  - name: "deferred-send-bound-argument-256.ges"
    program: main
```

### Source code under test

```ges
record :S as { n: :Number }
handle @X of :S with id :Number integer between 1 and 10

on A(x) {
  emit on change of @X(1) as w B(
    a0: 1, a1: 1, a2: 1, a3: 1, a4: 1, a5: 1, a6: 1, a7: 1,
    a8: 1, a9: 1, a10: 1, a11: 1, a12: 1, a13: 1, a14: 1, a15: 1,
    a16: 1, a17: 1, a18: 1, a19: 1, a20: 1, a21: 1, a22: 1, a23: 1,
    a24: 1, a25: 1, a26: 1, a27: 1, a28: 1, a29: 1, a30: 1, a31: 1,
    a32: 1, a33: 1, a34: 1, a35: 1, a36: 1, a37: 1, a38: 1, a39: 1,
    a40: 1, a41: 1, a42: 1, a43: 1, a44: 1, a45: 1, a46: 1, a47: 1,
    a48: 1, a49: 1, a50: 1, a51: 1, a52: 1, a53: 1, a54: 1, a55: 1,
    a56: 1, a57: 1, a58: 1, a59: 1, a60: 1, a61: 1, a62: 1, a63: 1,
    a64: 1, a65: 1, a66: 1, a67: 1, a68: 1, a69: 1, a70: 1, a71: 1,
    a72: 1, a73: 1, a74: 1, a75: 1, a76: 1, a77: 1, a78: 1, a79: 1,
    a80: 1, a81: 1, a82: 1, a83: 1, a84: 1, a85: 1, a86: 1, a87: 1,
    a88: 1, a89: 1, a90: 1, a91: 1, a92: 1, a93: 1, a94: 1, a95: 1,
    a96: 1, a97: 1, a98: 1, a99: 1, a100: 1, a101: 1, a102: 1, a103: 1,
    a104: 1, a105: 1, a106: 1, a107: 1, a108: 1, a109: 1, a110: 1, a111: 1,
    a112: 1, a113: 1, a114: 1, a115: 1, a116: 1, a117: 1, a118: 1, a119: 1,
    a120: 1, a121: 1, a122: 1, a123: 1, a124: 1, a125: 1, a126: 1, a127: 1,
    a128: 1, a129: 1, a130: 1, a131: 1, a132: 1, a133: 1, a134: 1, a135: 1,
    a136: 1, a137: 1, a138: 1, a139: 1, a140: 1, a141: 1, a142: 1, a143: 1,
    a144: 1, a145: 1, a146: 1, a147: 1, a148: 1, a149: 1, a150: 1, a151: 1,
    a152: 1, a153: 1, a154: 1, a155: 1, a156: 1, a157: 1, a158: 1, a159: 1,
    a160: 1, a161: 1, a162: 1, a163: 1, a164: 1, a165: 1, a166: 1, a167: 1,
    a168: 1, a169: 1, a170: 1, a171: 1, a172: 1, a173: 1, a174: 1, a175: 1,
    a176: 1, a177: 1, a178: 1, a179: 1, a180: 1, a181: 1, a182: 1, a183: 1,
    a184: 1, a185: 1, a186: 1, a187: 1, a188: 1, a189: 1, a190: 1, a191: 1,
    a192: 1, a193: 1, a194: 1, a195: 1, a196: 1, a197: 1, a198: 1, a199: 1,
    a200: 1, a201: 1, a202: 1, a203: 1, a204: 1, a205: 1, a206: 1, a207: 1,
    a208: 1, a209: 1, a210: 1, a211: 1, a212: 1, a213: 1, a214: 1, a215: 1,
    a216: 1, a217: 1, a218: 1, a219: 1, a220: 1, a221: 1, a222: 1, a223: 1,
    a224: 1, a225: 1, a226: 1, a227: 1, a228: 1, a229: 1, a230: 1, a231: 1,
    a232: 1, a233: 1, a234: 1, a235: 1, a236: 1, a237: 1, a238: 1, a239: 1,
    a240: 1, a241: 1, a242: 1, a243: 1, a244: 1, a245: 1, a246: 1, a247: 1,
    a248: 1, a249: 1, a250: 1, a251: 1, a252: 1, a253: 1, a254: 1, c: w)
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: "validate"
  code: "validate.numericLimitExceeded"
  line: 5
  column: 3
```
