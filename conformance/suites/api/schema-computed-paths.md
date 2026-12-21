---
formatVersion: 1
suiteId: api.schema-computed-paths
title: GES computed fields in paths and in the client
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES computed fields in paths and in the client

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies that the paths of dependent fields (`path in`, `relative to`, roots) name computed fields read-only
with their declared type and continue in the parts of Vector, Point, Box and Disc values, stored or computed, but never
through a computed field into a record; and that a decoded record holds its computed fields, which the codec cases of a
client bound from a generation layout derive as well (capability `schema-computed`).

---

## Test: the view of the request checks against its source

Doctrine's view: `when canAddFavorite` names the computed Boolean of `:Profile`, a block body holds a row with labelled tags, and `card.name` continues in a stored record.

### Case description

```yaml
gesBlock: case
id: doctrine-view
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:UI_View)\nsource: @Profile\nbody: column {\n  text card.name\n  when canAddFavorite {\n    row gap: #small, align: #end {\n      icon favorites\n    }\n  }\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a computed field after a root

A root's entry type continues in its computed fields as in its stored ones.

### Case description

```yaml
gesBlock: case
id: computed-after-root
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:UI_View)\nsource: @Profile\nstate: [[name: #other, type: :Profile]]\nbody: when other.canAddFavorite\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a computed field of the record a relative path enters

A path relative to the enclosing `favorites`, a List of `:Loadout`, names the element's computed `heavy`.

### Case description

```yaml
gesBlock: case
id: computed-relative-to-enclosing
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:UI_View)\nsource: @Profile\nbody: row favorites {\n  when heavy\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a computed field relative to a sibling

`key` reads in the record its sibling `path` selects, the element of `favorites`.

### Case description

```yaml
gesBlock: case
id: computed-relative-to-sibling
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Pick)\nsource: :Profile\npath: favorites\nkey: heavy\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a computed field starts no relative path

A computed field selects no record, so a path relative to it has nothing to continue in.

### Case description

```yaml
gesBlock: case
id: computed-relative-start
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Pick)\nsource: :Profile\npath: canAddFavorite\nkey: card\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 4, "column": 6}}}
```

---

## Test: a path never continues through a computed field

A computed field holds no record, so a segment after it names nothing.

### Case description

```yaml
gesBlock: case
id: computed-no-continuation
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:UI_View)\nsource: @Profile\nbody: when canAddFavorite.name\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 12}}}
```

---

## Test: a computed field of another record is no field here

`heavy` belongs to `:Loadout`; outside a relative path it names no field of `:Profile`.

### Case description

```yaml
gesBlock: case
id: computed-other-record
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:UI_View)\nsource: @Profile\nbody: when heavy\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 12}}}
```

---

## Test: a root of a computed field's name is ambiguous

Fields and computed fields share one namespace with the roots.

### Case description

```yaml
gesBlock: case
id: computed-ambiguous-root
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:UI_View)\nsource: @Profile\nstate: [[name: #canAddFavorite, type: :Boolean]]\nbody: when canAddFavorite\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.ambiguousName", "line": 4, "column": 12}}}
```

---

## Test: a type at value of a computed field

`type at path` takes the computed field's declared type, a Boolean.

### Case description

```yaml
gesBlock: case
id: computed-type-at
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Profile\npath: canAddFavorite\nvalue: true\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a type at value of a computed field rejects another type

A Number is no Boolean.

### Case description

```yaml
gesBlock: case
id: computed-type-at-mismatch
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #when)\ntype :UI_Path as :Text max 128 path in source with roots state, parameters relative to enclosing path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  parameters: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  gap: :Tag(#small, #large) optional\n  align: :Tag(#start, #end) optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :Pick as { source: :Type schema, path: :Text max 32 path in source, key: :Text max 32 path in source relative to path }\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Profile\npath: canAddFavorite\nvalue: 3\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 4, "column": 8}}}
```

---

## Test: parts of a computed Vector

`reach.x` of a computed `:Vector(m)` selects a `:Quantity(m)`.

### Case description

```yaml
gesBlock: case
id: computed-vector-part
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: reach.x\nvalue: 2m\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: parts of a computed Vector keep their unit

A part of a `:Vector(m)` takes no seconds.

### Case description

```yaml
gesBlock: case
id: computed-vector-part-unit
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: reach.x\nvalue: 2s\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 4, "column": 8}}}
```

---

## Test: parts of a stored Vector

A stored Vector continues in its parts as a computed one does.

### Case description

```yaml
gesBlock: case
id: stored-vector-part
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: aim.y\nvalue: -1m\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: parts of a computed Disc

`zone.radius` is a `:Quantity(m)`, `zone.center` a Point that continues in `x`.

### Case description

```yaml
gesBlock: case
id: computed-disc-parts
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: zone.center.x\nvalue: 1m\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: the size of a computed Box

`bounds.size` is a `:Vector(m)`.

### Case description

```yaml
gesBlock: case
id: computed-box-size
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: bounds.size\nvalue: :Vector(x: 1m, y: 2m)\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: the corners of a stored Box

`base.lower` is a `:Point(m)` whose `z` is a `:Quantity(m)`.

### Case description

```yaml
gesBlock: case
id: stored-box-corner
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: base.lower.z\nvalue: 0m\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a part a Vector lacks

A Vector has `x`, `y` and `z` only.

### Case description

```yaml
gesBlock: case
id: computed-vector-unknown-part
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: reach.w\nvalue: 1m\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 7}}}
```

---

## Test: a part a Disc lacks

A Disc has `center` and `radius` only.

### Case description

```yaml
gesBlock: case
id: computed-disc-unknown-part
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: zone.x\nvalue: 1m\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 7}}}
```

---

## Test: no segment after a number part

A Quantity part ends the path.

### Case description

```yaml
gesBlock: case
id: computed-part-end
schemaApi: {"sources": ["schema :Turret as {\n  aim: :Vector(m)\n  base: :Box(m)\n  reach: :Vector(m) computed by aim * 2\n  zone: :Disc(m) computed by :Disc(center: :Point(x: aim.x, y: aim.y), radius: 2m)\n  bounds: :Box(m) computed by :Box(center: :Point(x: 0m, y: 0m), size: aim)\n  ready: :Boolean computed by aim.x > 0m\n}\nschema :Bind as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\n"], "document": ":Schema(:Bind)\nsource: :Turret\npath: reach.x.y\nvalue: 1m\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 7}}}
```

---

## Test: a decoded profile can add a favorite

`canAddFavorite` follows the 2 favorites, and each `:Loadout` holds its `heavy`; a client bound from the generation layout derives both.

### Case description

```yaml
gesBlock: case
id: doctrine-decode-2
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\n"], "root": "Profile", "encode": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Ada"}}]}}, {"key": "favorites", "value": {"type": ":List", "items": [{"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "0", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "4", "unit": ":kilogram"}}]}]}}]}, "decode": "23882c4c001004"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "23882c4c001004"}, "decoded": {"value": {"type": ":Profile", "entries": [{"key": "canAddFavorite", "value": {"type": ":Boolean", "value": true}}, {"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Ada"}}]}}, {"key": "favorites", "value": {"type": ":List", "items": [{"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": false}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "0", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": false}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "4", "unit": ":kilogram"}}]}]}}]}, "byteCount": 7}}
```

---

## Test: a decoded profile with all favorites can add none

`canAddFavorite` follows the 8 favorites, and each `:Loadout` holds its `heavy`; a client bound from the generation layout derives both.

### Case description

```yaml
gesBlock: case
id: doctrine-decode-8
schemaApi: {"sources": ["schema :ProfileCard as { name: :Text max 16 }\nschema :Loadout as { slot: :Number integer between 0 and 9, weight: :Quantity(kg) between 0kg and 100kg step 1kg, heavy: :Boolean computed by weight > 10kg }\nwire model(view) schema :Profile as {\n  card: :ProfileCard\n  let maxFavorites be 8\n  favorites: :List(:Loadout) max maxFavorites\n  canAddFavorite: :Boolean computed by favorites[:count] < maxFavorites\n}\nhandle @Profile of :Profile with id :Number integer between 0 and 7\n"], "root": "Profile", "encode": {"type": ":Profile", "entries": [{"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Ada"}}]}}, {"key": "favorites", "value": {"type": ":List", "items": [{"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "0", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "4", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "8", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "12", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "16", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "20", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "6"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "24", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "slot", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "28", "unit": ":kilogram"}}]}]}}]}, "decode": "23882c0c011004410c83204531cc7100"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "23882c0c011004410c83204531cc7100"}, "decoded": {"value": {"type": ":Profile", "entries": [{"key": "canAddFavorite", "value": {"type": ":Boolean", "value": false}}, {"key": "card", "value": {"type": ":ProfileCard", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Ada"}}]}}, {"key": "favorites", "value": {"type": ":List", "items": [{"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": false}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "0", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": false}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "4", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": false}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "8", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": true}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "12", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": true}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "16", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": true}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "20", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": true}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "6"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "24", "unit": ":kilogram"}}]}, {"type": ":Loadout", "entries": [{"key": "heavy", "value": {"type": ":Boolean", "value": true}}, {"key": "slot", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "weight", "value": {"type": ":Quantity.int64", "value": "28", "unit": ":kilogram"}}]}]}}]}, "byteCount": 16}}
```
