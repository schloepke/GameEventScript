---
formatVersion: 1
suiteId: compile.import-sets
title: "Named sets of imports"
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [imports, schemas, diagnostics]
---

# Named sets of imports

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify what a [named set of imports](../../../specs/Language.md#sets-of-imports) brings when a host names it in place of an import: its
entries, the sets it includes, what it opens to scripts, the errors located in its `imports` block, and that a script cannot name one. The
declaration of the block itself belongs to [api.schema-import-sets](../api/schema-import-sets.md). Case setup:
[import setup](../../../specs/Conformance/MarkdownFormat.md#import-setup).

---

## Test: a set brings its entries and those of the sets it includes

`Drones` includes `Common`, which imports `:Size`: the validator knows its field, a Number and no predicate.

### Case description

```yaml
gesBlock: case
id: set-brings-its-entries
sources:
  - name: set-brings-its-entries.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["Drones"]
```

### Source code under test

```ges
module main
predicate wide(value as :Size) be value.width
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidPredicate", "symbol": "wide", "sourceName": "set-brings-its-entries.ges", "line": 2, "column": 35}
```

---

## Test: a set opens what it says and closes the rest

A script imports what the entries after `open` name. `@Unit` is imported by the host, `outbound Gone` is neither.

### Case description

```yaml
gesBlock: case
id: set-opens
sources:
  - name: set-opens.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["Drones"]
```

### Source code under test

```ges
module main
import :area
import outbound Hit
import @Unit
import outbound Gone
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": "Gone", "sourceName": "set-opens.ges", "line": 5, "column": 17}
```

---

## Test: a set without open closes everything else

`Common` opens nothing, so a script imports only what the host already did.

### Case description

```yaml
gesBlock: case
id: set-without-open
sources:
  - name: set-without-open.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["Common"]
```

### Source code under test

```ges
module main
import :Size
import :area
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": ":area", "sourceName": "set-without-open.ges", "line": 3, "column": 8}
```

---

## Test: several sets open together

Every set among the standard imports adds what it opens, in any place of the list.

### Case description

```yaml
gesBlock: case
id: several-sets-open
sources:
  - name: several-sets-open.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports A { open :area }\nimports B { open outbound Hit }\n"]
imports: ["A", "engine.world", "B"]
```

### Source code under test

```ges
module main
import :area
import outbound Hit
import outbound Gone
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": "Gone", "sourceName": "several-sets-open.ges", "line": 4, "column": 17}
```

---

## Test: an open list of the host replaces what sets open

The list of the host is final, whatever a set says.

### Case description

```yaml
gesBlock: case
id: host-open-replaces
sources:
  - name: host-open-replaces.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["Drones"]
open: ["outbound Gone"]
```

### Source code under test

```ges
module main
import :area
import outbound Gone
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": ":area", "sourceName": "host-open-replaces.ges", "line": 2, "column": 8}
```

---

## Test: an empty open list of the host opens nothing

An empty list is a list, so it closes what the set opens.

### Case description

```yaml
gesBlock: case
id: host-open-empty
sources:
  - name: host-open-empty.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["Drones"]
open: []
```

### Source code under test

```ges
module main
import :area
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": ":area", "sourceName": "host-open-empty.ges", "line": 2, "column": 8}
```

---

## Test: a set in an open list opens what it imports

In a list of what is open a set stands for its imports; what it opens itself does not count there.

### Case description

```yaml
gesBlock: case
id: set-in-open-list
sources:
  - name: set-in-open-list.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: []
open: ["Drones"]
```

### Source code under test

```ges
module main
import :Size
import inbound Hit
import :area
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": ":area", "sourceName": "set-in-open-list.ges", "line": 4, "column": 8}
```

---

## Test: a set opens what another set imports

`open` before the name of a set opens its imports, without importing them.

### Case description

```yaml
gesBlock: case
id: set-opens-a-set
sources:
  - name: set-opens-a-set.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\nimports Free { open Drones }\n"]
imports: ["Free"]
```

### Source code under test

```ges
module main
import :Size
import :area
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.importNotOpen", "symbol": ":area", "sourceName": "set-opens-a-set.ges", "line": 3, "column": 8}
```

---

## Test: schemas with sets that no host names

Without an open list and without a set among the imports everything stays open.

### Case description

```yaml
gesBlock: case
id: without-a-set-all-open
sources:
  - name: without-a-set-all-open.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["engine.world"]
```

### Source code under test

```ges
module main
import :area
import outbound Gone
import :Nope
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nope", "sourceName": "without-a-set-all-open.ges", "line": 4, "column": 8}
```

---

## Test: a script cannot name a set

A set is for the host. The error says so where the set is no secret: everything is open, or the host names it.

### Case description

```yaml
gesBlock: case
id: script-names-a-set
sources:
  - name: script-names-a-set.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: []
```

### Source code under test

```ges
module main
import Common
import inbound Drones
import Common from engine.scripts
import Common partial
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Common", "sourceName": "script-names-a-set.ges", "line": 2, "column": 8}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Drones", "sourceName": "script-names-a-set.ges", "line": 3, "column": 16}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Common", "sourceName": "script-names-a-set.ges", "line": 4, "column": 8}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "partial", "sourceName": "script-names-a-set.ges", "line": 5, "column": 15}
```

---

## Test: a script names the set of the host

The host names `Drones`, which includes `Common`.

### Case description

```yaml
gesBlock: case
id: script-names-the-used-set
sources:
  - name: script-names-the-used-set.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["Drones"]
```

### Source code under test

```ges
module main
import Drones
import Common
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Drones", "sourceName": "script-names-the-used-set.ges", "line": 2, "column": 8}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Common", "sourceName": "script-names-the-used-set.ges", "line": 3, "column": 8}
```

---

## Test: a script names a set it may not know

`Drones` is not in use, so the errors are those of a name that no schema declares.

### Case description

```yaml
gesBlock: case
id: script-names-a-hidden-set
sources:
  - name: script-names-a-hidden-set.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["Common"]
```

### Source code under test

```ges
module main
import Drones
import inbound Drones
import inbound Nope
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Drones", "sourceName": "script-names-a-hidden-set.ges", "line": 2, "column": 8}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "Drones", "sourceName": "script-names-a-hidden-set.ges", "line": 3, "column": 16}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "Nope", "sourceName": "script-names-a-hidden-set.ges", "line": 4, "column": 16}
```

---

## Test: errors in a set

They have the codes of imports and stand in the schema, at the name of the entry, also after a comment and in a set that is included. Each is reported once.

### Case description

```yaml
gesBlock: case
id: errors-in-a-set
sources:
  - name: errors-in-a-set.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Broken {\n  :Nope // a comment\n  open engine.nowhere\n  :Size, Hit\n  Inner, Inner\n}\nimports Inner { inbound Hit, Gon }\n"]
imports: ["Broken", "Inner", "Broken"]
```

### Source code under test

```ges
module main
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nope", "sourceName": "schemas-3.gess", "line": 3, "column": 3}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "engine.nowhere", "sourceName": "schemas-3.gess", "line": 4, "column": 8}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Hit", "sourceName": "schemas-3.gess", "line": 5, "column": 10}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "Gon", "sourceName": "schemas-3.gess", "line": 8, "column": 30}
```

---

## Test: what a set opens is not read beside a list of the host

The list of the host replaces it, so its errors do not count.

### Case description

```yaml
gesBlock: case
id: errors-in-an-unused-open
sources:
  - name: errors-in-an-unused-open.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports A {\n  open engine.nowhere\n  engine.world\n}\n"]
imports: ["A"]
open: []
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
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nope", "sourceName": "errors-in-an-unused-open.ges", "line": 2, "column": 8}
```

---

## Test: errors in a set that nobody names

A compilation reads only the sets it uses.

### Case description

```yaml
gesBlock: case
id: errors-in-an-unused-set
sources:
  - name: errors-in-an-unused-set.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports A { engine.nowhere }\n"]
imports: ["engine.world"]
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
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nope", "sourceName": "errors-in-an-unused-set.ges", "line": 2, "column": 8}
```

---

## Test: a host misnames a set

A set has no direction, no form and one module.

### Case description

```yaml
gesBlock: case
id: host-misnames-a-set
sources:
  - name: host-misnames-a-set.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports Common { engine.world, inbound DamageEvents }\nimports Drones {\n  Common\n  open engine.damage, outbound Hit\n}\n"]
imports: ["inbound Common", "Common from engine.world", "Commn", "Common partial", "Common from engine.scripts"]
```

### Source code under test

```ges
module main
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Common", "sourceName": "imports", "line": 1, "column": 9}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "Common", "sourceName": "imports", "line": 2, "column": 1}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "Commn", "sourceName": "imports", "line": 3, "column": 1}
  - {"phase": "validate", "code": "validate.invalidImport", "symbol": "partial", "sourceName": "imports", "line": 4, "column": 8}
```

---

## Test: a set of a source without a module

It is named without `from`.

### Case description

```yaml
gesBlock: case
id: set-without-a-module
sources:
  - name: set-without-a-module.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "imports Bare { :Size }\n"]
imports: ["Bare", "Bare from engine.world"]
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
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": "Bare", "sourceName": "imports", "line": 2, "column": 1}
  - {"phase": "validate", "code": "validate.unknownImport", "symbol": ":Nope", "sourceName": "set-without-a-module.ges", "line": 2, "column": 8}
```

---

## Test: forms of messages in a set

`partial` and `leading` work as in every import, and two different forms conflict where the second one stands.

### Case description

```yaml
gesBlock: case
id: forms-in-a-set
sources:
  - name: forms-in-a-set.ges
    program: main
schemas: ["module engine.world\nschema :Size as { width: :Number integer between 0 and 99 }\nschema :Unit as { name: :Text max 8 }\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n", "module engine.damage\nmessage Hit(part: :Text max 8)\nmessage Gone(part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nextension :area { function size(_ of: :Size) -> :Number }\n", "module engine.scripts\nimports A {\n  inbound DamageEvents leading (unit)\n}\nimports B {\n  inbound Hit leading (drone)\n}\n"]
imports: ["A", "B"]
```

### Source code under test

```ges
module main
on Hit(unit, part) { }
on Gone(part, more) { }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - {"phase": "validate", "code": "validate.conflictingImport", "symbol": "Hit", "sourceName": "schemas-3.gess", "line": 6, "column": 11}
```

---

## Test: a set compiles to the bytes of the imports written out

The Program is that of [`compile.imports/bytes-projection-first`](imports.md), whose host writes the same imports.

### Case description

```yaml
gesBlock: case
id: set-bytes
kind: bytecodeSnapshot
sources:
  - name: set-bytes.ges
    program: main
schemas: ["module engine.world\nconstant $most be 100\ntags :Color as (#red, #blue)\ntype :Speed as :Number integer between 0 and 9\nabstract schema :Named as { name: :Text max 16 }\nwire schema :Size as { width: :Number integer between 0 and 99 }\nschema :TeamState as { title: :Text max 16 }\nschema :Obstacle as { hardness: :Number integer between 0 and 9 }\nopen schema :UnitState as { with :Named, size: :Size, owner: @Team, hp: :Number integer between 0 and $most }\nextend schema :UnitState with { shield: :Size optional }\nschema :Scan as { target: :Size | :Failure(#blocked) with :Obstacle }\nprojection :UnitDisplay of :UnitState as { name, owner }\nhandle @Team of :TeamState with id :Number integer between 1 and 9\nhandle @Hero of :UnitState with id :Number integer between 1 and 9\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\n", "module engine.damage\nschema :Contact as { size: :Size, near: :Boolean }\nmessage Hit(part: :Text max 8, force: :Number integer between 0 and 9 optional)\nmessage Gone(_ part: :Text max 8)\nmessages DamageEvents as (Hit, Gone)\nmessages DamageCommands(ids: :List(:Number integer between 0 and 9) max 4) as (Hit)\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m) }\nnetwork :Game as { server publishes :Size latest }\n", "module engine.perception\nmessage Seen(target: :Size)\nmessages SenseEvents as (Seen)\nextension :navigation.core { predicate near(_ from: :Point(m), at: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "message Ping()\nschema :Loose as { size: :Size }\nimports Heroes { @Hero, open @Team }\nimports Views {\n  @Unit\n  Heroes\n}\n"]
imports: ["Views"]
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
