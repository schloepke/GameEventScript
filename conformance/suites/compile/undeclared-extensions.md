---
formatVersion: 1
suiteId: compile.undeclared-extensions
title: "Undeclared extension calls"
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [imports, schemas, extensions, diagnostics]
---

# Undeclared extension calls

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify that every extension call needs an imported declaration ([undeclared extensions](../../../specs/Language.md#undeclared-extensions)): `validate.undeclaredExtension`
for each call without one, with or without imports, wherever it stands and in the order of the other validation errors. `engine.damage` declares messages, a handle type and extensions,
`engine.secret` one extension.

---

## Test: an extension call no declaration has

A call needs a declaration with its namespace, name and argument labels. Predicates tested with `is` and calls in inline assembly count, and it makes no difference whether a name is declared as a
function or a predicate.

### Case description

```yaml
gesBlock: case
id: undeclared-extension
sources:
  - name: undeclared-extension.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import :navigation.core from engine.damage
on Go(a, b) {
  let one be :navigation.core.distance(a, to: b)
  let two be a is :navigation.core.near
  let three be :navigation.core.near(a)
  let four be :navigation.core.distance(a, b)
  let five be :navigation.core.distance of a
  let six be a is :navigation.core.far
  let seven be :navigation.radio.volume()
  let eight be :other.distance(a, to: b)
  let nine be :secret.peek
  asm {
    let result
    CallExternal result, :navigation.core.nope(a)
  }
  emit Out(a: [one, two, three, four, five, six, seven, eight, nine, result])
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.core.distance(_,_)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 7
    column: 15
    endLine: 7
    endColumn: 46
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.core.distance(_)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 8
    column: 15
    endLine: 8
    endColumn: 45
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.core.far(_)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 9
    column: 14
    endLine: 9
    endColumn: 39
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.radio.volume()"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 10
    column: 16
    endLine: 10
    endColumn: 42
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "other.distance(_,to)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 11
    column: 16
    endLine: 11
    endColumn: 41
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "secret.peek()"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 12
    column: 15
    endLine: 12
    endColumn: 27
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.core.nope(_)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 15
    column: 26
    endLine: 15
    endColumn: 50
```

---

## Test: declared calls compile

Functions and predicates are called or tested with `is` alike, by name, in any source of the program and in inline assembly.

### Case description

```yaml
gesBlock: case
id: declared
kind: bytecode
sources:
  - name: declared-1.ges
    program: main
  - name: declared-2.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import engine.damage
on Go(a, b) {
  asm {
    let result
    CallExternal result, :navigation.core.distance(a, to: b)
  }
  emit Out(a: [:navigation.core.near(a), a is :navigation.core.near, a is not :navigation.core.near, :navigation.radio.volume, result])
}
```

```ges
module main
on Out(a) { emit Volume(a: :navigation.radio.volume()) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["CallExternal"]
warnings: []
```

---

## Test: schemas alone declare nothing

The set has the declaration, but no source and no host imports it.

### Case description

```yaml
gesBlock: case
id: not-imported
sources:
  - name: not-imported.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Go(a, b) { emit Out(a: :navigation.core.distance(a, to: b), b: a is :navigation.core.near) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "navigation.core.distance(_,to)", sourceName: not-imported.ges, line: 2, column: 27 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "navigation.core.near(_)", sourceName: not-imported.ges, line: 2, column: 67 }
```

---

## Test: a compilation without schemas

Nothing is imported and no set is given. Calls, tests with `is` and inline assembly are errors alike, also in functions, record fields and selectors.

### Case description

```yaml
gesBlock: case
id: no-schemas
sources:
  - name: no-schemas.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
function far(_ a) be :other.nope(a)
predicate near(_ a) be a is :other.near
record :Held as { value: :Number default :other.zero() }
on Go(a) {
  if a is not :other.near { emit Near() }
  asm {
    let result
    CallExternal result, :other.nope(a)
  }
  emit Out(a: a[:map each by :other.each(each)], b: result)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.nope(_)", sourceName: no-schemas.ges, line: 2, column: 22 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.near(_)", sourceName: no-schemas.ges, line: 3, column: 24 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.zero()", sourceName: no-schemas.ges, line: 4, column: 42 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.near(_)", sourceName: no-schemas.ges, line: 6, column: 6 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.nope(_)", sourceName: no-schemas.ges, line: 9, column: 26 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.each(_)", sourceName: no-schemas.ges, line: 11, column: 30 }
```

---

## Test: imports of another kind declare nothing

Messages in both directions, a type and a handle type leave every extension undeclared.

### Case description

```yaml
gesBlock: case
id: other-imports
sources:
  - name: other-imports.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
import :UnitState, @Unit from engine.damage
on Hit(part, force) { publish Hit(part: :navigation.radio.volume()) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "navigation.radio.volume()", sourceName: other-imports.ges, line: 5, column: 41 }
```

---

## Test: an import counts for every source

`import :navigation.core` stands in the second source and serves both; each source reports its own calls.

### Case description

```yaml
gesBlock: case
id: joint-sources
sources:
  - name: joint-sources-1.ges
    program: main
  - name: joint-sources-2.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Go(a, b) { emit Out(a: :navigation.core.distance(a, to: b), b: :navigation.core.distance(a)) }
```

```ges
module main
import :navigation.core from engine.damage
on Out(a, b) { emit Done(a: :navigation.radio.volume(), b: b is :navigation.core.near) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "navigation.core.distance(_)", sourceName: joint-sources-1.ges, line: 2, column: 67 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "navigation.radio.volume()", sourceName: joint-sources-2.ges, line: 3, column: 29 }
```

---

## Test: several calls beside other errors

The other validation errors of a source come first, then its undeclared calls by position, then the next source.

### Case description

```yaml
gesBlock: case
id: beside-other-errors
sources:
  - name: beside-other-errors-1.ges
    program: main
  - name: beside-other-errors-2.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
on Go(a) {
  emit Out(a: :other.second(:other.inner()), b: missing(a))
  emit Out(a: :other.third(), b: :Nowhere(a: 1))
}
```

```ges
module main
on Out(a, b) { emit Done(a: :other.last(), b: nowhere(b)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.missingCallable, symbol: "missing", sourceName: beside-other-errors-1.ges, line: 3, column: 49 }
  - { phase: validate, code: validate.invalidTypeConstructor, symbol: "Nowhere", sourceName: beside-other-errors-1.ges, line: 4, column: 34 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.second(_)", sourceName: beside-other-errors-1.ges, line: 3, column: 15 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.inner()", sourceName: beside-other-errors-1.ges, line: 3, column: 29 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.third()", sourceName: beside-other-errors-1.ges, line: 4, column: 15 }
  - { phase: validate, code: validate.missingCallable, symbol: "nowhere", sourceName: beside-other-errors-2.ges, line: 2, column: 47 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "other.last()", sourceName: beside-other-errors-2.ges, line: 2, column: 29 }
```

---

## Test: beside an import that fails

What a failed import would have brought is undeclared.

### Case description

```yaml
gesBlock: case
id: beside-failed-import
sources:
  - name: beside-failed-import.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import :navigation.cor from engine.damage
on Go(a) { emit Out(a: a is :navigation.core.near) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.unknownImport, symbol: ":navigation.cor", sourceName: beside-failed-import.ges, line: 2, column: 8 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "navigation.core.near(_)", sourceName: beside-failed-import.ges, line: 3, column: 24 }
```

---

## Test: a closed declaration is like none

`engine.secret` is not open. Its function and one that does not exist give the same error.

### Case description

```yaml
gesBlock: case
id: closed
sources:
  - name: closed.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
open: [":navigation.core"]
```

### Source code under test

```ges
module main
import :navigation.core
on Go(a) { emit Out(a: :secret.peek(), b: :secret.nope()) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "secret.peek()", sourceName: closed.ges, line: 3, column: 24 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "secret.nope()", sourceName: closed.ges, line: 3, column: 43 }
```

---

## Test: the host library without its module

`:host` belongs to GES but is imported like every namespace.

### Case description

```yaml
gesBlock: case
id: host-not-imported
sources:
  - name: host-not-imported.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
on Go { emit Out(a: :host.now(), b: :host.storage().free, c: :host.later()) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.now()", sourceName: host-not-imported.ges, line: 2, column: 21 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.storage()", sourceName: host-not-imported.ges, line: 2, column: 37 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.later()", sourceName: host-not-imported.ges, line: 2, column: 62 }
```

---

## Test: the host library with its module

The module declares what the library has and nothing else.

### Case description

```yaml
gesBlock: case
id: host-imported
sources:
  - name: host-imported.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
import ges.host
on Go { emit Out(a: :host.now(), b: :host.storage().free, c: :host.later(), d: :host.now(1)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.later()", sourceName: host-imported.ges, line: 3, column: 62 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.now(_)", sourceName: host-imported.ges, line: 3, column: 80 }
```

---

## Test: the geometry library without its module

`:geometry` has no rule of its own.

### Case description

```yaml
gesBlock: case
id: geometry-not-imported
sources:
  - name: geometry-not-imported.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
on Go(p) { emit Out(a: :geometry.size(p), b: :geometry.nope(p)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "geometry.size(_)", sourceName: geometry-not-imported.ges, line: 2, column: 24 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "geometry.nope(_)", sourceName: geometry-not-imported.ges, line: 2, column: 46 }
```
