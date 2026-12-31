---
formatVersion: 1
suiteId: "compile.diagnostic-collection"
title: "CompileDiagnosticCollection"
categories: [conformance]
---

# CompileDiagnosticCollection

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies that compilation reports every error of the sources in one order: source by source, by position. Parsing recovers after a syntax error, and the rules of the validation hold beside it; [all-findings](all-findings.md) verifies what a syntax error hides. Syntax errors are checked with their positions; most errors of the validation are checked by phase and code.

---

## Test: parse recovers at declarations and statements

A syntax error inside a handler resumes at the next statement, and an error at declaration level resumes at the next declaration keyword.

### Case description

```yaml
gesBlock: case
id: parse-recovers-at-declarations-and-statements
kind: compileError
level: scenario
sources:
  - name: "parse-recovers-at-declarations-and-statements.ges"
    program: main
```

### Source code under test

```ges
module m
on Start {
  let a be (
  let b be 1 +
}
on Stop {
  emit X(
}
function f_x() be 1
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 4
    column: 3
  - phase: "parse"
    code: "parse.syntax"
    line: 8
    column: 1
  - phase: "parse"
    code: "parse.syntax"
    line: 9
    column: 10
```

---

## Test: parse recovers inside nested blocks

An error in a nested block resumes inside that block; a later error in the enclosing block is still reported.

### Case description

```yaml
gesBlock: case
id: parse-recovers-inside-nested-blocks
kind: compileError
level: scenario
sources:
  - name: "parse-recovers-inside-nested-blocks.ges"
    program: main
```

### Source code under test

```ges
module m
on A {
  if true {
    let a be (
    let b be 1
  }
  let c be *
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 5
    column: 5
  - phase: "parse"
    code: "parse.syntax"
    line: 7
    column: 12
```

---

## Test: parse reports unclosed block at end of input

An unclosed handler block reports the missing brace and the failed closing at the end of input.

### Case description

```yaml
gesBlock: case
id: parse-reports-unclosed-block-at-end-of-input
kind: compileError
level: scenario
sources:
  - name: "parse-reports-unclosed-block-at-end-of-input.ges"
    program: main
```

### Source code under test

```ges
module m
on A {
  let a be 1
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 3
    column: 13
  - phase: "parse"
    code: "parse.syntax"
    line: 3
    column: 13
```

---

## Test: parse recovers at semicolons

Statements separated by semicolons resume at the next semicolon.

### Case description

```yaml
gesBlock: case
id: parse-recovers-at-semicolons
kind: compileError
level: scenario
sources:
  - name: "parse-recovers-at-semicolons.ges"
    program: main
```

### Source code under test

```ges
module m
on A { let a be ( ; let b be ] ; let c be 3 }
on B { emit }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 2
    column: 19
  - phase: "parse"
    code: "parse.syntax"
    line: 2
    column: 30
  - phase: "parse"
    code: "parse.syntax"
    line: 3
    column: 13
```

---

## Test: parse skips illegal declaration tokens

Illegal tokens between declarations are each reported once and skipped.

### Case description

```yaml
gesBlock: case
id: parse-skips-illegal-declaration-tokens
kind: compileError
level: scenario
sources:
  - name: "parse-skips-illegal-declaration-tokens.ges"
    program: main
```

### Source code under test

```ges
module m
§
on A {}
@@
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 2
    column: 1
  - phase: "parse"
    code: "parse.syntax"
    line: 4
    column: 1
```

---

## Test: parse rejects a late module declaration

A module declaration after another declaration is a syntax error at its keyword, and parsing ends normally instead of resuming at the same keyword again.

### Case description

```yaml
gesBlock: case
id: parse-rejects-late-module-declaration
kind: compileError
level: scenario
sources:
  - name: "parse-rejects-late-module-declaration.ges"
    program: main
```

### Source code under test

```ges
on Main {}
module late
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 2
    column: 1
```

---

## Test: parse rejects a repeated module declaration

A second module declaration is a syntax error at its keyword; parsing resumes at the next declaration.

### Case description

```yaml
gesBlock: case
id: parse-rejects-repeated-module-declaration
kind: compileError
level: scenario
sources:
  - name: "parse-rejects-repeated-module-declaration.ges"
    program: main
```

### Source code under test

```ges
module first
module second
on Main {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 2
    column: 1
```

---

## Test: parse keeps syntax errors before a nesting limit

The nesting limit ends parsing, but the syntax errors found earlier in the same source are still reported before it.

### Case description

```yaml
gesBlock: case
id: parse-keeps-syntax-errors-before-nesting-limit
kind: compileError
level: scenario
sources:
  - name: "parse-keeps-syntax-errors-before-nesting-limit.ges"
    program: main
```

### Source code under test

```ges
on A {
  let a be (
}
on B {
  let b be ((((((((((((((((((((((((((((((((((((((((1))))))))))))))))))))))))))))))))))))))))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 3
    column: 1
  - phase: "parse"
    code: "parse.sourceNestingExceeded"
    line: 5
    column: 44
```

---

## Test: parse recovers in send statements

Malformed sends report each statement and parsing continues with the next handler.

### Case description

```yaml
gesBlock: case
id: parse-recovers-in-send-statements
kind: compileError
level: scenario
sources:
  - name: "parse-recovers-in-send-statements.ges"
    program: main
```

### Source code under test

```ges
module m
on A {
  emit B(x: 1,, y: 2)
  publish C(
}
on D {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 3
    column: 15
  - phase: "parse"
    code: "parse.syntax"
    line: 5
    column: 1
```

---

## Test: parse reports every failing source

Every source reports its syntax errors, in source order. A nesting limit ends the parsing of its own source only. The unknown name of the third source is reported beside them; the call of `lost`, which the second source would declare, is not.

### Case description

```yaml
gesBlock: case
id: parse-reports-every-failing-source
kind: compileError
level: scenario
sources:
  - name: "parse-reports-every-failing-source-first.ges"
    program: main
  - name: "parse-reports-every-failing-source-second.ges"
    program: main
  - name: "parse-reports-every-failing-source-third.ges"
    program: main
  - name: "parse-reports-every-failing-source-fourth.ges"
    program: main
```

### Source code under test

```ges
module m
on A { let a be ( }
on B { let b be ] }
```

### Source code under test

```ges
module m
on C { let c be ) }
function lost(x be x
on D { let d be ((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((1)))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))) }
on E { let e be ) }
```

### Source code under test

```ges
module m
on F { let f be unknown + lost(1) }
```

### Source code under test

```ges
on G { let g be ( }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "parse-reports-every-failing-source-first.ges", "line": 2, "column": 19}
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "parse-reports-every-failing-source-first.ges", "line": 3, "column": 17}
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "parse-reports-every-failing-source-second.ges", "line": 2, "column": 17}
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "parse-reports-every-failing-source-second.ges", "line": 3, "column": 17}
  - {"phase": "parse", "code": "parse.sourceNestingExceeded", "sourceName": "parse-reports-every-failing-source-second.ges", "line": 4, "column": 49}
  - { phase: "validate", code: "validate.unresolvedVariable", symbol: "unknown", sourceName: "parse-reports-every-failing-source-third.ges", line: 2, column: 17 }
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "parse-reports-every-failing-source-fourth.ges", "line": 1, "column": 19}
```

---

## Test: validate collects declaration and body errors

A predicate/function conflict, a non-boolean predicate result and a repeated binding are all reported, in the order of their places.

### Case description

```yaml
gesBlock: case
id: validate-collects-declaration-and-body-errors
kind: compileError
level: scenario
sources:
  - name: "validate-collects-declaration-and-body-errors.ges"
    program: main
```

### Source code under test

```ges
module m
on Start {
  let a be 1
  let a be 2
}
predicate p(_ v) be v
function p(_ v) be v
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateVariable"
  - phase: "validate"
    code: "validate.invalidPredicate"
  - phase: "validate"
    code: "validate.predicateFunctionConflict"
```

---

## Test: validate collects parameter errors

Repeated parameters of a function and a handler and an unknown parameter type are all reported.

### Case description

```yaml
gesBlock: case
id: validate-collects-parameter-errors
kind: compileError
level: scenario
sources:
  - name: "validate-collects-parameter-errors.ges"
    program: main
```

### Source code under test

```ges
module m
function f(a, a) be 1
on A(b, b) {}
on B(c as :Nope) {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateDefinitionParameter"
  - phase: "validate"
    code: "validate.duplicateHandlerParameter"
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
```

---

## Test: validate collects shadowing

Every shadowing binding of a handler is reported.

### Case description

```yaml
gesBlock: case
id: validate-collects-shadowing
kind: compileError
level: scenario
sources:
  - name: "validate-collects-shadowing.ges"
    program: main
```

### Source code under test

```ges
module m
on A {
  let x be 1
  if true {
    let x be 2
  }
  for x in [1] {}
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.shadowedVariable"
  - phase: "validate"
    code: "validate.shadowedVariable"
```

---

## Test: validate collects predicate results

Each predicate with a non-boolean result is reported.

### Case description

```yaml
gesBlock: case
id: validate-collects-predicate-results
kind: compileError
level: scenario
sources:
  - name: "validate-collects-predicate-results.ges"
    program: main
```

### Source code under test

```ges
module m
predicate p() be 1
predicate r() be "t"
on A {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.invalidPredicate"
  - phase: "validate"
    code: "validate.invalidPredicate"
```

---

## Test: validate collects system endpoint errors

Each malformed system endpoint is reported.

### Case description

```yaml
gesBlock: case
id: validate-collects-system-endpoint-errors
kind: compileError
level: scenario
sources:
  - name: "validate-collects-system-endpoint-errors.ges"
    program: main
```

### Source code under test

```ges
module m
on undeliverable {}
on initialization(x) {}
on A {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.invalidMessageCase"
  - phase: "validate"
    code: "validate.invalidMessageCase"
```

---

## Test: validate reports duplicates and conflicts by position

A repeated function signature and a predicate/function name conflict are reported in the order of their places.

### Case description

```yaml
gesBlock: case
id: validate-reports-duplicates-before-conflicts
kind: compileError
level: scenario
sources:
  - name: "validate-reports-duplicates-before-conflicts.ges"
    program: main
```

### Source code under test

```ges
module m
function f(_ a) be 1
function f(_ b) be 2
predicate f(_ c) be true
on A {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.predicateFunctionConflict"
  - phase: "validate"
    code: "validate.duplicateFunction"
```

---

## Test: validate collects repeated bindings

Every repeated binding in every handler is reported.

### Case description

```yaml
gesBlock: case
id: validate-collects-repeated-bindings
kind: compileError
level: scenario
sources:
  - name: "validate-collects-repeated-bindings.ges"
    program: main
```

### Source code under test

```ges
module m
on A { let a be 1; let a be 2; let a be 3 }
on B { let b be 1; let b be 2 }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateVariable"
  - phase: "validate"
    code: "validate.duplicateVariable"
  - phase: "validate"
    code: "validate.duplicateVariable"
```

---

## Test: validate collects call errors

Wrong arities and missing callables are reported in source order, a labeled call to an unknown name among them.

### Case description

```yaml
gesBlock: case
id: validate-collects-call-errors
kind: compileError
level: scenario
sources:
  - name: "validate-collects-call-errors.ges"
    program: main
```

### Source code under test

```ges
module m
function f(_ a) be a
on A {
  let x be f(1, 2)
  let y be f(b: 1)
  let z be h(1)
  let w be h(c: 1)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.wrongFunctionArity"
  - phase: "validate"
    code: "validate.wrongFunctionArity"
  - phase: "validate"
    code: "validate.missingCallable"
  - phase: "validate"
    code: "validate.missingCallable"
```

---

## Test: validate reports each repeated argument once

Each repeated message argument label is reported once.

### Case description

```yaml
gesBlock: case
id: validate-reports-each-repeated-argument-once
kind: compileError
level: scenario
sources:
  - name: "validate-reports-each-repeated-argument-once.ges"
    program: main
```

### Source code under test

```ges
module m
on A {
  emit B(x: 1, x: 2, x: 3, y: 1, y: 2)
  emit C(a: 1, a: 2)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicatePublishArgument"
  - phase: "validate"
    code: "validate.duplicatePublishArgument"
  - phase: "validate"
    code: "validate.duplicatePublishArgument"
```

---

## Test: validate collects vector constructor errors

Every invalid vector or point constructor is reported.

### Case description

```yaml
gesBlock: case
id: validate-collects-vector-constructor-errors
kind: compileError
level: scenario
sources:
  - name: "validate-collects-vector-constructor-errors.ges"
    program: main
```

### Source code under test

```ges
module m
on A {
  let v be :Vector(z: 1, x: 2)
  let w be :Vector(x: 1, 2)
  let p be :Point(1, 2, 3, 4)
  let q be :Vector(q: 1)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
```

---

## Test: validate checks the operands of geometric functions

The operands of `normalize`, `dot`, `cross`, `distance`, `hypot`, `atan2` and `length squared` are checked like any other
expression.

### Case description

```yaml
gesBlock: case
id: validate-checks-the-operands-of-geometric-functions
kind: compileError
level: scenario
sources:
  - name: "validate-checks-the-operands-of-geometric-functions.ges"
    program: main
```

### Source code under test

```ges
module m
on A(v) {
  let a be normalize(:Vector(1, 2, 3, q: 4))
  let b be dot(:Vector(1, y: 2), v)
  let c be cross(:Point(1, 2, 3, 4), v)
  let d be distance(v, :Unknown(1, 2))
  let h be hypot(missing(1), 2)
  let f be atan2(1, :Vector(q: 1))
  let g be length squared(:Vector(z: 1, x: 2))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    line: 3
    column: 22
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    line: 4
    column: 16
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    line: 5
    column: 18
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    line: 6
    column: 24
  - phase: "validate"
    code: "validate.missingCallable"
    line: 7
    column: 18
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    line: 8
    column: 21
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
    line: 9
    column: 27
```

---

## Test: validate collects handler endpoint errors

Initialization and undeliverable endpoint violations are each reported.

### Case description

```yaml
gesBlock: case
id: validate-collects-handler-endpoint-errors
kind: compileError
level: scenario
sources:
  - name: "validate-collects-handler-endpoint-errors.ges"
    program: main
```

### Source code under test

```ges
module m
on initialization(x) {}
on initialization matching #t {}
on undeliverable {}
on B as m {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.invalidMessageCase"
  - phase: "validate"
    code: "validate.invalidMessageCase"
  - phase: "validate"
    code: "validate.invalidMessageCase"
```

---

## Test: validate collects repeated constants and types

Every repeated constant and record type is reported, constants first.

### Case description

```yaml
gesBlock: case
id: validate-collects-repeated-constants-and-types
kind: compileError
level: scenario
sources:
  - name: "validate-collects-repeated-constants-and-types.ges"
    program: main
```

### Source code under test

```ges
module m
constant $a be 1
constant $b be 2
constant $a be 3
constant $b be 4
record :X as { a: :Number }
record :X as { b: :Number }
record :X as { c: :Number }
on A {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateConstant"
  - phase: "validate"
    code: "validate.duplicateConstant"
  - phase: "validate"
    code: "validate.duplicateType"
  - phase: "validate"
    code: "validate.duplicateType"
```

---

## Test: validate rejects records named after built-in types

A record cannot take the name of a built-in type such as `:Tag`, `:Number` or `:List`.

### Case description

```yaml
gesBlock: case
id: validate-rejects-built-in-record-names
kind: compileError
level: scenario
sources:
  - name: "validate-rejects-built-in-record-names.ges"
    program: main
```

### Source code under test

```ges
module m
record :Tag as { size: :Number }
record :Number as { a: :Number }
record :List as { a: :Number }
on A {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateType"
  - phase: "validate"
    code: "validate.duplicateType"
  - phase: "validate"
    code: "validate.duplicateType"
```

---

## Test: validate orders program wide declarations

Repeated predicates, repeated functions and name conflicts are reported in the order of their places.

### Case description

```yaml
gesBlock: case
id: validate-orders-program-wide-declarations
kind: compileError
level: scenario
sources:
  - name: "validate-orders-program-wide-declarations.ges"
    program: main
```

### Source code under test

```ges
module m
predicate p() be true
predicate p() be false
function q() be 1
function q() be 2
function p(_ x) be 1
predicate q(_ y) be true
on A {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicatePredicate"
  - phase: "validate"
    code: "validate.predicateFunctionConflict"
  - phase: "validate"
    code: "validate.duplicateFunction"
  - phase: "validate"
    code: "validate.predicateFunctionConflict"
```

---

## Test: validate collects binding errors in conditions and loops

Repeated if-let bindings, a shadowing then-branch binding and repeated loop bindings are all reported.

### Case description

```yaml
gesBlock: case
id: validate-collects-binding-errors-in-conditions-and-loops
kind: compileError
level: scenario
sources:
  - name: "validate-collects-binding-errors-in-conditions-and-loops.ges"
    program: main
```

### Source code under test

```ges
module m
on A {
  if let a be 1; let a be 2 { let b be 1 }
  if let c be 1 { let c be 2 }
  for x, x in [[1, 2]] {}
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateVariable"
  - phase: "validate"
    code: "validate.duplicateVariable"
  - phase: "validate"
    code: "validate.duplicateVariable"
```

---

## Test: validate collects repeated parameters and types

Each repeated parameter name is reported once per declaration, among the unknown parameter types; at one place the code decides.

### Case description

```yaml
gesBlock: case
id: validate-collects-repeated-parameters-and-types
kind: compileError
level: scenario
sources:
  - name: "validate-collects-repeated-parameters-and-types.ges"
    program: main
```

### Source code under test

```ges
module m
function f(a, a, b, b) be 1
predicate g(c as :Nope, c as :Nope2) be true
on H(d, d, d) {}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateDefinitionParameter"
  - phase: "validate"
    code: "validate.duplicateDefinitionParameter"
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
  - phase: "validate"
    code: "validate.duplicateDefinitionParameter"
  - phase: "validate"
    code: "validate.invalidTypeConstructor"
  - phase: "validate"
    code: "validate.duplicateHandlerParameter"
```

---

## Test: validate collects across sources

The repeated binding of the second source and its program-wide duplicates stand in one list, by position.

### Case description

```yaml
gesBlock: case
id: validate-collects-across-sources
kind: compileError
level: scenario
sources:
  - name: "validate-collects-across-sources-first.ges"
    program: main
  - name: "validate-collects-across-sources-second.ges"
    program: main
```

### Source code under test

```ges
module m
function f() be 1
constant $a be 1
```

### Source code under test

```ges
module m
function f() be 2
constant $a be 2
on A { let x be 1; let x be 2 }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateFunction"
  - phase: "validate"
    code: "validate.duplicateConstant"
  - phase: "validate"
    code: "validate.duplicateVariable"
```

---

## Test: validate scopes an unbraced loop body

A single-statement loop body has its own scope, as a braced one does, so a binding there shadows the loop binding.

### Case description

```yaml
gesBlock: case
id: validate-scopes-unbraced-loop-body
kind: compileError
level: scenario
sources:
  - name: "validate-scopes-unbraced-loop-body.ges"
    program: main
```

### Source code under test

```ges
module m
on Start(items) {
  for x in items
    let x be 1
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.shadowedVariable"
    line: 4
    column: 5
```

---

## Test: validate keeps unbraced random bindings local

A binding in a single-statement `random with` body stays in that body; only the repeated binding of the handler is reported.

### Case description

```yaml
gesBlock: case
id: validate-keeps-unbraced-random-bindings-local
kind: compileError
level: scenario
sources:
  - name: "validate-keeps-unbraced-random-bindings-local.ges"
    program: main
```

### Source code under test

```ges
module m
on Start {
  random with 1
    let y be 1
  let y be 2
  let z be 1
  let z be 2
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateVariable"
    line: 7
    column: 3
```

---

## Test: validate binds nothing for selectors without a binding

`:sum` and `:average` without a binding name no binding, so an enclosing `value` is not shadowed.

### Case description

```yaml
gesBlock: case
id: validate-binds-nothing-for-selectors-without-binding
kind: compileError
level: scenario
sources:
  - name: "validate-binds-nothing-for-selectors-without-binding.ges"
    program: main
```

### Source code under test

```ges
module m
on Start(value, items) {
  let s be items[:sum]
  let s be items[:average]
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateVariable"
    line: 4
    column: 3
```

---

## Test: validate reports a repeated handler data form parameter at the parameter

A repeated parameter of a `:Handler` data form is reported at its second occurrence.

### Case description

```yaml
gesBlock: case
id: validate-reports-handler-data-form-parameter
kind: compileError
level: scenario
sources:
  - name: "validate-reports-handler-data-form-parameter.ges"
    program: main
```

### Source code under test

```ges
module m
on Start {
  let h be :Handler(Msg(x, x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.duplicateHandlerParameter"
    line: 3
    column: 28
```

---

## Test: parse rejects a kind after pair

Only the counts from three take `of a kind`; `pair of` takes a face, so `a kind` is no face.

### Case description

```yaml
gesBlock: case
id: parse-rejects-kind-after-pair
kind: compileError
level: scenario
sources:
  - name: "parse-rejects-kind-after-pair.ges"
    program: main
```

### Source code under test

```ges
module m
on Start {
  let v be [1][:has pair of a kind]
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 3
    column: 31
```

---

## Test: validate checks a pair face

The face after `pair of` is an expression, also when it starts with a name such as `a`.

### Case description

```yaml
gesBlock: case
id: validate-checks-pair-face
kind: compileError
level: scenario
sources:
  - name: "validate-checks-pair-face.ges"
    program: main
```

### Source code under test

```ges
module m
on Start(a) {
  let v be [1][:has pair of a[:filter a where true]]
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "validate"
    code: "validate.shadowedVariable"
    line: 3
    column: 31
```

---

## Test: parse leaves the token after a missing dice pattern unread

A selector that expects a dice pattern does not consume the unexpected token, so a closing brace there still ends the handler and recovery resumes after it.

### Case description

```yaml
gesBlock: case
id: parse-leaves-token-after-missing-dice-pattern-unread
kind: compileError
level: scenario
sources:
  - name: "parse-leaves-token-after-missing-dice-pattern-unread.ges"
    program: main
```

### Source code under test

```ges
on Start {
  emit Done(first: [1, 2][:take } 2])
first
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: "parse"
    code: "parse.syntax"
    line: 2
    column: 33
  - phase: "parse"
    code: "parse.syntax"
    line: 2
    column: 35
```
