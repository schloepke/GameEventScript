---
formatVersion: 1
suiteId: api.schema-externals
title: External types of schemas
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# External types of schemas

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the `external` blocks of schema sources: their grammar, fields, constructors and the word `unit`, their description and
formatting, where their names stand, that no hash contains them, and the
[check of a registry](../../../specs/PublicApi.md#registry-check) against them. *Since: Unreleased.*

---

## Test: the described model

A type lists its fields and constructors in source order. An argument without a type takes those of its field, `optional` included; one
with a type replaces them. A constructor's signature holds its labels in scalar order.

### Case description

```yaml
gesBlock: case
id: external-model
requires:
  optional: [external-declarations]
schemaApi: {"sources": ["module game.navigation\nexternal :Route as {\n  length: :Quantity(m)\n  stops: :List(:Point(m)), next: :Route optional\n  key: :Text | :Nothing\n  constructor (stops, length)\n  constructor (stops: :List(:Point(m) | :Route), next)\n  constructor ()\n}\n"], "externals": true, "modules": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"externals": [{"name": "Route", "fields": [{"name": "length", "alternatives": [{"kind": "Quantity", "unit": "meter"}]}, {"name": "stops", "alternatives": [{"kind": "List", "element": [{"kind": "Point", "unit": "meter"}]}]}, {"name": "next", "alternatives": [{"kind": "External", "external": "Route"}], "optional": true}, {"name": "key", "alternatives": [{"kind": "Text"}, {"kind": "Nothing"}]}], "constructors": [{"signature": "Route(length,stops)", "arguments": [{"name": "stops", "alternatives": [{"kind": "List", "element": [{"kind": "Point", "unit": "meter"}]}]}, {"name": "length", "alternatives": [{"kind": "Quantity", "unit": "meter"}]}]}, {"signature": "Route(next,stops)", "arguments": [{"name": "stops", "alternatives": [{"kind": "List", "element": [{"kind": "Point", "unit": "meter"}, {"kind": "External", "external": "Route"}]}]}, {"name": "next", "alternatives": [{"kind": "External", "external": "Route"}], "optional": true}]}, {"signature": "Route()", "arguments": []}]}], "modules": {"names": ["game.navigation"], "declarations": {":Route": "game.navigation"}}}
```

---

## Test: names that join segments with underscores

An external type name follows the grammar of type names.

### Case description

```yaml
gesBlock: case
id: external-underscore-names
requires:
  optional: [external-declarations]
schemaApi: {"sources": ["external :Unit_Weapon as {}\nexternal :Unit_Weapon_Sniper as {}\nexternal :Unit_Type1 as {}\n"], "externals": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"externals": [{"name": "Unit_Weapon"}, {"name": "Unit_Weapon_Sniper"}, {"name": "Unit_Type1"}]}
```

---

## Test: members in any order and types without some of them

Fields and constructors mix in any order, on lines or behind commas. A type has any number of both; `constructor` before `:` is a field and
`external` a name like any other.

### Case description

```yaml
gesBlock: case
id: external-members
requires:
  optional: [external-declarations]
schemaApi: {"sources": ["external :Empty as { }\nexternal :Opaque as {\n  // only read\n  constructor: :Boolean, external: :Number\n  unit: :Text\n}\nexternal :Mixed as { constructor (b), a: :Number, constructor (a, b), b: :Number }\nexternal :Made as { constructor () }\nmessage External(external: :Number, constructor: :Boolean, unit: :Text max 4)\n"], "externals": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"externals": [{"name": "Empty"}, {"name": "Opaque", "fields": [{"name": "constructor", "alternatives": [{"kind": "Boolean"}]}, {"name": "external", "alternatives": [{"kind": "Number"}]}, {"name": "unit", "alternatives": [{"kind": "Text"}]}]}, {"name": "Mixed", "fields": [{"name": "a", "alternatives": [{"kind": "Number"}]}, {"name": "b", "alternatives": [{"kind": "Number"}]}], "constructors": [{"signature": "Mixed(b)", "arguments": [{"name": "b", "alternatives": [{"kind": "Number"}]}]}, {"signature": "Mixed(a,b)", "arguments": [{"name": "a", "alternatives": [{"kind": "Number"}]}, {"name": "b", "alternatives": [{"kind": "Number"}]}]}]}, {"name": "Made", "constructors": [{"signature": "Made()", "arguments": []}]}]}
```

---

## Test: what a field names

A field and an argument take every type of an extension's argument: free forms, closed tags, unions with labels, schemas, handle types, tag
sets, named types and external types declared anywhere in the set.

### Case description

```yaml
gesBlock: case
id: external-types
requires:
  optional: [external-declarations]
schemaApi: {"sources": ["external :Survey as {\n  site: :Site\n  dock: @Dock\n  wind: :Wind\n  course: :Course\n  route: :Route | :Nothing\n  pick: near: :Point(m) | far: :Vector(m)\n  kinds: :Tag(#a, #b)\n  marks: :Flags(#a, #b)\n  count: :Number integer\n  area: :Box(m)\n  data: :Map\n}\n", "schema :Site as { id: :Text }\nhandle @Dock with id :Text max 8\ntags :Wind as (#calm, #storm)\ntype :Course as :Number | :Tag\nexternal :Route as { }\n"], "externals": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"externals": [{"name": "Survey", "fields": [{"name": "site", "alternatives": [{"kind": "Reference", "schema": "Site"}]}, {"name": "dock", "alternatives": [{"kind": "Handle"}]}, {"name": "wind", "alternatives": [{"kind": "Tag", "tags": ["calm", "storm"]}]}, {"name": "course", "alternatives": [{"kind": "Number"}, {"kind": "Tag"}]}, {"name": "route", "alternatives": [{"kind": "External", "external": "Route"}, {"kind": "Nothing"}]}, {"name": "pick", "alternatives": [{"kind": "Point", "unit": "meter"}, {"kind": "Vector", "unit": "meter"}]}, {"name": "kinds", "alternatives": [{"kind": "Tag", "tags": ["a", "b"]}]}, {"name": "marks", "alternatives": [{"kind": "Flags", "tags": ["a", "b"]}]}, {"name": "count", "alternatives": [{"kind": "Number", "integer": true}]}, {"name": "area", "alternatives": [{"kind": "Box", "unit": "meter"}]}, {"name": "data", "alternatives": [{"kind": "Map"}]}]}, {"name": "Route"}]}
```

---

## Test: extensions name external types

Arguments, results and Lists of an extension name an external type, also one of a later source.

### Case description

```yaml
gesBlock: case
id: external-in-extensions
requires:
  optional: [external-declarations]
schemaApi: {"sources": ["extension :navigation {\n  function route(from: :Point(m), via: :List(:Route) optional) -> :Route optional\n  predicate open(_ route: :Route | :Text)\n}\n", "external :Route as { length: :Quantity(m) }\n"], "extensions": true, "externals": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "navigation.route(from,via)", "optional": true, "result": [{"kind": "External", "external": "Route"}], "arguments": [{"name": "from", "alternatives": [{"kind": "Point", "unit": "meter"}]}, {"name": "via", "alternatives": [{"kind": "List", "element": [{"kind": "External", "external": "Route"}]}], "optional": true}]}, {"signature": "navigation.open(_)", "arguments": [{"name": "route", "alternatives": [{"kind": "External", "external": "Route"}, {"kind": "Text"}], "unlabeled": true}]}], "externals": [{"name": "Route"}]}
```

---

## Test: the word unit

`unit` stands for one unit or none in the parentheses of every type with a unit, in external types and extensions.

### Case description

```yaml
gesBlock: case
id: external-unit
requires:
  optional: [external-declarations]
schemaApi: {"sources": ["external :Ring as {\n  center: :Point(unit)\n  radius: :Quantity( unit )\n  constructor (center, radius: :Quantity(unit) | :Quantity(m) integer)\n}\nextension :area {\n  function size(_ of: :Box(unit) | :Poly(unit) | :Disc(unit)) -> :Vector(unit)\n}\n"], "extensions": true, "externals": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "area.size(_)", "result": [{"kind": "Vector", "freeUnit": true}], "arguments": [{"name": "of", "alternatives": [{"kind": "Box", "freeUnit": true}, {"kind": "Poly", "freeUnit": true}, {"kind": "Disc", "freeUnit": true}], "unlabeled": true}]}], "externals": [{"name": "Ring", "fields": [{"name": "center", "alternatives": [{"kind": "Point", "freeUnit": true}]}, {"name": "radius", "alternatives": [{"kind": "Quantity", "freeUnit": true}]}], "constructors": [{"signature": "Ring(center,radius)", "arguments": [{"name": "center", "alternatives": [{"kind": "Point", "freeUnit": true}]}, {"name": "radius", "alternatives": [{"kind": "Quantity", "freeUnit": true}, {"kind": "Quantity", "unit": "meter", "integer": true}]}]}]}]}
```

---

## Test: units tell spatial types of a union apart

In an extension or external type a union may hold one spatial type with several units and without one. The word `unit` counts as a unit of
its own.

### Case description

```yaml
gesBlock: case
id: external-unit-unions
requires:
  optional: [external-declarations]
schemaApi: {"sources": ["extension :area {\n  function mark(at: :Point(m) | :Point | :Vector | :Vector(m) | :Vector(m/s)) -> :Box(m) | :Box | :Box(unit)\n}\nexternal :Mark as { at: :Point(m) | :Point }\n"], "extensions": true, "externals": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "area.mark(at)", "result": [{"kind": "Box", "unit": "meter"}, {"kind": "Box"}, {"kind": "Box", "freeUnit": true}], "arguments": [{"name": "at", "alternatives": [{"kind": "Point", "unit": "meter"}, {"kind": "Point"}, {"kind": "Vector"}, {"kind": "Vector", "unit": "meter"}, {"kind": "Vector", "unit": "meterPerSecond"}]}]}], "externals": [{"name": "Mark", "fields": [{"name": "at", "alternatives": [{"kind": "Point", "unit": "meter"}, {"kind": "Point"}]}]}]}
```

---

## Test: a spatial type with one unit twice

A union names a type with one unit once; outside extensions and external types a unit tells only Quantities apart.

### Case description

```yaml
gesBlock: case
id: external-union-error-0
schemaApi: {"sources": ["extension :area { function mark(at: :Point(m) | :Point(m)) -> :Nothing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 49, "source": "schema0.gess"}}
```

---

## Test: unit twice

A union names a type with one unit once; outside extensions and external types a unit tells only Quantities apart.

### Case description

```yaml
gesBlock: case
id: external-union-error-1
schemaApi: {"sources": ["external :Mark as { at: :Quantity(unit) | :Quantity(unit) }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 43, "source": "schema0.gess"}}
```

---

## Test: one external type twice

A union names a type with one unit once; outside extensions and external types a unit tells only Quantities apart.

### Case description

```yaml
gesBlock: case
id: external-union-error-2
schemaApi: {"sources": ["external :Mark as { next: :Mark | :Mark }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 35, "source": "schema0.gess"}}
```

---

## Test: Points of two units in a schema

A union names a type with one unit once; outside extensions and external types a unit tells only Quantities apart.

### Case description

```yaml
gesBlock: case
id: external-union-error-3
schemaApi: {"sources": ["schema :Mark as { at: :Point(m) | :Point }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 35, "source": "schema0.gess"}}
```

---

## Test: Points of two units in a named type

A union names a type with one unit once; outside extensions and external types a unit tells only Quantities apart.

### Case description

```yaml
gesBlock: case
id: external-union-error-4
schemaApi: {"sources": ["type :At as :Point(m) | :Point\nextension :area { function mark(at: :At) -> :Nothing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 25, "source": "schema0.gess"}}
```

---

## Test: an optional union with Nothing

A union with Nothing is not optional as well.

### Case description

```yaml
gesBlock: case
id: external-optional-union
schemaApi: {"sources": ["external :Mark as { at: :Text | :Nothing optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 21, "source": "schema0.gess"}}
```

---

## Test: an optional argument with Nothing

An argument with a type of its own follows the same rule.

### Case description

```yaml
gesBlock: case
id: external-optional-argument
schemaApi: {"sources": ["external :Mark as {\n  at: :Text\n  constructor (at: :Text | :Nothing optional)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 3, "column": 16, "source": "schema0.gess"}}
```

---

## Test: the recommended layout

Fields come before constructors, each on a line, in their written order. A constructor wider than 100 characters breaks like a member of an
extension.

### Case description

```yaml
gesBlock: case
id: external-format
schemaApi: {"sources": ["external   :Ring as{constructor(center,radius:  :Quantity( unit ) optional),center::Point(unit),constructor ( )\n  radius: :Quantity(unit)|:Number}\nexternal :Empty as {}\nexternal :Long as {\n  constructor (firstCorner, secondCorner: :Point(unit), thirdCorner, fourthCorner, fifthCorner: :List(:Long))\n  firstCorner: :Point(m), secondCorner: :Point, thirdCorner: :Point, fourthCorner: :Point, fifthCorner: :List\n}\n"], "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"formatted": ["external :Ring as {\n  center: :Point(unit)\n  radius: :Quantity(unit) | :Number\n  constructor (center, radius: :Quantity(unit) optional)\n  constructor ()\n}\n\nexternal :Empty as {\n}\n\nexternal :Long as {\n  firstCorner: :Point(m)\n  secondCorner: :Point\n  thirdCorner: :Point\n  fourthCorner: :Point\n  fifthCorner: :List\n  constructor (\n    firstCorner,\n    secondCorner: :Point(unit),\n    thirdCorner,\n    fourthCorner,\n    fifthCorner: :List(:Long)\n  )\n}\n"]}
```

---

## Test: contents without an external type

The reference for the next case.

### Case description

```yaml
gesBlock: case
id: external-no-hash-a
schemaApi: {"sources": ["schema :Boat as { id: :Number integer between 0 and 255 key }\nhandle @Dock of :Boat with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Sea as {\n  server publishes :Tick latest\n  server owns @Dock\n}\n"], "root": "Boat", "network": "Sea", "handle": "Dock"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Boat\nfield id Number integer between 0e0 255e0 key\n", "hash": "7b44125c02d6a71c", "bindingHash": "ce10c91668374153", "network": {"canonical": "gesn1\nnetwork Sea\nroute server publishes Tick latest 0 d0a197bf58f5d666\nowns server Dock 78f57132e04ed5b1 7b44125c02d6a71c\nstore Dock server Boat ce10c91668374153\n", "hash": "f0bb724b37058e29"}, "handle": {"canonical": "gess1\nhandle Dock\nid Number integer between 0e0 255e0\nversion none\n", "hash": "78f57132e04ed5b1"}}
```

---

## Test: contents with an external type

The canonical forms and hashes are those of the previous case.

### Case description

```yaml
gesBlock: case
id: external-no-hash-b
schemaApi: {"sources": ["external :Arc as { boat: :Boat, dock: @Dock, start: :Quantity(unit), constructor (start) }\nschema :Boat as { id: :Number integer between 0 and 255 key }\nhandle @Dock of :Boat with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Sea as {\n  server publishes :Tick latest\n  server owns @Dock\n}\nextension :sea { function arc(_ of: :Boat) -> :Arc }\n"], "root": "Boat", "network": "Sea", "handle": "Dock"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Boat\nfield id Number integer between 0e0 255e0 key\n", "hash": "7b44125c02d6a71c", "bindingHash": "ce10c91668374153", "network": {"canonical": "gesn1\nnetwork Sea\nroute server publishes Tick latest 0 d0a197bf58f5d666\nowns server Dock 78f57132e04ed5b1 7b44125c02d6a71c\nstore Dock server Boat ce10c91668374153\n", "hash": "f0bb724b37058e29"}, "handle": {"canonical": "gess1\nhandle Dock\nid Number integer between 0e0 255e0\nversion none\n", "hash": "78f57132e04ed5b1"}}
```

---

## Test: an external type in a field of a schema

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-0
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :A as { arc: :Arc }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 21, "source": "schema0.gess"}}
```

---

## Test: an external type in a union of a schema

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-1
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :A as { arc: :Text | :Arc }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 29, "source": "schema0.gess"}}
```

---

## Test: an external type in a List of a schema

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-2
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :A as { arcs: :List(:Arc) }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 28, "source": "schema0.gess"}}
```

---

## Test: an external type in an argument of a message

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-3
schemaApi: {"sources": ["external :Arc as { start: :Number }\nmessage Draw(arc: :Arc)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 19, "source": "schema0.gess"}}
```

---

## Test: an external type as the state of a handle type

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-4
schemaApi: {"sources": ["external :Arc as { start: :Number }\nhandle @A of :Arc with id :Text max 8\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 14, "source": "schema0.gess"}}
```

---

## Test: an external type as the id of a handle type

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-5
schemaApi: {"sources": ["external :Arc as { start: :Number }\nhandle @A with id :Arc\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 19, "source": "schema0.gess"}}
```

---

## Test: an external type in a named type

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-6
schemaApi: {"sources": ["external :Arc as { start: :Number }\ntype :A as :Arc\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 12, "source": "schema0.gess"}}
```

---

## Test: an external type in a named type of an extension

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-7
schemaApi: {"sources": ["external :Arc as { start: :Number }\ntype :A as :Text | :Arc\nextension :a { function b(c: :A) -> :Nothing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 20, "source": "schema0.gess"}}
```

---

## Test: an external type in taken fields

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-8
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :A as { with :Arc }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 16, "source": "schema0.gess"}}
```

---

## Test: an external type as the source of a projection

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-9
schemaApi: {"sources": ["external :Arc as { start: :Number }\nprojection :A of :Arc as { start }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 18, "source": "schema0.gess"}}
```

---

## Test: an external type in added fields

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-10
schemaApi: {"sources": ["external :Arc as { start: :Number }\nextend schema :Arc with { more: :Number optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 15, "source": "schema0.gess"}}
```

---

## Test: an external type as the details of a failure

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-11
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :A as { a: :Text | :Failure(#no) with :Arc }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 46, "source": "schema0.gess"}}
```

---

## Test: an external type as the bound of a type value

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-12
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :A as { a: :Type of :Arc }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 28, "source": "schema0.gess"}}
```

---

## Test: an external type as the bound of a type value in an extension

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-13
schemaApi: {"sources": ["external :Arc as { start: :Number }\nextension :a { function b(c: :Type of :Arc) -> :Nothing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 39, "source": "schema0.gess"}}
```

---

## Test: an external type as a route of a network

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-14
schemaApi: {"sources": ["external :Arc as { start: :Number }\nnetwork :A as { server publishes :Arc latest }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 34, "source": "schema0.gess"}}
```

---

## Test: an external type as a view of a handle type

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-15
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :S as { a: :Number }\nhandle @D of :S with id :Text max 8\nschema :A as { d: @D(:Arc) }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 4, "column": 22, "source": "schema0.gess"}}
```

---

## Test: an external type as a restricted handle

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-16
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :S as { a: :Number }\nhandle @D of :S with id :Text max 8\nschema :A as { d: @D in :Arc }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 4, "column": 25, "source": "schema0.gess"}}
```

---

## Test: an external type as a view of a network

An external type has no encoding, so only extensions and external types name it.

### Case description

```yaml
gesBlock: case
id: external-place-error-17
schemaApi: {"sources": ["external :Arc as { start: :Number }\nschema :S as { a: :Number }\nhandle @D of :S with id :Text max 8\nwire schema :T as { a: :Boolean }\nnetwork :A as {\n  server publishes :T latest\n  server owns @D {\n    as @D\n    as :Arc\n  }\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 9, "column": 8, "source": "schema0.gess"}}
```

---

## Test: an external type is no root

A root is a schema, a message or a message set.

### Case description

```yaml
gesBlock: case
id: external-root
schemaApi: {"sources": ["external :Arc as { start: :Number }\n"], "root": "Arc"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 0, "column": 0}}
```

---

## Test: an argument that is no field

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-0
schemaApi: {"sources": ["external :A as {\n  a: :Number\n  constructor (a, b)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 3, "column": 19, "source": "schema0.gess"}}
```

---

## Test: a typed argument that is no field

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-1
schemaApi: {"sources": ["external :A as {\n  constructor (b: :Number)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExternal", "line": 2, "column": 16, "source": "schema0.gess"}}
```

---

## Test: a repeated field

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-2
schemaApi: {"sources": ["external :A as { a: :Number, a: :Text }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 30, "source": "schema0.gess"}}
```

---

## Test: a repeated argument

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-3
schemaApi: {"sources": ["external :A as { a: :Number, constructor (a, a) }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 46, "source": "schema0.gess"}}
```

---

## Test: constructors with the same labels

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-4
schemaApi: {"sources": ["external :A as {\n  a: :Number\n  b: :Number\n  constructor (a, b)\n  constructor (b: :Text, a)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 5, "column": 3, "source": "schema0.gess"}}
```

---

## Test: a built-in name

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-5
schemaApi: {"sources": ["external :Box as { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a name of GES

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-6
schemaApi: {"sources": ["external :GesArc as { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.reservedName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a name declared twice

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-7
schemaApi: {"sources": ["external :A as { }\nexternal :A as { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: the name of an earlier schema

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-8
schemaApi: {"sources": ["schema :A as { a: :Number }\nexternal :A as { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: the name of a later schema

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-9
schemaApi: {"sources": ["external :A as { }\nschema :A as { a: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: the name of an earlier tag set

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-10
schemaApi: {"sources": ["tags :A as (#a)\nexternal :A as { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: the name of a later tag set

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-11
schemaApi: {"sources": ["external :A as { }\ntags :A as (#a)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: the name of a later named type

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-12
schemaApi: {"sources": ["external :A as { }\ntype :A as :Number\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: the name of a later network

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-13
schemaApi: {"sources": ["external :A as { }\nwire schema :T as { a: :Boolean }\nnetwork :A as { server publishes :T latest }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 3, "column": 1, "source": "schema0.gess"}}
```

---

## Test: the name of an earlier network

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-14
schemaApi: {"sources": ["wire schema :T as { a: :Boolean }\nnetwork :A as { server publishes :T latest }\nexternal :A as { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 3, "column": 1, "source": "schema0.gess"}}
```

---

## Test: an unknown type

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-15
schemaApi: {"sources": ["external :A as { a: :B }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 1, "column": 21, "source": "schema0.gess"}}
```

---

## Test: unit in a schema

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-16
schemaApi: {"sources": ["schema :A as { a: :Quantity(unit) }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidConstraint", "line": 1, "column": 29, "source": "schema0.gess"}}
```

---

## Test: unit in a named type

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-17
schemaApi: {"sources": ["type :A as :Point(unit)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidConstraint", "line": 1, "column": 19, "source": "schema0.gess"}}
```

---

## Test: unit in a message

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-18
schemaApi: {"sources": ["message A(a: :Box(unit) optional)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidConstraint", "line": 1, "column": 19, "source": "schema0.gess"}}
```

---

## Test: a range

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-19
schemaApi: {"sources": ["external :A as { a: :Number between 0 and 1 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 1, "column": 29, "source": "schema0.gess"}}
```

---

## Test: a maximum of an argument

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-20
schemaApi: {"sources": ["external :A as { a: :Text, constructor (a: :Text max 4) }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 1, "column": 50, "source": "schema0.gess"}}
```

---

## Test: a default

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-21
schemaApi: {"sources": ["external :A as { a: :Number default 1 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 1, "column": 29, "source": "schema0.gess"}}
```

---

## Test: a key

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-22
schemaApi: {"sources": ["external :A as { a: :Number integer key }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 1, "column": 37, "source": "schema0.gess"}}
```

---

## Test: a missing name

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-23
schemaApi: {"sources": ["external { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 10, "source": "schema0.gess"}}
```

---

## Test: a role

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-24
schemaApi: {"sources": ["wire external :A as { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRole", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: an external type with a unit

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-25
schemaApi: {"sources": ["external :A as { }\nextension :a { function b(c: :A(m)) -> :Nothing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 2, "column": 32, "source": "schema0.gess"}}
```

---

## Test: an unlabeled argument

The error stands where the declaration breaks the rule.

### Case description

```yaml
gesBlock: case
id: external-error-26
schemaApi: {"sources": ["external :A as { a: :Number, constructor (_ a: :Number) }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 43, "source": "schema0.gess"}}
```

---

## Test: a message of the same name

A message shares no namespace with an external type, so its plain name stays its root.

### Case description

```yaml
gesBlock: case
id: external-message-name
schemaApi: {"sources": ["external :Arc as { }\nmessage Arc(a: :Boolean)\n"], "root": "Arc"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nmessage Arc\nargument a Boolean\n"}
```

---

## Test: a registry that offers every declaration

The order of a registry does not matter. A type without a unit fits every unit and the word `unit`, and one type of a union is enough. A
registry that cannot list is asked for the constructors only. Every name may be given with or without `:`.

### Case description

```yaml
gesBlock: case
id: external-check-agrees
requires:
  optional: [external-declarations]
schemaApi:
  sources: ["external :Ring as {\n  center: :Point(unit)\n  radius: :Quantity(unit)\n  constructor (center, radius)\n  constructor (radius)\n}\nexternal :Route as {\n  length: :Quantity(m) optional\n  stops: :List(:Point(m))\n  kind: :Tag | :Text\n  ring: :Ring\n}\n"]
  checkExternalTypes:
    - {"registry": [{"name": "Route", "fields": {"length": "Quantity(m)", "stops": "List", "kind": "Text", "ring": "Ring"}}, {"name": "Ring", "fields": {"radius": "Number", "center": "Point"}, "constructors": [{"radius": "Number"}, {"radius": "Number", "center": "Point"}]}]}
    - {"registry": [{"name": "Ring", "fields": {"radius": "Number", "center": "Point"}, "constructors": [{"radius": "Number"}, {"radius": "Number", "center": "Point"}]}], "lists": false}
    - {"registry": [{"name": "Ring", "fields": {"radius": "Number", "center": "Point"}, "constructors": [{"radius": "Number"}, {"radius": "Number", "center": "Point"}]}, {"name": "Route", "fields": {"length": "Quantity(m)", "stops": "List", "kind": "Text", "ring": "Ring"}}], "types": [":Route", "Ring"]}
    - {"registry": [{"name": "Route", "fields": {"length": "Number", "stops": "List", "kind": "Text", "ring": "Ring"}}, {"name": "Ring", "fields": {"radius": "Number", "center": "Point"}, "constructors": [{"radius": "Number"}, {"radius": "Number", "center": "Point"}]}], "behind": true}
    - {"registry": [{"name": "Ring", "fields": {"radius": "Number", "center": "Point"}, "constructors": [{"radius": "Number"}, {"radius": "Number", "center": "Point"}]}], "types": ["Ring"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  externalIssues:
    - []
    - []
    - []
    - []
    - []
```

---

## Test: what the registry lacks

A type that a registry neither lists nor constructs is one issue. Otherwise fields come before constructors, in source order. A registry
that cannot list names each missing constructor.

### Case description

```yaml
gesBlock: case
id: external-check-missing
requires:
  optional: [external-declarations]
schemaApi:
  sources: ["external :Ring as {\n  center: :Point(unit)\n  radius: :Quantity(unit)\n  constructor (center, radius)\n  constructor (radius)\n}\nexternal :Route as {\n  length: :Quantity(m) optional\n  stops: :List(:Point(m))\n  kind: :Tag | :Text\n  ring: :Ring\n}\n"]
  checkExternalTypes:
    - {"registry": []}
    - {"registry": [], "lists": false}
    - {"registry": [{"name": "Route", "fields": {"kind": "Tag"}}, {"name": "Ring", "fields": {"radius": "Number"}}]}
    - {"registry": [{"name": "Ring", "fields": {"radius": "Number", "center": "Point"}, "constructors": [{"radius": "Number"}, {"radius": "Number", "center": "Point"}]}, {"name": "Route", "fields": {"length": "Quantity(m)", "stops": "List", "kind": "Text", "ring": "Ring"}}], "unresolved": ["Ring(radius)"]}
    - {"registry": [{"name": "Ring", "fields": {"radius": "Number", "center": "Point"}, "constructors": [{"radius": "Number"}, {"radius": "Number", "center": "Point"}]}, {"name": "Route", "fields": {"length": "Quantity(m)", "stops": "List", "kind": "Text", "ring": "Ring"}}], "hidden": ["Ring"], "unresolved": ["Ring(center,radius)"]}
    - {"registry": [{"name": "Ring", "fields": {"radius": "Number", "center": "Point"}, "constructors": [{"radius": "Number"}, {"radius": "Number", "center": "Point"}]}], "lists": false, "unresolved": ["Ring(center,radius)", "Ring(radius)"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  externalIssues:
    - ["missing Ring", "missing Route"]
    - ["missing Ring(center,radius)", "missing Ring(radius)"]
    - ["missing Ring.center", "missing Ring(center,radius)", "missing Ring(radius)", "missing Route.length", "missing Route.stops", "missing Route.ring"]
    - ["missing Ring(radius)"]
    - ["missing Ring(center,radius)"]
    - ["missing Ring(center,radius)", "missing Ring(radius)"]
```

---

## Test: what no declaration has

Undeclared types, constructors and fields follow every other issue, ordered by name. A type outside the given ones is undeclared as a whole.
The types of the geometry library stay out of its list, those behind it do not.

### Case description

```yaml
gesBlock: case
id: external-check-undeclared
requires:
  optional: [external-declarations]
schemaApi:
  sources: ["external :B as { a: :Number, constructor (a) }\nexternal :A as { }\n"]
  checkExternalTypes:
    - {"registry": [{"name": "C", "fields": {"x": "Number"}, "constructors": [{"x": "Number"}]}, {"name": "B", "fields": {"z": "Text", "a": "Number", "y": "Text"}, "constructors": [{"a": "Number"}, {"z": "Text", "a": "Number"}, {}]}, {"name": "A", "fields": {"q": "Number"}}]}
    - {"registry": [{"name": "B", "fields": {"a": "Number"}, "constructors": [{"a": "Number"}]}, {"name": "A"}], "types": ["A"]}
    - {"registry": [{"name": "B", "fields": {"a": "Number"}, "constructors": [{"a": "Number"}]}, {"name": "A"}, {"name": "Zone"}, {"name": "Disc"}], "behind": true}
    - {"registry": [{"name": "B", "fields": {"a": "Number"}, "constructors": [{"a": "Number"}]}, {"name": "C"}], "lists": false}
```

### Expectation

```yaml
gesBlock: expect
schema:
  externalIssues:
    - ["undeclared A.q", "undeclared B()", "undeclared B(a,z)", "undeclared B.y", "undeclared B.z", "undeclared C"]
    - ["undeclared B"]
    - ["undeclared Zone"]
    - []
```

---

## Test: types that do not fit

A type with a unit fits only that unit, never `unit` or none. A type a registry knows by its name has the name of the declaration, also of
a schema or a named type; Flags are a Map. An argument is compared with its own type.

### Case description

```yaml
gesBlock: case
id: external-check-different
requires:
  optional: [external-declarations]
schemaApi:
  sources: ["tags :Wind as (#calm)\ntype :Course as :Quantity(°)\nschema :Site as { id: :Text }\nexternal :A as {\n  a: :Quantity(m)\n  b: :Number\n  c: :Point(unit)\n  d: :Percentage\n  e: :Site\n  f: :Box(m)\n  g: :Course\n  h: :Wind\n  i: :Flags(#x)\n  j: :Vector(m) | :Point\n  k: :Date\n  constructor (a: :Number, b)\n}\n"]
  checkExternalTypes:
    - {"registry": [{"name": "A", "fields": {"a": "Quantity(m)", "b": "Number", "c": "Point", "d": "Percentage", "e": "Site", "f": "Box", "g": "Quantity(°)", "h": "Tag", "i": "Map", "j": "Point", "k": "Date"}, "constructors": [{"a": "Number", "b": "Number"}]}]}
    - {"registry": [{"name": "A", "fields": {"a": "Quantity(s)", "b": "Quantity(m)", "c": "Point(m)", "d": "Number", "e": "Sites", "f": "Disc", "g": "Quantity(K)", "h": "Text", "i": "List", "j": "Vector(s)", "k": "DateTime"}, "constructors": [{"a": "Quantity(m)", "b": "Text"}]}]}
    - {"registry": [{"name": "A", "fields": {"a": "Quantity(m)", "b": "Number", "c": "Point", "d": "Percentage", "e": "Site", "f": "Box", "g": "Course", "h": "Wind", "i": "Map", "j": "Vector(m)", "k": "Date"}, "constructors": [{"a": "Number", "b": "Number"}]}]}
    - {"registry": [{"name": "A", "fields": {"a": "Quantity(m)", "b": "Number", "c": "Point", "d": "Percentage", "e": "Site", "f": "Box", "g": "Quantity(°)", "h": "Tag", "i": "Map", "j": "Point", "k": "Date"}, "constructors": [{"a": "Text", "b": "Number"}]}], "lists": false}
```

### Expectation

```yaml
gesBlock: expect
schema:
  externalIssues:
    - []
    - ["different A.a", "different A.b", "different A.c", "different A.d", "different A.e", "different A.f", "different A.g", "different A.h", "different A.i", "different A.j", "different A.k", "different A(a,b).a", "different A(a,b).b"]
    - []
    - ["different A(a,b).a"]
```

---

## Test: names no declaration has

A name without an external type is an invalid argument, also that of a schema.

### Case description

```yaml
gesBlock: case
id: external-check-names
requires:
  optional: [external-declarations]
schemaApi:
  sources: ["schema :Site as { id: :Text }\nexternal :Arc as {\n  start: :Quantity(°)\n  center: :Point(m)\n  constructor (start, center)\n}\n"]
  checkExternalTypes:
    - {"registry": [], "types": ["Arcs"]}
    - {"registry": [], "types": ["Arc", "Site"]}
    - {"registry": [], "types": ["::Arc"]}
    - {"registry": [], "types": ["arc"]}
    - {"registry": [], "types": [""]}
    - {"registry": [], "types": ["Arc", "Arc"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  externalIssues:
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - ["missing Arc"]
```
