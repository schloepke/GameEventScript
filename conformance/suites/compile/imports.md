---
formatVersion: 1
suiteId: compile.imports
title: "Imports of schema declarations"
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [imports, schemas, diagnostics]
---

# Imports of schema declarations

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify which declarations of [schemas](../../../specs/Schemas.md) an [import](../../../specs/Language.md#imports) brings into a compilation, written in
a source or given by the host, what the host [opens](../../../specs/Language.md#what-is-open), and the diagnostics `validate.unknownImport`,
`validate.importNotOpen`, `validate.invalidImport` and `validate.conflictingImport`. No case has a registry of extensions: scripts and schemas are
enough to compile. The case setup is described under [import setup](../../../specs/Conformance/MarkdownFormat.md#import-setup). All cases share the same schemas: `engine.world` declares units and teams, `engine.damage` and `engine.perception`
messages and extensions, and one source has no module.

---

## Test: a module import brings its types, handle types and extensions

`import engine.world` brings `:UnitState`, `:UnitDisplay` and `@Unit`: the validator knows their fields, so a predicate over a Number or Text field fails, and `:Contact` of another module stays unknown.

### Case description

```yaml
gesBlock: case
id: module-in-source
sources:
  - name: module-in-source.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import engine.world
predicate healthy(unit as :UnitState) be unit.hp
predicate named(view as :UnitDisplay) be view.name
predicate strong(unit as @Unit) be unit.hp
on Go(value as :Contact) { emit Out(value: value) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: "healthy"
    symbolKind: predicate
    sourceName: module-in-source.ges
    line: 3
    column: 42
    endLine: 3
    endColumn: 46
  - phase: validate
    code: validate.invalidPredicate
    symbol: "named"
    symbolKind: predicate
    sourceName: module-in-source.ges
    line: 4
    column: 42
    endLine: 4
    endColumn: 46
  - phase: validate
    code: validate.invalidPredicate
    symbol: "strong"
    symbolKind: predicate
    sourceName: module-in-source.ges
    line: 5
    column: 36
    endLine: 5
    endColumn: 40
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: "Contact"
    symbolKind: type
    sourceName: module-in-source.ges
    line: 6
    column: 7
    endLine: 6
    endColumn: 24
```

---

## Test: the same import given by the host brings the same

A standard import counts as if written in every source, so the errors are those of the written one.

### Case description

```yaml
gesBlock: case
id: module-by-host
sources:
  - name: module-by-host.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["engine.world"]
```

### Source code under test

```ges
module main
predicate healthy(unit as :UnitState) be unit.hp
predicate named(view as :UnitDisplay) be view.name
predicate strong(unit as @Unit) be unit.hp
on Go(value as :Contact) { emit Out(value: value) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: "healthy"
    symbolKind: predicate
    sourceName: module-by-host.ges
    line: 2
    column: 42
    endLine: 2
    endColumn: 46
  - phase: validate
    code: validate.invalidPredicate
    symbol: "named"
    symbolKind: predicate
    sourceName: module-by-host.ges
    line: 3
    column: 42
    endLine: 3
    endColumn: 46
  - phase: validate
    code: validate.invalidPredicate
    symbol: "strong"
    symbolKind: predicate
    sourceName: module-by-host.ges
    line: 4
    column: 36
    endLine: 4
    endColumn: 40
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: "Contact"
    symbolKind: type
    sourceName: module-by-host.ges
    line: 5
    column: 7
    endLine: 5
    endColumn: 24
```

---

## Test: a type brings every schema its fields reach and no handle type

`:UnitState` reaches `:Size`; its `owner` reads as unknown, because `@Team` is not imported and a script cannot name it.

### Case description

```yaml
gesBlock: case
id: type-brings-reached-types
sources:
  - name: type-brings-reached-types.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :UnitState
predicate wide(size as :Size) be size.width
function owner(unit as :UnitState) be unit.owner
on Go(team as @Team) { emit Out(team: team) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: "wide"
    symbolKind: predicate
    sourceName: type-brings-reached-types.ges
    line: 3
    column: 34
    endLine: 3
    endColumn: 38
  - phase: validate
    code: validate.unknownHandleType
    symbol: "@Team"
    symbolKind: type
    sourceName: type-brings-reached-types.ges
    line: 5
    column: 7
    endLine: 5
    endColumn: 20
```

---

## Test: a type brings the details of a failure

`:Scan` names `:Obstacle` only as the details of its failure.

### Case description

```yaml
gesBlock: case
id: failure-details
sources:
  - name: failure-details.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :Scan
predicate hard(obstacle as :Obstacle) be obstacle.hardness
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: "hard"
    symbolKind: predicate
    sourceName: failure-details.ges
    line: 3
    column: 42
    endLine: 3
    endColumn: 50
```

---

## Test: added fields are part of what a type brings

The set extends `:UnitState` with `shield`, which reads as its type `:Size`.

### Case description

```yaml
gesBlock: case
id: added-fields
sources:
  - name: added-fields.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :UnitState
predicate shielded(unit as :UnitState) be unit.shield.width
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: "shielded"
    symbolKind: predicate
    sourceName: added-fields.ges
    line: 3
    column: 43
    endLine: 3
    endColumn: 47
```

---

## Test: a handle type brings its state, its projections and its roots

`@Unit` brings `:UnitState`, `:UnitDisplay` and what they reach, but neither `@Hero`, which has the same state, nor `@Team`, which a field names.

### Case description

```yaml
gesBlock: case
id: handle-type
sources:
  - name: handle-type.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import @Unit
predicate healthy(unit as :UnitState) be unit.hp
predicate named(view as :UnitDisplay) be view.name
predicate wide(size as :Size) be size.width
on Go(hero as @Hero, team as @Team) { emit Out(hero: hero, team: team) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: "healthy"
    symbolKind: predicate
    sourceName: handle-type.ges
    line: 3
    column: 42
    endLine: 3
    endColumn: 46
  - phase: validate
    code: validate.invalidPredicate
    symbol: "named"
    symbolKind: predicate
    sourceName: handle-type.ges
    line: 4
    column: 42
    endLine: 4
    endColumn: 46
  - phase: validate
    code: validate.invalidPredicate
    symbol: "wide"
    symbolKind: predicate
    sourceName: handle-type.ges
    line: 5
    column: 34
    endLine: 5
    endColumn: 38
  - phase: validate
    code: validate.unknownHandleType
    symbol: "@Hero"
    symbolKind: type
    sourceName: handle-type.ges
    line: 6
    column: 7
    endLine: 6
    endColumn: 20
  - phase: validate
    code: validate.unknownHandleType
    symbol: "@Team"
    symbolKind: type
    sourceName: handle-type.ges
    line: 6
    column: 22
    endLine: 6
    endColumn: 35
```

---

## Test: a projection can be imported alone

Its fields are known; the state it projects is not.

### Case description

```yaml
gesBlock: case
id: projection-alone
sources:
  - name: projection-alone.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :UnitDisplay
predicate named(view as :UnitDisplay) be view.name
on Go(unit as :UnitState) { emit Out(unit: unit) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: "named"
    symbolKind: predicate
    sourceName: projection-alone.ges
    line: 3
    column: 42
    endLine: 3
    endColumn: 46
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: "UnitState"
    symbolKind: type
    sourceName: projection-alone.ges
    line: 4
    column: 7
    endLine: 4
    endColumn: 25
```

---

## Test: an imported type has no constructor

Schema types serve as a hint, cast and test only, whichever way they came.

### Case description

```yaml
gesBlock: case
id: no-constructor
sources:
  - name: no-constructor.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :Size
on Go { emit Out(size: :Size(width: 3)) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: "Size"
    symbolKind: type
    sourceName: no-constructor.ges
    line: 3
    column: 24
    endLine: 3
    endColumn: 39
```

---

## Test: an import of a message brings no types

`Seen` has an argument of type `:Size`, which the script still has to import to name it.

### Case description

```yaml
gesBlock: case
id: messages-bring-no-types
sources:
  - name: messages-bring-no-types.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import inbound Seen
on Seen(target as :Size) { emit Out(target: target) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: "Size"
    symbolKind: type
    sourceName: messages-bring-no-types.ges
    line: 3
    column: 9
    endLine: 3
    endColumn: 24
```

---

## Test: an import holds for every source of the compilation

The second source uses what the first one imports. The import may be repeated.

### Case description

```yaml
gesBlock: case
id: joint-sources
sources:
  - name: joint-sources-1.ges
    program: main
  - name: joint-sources-2.ges
    program: main
  - name: joint-sources-3.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

#### `joint-sources-1.ges`

```ges
module main
import :Size
on Go(size as :Size) { emit Out(size: size) }
```

#### `joint-sources-2.ges`

```ges
import :Size
predicate wide(size as :Size) be size.width
```

#### `joint-sources-3.ges`

```ges
predicate narrow(size as :Size) be size.width
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidPredicate
    symbol: "wide"
    symbolKind: predicate
    sourceName: joint-sources-2.ges
    line: 2
    column: 34
    endLine: 2
    endColumn: 38
  - phase: validate
    code: validate.invalidPredicate
    symbol: "narrow"
    symbolKind: predicate
    sourceName: joint-sources-3.ges
    line: 1
    column: 36
    endLine: 1
    endColumn: 40
```

---

## Test: nothing is known without an import

Schemas alone bring nothing: what a script may name comes from imports.

### Case description

```yaml
gesBlock: case
id: without-import
sources:
  - name: without-import.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
on Go(size as :Size) { emit Out(size: size) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: "Size"
    symbolKind: type
    sourceName: without-import.ges
    line: 2
    column: 7
    endLine: 2
    endColumn: 20
```

---

## Test: every form of an import

All kinds of items, lists over lines, `from`, `partial` and `leading` compile and leave no trace among the messages of the Program.

### Case description

```yaml
gesBlock: case
id: forms
kind: compileMetadata
sources:
  - name: forms.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main

import engine.world;
import :Size, @Unit,
  @Team,
  // a comment between two items
  :UnitDisplay from engine.world
import :navigation.core
import :navigation.core from engine.perception
import inbound Hit, Gone from engine.damage
import inbound SenseEvents partial leading (
  observer,
  time
)
import outbound DamageCommands, Hit
import outbound Ping
import :Loose
on Hit(part, force) { publish Ping() }
on Gone(part) { publish Ping() }
```

### Expectation

```yaml
gesBlock: expect
metadata:
  messageDefinitions:
    - name: Hit
      count: 1
    - name: Gone
      count: 1
```

---

## Test: every form as a standard import

The host writes the same text without the word `import`.

### Case description

```yaml
gesBlock: case
id: forms-by-host
kind: compileMetadata
sources:
  - name: forms-by-host.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["engine.world", ":Size, @Unit, @Team, :UnitDisplay from engine.world", ":navigation.core", ":navigation.core from engine.perception", "inbound Hit, Gone from engine.damage", "inbound SenseEvents partial leading (observer, time)", "outbound DamageCommands, Hit", "outbound Ping", ":Loose"]
```

### Source code under test

```ges
module main
on Hit(part, force) { publish Ping() }
```

### Expectation

```yaml
gesBlock: expect
metadata:
  messageDefinitions:
    - name: Hit
      count: 1
```

---

## Test: the words of an import are names elsewhere

`import`, `inbound`, `outbound`, `partial`, `leading` and `from` name variables, functions and arguments; modules may be called like a keyword.

### Case description

```yaml
gesBlock: case
id: words-stay-names
kind: compileMetadata
sources:
  - name: words-stay-names.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main.import.from
import engine.world
function import(value) be value
on Go(inbound, partial) {
  let leading be import(value: inbound)
  let outbound be partial
  emit Out(import: leading, from: outbound)
}
```

### Expectation

```yaml
gesBlock: expect
metadata:
  messageDefinitions:
    - name: Go
      count: 1
```

---

## Test: the same import twice has no effect

A message named by itself and through its set, a type through its module and by name, written and given by the host.

### Case description

```yaml
gesBlock: case
id: repeated
kind: compileMetadata
sources:
  - name: repeated.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["engine.world", "inbound Hit"]
```

### Source code under test

```ges
module main
import engine.world
import :Size
import inbound DamageEvents
import inbound Hit, Hit
import outbound Hit
on Go(size as :Size) { emit Out(size: size) }
```

### Expectation

```yaml
gesBlock: expect
metadata:
  messageDefinitions:
    - name: Go
      count: 1
```

---

## Test: own functions, handlers and messages may have imported names

Functions, handlers and messages live in other namespaces than types and extensions, and handling an imported message is how a script uses it.

### Case description

```yaml
gesBlock: case
id: own-names
kind: compileMetadata
sources:
  - name: own-names.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import engine.damage
import inbound Hit
function steps(first, last) be last - first
export function near(first) be first
on Hit(part, force) { emit Hit(part: part, force: steps(first: 1, last: 3)) }
```

### Expectation

```yaml
gesBlock: expect
metadata:
  messageDefinitions:
    - name: Hit
      count: 1
```

---

## Test: a type no handle type reaches works as a hint, in as and in is

`:Contact` is reached by no handle type. A Record of another type, a Map and a Number give `nothing`. The host knows no schema.

### Case description

```yaml
gesBlock: case
id: type-without-handle-type
kind: scriptApi
level: scenario
sources:
  - name: type-without-handle-type.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :Contact
on Start {
  let size be :Record("Size", [width: 3])
  let contact be :Record("Contact", [size: size, near: true])
  emit Tests(size: size is :Size, contact: size is :Contact, number: 3 is :Size)
  emit Casts(same: (size as :Size).width, other: (size as :Contact) is nothing, number: (3 as :Size) is nothing)
  emit Hint(value: size)
  emit Hint(value: contact)
  emit Hint(value: [width: 3])
}
on Hint(value as :Contact) { emit Read(width: value.size.width, near: value.near, unknown: value.missing) }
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
      - {"name": "Tests", "args": [{"name": "size", "value": {"type": ":Boolean", "value": "true"}}, {"name": "contact", "value": {"type": ":Boolean", "value": "false"}}, {"name": "number", "value": {"type": ":Boolean", "value": "false"}}]}
      - {"name": "Casts", "args": [{"name": "same", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "other", "value": {"type": ":Boolean", "value": "true"}}, {"name": "number", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Hint", "args": [{"name": "value", "value": {"type": ":Size", "entries": [{"key": "width", "value": {"type": ":Number.int64", "value": "3"}}]}}]}
      - {"name": "Hint", "args": [{"name": "value", "value": {"type": ":Contact", "entries": [{"key": "size", "value": {"type": ":Size", "entries": [{"key": "width", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"key": "near", "value": {"type": ":Boolean", "value": "true"}}]}}]}
      - {"name": "Hint", "args": [{"name": "value", "value": {"type": ":Map", "entries": [{"key": "width", "value": {"type": ":Number.int64", "value": "3"}}]}}]}
      - {"name": "Read", "args": [{"name": "width", "value": {"type": ":Nothing"}}, {"name": "near", "value": {"type": ":Nothing"}}, {"name": "unknown", "value": {"type": ":Nothing"}}]}
      - {"name": "Read", "args": [{"name": "width", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "near", "value": {"type": ":Boolean", "value": "true"}}, {"name": "unknown", "value": {"type": ":Nothing"}}]}
      - {"name": "Read", "args": [{"name": "width", "value": {"type": ":Nothing"}}, {"name": "near", "value": {"type": ":Nothing"}}, {"name": "unknown", "value": {"type": ":Nothing"}}]}
    diagnostics: []
```

---

## Test: a type given by a standard import works the same

The same script without the line.

### Case description

```yaml
gesBlock: case
id: type-by-host
kind: scriptApi
level: scenario
sources:
  - name: type-by-host.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: [":Contact"]
```

### Source code under test

```ges
module main
on Start {
  let size be :Record("Size", [width: 3])
  let contact be :Record("Contact", [size: size, near: true])
  emit Tests(size: size is :Size, contact: size is :Contact, number: 3 is :Size)
  emit Casts(same: (size as :Size).width, other: (size as :Contact) is nothing, number: (3 as :Size) is nothing)
  emit Hint(value: size)
  emit Hint(value: contact)
  emit Hint(value: [width: 3])
}
on Hint(value as :Contact) { emit Read(width: value.size.width, near: value.near, unknown: value.missing) }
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
      - {"name": "Tests", "args": [{"name": "size", "value": {"type": ":Boolean", "value": "true"}}, {"name": "contact", "value": {"type": ":Boolean", "value": "false"}}, {"name": "number", "value": {"type": ":Boolean", "value": "false"}}]}
      - {"name": "Casts", "args": [{"name": "same", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "other", "value": {"type": ":Boolean", "value": "true"}}, {"name": "number", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Hint", "args": [{"name": "value", "value": {"type": ":Size", "entries": [{"key": "width", "value": {"type": ":Number.int64", "value": "3"}}]}}]}
      - {"name": "Hint", "args": [{"name": "value", "value": {"type": ":Contact", "entries": [{"key": "size", "value": {"type": ":Size", "entries": [{"key": "width", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"key": "near", "value": {"type": ":Boolean", "value": "true"}}]}}]}
      - {"name": "Hint", "args": [{"name": "value", "value": {"type": ":Map", "entries": [{"key": "width", "value": {"type": ":Number.int64", "value": "3"}}]}}]}
      - {"name": "Read", "args": [{"name": "width", "value": {"type": ":Nothing"}}, {"name": "near", "value": {"type": ":Nothing"}}, {"name": "unknown", "value": {"type": ":Nothing"}}]}
      - {"name": "Read", "args": [{"name": "width", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "near", "value": {"type": ":Boolean", "value": "true"}}, {"name": "unknown", "value": {"type": ":Nothing"}}]}
      - {"name": "Read", "args": [{"name": "width", "value": {"type": ":Nothing"}}, {"name": "near", "value": {"type": ":Nothing"}}, {"name": "unknown", "value": {"type": ":Nothing"}}]}
    diagnostics: []
```

---

## Test: an import after a declaration is a syntax error

Imports follow the module declaration and precede all other declarations.

### Case description

```yaml
gesBlock: case
id: late-import
sources:
  - name: late-import.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :Size
constant $a be 1
import :Obstacle
on Go(value) { emit Out(value: value) }
import engine.world
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: parse
    code: parse.syntax
    sourceName: late-import.ges
    line: 4
    column: 1
  - phase: parse
    code: parse.syntax
    sourceName: late-import.ges
    line: 6
    column: 1
```

---

## Test: a module declaration after an import is a syntax error

The module stays the first declaration.

### Case description

```yaml
gesBlock: case
id: import-before-module
sources:
  - name: import-before-module.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
import :Size
module main
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: parse
    code: parse.syntax
    sourceName: import-before-module.ges
    line: 2
    column: 1
```

---

## Test: each broken import is reported once

Every line but `import inbound`, which names a module that no schema has, lacks something or has too much; the next line is read again.

### Case description

```yaml
gesBlock: case
id: incomplete-imports
sources:
  - name: incomplete-imports.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import
import inbound
import "Size"
import :Size,
import :Size from
import inbound Hit leading ()
import inbound Hit leading (part
import engine.world, :Size
import :Size as :Other
import inbound Hit from engine.damage partial
import Engine.damage
on Go(value) { emit Out(value: value) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 2
    column: 7
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 4
    column: 8
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 6
    column: 1
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 6
    column: 18
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 7
    column: 29
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 9
    column: 1
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 9
    column: 20
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 10
    column: 14
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 11
    column: 39
  - phase: parse
    code: parse.syntax
    sourceName: incomplete-imports.ges
    line: 12
    column: 14
  - phase: validate
    code: validate.unknownImport
    symbol: inbound
    symbolKind: globalDefinition
    sourceName: incomplete-imports.ges
    line: 3
    column: 8
```

---

## Test: unknown names are reported at the item

Each kind of item, each at its own place in the list.

### Case description

```yaml
gesBlock: case
id: unknown-names
sources:
  - name: unknown-names.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import engine.wrld
import :Sizes, @Unti, :navigation.radar
import inbound Hits, Hit
import outbound Pong
on Go(value) { emit Out(value: value) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unknownImport
    symbol: "engine.wrld"
    symbolKind: globalDefinition
    sourceName: unknown-names.ges
    line: 2
    column: 8
    endLine: 2
    endColumn: 19
  - phase: validate
    code: validate.unknownImport
    symbol: ":Sizes"
    symbolKind: type
    sourceName: unknown-names.ges
    line: 3
    column: 8
    endLine: 3
    endColumn: 14
  - phase: validate
    code: validate.unknownImport
    symbol: "@Unti"
    symbolKind: type
    sourceName: unknown-names.ges
    line: 3
    column: 16
    endLine: 3
    endColumn: 21
  - phase: validate
    code: validate.unknownImport
    symbol: ":navigation.radar"
    symbolKind: globalDefinition
    sourceName: unknown-names.ges
    line: 3
    column: 23
    endLine: 3
    endColumn: 40
  - phase: validate
    code: validate.unknownImport
    symbol: "Hits"
    symbolKind: message
    sourceName: unknown-names.ges
    line: 4
    column: 16
    endLine: 4
    endColumn: 20
  - phase: validate
    code: validate.unknownImport
    symbol: "Pong"
    symbolKind: message
    sourceName: unknown-names.ges
    line: 5
    column: 17
    endLine: 5
    endColumn: 21
```

---

## Test: with from only the named module counts

The names exist in another module; an unknown module is reported once, at its name.

### Case description

```yaml
gesBlock: case
id: wrong-module
sources:
  - name: wrong-module.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.perception
import :Size, @Unit from engine.damage
import :navigation.radio from engine.damage
import :Loose from engine.world
import :Size, @Unit from engine.nowhere
import engine
on Go(value) { emit Out(value: value) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unknownImport
    symbol: "Hit"
    symbolKind: message
    sourceName: wrong-module.ges
    line: 2
    column: 16
    endLine: 2
    endColumn: 19
  - phase: validate
    code: validate.unknownImport
    symbol: ":Size"
    symbolKind: type
    sourceName: wrong-module.ges
    line: 3
    column: 8
    endLine: 3
    endColumn: 13
  - phase: validate
    code: validate.unknownImport
    symbol: "@Unit"
    symbolKind: type
    sourceName: wrong-module.ges
    line: 3
    column: 15
    endLine: 3
    endColumn: 20
  - phase: validate
    code: validate.unknownImport
    symbol: ":navigation.radio"
    symbolKind: globalDefinition
    sourceName: wrong-module.ges
    line: 4
    column: 8
    endLine: 4
    endColumn: 25
  - phase: validate
    code: validate.unknownImport
    symbol: ":Loose"
    symbolKind: type
    sourceName: wrong-module.ges
    line: 5
    column: 8
    endLine: 5
    endColumn: 14
  - phase: validate
    code: validate.unknownImport
    symbol: "engine.nowhere"
    symbolKind: globalDefinition
    sourceName: wrong-module.ges
    line: 6
    column: 26
    endLine: 6
    endColumn: 40
  - phase: validate
    code: validate.unknownImport
    symbol: "engine"
    symbolKind: globalDefinition
    sourceName: wrong-module.ges
    line: 7
    column: 8
    endLine: 7
    endColumn: 14
```

---

## Test: a namespace names no other namespace below it

`:navigation` has no functions of its own.

### Case description

```yaml
gesBlock: case
id: namespace-alone
sources:
  - name: namespace-alone.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :navigation
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unknownImport
    symbol: ":navigation"
    symbolKind: globalDefinition
    sourceName: namespace-alone.ges
    line: 2
    column: 8
    endLine: 2
    endColumn: 19
```

---

## Test: without schemas every import is unknown

The host gave no schema set.

### Case description

```yaml
gesBlock: case
id: no-schemas
sources:
  - name: no-schemas.ges
    program: main
```

### Source code under test

```ges
module main
import engine.world
import :Size, @Unit
import inbound Hit
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unknownImport
    symbol: "engine.world"
    symbolKind: globalDefinition
    sourceName: no-schemas.ges
    line: 2
    column: 8
    endLine: 2
    endColumn: 20
  - phase: validate
    code: validate.unknownImport
    symbol: ":Size"
    symbolKind: type
    sourceName: no-schemas.ges
    line: 3
    column: 8
    endLine: 3
    endColumn: 13
  - phase: validate
    code: validate.unknownImport
    symbol: "@Unit"
    symbolKind: type
    sourceName: no-schemas.ges
    line: 3
    column: 15
    endLine: 3
    endColumn: 20
  - phase: validate
    code: validate.unknownImport
    symbol: "Hit"
    symbolKind: message
    sourceName: no-schemas.ges
    line: 4
    column: 16
    endLine: 4
    endColumn: 19
```

---

## Test: without schemas a standard import is unknown

The error stands at the source `imports`.

### Case description

```yaml
gesBlock: case
id: no-schemas-by-host
sources:
  - name: no-schemas-by-host.ges
    program: main
imports: ["engine.world"]
```

### Source code under test

```ges
module main
on Go(value) { emit Out(value: value) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unknownImport
    symbol: "engine.world"
    symbolKind: globalDefinition
    sourceName: imports
    line: 1
    column: 1
    endLine: 1
    endColumn: 13
```

---

## Test: kinds that cannot be imported

A message needs its direction and nothing else takes one. Abstract schemas, networks, named types and tag sets cannot be imported, and `partial` and `leading` belong to inbound messages.

### Case description

```yaml
gesBlock: case
id: no-import-kinds
sources:
  - name: no-import-kinds.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import Hit
import inbound :Size
import outbound @Unit, :navigation.core
import :Named, :Game, :Speed, :Color
import outbound Hit partial
import outbound Hit leading (part)
import inbound Hit leading (unit, unit)
import :Size partial
on Go(value) { emit Out(value: value) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidImport
    symbol: "Hit"
    symbolKind: message
    sourceName: no-import-kinds.ges
    line: 2
    column: 8
    endLine: 2
    endColumn: 11
  - phase: validate
    code: validate.invalidImport
    symbol: ":Size"
    symbolKind: type
    sourceName: no-import-kinds.ges
    line: 3
    column: 16
    endLine: 3
    endColumn: 21
  - phase: validate
    code: validate.invalidImport
    symbol: "@Unit"
    symbolKind: type
    sourceName: no-import-kinds.ges
    line: 4
    column: 17
    endLine: 4
    endColumn: 22
  - phase: validate
    code: validate.invalidImport
    symbol: ":navigation.core"
    symbolKind: globalDefinition
    sourceName: no-import-kinds.ges
    line: 4
    column: 24
    endLine: 4
    endColumn: 40
  - phase: validate
    code: validate.invalidImport
    symbol: ":Named"
    symbolKind: type
    sourceName: no-import-kinds.ges
    line: 5
    column: 8
    endLine: 5
    endColumn: 14
  - phase: validate
    code: validate.invalidImport
    symbol: ":Game"
    symbolKind: type
    sourceName: no-import-kinds.ges
    line: 5
    column: 16
    endLine: 5
    endColumn: 21
  - phase: validate
    code: validate.invalidImport
    symbol: ":Speed"
    symbolKind: type
    sourceName: no-import-kinds.ges
    line: 5
    column: 23
    endLine: 5
    endColumn: 29
  - phase: validate
    code: validate.invalidImport
    symbol: ":Color"
    symbolKind: type
    sourceName: no-import-kinds.ges
    line: 5
    column: 31
    endLine: 5
    endColumn: 37
  - phase: validate
    code: validate.invalidImport
    symbol: "partial"
    symbolKind: globalDefinition
    sourceName: no-import-kinds.ges
    line: 6
    column: 21
    endLine: 6
    endColumn: 28
  - phase: validate
    code: validate.invalidImport
    symbol: "leading"
    symbolKind: globalDefinition
    sourceName: no-import-kinds.ges
    line: 7
    column: 21
    endLine: 7
    endColumn: 28
  - phase: validate
    code: validate.invalidImport
    symbol: "unit"
    symbolKind: variable
    sourceName: no-import-kinds.ges
    line: 8
    column: 35
    endLine: 8
    endColumn: 39
  - phase: validate
    code: validate.invalidImport
    symbol: "partial"
    symbolKind: globalDefinition
    sourceName: no-import-kinds.ges
    line: 9
    column: 14
    endLine: 9
    endColumn: 21
```

---

## Test: a module with nothing but messages cannot be imported

A module import leaves the messages out, because the direction is missing, so it would bring nothing.

### Case description

```yaml
gesBlock: case
id: module-with-messages-only
sources:
  - name: module-with-messages-only.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.talk\nmessage Talk()\n"]
```

### Source code under test

```ges
module main
import engine.talk
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidImport
    symbol: "engine.talk"
    symbolKind: globalDefinition
    sourceName: module-with-messages-only.ges
    line: 2
    column: 8
    endLine: 2
    endColumn: 19
```

---

## Test: leading cannot name an argument the message has

`Hit` declares `part` itself. The error is at the item, once for each message.

### Case description

```yaml
gesBlock: case
id: leading-label-of-the-message
sources:
  - name: leading-label-of-the-message.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import inbound Hit leading (unit, part)
import inbound DamageCommands leading (ids)
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidImport
    symbol: "Hit"
    symbolKind: message
    sourceName: leading-label-of-the-message.ges
    line: 2
    column: 16
    endLine: 2
    endColumn: 19
  - phase: validate
    code: validate.invalidImport
    symbol: "DamageCommands"
    symbolKind: message
    sourceName: leading-label-of-the-message.ges
    line: 3
    column: 16
    endLine: 3
    endColumn: 30
```

---

## Test: one message has one form of delivery

Different `leading` lists and an import with and without `partial` contradict each other, also through a set.

### Case description

```yaml
gesBlock: case
id: conflicting-forms
sources:
  - name: conflicting-forms.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import inbound Hit leading (unit)
import inbound DamageEvents
import inbound Seen
import inbound SenseEvents partial
import outbound Hit
import inbound Hit leading (unit)
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.conflictingImport
    symbol: "DamageEvents"
    symbolKind: message
    sourceName: conflicting-forms.ges
    line: 3
    column: 16
    endLine: 3
    endColumn: 28
  - phase: validate
    code: validate.conflictingImport
    symbol: "SenseEvents"
    symbolKind: message
    sourceName: conflicting-forms.ges
    line: 5
    column: 16
    endLine: 5
    endColumn: 27
```

---

## Test: a written import may contradict a standard one

The host delivers `Hit` with `unit` before its arguments.

### Case description

```yaml
gesBlock: case
id: conflict-with-host
sources:
  - name: conflict-with-host.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["inbound Hit leading (unit)"]
```

### Source code under test

```ges
module main
import inbound Hit
import inbound Hit leading (unit)
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.conflictingImport
    symbol: "Hit"
    symbolKind: message
    sourceName: conflict-with-host.ges
    line: 2
    column: 16
    endLine: 2
    endColumn: 19
```

---

## Test: an own record cannot take the name of an imported type

The error is at the record.

### Case description

```yaml
gesBlock: case
id: imported-type-and-record
sources:
  - name: imported-type-and-record.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :Size
record :Size as { width: :Number }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.duplicateType
    symbol: "Size"
    symbolKind: type
    sourceName: imported-type-and-record.ges
    line: 3
    column: 1
    endLine: 3
    endColumn: 35
```

---

## Test: an internal store cannot take the name of an imported handle type

The error is the one beside a handle type that the host imports.

### Case description

```yaml
gesBlock: case
id: imported-type-and-store
sources:
  - name: imported-type-and-store.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import @Unit
record :Own as { width: :Number }
handle @Unit of :Own with id :Number integer between 1 and 9
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidHandleDeclaration
    symbol: "@Unit"
    symbolKind: type
    sourceName: imported-type-and-store.ges
    line: 4
    column: 1
    endLine: 4
    endColumn: 61
```

---

## Test: a faulty import brings nothing and the rest is checked

The type stays unknown; other imports of the same statement hold.

### Case description

```yaml
gesBlock: case
id: faulty-import-brings-nothing
sources:
  - name: faulty-import-brings-nothing.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
```

### Source code under test

```ges
module main
import :Sizes, :Contact
predicate close(contact as :Contact) be contact.size
on Go(size as :Sizes) { emit Out(size: size) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unknownImport
    symbol: ":Sizes"
    symbolKind: type
    sourceName: faulty-import-brings-nothing.ges
    line: 2
    column: 8
    endLine: 2
    endColumn: 14
  - phase: validate
    code: validate.invalidPredicate
    symbol: "close"
    symbolKind: predicate
    sourceName: faulty-import-brings-nothing.ges
    line: 3
    column: 41
    endLine: 3
    endColumn: 48
  - phase: validate
    code: validate.invalidTypeConstructor
    symbol: "Sizes"
    symbolKind: type
    sourceName: faulty-import-brings-nothing.ges
    line: 4
    column: 7
    endLine: 4
    endColumn: 21
```

---

## Test: errors in the lists of the host

The line is the place in the list and the column counts its text. The entries of `open` come first, then the standard imports and the sources.

### Case description

```yaml
gesBlock: case
id: errors-in-host-lists
sources:
  - name: errors-in-host-lists.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: [":Size", ":Size, :Nowhere from engine.world", "Hit"]
open: ["engine.nowhere", ":Size", "Hit"]
```

### Source code under test

```ges
module main
import :Nope
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unknownImport
    symbol: "engine.nowhere"
    symbolKind: globalDefinition
    sourceName: open
    line: 1
    column: 1
    endLine: 1
    endColumn: 15
  - phase: validate
    code: validate.invalidImport
    symbol: "Hit"
    symbolKind: message
    sourceName: open
    line: 3
    column: 1
    endLine: 3
    endColumn: 4
  - phase: validate
    code: validate.unknownImport
    symbol: ":Nowhere"
    symbolKind: type
    sourceName: imports
    line: 2
    column: 8
    endLine: 2
    endColumn: 16
  - phase: validate
    code: validate.invalidImport
    symbol: "Hit"
    symbolKind: message
    sourceName: imports
    line: 3
    column: 1
    endLine: 3
    endColumn: 4
  - phase: validate
    code: validate.unknownImport
    symbol: ":Nope"
    symbolKind: type
    sourceName: errors-in-host-lists.ges
    line: 2
    column: 8
    endLine: 2
    endColumn: 13
```

---

## Test: a text of the host that is no import

It is written without the word `import`, and an entry is one import.

### Case description

```yaml
gesBlock: case
id: syntax-in-host-lists
sources:
  - name: syntax-in-host-lists.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["import :Size"]
open: ["@"]
```

### Source code under test

```ges
module main
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: parse
    code: parse.syntax
    sourceName: open
    line: 1
    column: 1
  - phase: parse
    code: parse.syntax
    sourceName: imports
    line: 1
    column: 8
```

---

## Test: import errors beside syntax errors

Syntax errors come first, those of the host's lists and then those of each source; the errors of all imports that could be read follow, in the order of the lists and sources. An import with a syntax error reports only that.

### Case description

```yaml
gesBlock: case
id: import-errors-beside-syntax-errors
sources:
  - name: import-errors-beside-syntax-errors-1.ges
    program: main
  - name: import-errors-beside-syntax-errors-2.ges
    program: main
  - name: import-errors-beside-syntax-errors-3.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: [":Nowhere", "engine.world,,", "Hit"]
```

### Source code under test

```ges
module main
import engine.nowhere
on Start() { let a be ( }
```

### Source code under test

```ges
import engine.damag
import :Size frm engine.world
import :Siz
on Other() { let b be unknown }
```

### Source code under test

```ges
import inbound Hit
import inbound Hit leading (unit)
on Third() { let c be ) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "imports", "line": 2, "column": 13}
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "import-errors-beside-syntax-errors-1.ges", "line": 3, "column": 25}
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "import-errors-beside-syntax-errors-2.ges", "line": 2, "column": 14}
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "import-errors-beside-syntax-errors-3.ges", "line": 3, "column": 23}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nowhere", "sourceName": "imports", "line": 1, "column": 1}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Hit", "sourceName": "imports", "line": 3, "column": 1}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "engine.nowhere", "sourceName": "import-errors-beside-syntax-errors-1.ges", "line": 2, "column": 8}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "engine.damag", "sourceName": "import-errors-beside-syntax-errors-2.ges", "line": 1, "column": 8}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Siz", "sourceName": "import-errors-beside-syntax-errors-2.ges", "line": 3, "column": 8}
  - {"phase": "validate", "code": "validate.conflictingImport", "symbol": "Hit", "sourceName": "import-errors-beside-syntax-errors-3.ges", "line": 2, "column": 16}
```

---

## Test: what a list with a syntax error leaves open

A text of the host that cannot be read may be the one that opens an import or gives it a form, so what depends on it is not reported: `validate.importNotOpen` and `validate.conflictingImport` of the sources. The other errors are.

### Case description

```yaml
gesBlock: case
id: syntax-in-open-list
sources:
  - name: syntax-in-open-list.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["@Unit", "inbound Hit leading (unit)"]
open: [":Loose,,", "inbound Hit leading (unit"]
```

### Source code under test

```ges
module main
import @Hero, :Nowhere, :Size
import inbound Hit
import outbound Hit
import outbound :Size
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "open", "line": 1, "column": 8}
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "open", "line": 2, "column": 26}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nowhere", "sourceName": "syntax-in-open-list.ges", "line": 2, "column": 15}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": ":Size", "sourceName": "syntax-in-open-list.ges", "line": 5, "column": 17}
```

---

## Test: what a standard import with a syntax error leaves open

What the host imports is open to the sources too, so `validate.importNotOpen` is not reported. A form comes from the open list alone, so two forms of one message still are.

### Case description

```yaml
gesBlock: case
id: syntax-in-standard-imports
sources:
  - name: syntax-in-standard-imports.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["@Unit,,"]
open: [":Loose", "inbound Hit"]
```

### Source code under test

```ges
module main
import @Unit, :Loose, :Nowhere
import inbound Hit
import inbound Hit partial
on Start() { let a be ( }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "imports", "line": 1, "column": 7}
  - {"phase": "parse", "code": "parse.syntax", "sourceName": "syntax-in-standard-imports.ges", "line": 5, "column": 25}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nowhere", "sourceName": "syntax-in-standard-imports.ges", "line": 2, "column": 23}
  - {"phase": "validate", "code": "validate.conflictingImport", "symbol": "Hit", "sourceName": "syntax-in-standard-imports.ges", "line": 4, "column": 16}
```

---

## Test: a script may import only what is open

An entry opens what the same import brings: `@Unit` its state and what that reaches, a module everything but its messages.

### Case description

```yaml
gesBlock: case
id: open-entries
sources:
  - name: open-entries.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
open: ["@Unit", "engine.damage"]
```

### Source code under test

```ges
module main
import @Unit, :UnitState, :Size, :UnitDisplay
import engine.damage
import :navigation.core from engine.damage
import @Hero, :TeamState, :Obstacle
import engine.world
import inbound Hit
import outbound Hit
import :navigation.core
import inbound DamageEvents
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.importNotOpen
    symbol: "@Hero"
    symbolKind: type
    sourceName: open-entries.ges
    line: 5
    column: 8
    endLine: 5
    endColumn: 13
  - phase: validate
    code: validate.importNotOpen
    symbol: ":TeamState"
    symbolKind: type
    sourceName: open-entries.ges
    line: 5
    column: 15
    endLine: 5
    endColumn: 25
  - phase: validate
    code: validate.importNotOpen
    symbol: ":Obstacle"
    symbolKind: type
    sourceName: open-entries.ges
    line: 5
    column: 27
    endLine: 5
    endColumn: 36
  - phase: validate
    code: validate.importNotOpen
    symbol: "engine.world"
    symbolKind: globalDefinition
    sourceName: open-entries.ges
    line: 6
    column: 8
    endLine: 6
    endColumn: 20
  - phase: validate
    code: validate.importNotOpen
    symbol: "Hit"
    symbolKind: message
    sourceName: open-entries.ges
    line: 7
    column: 16
    endLine: 7
    endColumn: 19
  - phase: validate
    code: validate.importNotOpen
    symbol: "Hit"
    symbolKind: message
    sourceName: open-entries.ges
    line: 8
    column: 17
    endLine: 8
    endColumn: 20
  - phase: validate
    code: validate.importNotOpen
    symbol: ":navigation.core"
    symbolKind: globalDefinition
    sourceName: open-entries.ges
    line: 9
    column: 8
    endLine: 9
    endColumn: 24
  - phase: validate
    code: validate.importNotOpen
    symbol: "DamageEvents"
    symbolKind: message
    sourceName: open-entries.ges
    line: 10
    column: 16
    endLine: 10
    endColumn: 28
```

---

## Test: a message is open in the direction the entry names

A set opens its members, and an open member does not open its set.

### Case description

```yaml
gesBlock: case
id: open-directions
sources:
  - name: open-directions.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
open: ["inbound DamageEvents", "outbound Seen"]
```

### Source code under test

```ges
module main
import inbound Hit, Gone, DamageEvents
import outbound Hit
import outbound Seen
import outbound SenseEvents
import inbound Seen
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.importNotOpen
    symbol: "Hit"
    symbolKind: message
    sourceName: open-directions.ges
    line: 3
    column: 17
    endLine: 3
    endColumn: 20
  - phase: validate
    code: validate.importNotOpen
    symbol: "Seen"
    symbolKind: message
    sourceName: open-directions.ges
    line: 6
    column: 16
    endLine: 6
    endColumn: 20
```

---

## Test: an import takes the form the host opened

Without `partial` or `leading` the import takes those of the entry; writing the same is allowed, others are a conflict. An entry without them, as for `Seen`, leaves the form to the script.

### Case description

```yaml
gesBlock: case
id: open-forms
sources:
  - name: open-forms.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
open: ["inbound DamageEvents partial leading (unit)", "inbound Seen"]
```

### Source code under test

```ges
module main
import inbound Hit
import inbound Hit partial leading (unit)
import inbound Gone partial leading (unit)
import inbound Seen leading (unit)
import inbound DamageEvents leading (unit)
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.conflictingImport
    symbol: "DamageEvents"
    symbolKind: message
    sourceName: open-forms.ges
    line: 6
    column: 16
    endLine: 6
    endColumn: 28
```

---

## Test: an empty list opens nothing

Standard imports are not bound by it, and repeating one is allowed. A closed name is told from an unknown one.

### Case description

```yaml
gesBlock: case
id: open-nothing
sources:
  - name: open-nothing.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: [":Size"]
open: []
```

### Source code under test

```ges
module main
import :Size
import :Contact, :Contacts
import @Unit
import inbound Hit
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.importNotOpen
    symbol: ":Contact"
    symbolKind: type
    sourceName: open-nothing.ges
    line: 3
    column: 8
    endLine: 3
    endColumn: 16
  - phase: validate
    code: validate.unknownImport
    symbol: ":Contacts"
    symbolKind: type
    sourceName: open-nothing.ges
    line: 3
    column: 18
    endLine: 3
    endColumn: 27
  - phase: validate
    code: validate.importNotOpen
    symbol: "@Unit"
    symbolKind: type
    sourceName: open-nothing.ges
    line: 4
    column: 8
    endLine: 4
    endColumn: 13
  - phase: validate
    code: validate.importNotOpen
    symbol: "Hit"
    symbolKind: message
    sourceName: open-nothing.ges
    line: 5
    column: 16
    endLine: 5
    endColumn: 19
```

---

## Test: the Program of a source with imports

Imports leave no trace outside the debug sections: this Program, the next one and the one after it are the same.

### Case description

```yaml
gesBlock: case
id: bytes-written
kind: bytecodeSnapshot
sources:
  - name: bytes-written.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
import engine.world
import :navigation.core from engine.damage
import inbound Hit
import outbound Seen
on Go(unit as @Unit, size as :Size) {
  emit Hit(part: unit.name, width: size.width, owner: unit.owner)
  emit Far(value: :navigation.core.distance(:Point(1m, 2m), to: :Point(1m, 2m)))
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_unit:				.text "unit"
T_size:				.text "size"
T_Go:				.text "Go"
T_part:				.text "part"
T_width:			.text "width"
T_owner:			.text "owner"
T_Hit:				.text "Hit"
T_value:			.text "value"
T_Far:				.text "Far"
T_9:				.text "_"
T_to:				.text "to"
T_navigation_core_distance:	.text "navigation.core.distance"
T_Unit:				.text "Unit"
T__Unit:			.text "@Unit"
T_Size:				.text "Size"
T_name:				.text "name"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
U16_2:				.u16 [3, 4, 5]
U16_3:				.u16 [7]
U16_4:				.u16 [9, 10]
U16_5:				.u16 [29288, 21098, 56944, 50018]
Args_6:				.registers [r2, r3, r4]
Args_7:				.registers [r2, r3]
Args_8:				.registers [r4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_unit, T_size] entry=Go // "Go(unit, size)"
Outbound_Hit:		.bind OutboundMessage id=0 name=T_Hit args=[T_part, T_width, T_owner] // "Hit(part, width, owner)"
Outbound_Far:		.bind OutboundMessage id=1 name=T_Far args=[T_value] // "Far(value)"
Extension_navigation_core_distance:	.bind ExtensionCall id=0 name=T_navigation_core_distance args=[T_9, T_to] // "navigation.core.distance(_, to)"
HandleType_Unit:	.bind HandleType id=none name=T_Unit hash=0xc362de70526a7268 entry=Go_3 // "@Unit"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(unit, size)
					RegisterLocals #3
					CastCustom r0, r0, T__Unit // "@Unit"
					CastCustom r1, r1, T_Size // "Size"
Go_3:				MemberAccess r2, T_name, r0 // "name"
					MemberAccess r3, T_width, r1 // "width"
					MemberAccess r4, T_owner, r0 // "owner"
					EmitMessage Outbound_Hit, Args_6 // "Hit(part, width, owner)"
					StageInteger #1, unit:meter
					StageInteger #2, unit:meter
					CreatePoint r2, #0
					StageInteger #1, unit:meter
					StageInteger #2, unit:meter
					CreatePoint r3, #0
					CallExternal r4, Extension_navigation_core_distance, Args_7 // "navigation.core.distance(_, to)"
					EmitMessage Outbound_Far, Args_8 // "Far(value)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: the same Program with standard imports

The source has no import; the host gives them in another order.

### Case description

```yaml
gesBlock: case
id: bytes-by-host
kind: bytecodeSnapshot
sources:
  - name: bytes-by-host.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["outbound Seen", "inbound Hit", ":navigation.core", "@Unit", "engine.world"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
on Go(unit as @Unit, size as :Size) {
  emit Hit(part: unit.name, width: size.width, owner: unit.owner)
  emit Far(value: :navigation.core.distance(:Point(1m, 2m), to: :Point(1m, 2m)))
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_unit:				.text "unit"
T_size:				.text "size"
T_Go:				.text "Go"
T_part:				.text "part"
T_width:			.text "width"
T_owner:			.text "owner"
T_Hit:				.text "Hit"
T_value:			.text "value"
T_Far:				.text "Far"
T_9:				.text "_"
T_to:				.text "to"
T_navigation_core_distance:	.text "navigation.core.distance"
T_Unit:				.text "Unit"
T__Unit:			.text "@Unit"
T_Size:				.text "Size"
T_name:				.text "name"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
U16_2:				.u16 [3, 4, 5]
U16_3:				.u16 [7]
U16_4:				.u16 [9, 10]
U16_5:				.u16 [29288, 21098, 56944, 50018]
Args_6:				.registers [r2, r3, r4]
Args_7:				.registers [r2, r3]
Args_8:				.registers [r4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_unit, T_size] entry=Go // "Go(unit, size)"
Outbound_Hit:		.bind OutboundMessage id=0 name=T_Hit args=[T_part, T_width, T_owner] // "Hit(part, width, owner)"
Outbound_Far:		.bind OutboundMessage id=1 name=T_Far args=[T_value] // "Far(value)"
Extension_navigation_core_distance:	.bind ExtensionCall id=0 name=T_navigation_core_distance args=[T_9, T_to] // "navigation.core.distance(_, to)"
HandleType_Unit:	.bind HandleType id=none name=T_Unit hash=0xc362de70526a7268 entry=Go_3 // "@Unit"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(unit, size)
					RegisterLocals #3
					CastCustom r0, r0, T__Unit // "@Unit"
					CastCustom r1, r1, T_Size // "Size"
Go_3:				MemberAccess r2, T_name, r0 // "name"
					MemberAccess r3, T_width, r1 // "width"
					MemberAccess r4, T_owner, r0 // "owner"
					EmitMessage Outbound_Hit, Args_6 // "Hit(part, width, owner)"
					StageInteger #1, unit:meter
					StageInteger #2, unit:meter
					CreatePoint r2, #0
					StageInteger #1, unit:meter
					StageInteger #2, unit:meter
					CreatePoint r3, #0
					CallExternal r4, Extension_navigation_core_distance, Args_7 // "navigation.core.distance(_, to)"
					EmitMessage Outbound_Far, Args_8 // "Far(value)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: the same Program with every handle type imported by the host

The `handles` mapping imports all handle types of its set and nothing else, so the source imports the extension.

### Case description

```yaml
gesBlock: case
id: bytes-handle-types
kind: bytecodeSnapshot
sources:
  - name: bytes-handle-types.ges
    program: main
compile: {debugInfo: []}
handles: {schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\n"], resolvers: []}
```

### Source code under test

```ges
module main
import :navigation.core
on Go(unit as @Unit, size as :Size) {
  emit Hit(part: unit.name, width: size.width, owner: unit.owner)
  emit Far(value: :navigation.core.distance(:Point(1m, 2m), to: :Point(1m, 2m)))
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_unit:				.text "unit"
T_size:				.text "size"
T_Go:				.text "Go"
T_part:				.text "part"
T_width:			.text "width"
T_owner:			.text "owner"
T_Hit:				.text "Hit"
T_value:			.text "value"
T_Far:				.text "Far"
T_9:				.text "_"
T_to:				.text "to"
T_navigation_core_distance:	.text "navigation.core.distance"
T_Unit:				.text "Unit"
T__Unit:			.text "@Unit"
T_Size:				.text "Size"
T_name:				.text "name"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
U16_1:				.u16 []
U16_2:				.u16 [3, 4, 5]
U16_3:				.u16 [7]
U16_4:				.u16 [9, 10]
U16_5:				.u16 [29288, 21098, 56944, 50018]
Args_6:				.registers [r2, r3, r4]
Args_7:				.registers [r2, r3]
Args_8:				.registers [r4]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_unit, T_size] entry=Go // "Go(unit, size)"
Outbound_Hit:		.bind OutboundMessage id=0 name=T_Hit args=[T_part, T_width, T_owner] // "Hit(part, width, owner)"
Outbound_Far:		.bind OutboundMessage id=1 name=T_Far args=[T_value] // "Far(value)"
Extension_navigation_core_distance:	.bind ExtensionCall id=0 name=T_navigation_core_distance args=[T_9, T_to] // "navigation.core.distance(_, to)"
HandleType_Unit:	.bind HandleType id=none name=T_Unit hash=0xc362de70526a7268 entry=Go_3 // "@Unit"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(unit, size)
					RegisterLocals #3
					CastCustom r0, r0, T__Unit // "@Unit"
					CastCustom r1, r1, T_Size // "Size"
Go_3:				MemberAccess r2, T_name, r0 // "name"
					MemberAccess r3, T_width, r1 // "width"
					MemberAccess r4, T_owner, r0 // "owner"
					EmitMessage Outbound_Hit, Args_6 // "Hit(part, width, owner)"
					StageInteger #1, unit:meter
					StageInteger #2, unit:meter
					CreatePoint r2, #0
					StageInteger #1, unit:meter
					StageInteger #2, unit:meter
					CreatePoint r3, #0
					CallExternal r4, Extension_navigation_core_distance, Args_7 // "navigation.core.distance(_, to)"
					EmitMessage Outbound_Far, Args_8 // "Far(value)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: a member of a handle whose type is not imported

`unit.owner` reads as unknown, so `title` is a general member read.

### Case description

```yaml
gesBlock: case
id: bytes-member-unknown
kind: bytecodeSnapshot
sources:
  - name: bytes-member-unknown.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["@Unit"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
on Go(unit as :UnitState) { emit Out(title: unit.owner.title) }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_unit:				.text "unit"
T_Go:				.text "Go"
T_title:			.text "title"
T_Out:				.text "Out"
T_UnitState:		.text "UnitState"
T_owner:			.text "owner"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
Args_2:				.registers [r2]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_unit] entry=Go // "Go(unit)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_title] // "Out(title)"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(unit)
					RegisterLocals #2
					CastCustom r0, r0, T_UnitState // "UnitState"
					MemberAccess r1, T_owner, r0 // "owner"
					MemberAccess r2, T_title, r1 // "title"
					EmitMessage Outbound_Out, Args_2 // "Out(title)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: a further handle type makes a member read typed

With `@Team` imported as well the same read becomes one of the state of `@Team`, and the Program needs that type.

### Case description

```yaml
gesBlock: case
id: bytes-member-known
kind: bytecodeSnapshot
sources:
  - name: bytes-member-known.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["@Unit", "@Team"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
on Go(unit as :UnitState) { emit Out(title: unit.owner.title) }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_unit:				.text "unit"
T_Go:				.text "Go"
T_title:			.text "title"
T_Out:				.text "Out"
T_Team:				.text "Team"
T_UnitState:		.text "UnitState"
T_owner:			.text "owner"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
Args_2:				.registers [r2]
U16_3:				.u16 [24520, 21908, 31843, 39030]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_unit] entry=Go // "Go(unit)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_title] // "Out(title)"
HandleType_Team:	.bind HandleType id=none name=T_Team hash=0x98767c6355945fc8 entry=Go_3 // "@Team"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(unit)
					RegisterLocals #2
					CastCustom r0, r0, T_UnitState // "UnitState"
					MemberAccess r1, T_owner, r0 // "owner"
Go_3:				MemberAccess r2, T_title, r1 // "title"
					EmitMessage Outbound_Out, Args_2 // "Out(title)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: a projection names the handle type that has it

Only `@Unit` is imported.

### Case description

```yaml
gesBlock: case
id: bytes-projection-one
kind: bytecodeSnapshot
sources:
  - name: bytes-projection-one.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["@Unit"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
on Go(value) { emit Out(name: (value as :UnitDisplay).name) }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Go:				.text "Go"
T_name:				.text "name"
T_Out:				.text "Out"
T_Unit:				.text "Unit"
T_UnitDisplay:		.text "UnitDisplay"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
Args_2:				.registers [r2]
U16_3:				.u16 [29288, 21098, 56944, 50018]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_value] entry=Go // "Go(value)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_name] // "Out(name)"
HandleType_Unit:	.bind HandleType id=none name=T_Unit hash=0xc362de70526a7268 // "@Unit"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(value)
					RegisterLocals #2
					CastCustom r1, r0, T_UnitDisplay // "UnitDisplay"
					MemberAccess r2, T_name, r1 // "name"
					EmitMessage Outbound_Out, Args_2 // "Out(name)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: a projection names the first handle type that has it

With `@Hero` imported as well, which the set declares first, the cast names that one.

### Case description

```yaml
gesBlock: case
id: bytes-projection-first
kind: bytecodeSnapshot
sources:
  - name: bytes-projection-first.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\n"]
imports: ["@Unit", "@Hero"]
compile: {debugInfo: []}
```

### Source code under test

```ges
module main
on Go(value) { emit Out(name: (value as :UnitDisplay).name) }
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_value:			.text "value"
T_Go:				.text "Go"
T_name:				.text "name"
T_Out:				.text "Out"
T_Hero:				.text "Hero"
T_UnitDisplay:		.text "UnitDisplay"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
Args_2:				.registers [r2]
U16_3:				.u16 [52770, 58726, 17363, 13696]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_value] entry=Go // "Go(value)"
Outbound_Out:		.bind OutboundMessage id=0 name=T_Out args=[T_name] // "Out(name)"
HandleType_Hero:	.bind HandleType id=none name=T_Hero hash=0x358043d3e566ce22 // "@Hero"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

// compiler-generated
Go:					 // handler Go(value)
					RegisterLocals #2
					CastCustom r1, r0, T_UnitDisplay // "UnitDisplay"
					MemberAccess r2, T_name, r1 // "name"
					EmitMessage Outbound_Out, Args_2 // "Out(name)"
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: `by name` stands behind the names of an outbound import

In a script, in imports of the host and in what it opens. It compiles beside an import without it, and an opened message brings it to a plain import. `by` and `name` stay names elsewhere, also as module names.

### Case description

```yaml
gesBlock: case
id: by-name
sources:
  - name: by-name.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
kind: bytecode
imports: ["outbound Log by name from game", "outbound Events"]
open: ["outbound Events by name", "outbound Log", "inbound Hit"]
```

### Source code under test

```ges
module main
import outbound Log by name
import outbound Hit, Gone by name from game
import outbound Hit
import outbound Events by name; import inbound Hit
on Hit(by, name) { publish Log(by, name: name) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hit(by,name)"
    symbolKind: handler
    sourceName: by-name.ges
    line: 6
    column: 1
    endLine: 6
    endColumn: 49
```

---

## Test: `by name` belongs to an outbound import

An inbound import, one without a direction and every other kind of item refuse it where it stands; `partial` in an outbound import is refused as before.

### Case description

```yaml
gesBlock: case
id: by-name-misplaced
sources:
  - name: by-name-misplaced.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Hit by name
import Log by name
import :Size by   name
import outbound Log partial by name
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.invalidImport
    symbol: "by name"
    symbolKind: globalDefinition
    sourceName: by-name-misplaced.ges
    line: 2
    column: 20
    endLine: 2
    endColumn: 27
  - phase: validate
    code: validate.invalidImport
    symbol: "by name"
    symbolKind: globalDefinition
    sourceName: by-name-misplaced.ges
    line: 3
    column: 12
    endLine: 3
    endColumn: 19
  - phase: validate
    code: validate.invalidImport
    symbol: "by name"
    symbolKind: globalDefinition
    sourceName: by-name-misplaced.ges
    line: 4
    column: 14
    endLine: 4
    endColumn: 23
  - phase: validate
    code: validate.invalidImport
    symbol: "partial"
    symbolKind: globalDefinition
    sourceName: by-name-misplaced.ges
    line: 5
    column: 21
    endLine: 5
    endColumn: 28
```

---

## Test: an incomplete `by name` is a syntax error

`name` has to follow `by`, and nothing but `from` may follow `by name`. The other imports of the source are still read.

### Case description

```yaml
gesBlock: case
id: by-name-incomplete
sources:
  - name: by-name-incomplete.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import outbound Log by from game
import outbound Log by name partial
import outbound Log by name by name
import outbound Log from game by name
import game by name
import outbound Lgo by name
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: parse
    code: parse.syntax
    sourceName: by-name-incomplete.ges
    line: 2
    column: 24
  - phase: parse
    code: parse.syntax
    sourceName: by-name-incomplete.ges
    line: 3
    column: 29
  - phase: parse
    code: parse.syntax
    sourceName: by-name-incomplete.ges
    line: 4
    column: 29
  - phase: parse
    code: parse.syntax
    sourceName: by-name-incomplete.ges
    line: 5
    column: 31
  - phase: parse
    code: parse.syntax
    sourceName: by-name-incomplete.ges
    line: 6
    column: 13
  - phase: validate
    code: validate.unknownImport
    symbol: Lgo
    symbolKind: message
    sourceName: by-name-incomplete.ges
    line: 7
    column: 17
```
