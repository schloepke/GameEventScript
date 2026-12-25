---
formatVersion: 1
suiteId: api.change-bases
title: Change bases
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas, handles, change-requests]
---

# Change bases

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the public base computation (`GesChangeBase.Of`, Swift `GesChangeBase(of:state:path:)`,
TypeScript `GesChangeBase.of`) of an entry or a place in it from a read state
([Change paths](../../../specs/HostRuntime.md#change-paths), [Change bases](../../../specs/HostRuntime.md#change-bases)).
The cases share one source set, those of nested paths a second one; `:Crate` of each reaches the parameter `maxCount`,
so its bases take the JSON form, while the other states encode without parameters although the layout a client binds
has them. The expected bases are written from the wire format and the value JSON, independent
of any implementation.

---

## Test: a whole entry longer than 8 bytes is hashed

The state encodes in 15 bytes through the parameterless state schema: rank and tier hold their default 3, as the owner's state does, and the fixed List `cells` is filled with 2; the base is the FNV-1a 64 hash of those bytes.

### Case description

```yaml
gesBlock: case
id: entry-long
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "rank", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "tier", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:debc2846b316d57c"}
```

---

## Test: a whole entry of at most 8 bytes is its encoding

`x` 200 in 8 bits and `lit` in one bit fill 2 bytes, which the base holds as they are.

### Case description

```yaml
gesBlock: case
id: entry-short
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Spot", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Lamp", "changeBase": {"state": {"type": ":Spot", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "200"}}, {"key": "lit", "value": {"type": ":Boolean", "value": true}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:c801"}
```

---

## Test: a Map state gives the base of the Record

A Map without a type name stands for the state as a Record does.

### Case description

```yaml
gesBlock: case
id: entry-map
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Spot", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Lamp", "changeBase": {"state": {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "200"}}, {"key": "lit", "value": {"type": ":Boolean", "value": true}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:c801"}
```

---

## Test: Nothing is the base of an entry read as missing

A writer that read the entry and found it missing sends the form absent.

### Case description

```yaml
gesBlock: case
id: entry-absent
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Nothing"}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "absent"}
```

---

## Test: Nothing is absent for a field base as well

The entry was missing, so the field base is absent too.

### Case description

```yaml
gesBlock: case
id: field-absent
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Nothing"}, "path": "level"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "absent"}
```

---

## Test: an integer field is its own encoding

`level` 42 encodes in 7 bits from bit 0.

### Case description

```yaml
gesBlock: case
id: field-integer
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "level"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:2a"}
```

---

## Test: a Text field is its count and bytes

`name` "Al": the count 2 in 5 bits, then its two bytes, padded to 3 bytes.

### Case description

```yaml
gesBlock: case
id: field-text
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "name"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:22880d"}
```

---

## Test: a List field is its count and elements

`tags` [1, 2]: the count in 3 bits and each element in 4 bits.

### Case description

```yaml
gesBlock: case
id: field-list
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "tags"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:0a01"}
```

---

## Test: an element base encodes the element alone

Element 2 of `tags` is 2, 4 bits.

### Case description

```yaml
gesBlock: case
id: element
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "tags[2]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:02"}
```

---

## Test: an element beyond the List has no base

`tags` holds two elements.

### Case description

```yaml
gesBlock: case
id: element-beyond
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "tags[3]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: an element of a field that is no List has no base

`level` is a Number.

### Case description

```yaml
gesBlock: case
id: element-not-list
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "level[1]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a binary64 field is its IEEE 754 bits

`speed` 0 writes 64 zero bits; the field rules write −0 the same way, which the native tests of each port show, since this transport spells no −0.

### Case description

```yaml
gesBlock: case
id: binary64-zero
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.int64", "value": "1", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "path": "speed"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:0000000000000000"}
```

---

## Test: a Quantity encodes its quantized index

5 kg with the step 0.5 kg is index 10 in 5 bits, whatever the storage of the value.

### Case description

```yaml
gesBlock: case
id: quantity-int64
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "name", "value": {"type": ":Text", "value": ""}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.int64", "value": "5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "path": "mass"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:0a"}
```

---

## Test: a binary64 Quantity of the same value has the same base

The counterpart of the Int64 case.

### Case description

```yaml
gesBlock: case
id: quantity-binary64
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "name", "value": {"type": ":Text", "value": ""}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "path": "mass"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:0a"}
```

---

## Test: a field the state leaves out takes its default

`rank` defaults to 3.

### Case description

```yaml
gesBlock: case
id: default
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "rank"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:03"}
```

---

## Test: a sibling default comes from the state

`tier` defaults to `rank`, which the state gives as 5.

### Case description

```yaml
gesBlock: case
id: sibling-default
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.int64", "value": "1", "unit": ":kilogram"}}, {"key": "rank", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "path": "tier"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:05"}
```

---

## Test: a fixed List is filled with its default

`cells` [1] is filled to [1, 2, 2]; 2 bits each.

### Case description

```yaml
gesBlock: case
id: fixed-list-filled
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "cells"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:29"}
```

---

## Test: an element of a fixed List that the state leaves short is its default

Element 3 of the filled `cells` is 2.

### Case description

```yaml
gesBlock: case
id: fixed-element
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "cells[3]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:02"}
```

---

## Test: a computed field has no base

`score` is no stored field, so no wire node encodes it.

### Case description

```yaml
gesBlock: case
id: computed-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "score"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a field the state schema lacks has no base

`nope` is no field of `:Profile`.

### Case description

```yaml
gesBlock: case
id: unknown-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "nope"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a value outside its range has no base

`level` 200 lies outside 0 to 100.

### Case description

```yaml
gesBlock: case
id: unencodable
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "200"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.int64", "value": "1", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "path": "level"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a field base comes from a projection that takes the field by name

`:ProfileCard` takes `level` by its bare name, so its copy gives the field base of the full state.

### Case description

```yaml
gesBlock: case
id: projection-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":ProfileCard", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "title", "value": {"type": ":Text", "value": "Al"}}]}, "path": "level"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:2a"}
```

---

## Test: a whole-entry base of a projection is an argument error

A projection holds only some fields, so its base would never match the owner's.

### Case description

```yaml
gesBlock: case
id: projection-entry
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":ProfileCard", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "title", "value": {"type": ":Text", "value": "Al"}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a whole-entry base of a Map that lacks a stored field is an argument error

A writer's draft that holds only some fields would take the defaults of the others, `rank` and `tier` here, while the owner's state holds their stored values, so its base would not match.

### Case description

```yaml
gesBlock: case
id: entry-partial-map
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Map", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a whole-entry base of a state Record that lacks a stored field is an argument error

The Record has the state's type name but leaves out `label` and `sizes`, which have defaults; only an optional field such as `note` may be left out.

### Case description

```yaml
gesBlock: case
id: json-entry-partial-record
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "label", "value": {"type": ":Text", "value": "box"}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: an element 0 is an argument error

Elements count from 1, so `tags[0]` is no change path.

### Case description

```yaml
gesBlock: case
id: element-zero
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "tags[0]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: an index without a field is an argument error

An element belongs to a List field.

### Case description

```yaml
gesBlock: case
id: index-without-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "path": "[1]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a type without state is an argument error

`@Marker` declares no state.

### Case description

```yaml
gesBlock: case
id: stateless
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Spot", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Marker", "changeBase": {"state": {"type": ":Spot", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "lit", "value": {"type": ":Boolean", "value": false}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a state that needs parameters hashes its normalized value JSON

`:Crate` reaches the parameter `maxCount`, so it has no parameterless encoding: the base hashes the compact value JSON of the state, which holds `label` "box" and `sizes` [] and leaves out the optional `note`, as the owner's normalized state does.

### Case description

```yaml
gesBlock: case
id: json-entry
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "label", "value": {"type": ":Text", "value": "box"}}, {"key": "sizes", "value": {"type": ":List", "items": []}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:b208fce033b2c041"}
```

---

## Test: a field of such a state hashes the field's value JSON

The value object of the Number 3.

### Case description

```yaml
gesBlock: case
id: json-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "path": "count"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:382720f2165ec910"}
```

---

## Test: a field default enters the JSON form

`label` takes its default "box".

### Case description

```yaml
gesBlock: case
id: json-default
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "path": "label"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:7a656568e90dfd52"}
```

---

## Test: an absent optional field hashes Nothing

`note` is absent.

### Case description

```yaml
gesBlock: case
id: json-optional
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "path": "note"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:1f23aa9885601062"}
```

---

## Test: an element of such a state hashes the element's value JSON

Element 2 of `sizes` [4, 7] is 7.

### Case description

```yaml
gesBlock: case
id: json-element
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "sizes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "7"}]}}]}, "path": "sizes[2]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:15817cf202bf48bc"}
```

---

## Test: an element beyond the List has no JSON base

`sizes` holds two elements.

### Case description

```yaml
gesBlock: case
id: json-element-beyond
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "sizes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "7"}]}}]}, "path": "sizes[3]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a computed field has no JSON base

`double` is computed.

### Case description

```yaml
gesBlock: case
id: json-computed
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "path": "double"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a projection gives the JSON field base of a field it takes by name

`:CrateTag` lacks the required `count`, which only the whole state needs.

### Case description

```yaml
gesBlock: case
id: json-projection-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":CrateTag", "entries": [{"key": "label", "value": {"type": ":Text", "value": "pen"}}]}, "path": "label"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:b3a4373249aa1564"}
```

---

## Test: a required field without value has no JSON base

`count` has no default.

### Case description

```yaml
gesBlock: case
id: json-missing-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":CrateTag", "entries": [{"key": "label", "value": {"type": ":Text", "value": "pen"}}]}, "path": "count"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a field of a record is its own encoding

`card.bio` is the field `bio` of the record `card`. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.bio"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:22880d"}
```

---

## Test: a record on the path is encoded whole

`card.rank` ends at the record, whose `bonus` holds the default of its sibling `level`. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-record
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.rank"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:55"}
```

---

## Test: a default inside a record comes from that record

`bonus` takes `level` of its own record, 5, not of the state, 42. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-sibling-default
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.rank.bonus"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:05"}
```

---

## Test: a field a record leaves out takes its default

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-default
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.bio"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:00"}
```

---

## Test: an absent optional field of a record is its presence bit

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-optional-absent
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.motto"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:00"}
```

---

## Test: a path below an absent optional record is absent

The state holds no `look`, so the writer read nothing at `look.level`. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: record-absent
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "look.level"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "absent"}
```

---

## Test: an unknown name below an absent record has no base

`look` is absent, but `:Rank` has no field `nope`. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: record-absent-unknown
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "look.nope"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: Nothing is absent for a nested path as well

The entry was missing. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-entry-absent
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Nothing"}, "path": "card.bio"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "absent"}
```

---

## Test: a fixed List of a record is filled with its default

`card.cells` holds 1 and takes 2 twice. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-fixed-list
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.cells"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:29"}
```

---

## Test: an element of a nested List is encoded alone

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-element
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.tags[2]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:02"}
```

---

## Test: a path below an element gives the base of the whole element

`steps[2].name` cuts to `steps[2]`: the Step `Bo` with the badges 3 and 9. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: below-element
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "steps[2].name"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:22f4a649"}
```

---

## Test: the element itself has the same base

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: element-whole
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "steps[2]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:22f4a649"}
```

---

## Test: the first index counts below a nested List

`steps[2].badges[1]` cuts to `steps[2]` as well. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: below-nested-list
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "steps[2].badges[1]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:22f4a649"}
```

---

## Test: a path below an element beyond the List has no base

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: below-element-beyond
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "steps[3].name"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a union ends a path

`card.form` holds its second alternative, so one bit names it before the Text. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-union
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.form"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:152606"}
```

---

## Test: a path through a union has no base

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: through-union
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.form.level"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a path through a field that is no record has no base

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: through-number
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "level.value"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: an index on a record has no base

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: index-on-record
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card[1].bio"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a computed field of a record has no base

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-computed
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.rank.double"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a projection gives the base of a path in a record it takes

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: nested-projection
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":ProfileCard", "entries": [{"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}]}}]}, "path": "card.bio"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:22880d"}
```

---

## Test: a path has up to 16 parts

Names and indices count alone: 14 names and 2 indices. The base is that of `steps[1]`, whose names below it only the owner checks. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-sixteen-parts
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "steps[1].badges[1].a.b.c.d.e.f.g.h.i.j.k.l"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:1104"}
```

---

## Test: a path of 17 parts is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-seventeen-parts
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "steps[1].badges[1].a.b.c.d.e.f.g.h.i.j.k.l.m"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a nested field of such a state hashes its value JSON

`:Crate` reaches the parameter `maxCount`, though the record does not. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: json-nested-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "rank.level"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:03472ef1f82a87c2"}
```

---

## Test: a default of a record enters the JSON form

`bonus` takes `level` of its record. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: json-nested-default
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "rank.bonus"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:03472ef1f82a87c2"}
```

---

## Test: a path below an absent optional record is absent in the JSON form too

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: json-record-absent
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "look.level"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "absent"}
```

---

## Test: a path below an element hashes the whole element's value JSON

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: json-below-element
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "steps[1].name"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:45cb467d7a0f4aff"}
```

---

## Test: an index on a record has no JSON base

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: json-index-on-record
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "rank[1]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a path through a number has no JSON base

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: json-through-number
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "count.value"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: an index with a leading zero is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-leading-zero
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.tags[01]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: an index without an end is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-open-bracket
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.tags["}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: an empty name is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-empty-name
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card..bio"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: an element of an element is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-double-index
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.tags[1][2]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a trailing dot is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-trailing-dot
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card."}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a signed index is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-signed-index
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.tags[-1]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: an index above 2³¹−1 is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-index-too-large
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.tags[2147483648]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: an uppercase name is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-upper-name
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card.Bio"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a space is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-space
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": "card. bio"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: an empty text is an argument error

*Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: path-empty-text
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Rank as {\n  level: :Number integer between 0 and 15\n  bonus: :Number integer between 0 and 15 default level\n  double: :Number computed by level * 2\n}\nschema :Card as {\n  bio: :Text max 20 default \"\"\n  motto: :Number integer between 0 and 255 optional\n  rank: :Rank\n  tags: :List(:Number integer between 0 and 15) max 4 default []\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  form: :Number integer between 0 and 255 | :Text max 4\n}\nschema :Step as { name: :Text max 8, badges: :List(:Number integer between 0 and 15) max 4 }\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  card: :Card\n  look: :Rank optional\n  steps: :List(:Step) max 4\n}\nprojection :ProfileCard of :Profile as { card }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  rank: :Rank\n  look: :Rank optional\n  steps: :List(:Step) max 4 default []\n}\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Box\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "card", "value": {"type": ":Card", "entries": [{"key": "rank", "value": {"type": ":Rank", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "form", "value": {"type": ":Text", "value": "ab"}}, {"key": "bio", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "A"}}, {"key": "badges", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "name", "value": {"type": ":Text", "value": "Bo"}}, {"key": "badges", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "9"}]}}]}]}}]}, "path": ""}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "invalidArgument"}
```

---

## Test: a date field is its count in the field's range

`due` 2026-01-31 is day 30 of its `between`, in the 11 bits that 1,826 days need.

### Case description

```yaml
gesBlock: case
id: temporal-date-field
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date between '2026-01-01' and '2030-12-31'\n  start: :DateTime optional\n  span: :Duration exact optional\n  period: :Duration\n  days: :List(:Date) max 3 default []\n}\nhandle @Plan of :Plan with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Plans as {\n  server publishes :Tick latest\n  server owns @Plan\n}\n"], "root": "Plan", "network": "Plans", "handle": "Plan", "changeBase": {"state": {"type": ":Plan", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-01-31"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1M30S"}}, {"key": "period", "value": {"type": ":Duration", "value": "P1M2D"}}, {"key": "days", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-05-01"}, {"type": ":Date", "value": "1970-01-02"}]}}]}, "path": "due"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:1e00"}
```

---

## Test: a Duration field longer than 8 bytes is hashed

`period` P1M2D sends its months, days and milliseconds, each signed over its bound in 18, 23 and 50 bits, so the base is the hash of
those 12 bytes.

### Case description

```yaml
gesBlock: case
id: temporal-duration-field
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date between '2026-01-01' and '2030-12-31'\n  start: :DateTime optional\n  span: :Duration exact optional\n  period: :Duration\n  days: :List(:Date) max 3 default []\n}\nhandle @Plan of :Plan with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Plans as {\n  server publishes :Tick latest\n  server owns @Plan\n}\n"], "root": "Plan", "network": "Plans", "handle": "Plan", "changeBase": {"state": {"type": ":Plan", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-01-31"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1M30S"}}, {"key": "period", "value": {"type": ":Duration", "value": "P1M2D"}}, {"key": "days", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-05-01"}, {"type": ":Date", "value": "1970-01-02"}]}}]}, "path": "period"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:923c610ca3427c1d"}
```

---

## Test: an exact Duration field encodes its milliseconds

`span` PT1M30S sends 90,000 milliseconds, signed over their bound in 50 bits, and no months or days; the optional field starts
with its presence bit.

### Case description

```yaml
gesBlock: case
id: temporal-exact-duration-field
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date between '2026-01-01' and '2030-12-31'\n  start: :DateTime optional\n  span: :Duration exact optional\n  period: :Duration\n  days: :List(:Date) max 3 default []\n}\nhandle @Plan of :Plan with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Plans as {\n  server publishes :Tick latest\n  server owns @Plan\n}\n"], "root": "Plan", "network": "Plans", "handle": "Plan", "changeBase": {"state": {"type": ":Plan", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-01-31"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1M30S"}}, {"key": "period", "value": {"type": ":Duration", "value": "P1M2D"}}, {"key": "days", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-05-01"}, {"type": ":Date", "value": "1970-01-02"}]}}]}, "path": "span"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:1f279cc8f53d02"}
```

---

## Test: an absent optional date field is its presence bit

`start` is left out, so its base is the cleared presence bit.

### Case description

```yaml
gesBlock: case
id: temporal-absent-field
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date between '2026-01-01' and '2030-12-31'\n  start: :DateTime optional\n  span: :Duration exact optional\n  period: :Duration\n  days: :List(:Date) max 3 default []\n}\nhandle @Plan of :Plan with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Plans as {\n  server publishes :Tick latest\n  server owns @Plan\n}\n"], "root": "Plan", "network": "Plans", "handle": "Plan", "changeBase": {"state": {"type": ":Plan", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-01-31"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1M30S"}}, {"key": "period", "value": {"type": ":Duration", "value": "P1M2D"}}, {"key": "days", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-05-01"}, {"type": ":Date", "value": "1970-01-02"}]}}]}, "path": "start"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:00"}
```

---

## Test: a date element encodes alone over the full range

`days[2]` 1970-01-02 is day 719,163 of the full date range in 22 bits.

### Case description

```yaml
gesBlock: case
id: temporal-date-element
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date between '2026-01-01' and '2030-12-31'\n  start: :DateTime optional\n  span: :Duration exact optional\n  period: :Duration\n  days: :List(:Date) max 3 default []\n}\nhandle @Plan of :Plan with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Plans as {\n  server publishes :Tick latest\n  server owns @Plan\n}\n"], "root": "Plan", "network": "Plans", "handle": "Plan", "changeBase": {"state": {"type": ":Plan", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-01-31"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1M30S"}}, {"key": "period", "value": {"type": ":Duration", "value": "P1M2D"}}, {"key": "days", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-05-01"}, {"type": ":Date", "value": "1970-01-02"}]}}]}, "path": "days[2]"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:3bf90a"}
```

---

## Test: a part of a Duration has no base

A Duration ends a path as a union does: `period.months` names no place of the state.

### Case description

```yaml
gesBlock: case
id: temporal-duration-part
schemaApi: {"sources": ["schema :Plan as {\n  due: :Date between '2026-01-01' and '2030-12-31'\n  start: :DateTime optional\n  span: :Duration exact optional\n  period: :Duration\n  days: :List(:Date) max 3 default []\n}\nhandle @Plan of :Plan with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Plans as {\n  server publishes :Tick latest\n  server owns @Plan\n}\n"], "root": "Plan", "network": "Plans", "handle": "Plan", "changeBase": {"state": {"type": ":Plan", "entries": [{"key": "due", "value": {"type": ":Date", "value": "2026-01-31"}}, {"key": "span", "value": {"type": ":Duration", "value": "PT1M30S"}}, {"key": "period", "value": {"type": ":Duration", "value": "P1M2D"}}, {"key": "days", "value": {"type": ":List", "items": [{"type": ":Date", "value": "2026-05-01"}, {"type": ":Date", "value": "1970-01-02"}]}}]}, "path": "period.months"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```

---

## Test: a Map in a union takes the first alternative that holds it in the JSON form

A Map without a type name is no Record of the first schema just because the union has one: `marks` stays the Map of its flags, `pick` has the field `b` that only `:Large` declares, and each element of `picks` decides on its own; `b` of the second takes its default.

### Case description

```yaml
gesBlock: case
id: json-union-entry
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Small as { a: :Number integer between 0 and 9 }\nschema :Large as { a: :Number integer between 0 and 9, b: :Number integer between 0 and 9 default 5 }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  marks: :Flags(#a, #b) | :Small\n  pick: :Small | :Large\n  picks: :List(:Large | :Flags(#c)) max 3\n  owned: :Small | :Map(@Box → :Large) max 2\n}\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "marks", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Boolean", "value": true}}]}}, {"key": "pick", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "b", "value": {"type": ":Number.int64", "value": "2"}}]}}, {"key": "picks", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "c", "value": {"type": ":Boolean", "value": true}}]}, {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "4"}}]}]}}, {"key": "owned", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "7"}}]}}]}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:ba3ac7dcb4526d9b"}
```

---

## Test: a flag Map beside a schema stays a Map

The field alone gives the base that the whole state holds there.

### Case description

```yaml
gesBlock: case
id: json-union-field
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Small as { a: :Number integer between 0 and 9 }\nschema :Large as { a: :Number integer between 0 and 9, b: :Number integer between 0 and 9 default 5 }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  marks: :Flags(#a, #b) | :Small\n  pick: :Small | :Large\n  picks: :List(:Large | :Flags(#c)) max 3\n  owned: :Small | :Map(@Box → :Large) max 2\n}\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "marks", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Boolean", "value": true}}]}}, {"key": "pick", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "b", "value": {"type": ":Number.int64", "value": "2"}}]}}, {"key": "picks", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "c", "value": {"type": ":Boolean", "value": true}}]}, {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "4"}}]}]}}, {"key": "owned", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "7"}}]}}]}, "path": "marks"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:37caaadce45054ed"}
```

---

## Test: the elements of a List of a union decide one by one

The first element is a Map of flags, the second one a `:Large`.

### Case description

```yaml
gesBlock: case
id: json-union-elements
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Small as { a: :Number integer between 0 and 9 }\nschema :Large as { a: :Number integer between 0 and 9, b: :Number integer between 0 and 9 default 5 }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  marks: :Flags(#a, #b) | :Small\n  pick: :Small | :Large\n  picks: :List(:Large | :Flags(#c)) max 3\n  owned: :Small | :Map(@Box → :Large) max 2\n}\nhandle @Box of :Crate with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Box\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "marks", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Boolean", "value": true}}]}}, {"key": "pick", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "b", "value": {"type": ":Number.int64", "value": "2"}}]}}, {"key": "picks", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "c", "value": {"type": ":Boolean", "value": true}}]}, {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "4"}}]}]}}, {"key": "owned", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "7"}}]}}]}, "path": "picks"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "hash:fc22f6dfcae00d10"}
```
