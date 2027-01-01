---
formatVersion: 1
suiteId: compile.all-findings
title: "All findings of a validation"
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [diagnostics, validation]
---

# All findings of a validation

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify that one compilation reports every error and warning in [one order](../../../specs/Diagnostics.md#order-of-the-findings), also beside syntax and
import errors, and that it leaves out only what one of these may have caused, under the
[rules for hidden findings](../../../specs/Diagnostics.md#hidden-findings) H1 to H5. Each case of a rule has a finding that is left out and one beside it that is
not. The lists are complete, with the start and end of each finding.

---

## Test: functions of a broken declaration (H1)

A call of a function whose own declaration does not parse is no finding: the repair brings it. A call of any other missing function is one.

### Case description

```yaml
gesBlock: case
id: functions-of-a-broken-declaration
sources:
  - name: functions-of-a-broken-declaration.ges
    program: main
```

### Source code under test

```ges
module m
function broken(_ a be a
on Go(x) {
  emit Out(a: broken(x), b: absent(x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: functions-of-a-broken-declaration.ges, line: 2, column: 21, endLine: 2, endColumn: 23 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: functions-of-a-broken-declaration.ges, line: 4, column: 29, endLine: 4, endColumn: 38 }
```

---

## Test: a misspelled declaration keyword (H1)

The first two names of a broken declaration count as declared, so a misspelled keyword hides the name behind it.

### Case description

```yaml
gesBlock: case
id: misspelled-declaration-keyword
sources:
  - name: misspelled-declaration-keyword.ges
    program: main
```

### Source code under test

```ges
module m
funktion near(_ a) be a
on Go(x) {
  emit Out(a: near(x), b: far(x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: misspelled-declaration-keyword.ges, line: 2, column: 1, endLine: 2, endColumn: 9 }
  - { phase: validate, code: validate.missingCallable, symbol: "far", symbolKind: globalDefinition, sourceName: misspelled-declaration-keyword.ges, line: 4, column: 27, endLine: 4, endColumn: 33 }
```

---

## Test: a misspelled keyword of a constant (H1)

A broken declaration ends only in front of a declaration keyword, so that one may contain a constant with a misspelled keyword. Each `$name` in front of `be` in it
counts as declared, also behind its first two names.

### Case description

```yaml
gesBlock: case
id: misspelled-constant-keyword
sources:
  - name: misspelled-constant-keyword.ges
    program: main
```

### Source code under test

```ges
module m
recrd :Speed as { v: :Number }
konstant $low be 1
on Go {
  emit Out(a: $low, b: $high)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: misspelled-constant-keyword.ges, line: 2, column: 1, endLine: 2, endColumn: 6 }
  - { phase: validate, code: validate.unresolvedConstant, symbol: "high", symbolKind: globalDefinition, sourceName: misspelled-constant-keyword.ges, line: 5, column: 24, endLine: 5, endColumn: 29 }
```

---

## Test: declarations behind an unclosed brace (H1)

An unclosed brace swallows the declarations behind it. Those that stand behind their keywords there count as declared, also for another source.

### Case description

```yaml
gesBlock: case
id: declarations-behind-an-open-brace
sources:
  - name: declarations-behind-an-open-brace-1.ges
    program: main
  - name: declarations-behind-an-open-brace-2.ges
    program: main
```

### Source code under test

```ges
module m
on Go(x) {
  emit Out(a: near(x), b: far(x))
}
on Broken(x) {
  if x { emit Out()
}
function near(_ a) be a
```

### Source code under test

```ges
module m
on More(x) {
  emit Out(a: near(x), b: far(x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.missingCallable, symbol: "far", symbolKind: globalDefinition, sourceName: declarations-behind-an-open-brace-1.ges, line: 3, column: 27, endLine: 3, endColumn: 33 }
  - { phase: parse, code: parse.syntax, sourceName: declarations-behind-an-open-brace-1.ges, line: 8, column: 1, endLine: 8, endColumn: 9 }
  - { phase: parse, code: parse.syntax, sourceName: declarations-behind-an-open-brace-1.ges, line: 8, column: 24, endLine: 8, endColumn: 24 }
  - { phase: validate, code: validate.missingCallable, symbol: "far", symbolKind: globalDefinition, sourceName: declarations-behind-an-open-brace-2.ges, line: 3, column: 27, endLine: 3, endColumn: 33 }
```

---

## Test: a broken declaration only mentions a name (H1)

What a broken declaration merely uses is not declared by it, so the finding about the same name elsewhere stays.

### Case description

```yaml
gesBlock: case
id: mentions-hide-nothing
sources:
  - name: mentions-hide-nothing.ges
    program: main
```

### Source code under test

```ges
module m
function broken(_ a be absent(a)
on Go(x) {
  emit Out(a: absent(x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: mentions-hide-nothing.ges, line: 2, column: 21, endLine: 2, endColumn: 23 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: mentions-hide-nothing.ges, line: 4, column: 15, endLine: 4, endColumn: 24 }
```

---

## Test: types, handle types and constants of broken declarations (H1)

The same holds for the constant, the record type and the handle type of a broken declaration beside others that are missing.

### Case description

```yaml
gesBlock: case
id: types-and-constants-of-broken-declarations
sources:
  - name: types-and-constants-of-broken-declarations.ges
    program: main
```

### Source code under test

```ges
module m
constant $low be +
record :Team as { name: }
handle @Desk of with id :Text
on Go(x) {
  emit Out(a: $low, b: $high)
  emit Out(a: :Team(x), b: :Crew(x))
  emit Out(a: @Desk(x), b: @Chair(x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: types-and-constants-of-broken-declarations.ges, line: 2, column: 18, endLine: 2, endColumn: 19 }
  - { phase: parse, code: parse.syntax, sourceName: types-and-constants-of-broken-declarations.ges, line: 3, column: 25, endLine: 3, endColumn: 26 }
  - { phase: validate, code: validate.unresolvedConstant, symbol: "high", symbolKind: globalDefinition, sourceName: types-and-constants-of-broken-declarations.ges, line: 6, column: 24, endLine: 6, endColumn: 29 }
  - { phase: validate, code: validate.invalidTypeConstructor, symbol: "Crew", symbolKind: type, sourceName: types-and-constants-of-broken-declarations.ges, line: 7, column: 28, endLine: 7, endColumn: 36 }
  - { phase: validate, code: validate.unknownHandleType, symbol: "@Chair", symbolKind: type, sourceName: types-and-constants-of-broken-declarations.ges, line: 8, column: 28, endLine: 8, endColumn: 37 }
```

---

## Test: the arity of a broken overload (H1)

A broken declaration may be the overload that a call needs; for another function the wrong labels are reported.

### Case description

```yaml
gesBlock: case
id: arity-of-a-broken-overload
sources:
  - name: arity-of-a-broken-overload.ges
    program: main
```

### Source code under test

```ges
module m
function near(_ a) be a
function far(_ a) be a
function near(_ a, by b be a
on Go(x) {
  emit Out(a: near(x, by: x), b: far(x, by: x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: arity-of-a-broken-overload.ges, line: 4, column: 23, endLine: 4, endColumn: 24 }
  - { phase: validate, code: validate.wrongFunctionArity, symbol: "far", symbolKind: function, sourceName: arity-of-a-broken-overload.ges, line: 6, column: 34, endLine: 6, endColumn: 47 }
```

---

## Test: variables of a broken statement (H1)

A name in a broken statement may be bound there, so its uses in the same declaration are no findings. Other names and other declarations are judged.

### Case description

```yaml
gesBlock: case
id: variables-of-a-broken-statement
sources:
  - name: variables-of-a-broken-statement.ges
    program: main
```

### Source code under test

```ges
module m
on Go(x) {
  let near be (x
  emit Out(a: near, b: far)
}
on Other(x) {
  emit Out(a: near)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: variables-of-a-broken-statement.ges, line: 4, column: 3, endLine: 4, endColumn: 7 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "near", symbolKind: variable, sourceName: variables-of-a-broken-statement.ges, line: 7, column: 15, endLine: 7, endColumn: 19 }
```

---

## Test: sound declarations beside a syntax error

Every other rule holds in declarations that parse: a duplicate, a cycle, a shadowed name and an unknown unit stand beside the syntax error, in the order of their places.

### Case description

```yaml
gesBlock: case
id: sound-declarations-are-judged
sources:
  - name: sound-declarations-are-judged.ges
    program: main
```

### Source code under test

```ges
module m
record :Pair as { a: :Number, a: :Number }
function loop(_ a) be loop(a)
on Broken(x) { emit }
on Go(x) {
  let x be 1
  emit Out(a: 1 as :Quantity(parsec))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.duplicateVariable, symbol: "a", symbolKind: variable, sourceName: sound-declarations-are-judged.ges, line: 2, column: 31, endLine: 2, endColumn: 41 }
  - { phase: validate, code: validate.cyclicCallGraph, symbol: "loop", symbolKind: function, sourceName: sound-declarations-are-judged.ges, line: 3, column: 1, endLine: 3, endColumn: 30 }
  - { phase: parse, code: parse.syntax, sourceName: sound-declarations-are-judged.ges, line: 4, column: 21, endLine: 4, endColumn: 22 }
  - { phase: validate, code: validate.duplicateVariable, symbol: "x", symbolKind: variable, sourceName: sound-declarations-are-judged.ges, line: 6, column: 3, endLine: 6, endColumn: 13 }
  - { phase: validate, code: validate.invalidTypeConstructor, symbol: "Quantity(parsec)", symbolKind: type, sourceName: sound-declarations-are-judged.ges, line: 7, column: 15, endLine: 7, endColumn: 16 }
```

---

## Test: messages of a broken declaration (H2)

A broken declaration may be the handler of a message it names, so no send of this name is judged; one of another name is. It may also send any message, for example behind a misspelled `emit`, so no handler is judged.

### Case description

```yaml
gesBlock: case
id: messages-of-a-broken-handler
sources:
  - name: messages-of-a-broken-handler.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import inbound Hit from game
import outbound Hit from game
on Lost(a) { }
on Go(a) {
  emit Named(a: a)
  emit Gone(a: a)
}
on Named(a b) { }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: messages-of-a-broken-handler.ges, line: 9, column: 12, endLine: 9, endColumn: 13 }
warnings:
  - { phase: validate, code: validate.undeliverableSend, symbol: "Gone(a)", symbolKind: message, sourceName: messages-of-a-broken-handler.ges, line: 7, column: 8, endLine: 7, endColumn: 18 }
```

---

## Test: messages of a broken statement (H2)

The same holds for a statement that does not parse inside a sound handler.

### Case description

```yaml
gesBlock: case
id: messages-of-a-broken-statement
sources:
  - name: messages-of-a-broken-statement.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import inbound Hit from game
import outbound Hit from game
on Lost(a) { }
on Hit(a) {
  emmit Lost(a: a)
  emit Gone(a: a)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: messages-of-a-broken-statement.ges, line: 6, column: 9, endLine: 6, endColumn: 13 }
warnings:
  - { phase: validate, code: validate.undeliverableSend, symbol: "Gone(a)", symbolKind: message, sourceName: messages-of-a-broken-statement.ges, line: 7, column: 8, endLine: 7, endColumn: 18 }
```

---

## Test: messages beside errors that are no syntax errors

An error of a rule hides no warning: both stand in one list.

### Case description

```yaml
gesBlock: case
id: messages-beside-errors-of-the-validation
sources:
  - name: messages-beside-errors-of-the-validation.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import inbound Hit from game
import outbound Hit from game
on Lost(a) { emit Hit(a: b) }
on Hit(a) { emit Gone(a: $high) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unresolvedVariable, symbol: "b", symbolKind: variable, sourceName: messages-beside-errors-of-the-validation.ges, line: 4, column: 26, endLine: 4, endColumn: 27 }
  - { phase: validate, code: validate.unresolvedConstant, symbol: "high", symbolKind: globalDefinition, sourceName: messages-beside-errors-of-the-validation.ges, line: 5, column: 26, endLine: 5, endColumn: 31 }
warnings:
  - { phase: validate, code: validate.unreachableHandler, symbol: "Lost(a)", symbolKind: handler, sourceName: messages-beside-errors-of-the-validation.ges, line: 4, column: 1, endLine: 4, endColumn: 30 }
  - { phase: validate, code: validate.undeliverableSend, symbol: "Gone(a)", symbolKind: message, sourceName: messages-beside-errors-of-the-validation.ges, line: 5, column: 18, endLine: 5, endColumn: 32 }
```

---

## Test: what depends on the end of a broken declaration (H3)

A broken statement may be the missing decision or the missing `return`. Without one both are reported; the other statements of the broken declarations are judged.

### Case description

```yaml
gesBlock: case
id: the-end-of-a-broken-declaration
sources:
  - name: the-end-of-a-broken-declaration-1.ges
    program: main
  - name: the-end-of-a-broken-declaration-2.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import @Unit
on changeRequest(request) for @Unit {
  let a be absent(1)
  accept (
}
function broken(_ a) {
  let b be absent(a)
  return (
}
function open(_ a) {
  let b be a
}
```

### Source code under test

```ges
module m
on changeRequest(request) for @Unit {
  let a be 1
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: the-end-of-a-broken-declaration-1.ges, line: 4, column: 12, endLine: 4, endColumn: 21 }
  - { phase: parse, code: parse.syntax, sourceName: the-end-of-a-broken-declaration-1.ges, line: 6, column: 1, endLine: 6, endColumn: 2 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: the-end-of-a-broken-declaration-1.ges, line: 8, column: 12, endLine: 8, endColumn: 21 }
  - { phase: parse, code: parse.syntax, sourceName: the-end-of-a-broken-declaration-1.ges, line: 10, column: 1, endLine: 10, endColumn: 2 }
  - { phase: validate, code: validate.duplicateChangeRequestHandler, symbol: "@Unit", symbolKind: type, sourceName: the-end-of-a-broken-declaration-2.ges, line: 2, column: 1, endLine: 4, endColumn: 2 }
  - { phase: validate, code: validate.undecidedChangeRequest, symbol: "changeRequest", symbolKind: handler, sourceName: the-end-of-a-broken-declaration-2.ges, line: 2, column: 1, endLine: 4, endColumn: 2 }
```

---

## Test: a statement behind a broken one (H3)

Whether a statement is reached is judged only where the declaration parses.

### Case description

```yaml
gesBlock: case
id: unreachable-behind-a-broken-statement
sources:
  - name: unreachable-behind-a-broken-statement.ges
    program: main
```

### Source code under test

```ges
module m
function broken(_ a) {
  let c be (
  return 1
  let b be 3
}
function sound(_ a) {
  return 1
  let b be 2
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: unreachable-behind-a-broken-statement.ges, line: 4, column: 10, endLine: 4, endColumn: 11 }
  - { phase: validate, code: validate.unreachableStatement, symbol: "return", symbolKind: variable, sourceName: unreachable-behind-a-broken-statement.ges, line: 9, column: 3, endLine: 9, endColumn: 13 }
```

---

## Test: a failed import of one name (H4)

An import that fails for one type hides the findings that this type is missing. What needs no import is reported.

### Case description

```yaml
gesBlock: case
id: a-failed-import-of-a-name
sources:
  - name: a-failed-import-of-a-name.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import :UnitStates
on Go(x) {
  emit Out(a: :UnitStates(x), b: absent(x), c: $high)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unknownImport, symbol: ":UnitStates", symbolKind: type, sourceName: a-failed-import-of-a-name.ges, line: 2, column: 8, endLine: 2, endColumn: 19 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: a-failed-import-of-a-name.ges, line: 4, column: 34, endLine: 4, endColumn: 43 }
  - { phase: validate, code: validate.unresolvedConstant, symbol: "high", symbolKind: globalDefinition, sourceName: a-failed-import-of-a-name.ges, line: 4, column: 48, endLine: 4, endColumn: 53 }
```

---

## Test: a failed import of a module (H4)

A module that does not exist could have brought any type and extension, so none is reported as missing. What needs no import is.

### Case description

```yaml
gesBlock: case
id: a-failed-import-of-a-module
sources:
  - name: a-failed-import-of-a-module.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import gane
on Go(x) {
  emit Out(a: :Crew(x), b: :nav.near(x), c: absent(x), d: other)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unknownImport, symbol: "gane", symbolKind: globalDefinition, sourceName: a-failed-import-of-a-module.ges, line: 2, column: 8, endLine: 2, endColumn: 12 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: a-failed-import-of-a-module.ges, line: 4, column: 45, endLine: 4, endColumn: 54 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "other", symbolKind: variable, sourceName: a-failed-import-of-a-module.ges, line: 4, column: 59, endLine: 4, endColumn: 64 }
```

---

## Test: a failed import of messages (H4)

A failed inbound import hides only that handlers are unreachable, a failed outbound import only that sends are undeliverable.

### Case description

```yaml
gesBlock: case
id: a-failed-import-of-a-direction
sources:
  - name: a-failed-import-of-a-direction.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import inbound Hit from game
import inbound Hitt from game
import outbound Hit from game
on Lost(a) { }
on Go(a) { emit Gone(a: a) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unknownImport, symbol: "Hitt", symbolKind: message, sourceName: a-failed-import-of-a-direction.ges, line: 3, column: 16, endLine: 3, endColumn: 20 }
warnings:
  - { phase: validate, code: validate.undeliverableSend, symbol: "Gone(a)", symbolKind: message, sourceName: a-failed-import-of-a-direction.ges, line: 6, column: 17, endLine: 6, endColumn: 27 }
```

---

## Test: a failed outbound import (H4)

The other direction: handlers are judged, sends are not.

### Case description

```yaml
gesBlock: case
id: a-failed-outbound-import
sources:
  - name: a-failed-outbound-import.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import inbound Hit from game
import outbound Hit from game
import outbound Hitt from game
on Lost(a) { }
on Go(a) { emit Gone(a: a) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unknownImport, symbol: "Hitt", symbolKind: message, sourceName: a-failed-outbound-import.ges, line: 4, column: 17, endLine: 4, endColumn: 21 }
warnings:
  - { phase: validate, code: validate.unreachableHandler, symbol: "Lost(a)", symbolKind: handler, sourceName: a-failed-outbound-import.ges, line: 5, column: 1, endLine: 5, endColumn: 15 }
  - { phase: validate, code: validate.unreachableHandler, symbol: "Go(a)", symbolKind: handler, sourceName: a-failed-outbound-import.ges, line: 6, column: 1, endLine: 6, endColumn: 29 }
```

---

## Test: failed texts of the host (H4)

The texts of the host come first, `open` before the imports, each in the order of its list, and hide as the import of a source does.

### Case description

```yaml
gesBlock: case
id: failed-texts-of-the-host
sources:
  - name: failed-texts-of-the-host.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: ["@Unit", "gane", ":Crew from game"]
open: ["@Unit", ":Nothing"]
```

### Source code under test

```ges
module m
on Go(x) {
  emit Out(a: :Crew(x), b: absent(x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unknownImport, symbol: ":Nothing", symbolKind: type, sourceName: open, line: 2, column: 1, endLine: 2, endColumn: 9 }
  - { phase: validate, code: validate.unknownImport, symbol: "gane", symbolKind: globalDefinition, sourceName: imports, line: 2, column: 1, endLine: 2, endColumn: 5 }
  - { phase: validate, code: validate.unknownImport, symbol: ":Crew", symbolKind: type, sourceName: imports, line: 3, column: 1, endLine: 3, endColumn: 6 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: failed-texts-of-the-host.ges, line: 3, column: 28, endLine: 3, endColumn: 37 }
```

---

## Test: an unreadable text in `open` (H4)

Nobody knows what the unreadable text opens, so no import of a source is reported as not open; one that does not exist is.

### Case description

```yaml
gesBlock: case
id: an-unreadable-text-in-open
sources:
  - name: an-unreadable-text-in-open.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
open: [":UnitState", "@"]
```

### Source code under test

```ges
module m
import @Unit
import :Crew
on Go(x) {
  emit Out(a: absent(x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: parse, code: parse.syntax, sourceName: open, line: 2, column: 1, endLine: 2, endColumn: 2 }
  - { phase: validate, code: validate.unknownImport, symbol: ":Crew", symbolKind: type, sourceName: an-unreadable-text-in-open.ges, line: 3, column: 8, endLine: 3, endColumn: 13 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: an-unreadable-text-in-open.ges, line: 5, column: 15, endLine: 5, endColumn: 24 }
```

---

## Test: an unresolved value is any value (H5)

The result of a missing function, constant or type may be anything, so nothing is reported about how it is used. Beside it a wrong result of a known value is reported.

### Case description

```yaml
gesBlock: case
id: unresolved-values-are-any-value
sources:
  - name: unresolved-values-are-any-value.ges
    program: main
```

### Source code under test

```ges
module m
record :Row as { a: :Number }
predicate good(_ x) be absent(x)
predicate bad(_ x) be 1
on Go(x) {
  let row be :Crew(x)
  let sound be :Row(a: 1)
  emit Out(a: row.b, b: $high.a, c: sound.b)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: unresolved-values-are-any-value.ges, line: 3, column: 24, endLine: 3, endColumn: 33 }
  - { phase: validate, code: validate.invalidPredicate, symbol: "bad", symbolKind: predicate, sourceName: unresolved-values-are-any-value.ges, line: 4, column: 23, endLine: 4, endColumn: 24 }
  - { phase: validate, code: validate.invalidTypeConstructor, symbol: "Crew", symbolKind: type, sourceName: unresolved-values-are-any-value.ges, line: 6, column: 14, endLine: 6, endColumn: 22 }
  - { phase: validate, code: validate.unresolvedConstant, symbol: "high", symbolKind: globalDefinition, sourceName: unresolved-values-are-any-value.ges, line: 8, column: 25, endLine: 8, endColumn: 30 }
```

---

## Test: a name declared twice

The second declaration is reported once, and calls are judged against the first.

### Case description

```yaml
gesBlock: case
id: duplicates-are-reported-once
sources:
  - name: duplicates-are-reported-once.ges
    program: main
```

### Source code under test

```ges
module m
function near(_ a) be a
function near(_ a) be a
predicate far(_ a) be true
function far(_ a) be a
on Go(x) {
  emit Out(a: near(x), b: near(x, x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.duplicateFunction, symbol: "near", symbolKind: function, sourceName: duplicates-are-reported-once.ges, line: 3, column: 1, endLine: 3, endColumn: 24 }
  - { phase: validate, code: validate.predicateFunctionConflict, symbol: "far", symbolKind: globalDefinition, sourceName: duplicates-are-reported-once.ges, line: 5, column: 1, endLine: 5, endColumn: 23 }
  - { phase: validate, code: validate.wrongFunctionArity, symbol: "near", symbolKind: function, sourceName: duplicates-are-reported-once.ges, line: 7, column: 27, endLine: 7, endColumn: 37 }
```

---

## Test: a module mismatch beside other errors

A second module name is reported with every other finding of its source and of the others.

### Case description

```yaml
gesBlock: case
id: the-module-mismatch-hides-nothing
sources:
  - name: the-module-mismatch-hides-nothing-1.ges
    program: main
  - name: the-module-mismatch-hides-nothing-2.ges
    program: main
```

### Source code under test

```ges
module main
on Go(x) { emit Out(a: absent(x)) }
```

### Source code under test

```ges
module other
on More(x) { emit Out(a: absent(x)) }
on Late { emit }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: the-module-mismatch-hides-nothing-1.ges, line: 2, column: 24, endLine: 2, endColumn: 33 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: "other", symbolKind: globalDefinition, sourceName: the-module-mismatch-hides-nothing-2.ges, line: 1, column: 1, endLine: 3, endColumn: 17 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: the-module-mismatch-hides-nothing-2.ges, line: 2, column: 26, endLine: 2, endColumn: 35 }
  - { phase: parse, code: parse.syntax, sourceName: the-module-mismatch-hides-nothing-2.ges, line: 3, column: 16, endLine: 3, endColumn: 17 }
```

---

## Test: cycles once per group

Each group of routines that call each other is one error, at its earliest declaration, also across sources and beside a syntax error. A routine that only calls into the group is none.

### Case description

```yaml
gesBlock: case
id: cycles-once-per-group
sources:
  - name: cycles-once-per-group-1.ges
    program: main
  - name: cycles-once-per-group-2.ges
    program: main
```

### Source code under test

```ges
module m
function outside(_ a) be second(a)
function first(_ a) be second(a)
function alone(_ a) be alone(a)
```

### Source code under test

```ges
module m
function second(_ a) be third(a)
function third(_ a) be first(a)
on Broken { emit }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.cyclicCallGraph, symbol: "first", symbolKind: function, sourceName: cycles-once-per-group-1.ges, line: 3, column: 1, endLine: 3, endColumn: 33 }
  - { phase: validate, code: validate.cyclicCallGraph, symbol: "alone", symbolKind: function, sourceName: cycles-once-per-group-1.ges, line: 4, column: 1, endLine: 4, endColumn: 32 }
  - { phase: parse, code: parse.syntax, sourceName: cycles-once-per-group-2.ges, line: 4, column: 18, endLine: 4, endColumn: 19 }
```

---

## Test: a declaration that ends in a test

The line break behind `is 2` [ends the test](../../../specs/Language.md#tests-at-the-end-of-a-line), so the range of the declaration ends with the test.

### Case description

```yaml
gesBlock: case
id: declaration-ending-in-a-test
sources:
  - name: declaration-ending-in-a-test.ges
    program: main
```

### Source code under test

```ges
module m
function first(_ a) be first(a) is 2

predicate second(_ a) be second(a) is not 2
on Go { emit Out(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.cyclicCallGraph, symbol: "first", symbolKind: function, sourceName: declaration-ending-in-a-test.ges, line: 2, column: 1, endLine: 2, endColumn: 37 }
  - { phase: validate, code: validate.cyclicCallGraph, symbol: "second", symbolKind: predicate, sourceName: declaration-ending-in-a-test.ges, line: 4, column: 1, endLine: 4, endColumn: 44 }
```

---

## Test: findings at one place

Where several findings start at one place, their codes decide.

### Case description

```yaml
gesBlock: case
id: order-in-one-place
sources:
  - name: order-in-one-place.ges
    program: main
```

### Source code under test

```ges
module m
on changeRequest(request) for @Nobody {
  let a be 1
}
on Go(x) { emit Out(a: x) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undecidedChangeRequest, symbol: "changeRequest", symbolKind: handler, sourceName: order-in-one-place.ges, line: 2, column: 1, endLine: 4, endColumn: 2 }
  - { phase: validate, code: validate.unknownHandleType, symbol: "@Nobody", symbolKind: type, sourceName: order-in-one-place.ges, line: 2, column: 1, endLine: 4, endColumn: 2 }
```

---

## Test: findings of several sources

Source by source in input order, there by place, whatever rule or phase a finding comes from.

### Case description

```yaml
gesBlock: case
id: order-across-sources
sources:
  - name: order-across-sources-1.ges
    program: main
  - name: order-across-sources-2.ges
    program: main
schemas: ["module game\nmessage Hit(a: :Number)\nmessage Gone(a: :Number)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :nav { function near(_ a: :Number) -> :Number }\n"]
imports: []
```

### Source code under test

```ges
module m
import :Crew
on Go(x) { emit Out(a: absent(x)) }
on Late { emit }
function loop(_ a) be loop(a)
```

### Source code under test

```ges
module m
import :Crew
on Next(x) { emit Out(b: other, c: $high) }
function broken( be
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unknownImport, symbol: ":Crew", symbolKind: type, sourceName: order-across-sources-1.ges, line: 2, column: 8, endLine: 2, endColumn: 13 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: order-across-sources-1.ges, line: 3, column: 24, endLine: 3, endColumn: 33 }
  - { phase: parse, code: parse.syntax, sourceName: order-across-sources-1.ges, line: 4, column: 16, endLine: 4, endColumn: 17 }
  - { phase: validate, code: validate.cyclicCallGraph, symbol: "loop", symbolKind: function, sourceName: order-across-sources-1.ges, line: 5, column: 1, endLine: 5, endColumn: 30 }
  - { phase: validate, code: validate.unknownImport, symbol: ":Crew", symbolKind: type, sourceName: order-across-sources-2.ges, line: 2, column: 8, endLine: 2, endColumn: 13 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "other", symbolKind: variable, sourceName: order-across-sources-2.ges, line: 3, column: 26, endLine: 3, endColumn: 31 }
  - { phase: validate, code: validate.unresolvedConstant, symbol: "high", symbolKind: globalDefinition, sourceName: order-across-sources-2.ges, line: 3, column: 36, endLine: 3, endColumn: 41 }
  - { phase: parse, code: parse.syntax, sourceName: order-across-sources-2.ges, line: 4, column: 18, endLine: 4, endColumn: 20 }
```

---

## Test: no limit on the number of findings

A program with more than 100 findings reports all of them; only the search for a closest name ends after the first 100.

### Case description

```yaml
gesBlock: case
id: many-findings
sources:
  - name: many-findings.ges
    program: main
```

### Source code under test

```ges
module m
on Go(x) {
  emit Out(a: v0)
  emit Out(a: v1)
  emit Out(a: v2)
  emit Out(a: v3)
  emit Out(a: v4)
  emit Out(a: v5)
  emit Out(a: v6)
  emit Out(a: v7)
  emit Out(a: v8)
  emit Out(a: v9)
  emit Out(a: v10)
  emit Out(a: v11)
  emit Out(a: v12)
  emit Out(a: v13)
  emit Out(a: v14)
  emit Out(a: v15)
  emit Out(a: v16)
  emit Out(a: v17)
  emit Out(a: v18)
  emit Out(a: v19)
  emit Out(a: v20)
  emit Out(a: v21)
  emit Out(a: v22)
  emit Out(a: v23)
  emit Out(a: v24)
  emit Out(a: v25)
  emit Out(a: v26)
  emit Out(a: v27)
  emit Out(a: v28)
  emit Out(a: v29)
  emit Out(a: v30)
  emit Out(a: v31)
  emit Out(a: v32)
  emit Out(a: v33)
  emit Out(a: v34)
  emit Out(a: v35)
  emit Out(a: v36)
  emit Out(a: v37)
  emit Out(a: v38)
  emit Out(a: v39)
  emit Out(a: v40)
  emit Out(a: v41)
  emit Out(a: v42)
  emit Out(a: v43)
  emit Out(a: v44)
  emit Out(a: v45)
  emit Out(a: v46)
  emit Out(a: v47)
  emit Out(a: v48)
  emit Out(a: v49)
  emit Out(a: v50)
  emit Out(a: v51)
  emit Out(a: v52)
  emit Out(a: v53)
  emit Out(a: v54)
  emit Out(a: v55)
  emit Out(a: v56)
  emit Out(a: v57)
  emit Out(a: v58)
  emit Out(a: v59)
  emit Out(a: v60)
  emit Out(a: v61)
  emit Out(a: v62)
  emit Out(a: v63)
  emit Out(a: v64)
  emit Out(a: v65)
  emit Out(a: v66)
  emit Out(a: v67)
  emit Out(a: v68)
  emit Out(a: v69)
  emit Out(a: v70)
  emit Out(a: v71)
  emit Out(a: v72)
  emit Out(a: v73)
  emit Out(a: v74)
  emit Out(a: v75)
  emit Out(a: v76)
  emit Out(a: v77)
  emit Out(a: v78)
  emit Out(a: v79)
  emit Out(a: v80)
  emit Out(a: v81)
  emit Out(a: v82)
  emit Out(a: v83)
  emit Out(a: v84)
  emit Out(a: v85)
  emit Out(a: v86)
  emit Out(a: v87)
  emit Out(a: v88)
  emit Out(a: v89)
  emit Out(a: v90)
  emit Out(a: v91)
  emit Out(a: v92)
  emit Out(a: v93)
  emit Out(a: v94)
  emit Out(a: v95)
  emit Out(a: v96)
  emit Out(a: v97)
  emit Out(a: v98)
  emit Out(a: v99)
  emit Out(a: v100)
  emit Out(a: v101)
  emit Out(a: v102)
  emit Out(a: v103)
  emit Out(a: v104)
  emit Out(a: v105)
  emit Out(a: v106)
  emit Out(a: v107)
  emit Out(a: v108)
  emit Out(a: v109)
  emit Out(a: v110)
  emit Out(a: v111)
  emit Out(a: v112)
  emit Out(a: v113)
  emit Out(a: v114)
  emit Out(a: v115)
  emit Out(a: v116)
  emit Out(a: v117)
  emit Out(a: v118)
  emit Out(a: v119)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v0", symbolKind: variable, sourceName: many-findings.ges, line: 3, column: 15, endLine: 3, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v1", symbolKind: variable, sourceName: many-findings.ges, line: 4, column: 15, endLine: 4, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v2", symbolKind: variable, sourceName: many-findings.ges, line: 5, column: 15, endLine: 5, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v3", symbolKind: variable, sourceName: many-findings.ges, line: 6, column: 15, endLine: 6, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v4", symbolKind: variable, sourceName: many-findings.ges, line: 7, column: 15, endLine: 7, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v5", symbolKind: variable, sourceName: many-findings.ges, line: 8, column: 15, endLine: 8, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v6", symbolKind: variable, sourceName: many-findings.ges, line: 9, column: 15, endLine: 9, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v7", symbolKind: variable, sourceName: many-findings.ges, line: 10, column: 15, endLine: 10, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v8", symbolKind: variable, sourceName: many-findings.ges, line: 11, column: 15, endLine: 11, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v9", symbolKind: variable, sourceName: many-findings.ges, line: 12, column: 15, endLine: 12, endColumn: 17 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v10", symbolKind: variable, sourceName: many-findings.ges, line: 13, column: 15, endLine: 13, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v11", symbolKind: variable, sourceName: many-findings.ges, line: 14, column: 15, endLine: 14, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v12", symbolKind: variable, sourceName: many-findings.ges, line: 15, column: 15, endLine: 15, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v13", symbolKind: variable, sourceName: many-findings.ges, line: 16, column: 15, endLine: 16, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v14", symbolKind: variable, sourceName: many-findings.ges, line: 17, column: 15, endLine: 17, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v15", symbolKind: variable, sourceName: many-findings.ges, line: 18, column: 15, endLine: 18, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v16", symbolKind: variable, sourceName: many-findings.ges, line: 19, column: 15, endLine: 19, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v17", symbolKind: variable, sourceName: many-findings.ges, line: 20, column: 15, endLine: 20, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v18", symbolKind: variable, sourceName: many-findings.ges, line: 21, column: 15, endLine: 21, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v19", symbolKind: variable, sourceName: many-findings.ges, line: 22, column: 15, endLine: 22, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v20", symbolKind: variable, sourceName: many-findings.ges, line: 23, column: 15, endLine: 23, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v21", symbolKind: variable, sourceName: many-findings.ges, line: 24, column: 15, endLine: 24, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v22", symbolKind: variable, sourceName: many-findings.ges, line: 25, column: 15, endLine: 25, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v23", symbolKind: variable, sourceName: many-findings.ges, line: 26, column: 15, endLine: 26, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v24", symbolKind: variable, sourceName: many-findings.ges, line: 27, column: 15, endLine: 27, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v25", symbolKind: variable, sourceName: many-findings.ges, line: 28, column: 15, endLine: 28, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v26", symbolKind: variable, sourceName: many-findings.ges, line: 29, column: 15, endLine: 29, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v27", symbolKind: variable, sourceName: many-findings.ges, line: 30, column: 15, endLine: 30, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v28", symbolKind: variable, sourceName: many-findings.ges, line: 31, column: 15, endLine: 31, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v29", symbolKind: variable, sourceName: many-findings.ges, line: 32, column: 15, endLine: 32, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v30", symbolKind: variable, sourceName: many-findings.ges, line: 33, column: 15, endLine: 33, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v31", symbolKind: variable, sourceName: many-findings.ges, line: 34, column: 15, endLine: 34, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v32", symbolKind: variable, sourceName: many-findings.ges, line: 35, column: 15, endLine: 35, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v33", symbolKind: variable, sourceName: many-findings.ges, line: 36, column: 15, endLine: 36, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v34", symbolKind: variable, sourceName: many-findings.ges, line: 37, column: 15, endLine: 37, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v35", symbolKind: variable, sourceName: many-findings.ges, line: 38, column: 15, endLine: 38, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v36", symbolKind: variable, sourceName: many-findings.ges, line: 39, column: 15, endLine: 39, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v37", symbolKind: variable, sourceName: many-findings.ges, line: 40, column: 15, endLine: 40, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v38", symbolKind: variable, sourceName: many-findings.ges, line: 41, column: 15, endLine: 41, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v39", symbolKind: variable, sourceName: many-findings.ges, line: 42, column: 15, endLine: 42, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v40", symbolKind: variable, sourceName: many-findings.ges, line: 43, column: 15, endLine: 43, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v41", symbolKind: variable, sourceName: many-findings.ges, line: 44, column: 15, endLine: 44, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v42", symbolKind: variable, sourceName: many-findings.ges, line: 45, column: 15, endLine: 45, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v43", symbolKind: variable, sourceName: many-findings.ges, line: 46, column: 15, endLine: 46, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v44", symbolKind: variable, sourceName: many-findings.ges, line: 47, column: 15, endLine: 47, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v45", symbolKind: variable, sourceName: many-findings.ges, line: 48, column: 15, endLine: 48, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v46", symbolKind: variable, sourceName: many-findings.ges, line: 49, column: 15, endLine: 49, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v47", symbolKind: variable, sourceName: many-findings.ges, line: 50, column: 15, endLine: 50, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v48", symbolKind: variable, sourceName: many-findings.ges, line: 51, column: 15, endLine: 51, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v49", symbolKind: variable, sourceName: many-findings.ges, line: 52, column: 15, endLine: 52, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v50", symbolKind: variable, sourceName: many-findings.ges, line: 53, column: 15, endLine: 53, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v51", symbolKind: variable, sourceName: many-findings.ges, line: 54, column: 15, endLine: 54, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v52", symbolKind: variable, sourceName: many-findings.ges, line: 55, column: 15, endLine: 55, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v53", symbolKind: variable, sourceName: many-findings.ges, line: 56, column: 15, endLine: 56, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v54", symbolKind: variable, sourceName: many-findings.ges, line: 57, column: 15, endLine: 57, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v55", symbolKind: variable, sourceName: many-findings.ges, line: 58, column: 15, endLine: 58, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v56", symbolKind: variable, sourceName: many-findings.ges, line: 59, column: 15, endLine: 59, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v57", symbolKind: variable, sourceName: many-findings.ges, line: 60, column: 15, endLine: 60, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v58", symbolKind: variable, sourceName: many-findings.ges, line: 61, column: 15, endLine: 61, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v59", symbolKind: variable, sourceName: many-findings.ges, line: 62, column: 15, endLine: 62, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v60", symbolKind: variable, sourceName: many-findings.ges, line: 63, column: 15, endLine: 63, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v61", symbolKind: variable, sourceName: many-findings.ges, line: 64, column: 15, endLine: 64, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v62", symbolKind: variable, sourceName: many-findings.ges, line: 65, column: 15, endLine: 65, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v63", symbolKind: variable, sourceName: many-findings.ges, line: 66, column: 15, endLine: 66, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v64", symbolKind: variable, sourceName: many-findings.ges, line: 67, column: 15, endLine: 67, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v65", symbolKind: variable, sourceName: many-findings.ges, line: 68, column: 15, endLine: 68, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v66", symbolKind: variable, sourceName: many-findings.ges, line: 69, column: 15, endLine: 69, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v67", symbolKind: variable, sourceName: many-findings.ges, line: 70, column: 15, endLine: 70, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v68", symbolKind: variable, sourceName: many-findings.ges, line: 71, column: 15, endLine: 71, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v69", symbolKind: variable, sourceName: many-findings.ges, line: 72, column: 15, endLine: 72, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v70", symbolKind: variable, sourceName: many-findings.ges, line: 73, column: 15, endLine: 73, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v71", symbolKind: variable, sourceName: many-findings.ges, line: 74, column: 15, endLine: 74, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v72", symbolKind: variable, sourceName: many-findings.ges, line: 75, column: 15, endLine: 75, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v73", symbolKind: variable, sourceName: many-findings.ges, line: 76, column: 15, endLine: 76, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v74", symbolKind: variable, sourceName: many-findings.ges, line: 77, column: 15, endLine: 77, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v75", symbolKind: variable, sourceName: many-findings.ges, line: 78, column: 15, endLine: 78, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v76", symbolKind: variable, sourceName: many-findings.ges, line: 79, column: 15, endLine: 79, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v77", symbolKind: variable, sourceName: many-findings.ges, line: 80, column: 15, endLine: 80, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v78", symbolKind: variable, sourceName: many-findings.ges, line: 81, column: 15, endLine: 81, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v79", symbolKind: variable, sourceName: many-findings.ges, line: 82, column: 15, endLine: 82, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v80", symbolKind: variable, sourceName: many-findings.ges, line: 83, column: 15, endLine: 83, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v81", symbolKind: variable, sourceName: many-findings.ges, line: 84, column: 15, endLine: 84, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v82", symbolKind: variable, sourceName: many-findings.ges, line: 85, column: 15, endLine: 85, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v83", symbolKind: variable, sourceName: many-findings.ges, line: 86, column: 15, endLine: 86, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v84", symbolKind: variable, sourceName: many-findings.ges, line: 87, column: 15, endLine: 87, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v85", symbolKind: variable, sourceName: many-findings.ges, line: 88, column: 15, endLine: 88, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v86", symbolKind: variable, sourceName: many-findings.ges, line: 89, column: 15, endLine: 89, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v87", symbolKind: variable, sourceName: many-findings.ges, line: 90, column: 15, endLine: 90, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v88", symbolKind: variable, sourceName: many-findings.ges, line: 91, column: 15, endLine: 91, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v89", symbolKind: variable, sourceName: many-findings.ges, line: 92, column: 15, endLine: 92, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v90", symbolKind: variable, sourceName: many-findings.ges, line: 93, column: 15, endLine: 93, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v91", symbolKind: variable, sourceName: many-findings.ges, line: 94, column: 15, endLine: 94, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v92", symbolKind: variable, sourceName: many-findings.ges, line: 95, column: 15, endLine: 95, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v93", symbolKind: variable, sourceName: many-findings.ges, line: 96, column: 15, endLine: 96, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v94", symbolKind: variable, sourceName: many-findings.ges, line: 97, column: 15, endLine: 97, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v95", symbolKind: variable, sourceName: many-findings.ges, line: 98, column: 15, endLine: 98, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v96", symbolKind: variable, sourceName: many-findings.ges, line: 99, column: 15, endLine: 99, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v97", symbolKind: variable, sourceName: many-findings.ges, line: 100, column: 15, endLine: 100, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v98", symbolKind: variable, sourceName: many-findings.ges, line: 101, column: 15, endLine: 101, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v99", symbolKind: variable, sourceName: many-findings.ges, line: 102, column: 15, endLine: 102, endColumn: 18 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v100", symbolKind: variable, sourceName: many-findings.ges, line: 103, column: 15, endLine: 103, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v101", symbolKind: variable, sourceName: many-findings.ges, line: 104, column: 15, endLine: 104, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v102", symbolKind: variable, sourceName: many-findings.ges, line: 105, column: 15, endLine: 105, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v103", symbolKind: variable, sourceName: many-findings.ges, line: 106, column: 15, endLine: 106, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v104", symbolKind: variable, sourceName: many-findings.ges, line: 107, column: 15, endLine: 107, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v105", symbolKind: variable, sourceName: many-findings.ges, line: 108, column: 15, endLine: 108, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v106", symbolKind: variable, sourceName: many-findings.ges, line: 109, column: 15, endLine: 109, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v107", symbolKind: variable, sourceName: many-findings.ges, line: 110, column: 15, endLine: 110, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v108", symbolKind: variable, sourceName: many-findings.ges, line: 111, column: 15, endLine: 111, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v109", symbolKind: variable, sourceName: many-findings.ges, line: 112, column: 15, endLine: 112, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v110", symbolKind: variable, sourceName: many-findings.ges, line: 113, column: 15, endLine: 113, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v111", symbolKind: variable, sourceName: many-findings.ges, line: 114, column: 15, endLine: 114, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v112", symbolKind: variable, sourceName: many-findings.ges, line: 115, column: 15, endLine: 115, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v113", symbolKind: variable, sourceName: many-findings.ges, line: 116, column: 15, endLine: 116, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v114", symbolKind: variable, sourceName: many-findings.ges, line: 117, column: 15, endLine: 117, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v115", symbolKind: variable, sourceName: many-findings.ges, line: 118, column: 15, endLine: 118, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v116", symbolKind: variable, sourceName: many-findings.ges, line: 119, column: 15, endLine: 119, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v117", symbolKind: variable, sourceName: many-findings.ges, line: 120, column: 15, endLine: 120, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v118", symbolKind: variable, sourceName: many-findings.ges, line: 121, column: 15, endLine: 121, endColumn: 19 }
  - { phase: validate, code: validate.unresolvedVariable, symbol: "v119", symbolKind: variable, sourceName: many-findings.ges, line: 122, column: 15, endLine: 122, endColumn: 19 }
```

---

## Test: numbers beyond a limit of one statement

A count that no instruction holds is an error of the validation at its literal, beside every other finding.

### Case description

```yaml
gesBlock: case
id: limits-of-one-statement
sources:
  - name: limits-of-one-statement.ges
    program: main
```

### Source code under test

```ges
module m
on Go(x) {
  emit Out(a: roll dice 40000d6)
  emit Out(a: roll dice 2d40000)
  emit Out(a: x[:choose 40000])
  emit Out(a: absent(x))
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.numericLimitExceeded, symbol: "dice count", sourceName: limits-of-one-statement.ges, line: 3, column: 20, endLine: 3, endColumn: 32 }
  - { phase: validate, code: validate.numericLimitExceeded, symbol: "dice side count", sourceName: limits-of-one-statement.ges, line: 4, column: 20, endLine: 4, endColumn: 32 }
  - { phase: validate, code: validate.numericLimitExceeded, symbol: "choose count", sourceName: limits-of-one-statement.ges, line: 5, column: 17, endLine: 5, endColumn: 30 }
  - { phase: validate, code: validate.missingCallable, symbol: "absent", symbolKind: globalDefinition, sourceName: limits-of-one-statement.ges, line: 6, column: 15, endLine: 6, endColumn: 24 }
```
