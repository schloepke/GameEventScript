---
formatVersion: 1
suiteId: api.schema-modules
title: Modules of schema sources
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# Modules of schema sources

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the `module` declaration of schema sources: its place and name, the module of every declaration, formatting and that
nothing else depends on it. *Since: Unreleased.*

---

## Test: the module of every declaration

Every declaration with a description names the module of its source, an empty text where its source has none.

### Case description

```yaml
gesBlock: case
id: module-every-kind
schemaApi: {"sources": ["// The world of the game.\nmodule engine.world\ntags :Wind as (#calm, #storm)\ntype :Course as :Quantity(°)\nwire schema :Unit as { id: :Number integer between 0 and 255 key, wind: :Wind }\nprojection :UnitWind of :Unit as { wind }\nhandle @Unit of :Unit with id :Number integer between 0 and 255\nnetwork :Game as { server publishes :Unit latest }\nextension :navigation.core { function course(to: @Unit) -> :Course optional }\n", "module engine.damage\nconstant $most be 100\nwire message Hit(unit: @Unit, amount: :Number integer between 0 and $most)\nmessages Damage as (Hit)\nextension :navigation.core { predicate near(_ unit: @Unit) }\n", "abstract schema :Named as { name: :Text max 8 }\nmessage Ping()\n"], "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"modules": {"names": ["engine.world", "engine.damage"], "declarations": {":Unit": "engine.world", ":UnitWind": "engine.world", "@Unit": "engine.world", ":Game": "engine.world", ":navigation.core.course(to)": "engine.world", "Hit()": "engine.damage", "Damage()": "engine.damage", ":navigation.core.near(_)": "engine.damage", ":Named": "", "Ping()": ""}}}
```

---

## Test: the order of the modules

Modules stand in order of appearance, each once, also those of a source without declarations.

### Case description

```yaml
gesBlock: case
id: module-order
schemaApi: {"sources": ["module b.second\nschema :B as { a: :A }\n", "module a\nschema :A as { x: :Boolean }\n", "module b.second\nschema :C as { b: :B }\n", "module last", "schema :D as { c: :C }\n"], "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"modules": {"names": ["b.second", "a", "last"], "declarations": {":B": "b.second", ":A": "a", ":C": "b.second", ":D": ""}}}
```

---

## Test: sources without a module

A set need not have a module.

### Case description

```yaml
gesBlock: case
id: module-none
schemaApi: {"sources": ["schema :A as { x: :Boolean }\n"], "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"modules": {"names": [], "declarations": {":A": ""}}}
```

---

## Test: a module below another

`engine` does not include `engine.damage`: both are modules of their own.

### Case description

```yaml
gesBlock: case
id: module-parent
schemaApi: {"sources": ["module engine\nmessage A()\n", "module engine.damage\nmessage B()\n"], "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"modules": {"names": ["engine", "engine.damage"], "declarations": {"A()": "engine", "B()": "engine.damage"}}}
```

---

## Test: an extension namespace in two modules

Blocks of one namespace may stand in several modules; each declaration keeps its own.

### Case description

```yaml
gesBlock: case
id: module-extension-namespace
schemaApi: {"sources": ["module a\nextension :area { function find() -> :Number }\n", "module b\nextension :area { function find(_ at: :Number) -> :Number }\n"], "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"modules": {"names": ["a", "b"], "declarations": {":area.find()": "a", ":area.find(_)": "b"}}}
```

---

## Test: contents without a module

The canonical forms and hashes of a schema, its binding, a network and a handle type; `module` is an ordinary field name.

### Case description

```yaml
gesBlock: case
id: module-no-hash-a
schemaApi: {"sources": ["schema :Boat as {\n  id: :Number integer between 0 and 255 key\n  module: :Boolean\n  function: :Tag max 8 optional\n  predicate: :Text max 4\n}\nmessage Launch(extension: :Boat, function: :Boolean)\nhandle @Dock of :Boat with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Sea as {\n  server publishes :Tick latest\n  server owns @Dock\n}\n"], "root": "Boat", "network": "Sea", "handle": "Dock"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Boat\nfield id Number integer between 0e0 255e0 key\nfield module Boolean\nfield function Tag max 8 optional\nfield predicate Text max 4\n", "hash": "c7eff28ee77534f6", "network": {"canonical": "gesn1\nnetwork Sea\nroute server publishes Tick latest 0 d0a197bf58f5d666\nowns server Dock 78f57132e04ed5b1 c7eff28ee77534f6\nstore Dock server Boat 464d09e601160cd6\n", "hash": "5dba37341fb2a740"}, "handle": {"canonical": "gess1\nhandle Dock\nid Number integer between 0e0 255e0\nversion none\n", "hash": "78f57132e04ed5b1"}, "bindingHash": "464d09e601160cd6", "maxByteCount": 15}
```

---

## Test: contents with a module

The same declarations in a module have the same canonical forms and hashes.

### Case description

```yaml
gesBlock: case
id: module-no-hash-b
schemaApi: {"sources": ["module engine.sea\nschema :Boat as {\n  id: :Number integer between 0 and 255 key\n  module: :Boolean\n  function: :Tag max 8 optional\n  predicate: :Text max 4\n}\nmessage Launch(extension: :Boat, function: :Boolean)\nhandle @Dock of :Boat with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Sea as {\n  server publishes :Tick latest\n  server owns @Dock\n}\n"], "root": "Boat", "network": "Sea", "handle": "Dock"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Boat\nfield id Number integer between 0e0 255e0 key\nfield module Boolean\nfield function Tag max 8 optional\nfield predicate Text max 4\n", "hash": "c7eff28ee77534f6", "network": {"canonical": "gesn1\nnetwork Sea\nroute server publishes Tick latest 0 d0a197bf58f5d666\nowns server Dock 78f57132e04ed5b1 c7eff28ee77534f6\nstore Dock server Boat 464d09e601160cd6\n", "hash": "5dba37341fb2a740"}, "handle": {"canonical": "gess1\nhandle Dock\nid Number integer between 0e0 255e0\nversion none\n", "hash": "78f57132e04ed5b1"}, "bindingHash": "464d09e601160cd6", "maxByteCount": 15}
```

---

## Test: known hashes in a module

A module leaves the hashes of declarations that another suite pins without one.

### Case description

```yaml
gesBlock: case
id: module-known-hashes
schemaApi: {"sources": ["// Boats.\nmodule engine.sea\nschema :Boat as {\n  id: :Number integer between 0 and 255 key\n  extension: :Boolean\n  function: :Tag max 8 optional\n  predicate: :Text max 4\n}\nmessage Launch(extension: :Boat, function: :Boolean)\nhandle @Dock of :Boat with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Sea as {\n  server publishes :Tick latest\n  server owns @Dock\n}\n"], "root": "Boat", "network": "Sea", "handle": "Dock"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Boat\nfield id Number integer between 0e0 255e0 key\nfield extension Boolean\nfield function Tag max 8 optional\nfield predicate Text max 4\n", "hash": "7b8d87850f43926f", "bindingHash": "5b78550bf82d6940", "network": {"canonical": "gesn1\nnetwork Sea\nroute server publishes Tick latest 0 d0a197bf58f5d666\nowns server Dock 78f57132e04ed5b1 7b8d87850f43926f\nstore Dock server Boat 5b78550bf82d6940\n", "hash": "1eb66c4b80a0fdfa"}, "handle": {"canonical": "gess1\nhandle Dock\nid Number integer between 0e0 255e0\nversion none\n", "hash": "78f57132e04ed5b1"}}
```

---

## Test: the bytes of a value

A module changes no encoding.

### Case description

```yaml
gesBlock: case
id: module-encoding
schemaApi: {"sources": ["module engine\nwire schema :Mark as { x: :Number integer between 0 and 255, on: :Boolean }\n"], "root": "Mark", "encode": {"type": ":Mark", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "on", "value": {"type": ":Boolean", "value": true}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Mark\nfield x Number integer between 0e0 255e0\nfield on Boolean\n", "hash": "cc8991dabbe4a3a2", "bindingHash": "df48462c0133ce4f", "maxByteCount": 2, "encoded": {"bytes": "0501"}}
```

---

## Test: a document of a schema in a module

A document names a schema without its module.

### Case description

```yaml
gesBlock: case
id: module-document
schemaApi: {"sources": ["module engine\nschema :Mark as { x: :Number }\n"], "document": ":Schema(:Mark)\nx: 1\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: added fields from another module

A block may add fields from any module; the fields belong to the schema and so to its module.

### Case description

```yaml
gesBlock: case
id: module-extend
schemaApi: {"sources": ["module engine.units\nopen schema :Unit as { id: :Text }\n", "module mods.armor\nextend schema :Unit with { armor: :Number optional }\n"], "root": "Unit", "bind": false, "describe": true, "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"modules": {"names": ["engine.units", "mods.armor"], "declarations": {":Unit": "engine.units"}}, "canonical": "gess1\nschema Unit\nfield id Text\n", "hash": "d52cc40ad4f1eedd", "description": {"name": "Unit", "kind": "Schema", "open": true, "extensionHash": "94d185978394f122", "fields": [{"name": "id", "alternatives": [{"kind": "Text"}]}, {"name": "armor", "alternatives": [{"kind": "Number"}], "optional": true, "addedBy": {"source": "schema1.gess", "line": 2, "column": 1}}]}}
```

---

## Test: one name in two modules

A module is no namespace: names are unique over the whole set.

### Case description

```yaml
gesBlock: case
id: module-duplicate
schemaApi: {"sources": ["module a\nschema :Unit as { id: :Text }\n", "module b\nschema :Unit as { id: :Text }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema1.gess"}}
```

---

## Test: `module` as a name

Behind the module declaration the word is an ordinary name of fields, arguments, labels, lets, parameters and roles.

### Case description

```yaml
gesBlock: case
id: module-names
schemaApi: {"sources": ["module engine.message.schema\nconstant $module be 4\nparameter module: :Number\nwire(module) schema :A as { module: :Number integer between 0 and module, other: :Number integer between 0 and $module }\nprojection :B of :A as { module }\nmessage C(module: :Boolean)\nextension :module.area { function module(module: :Text) -> :Number }\n"], "format": true, "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"modules": {"names": ["engine.message.schema"], "declarations": {":A": "engine.message.schema", ":B": "engine.message.schema", "C()": "engine.message.schema", ":module.area.module(module)": "engine.message.schema"}}, "formatted": ["module engine.message.schema\n\nconstant $module be 4\n\nparameter module: :Number\n\nwire(module) schema :A as {\n  module: :Number integer between 0 and module\n  other: :Number integer between 0 and $module\n}\n\nprojection :B of :A as {\n  module\n}\n\nmessage C(module: :Boolean)\n\nextension :module.area {\n  function module(module: :Text) → :Number\n}\n"]}
```

---

## Test: the formatted module

The module stands first, followed by an empty line where declarations follow.

### Case description

```yaml
gesBlock: case
id: module-format
schemaApi: {"sources": ["﻿ // first\n\n  module\tengine.damage2 // the module\nconstant $a be 1\nconstant $b be 2\nmessage Hit()", "module engine", "// nothing\n"], "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"formatted": ["module engine.damage2\n\nconstant $a be 1\nconstant $b be 2\n\nmessage Hit()\n", "module engine\n", ""]}
```

---

## Test: a late module

A module declaration stands before every other declaration.

### Case description

```yaml
gesBlock: case
id: module-late
schemaApi: {"sources": ["message Hit()\nmodule engine\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a second module

A source has at most one module declaration.

### Case description

```yaml
gesBlock: case
id: module-second
schemaApi: {"sources": ["module engine\nmodule engine\nmessage Hit()\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a module with a role

A module takes no role.

### Case description

```yaml
gesBlock: case
id: module-role
schemaApi: {"sources": ["wire module engine\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 6, "source": "schema0.gess"}}
```

---

## Test: a module without a name

The name follows on the same line.

### Case description

```yaml
gesBlock: case
id: module-invalid-missing
schemaApi: {"sources": ["module\nengine\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 7, "source": "schema0.gess"}}
```

---

## Test: an uppercase segment

Segments have lowercase letters and digits only, as in a script.

### Case description

```yaml
gesBlock: case
id: module-invalid-uppercase
schemaApi: {"sources": ["module engine.Damage\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 15, "source": "schema0.gess"}}
```

---

## Test: an uppercase letter inside

No segment has an uppercase letter.

### Case description

```yaml
gesBlock: case
id: module-invalid-camel
schemaApi: {"sources": ["module gameEngine\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 8, "source": "schema0.gess"}}
```

---

## Test: a segment that starts with a digit

A segment starts with a letter.

### Case description

```yaml
gesBlock: case
id: module-invalid-digit
schemaApi: {"sources": ["module engine.2d\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 15, "source": "schema0.gess"}}
```

---

## Test: an underscore

A name has no underscore.

### Case description

```yaml
gesBlock: case
id: module-invalid-underscore
schemaApi: {"sources": ["module game_engine\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 12, "source": "schema0.gess"}}
```

---

## Test: a trailing dot

A dot is followed by a segment.

### Case description

```yaml
gesBlock: case
id: module-invalid-trailing
schemaApi: {"sources": ["module engine.\nmessage Hit()\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 15, "source": "schema0.gess"}}
```

---

## Test: a doubled dot

No segment is empty.

### Case description

```yaml
gesBlock: case
id: module-invalid-doubled
schemaApi: {"sources": ["module engine..damage\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 15, "source": "schema0.gess"}}
```

---

## Test: a space in the name

The name is contiguous.

### Case description

```yaml
gesBlock: case
id: module-invalid-spaced
schemaApi: {"sources": ["module engine .damage\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 15, "source": "schema0.gess"}}
```

---

## Test: a quoted name

A name takes no backticks.

### Case description

```yaml
gesBlock: case
id: module-invalid-quoted
schemaApi: {"sources": ["module `engine`\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 8, "source": "schema0.gess"}}
```

---

## Test: a keyword as a segment

A script could not name such a module: `on` is a GES keyword.

### Case description

```yaml
gesBlock: case
id: module-invalid-keyword
schemaApi: {"sources": ["module engine.on\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 15, "source": "schema0.gess"}}
```

---

## Test: the module of GES

`ges` belongs to GES.

### Case description

```yaml
gesBlock: case
id: module-reserved
schemaApi: {"sources": ["message Hit()\n", "// Not ours.\nmodule ges\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.reservedName", "line": 2, "column": 1, "source": "schema1.gess"}}
```

---

## Test: a module below `ges`

So does every module below it.

### Case description

```yaml
gesBlock: case
id: module-reserved-below
schemaApi: {"sources": ["module ges.build\nmessage Hit()\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.reservedName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: modules that only resemble it

Whole segments count, and only the first.

### Case description

```yaml
gesBlock: case
id: module-reserved-near
schemaApi: {"sources": ["module gesture\n", "module engine.ges\n"], "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"modules": {"names": ["gesture", "engine.ges"], "declarations": {}}}
```
