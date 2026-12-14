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

This suite verifies the public base computation (`GesChangeBase.Of`, Swift `GesChangeBase(of:state:field:index:)`,
TypeScript `GesChangeBase.of`) of an entry, a field or a List element from a read state
([Change bases](../../../specs/HostRuntime.md#change-bases)). Every case shares one source set; `:Crate` reaches the
parameter `maxCount`, so its bases take the JSON form, while the other states encode without parameters although the
layout a client binds has them. The expected bases are written from the wire format and the value JSON, independent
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Nothing"}, "field": "level"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "level"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "name"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "tags"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "tags", "index": 2}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "tags", "index": 3}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "level", "index": 1}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.int64", "value": "1", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "field": "speed"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "name", "value": {"type": ":Text", "value": ""}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.int64", "value": "5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "field": "mass"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "name", "value": {"type": ":Text", "value": ""}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "field": "mass"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "rank"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.int64", "value": "1", "unit": ":kilogram"}}, {"key": "rank", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "field": "tier"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "cells"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "cells", "index": 3}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "score"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "nope"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "200"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "mass", "value": {"type": ":Quantity.int64", "value": "1", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": []}}]}, "field": "level"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":ProfileCard", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "title", "value": {"type": ":Text", "value": "Al"}}]}, "field": "level"}}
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

## Test: a negative index is an argument error

Elements count from 1, and 0 names the field itself.

### Case description

```yaml
gesBlock: case
id: negative-index
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "field": "tags", "index": -1}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Profile", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Player", "changeBase": {"state": {"type": ":Profile", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "name", "value": {"type": ":Text", "value": "Al"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "mass", "value": {"type": ":Quantity.binary64", "value": "2.5", "unit": ":kilogram"}}, {"key": "speed", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "cells", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}, "index": 1}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "field": "count"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "field": "label"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "field": "note"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "sizes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "7"}]}}]}, "field": "sizes", "index": 2}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "sizes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "7"}]}}]}, "field": "sizes", "index": 3}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":Crate", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "field": "double"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":CrateTag", "entries": [{"key": "label", "value": {"type": ":Text", "value": "pen"}}]}, "field": "label"}}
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
schemaApi: {"sources": ["parameter maxCount: :Number\nschema :Profile as {\n  level: :Number integer between 0 and 100\n  name: :Text max 20\n  tags: :List(:Number integer between 0 and 15) max 4\n  mass: :Quantity(kg) between 0kg and 10kg step 0.5kg\n  rank: :Number integer between 0 and 7 default 3\n  tier: :Number integer between 0 and 7 default rank\n  speed: :Number between -1 and 1\n  cells: :List(:Number integer between 0 and 3) exactly 3 default 2\n  score: :Number computed by level * 2\n}\nprojection :ProfileCard of :Profile as { level, title: name }\nschema :Spot as { x: :Number integer between 0 and 255, lit: :Boolean }\nschema :Crate as {\n  count: :Number integer between 0 and maxCount\n  label: :Text max 8 default \"box\"\n  note: :Text max 8 optional\n  sizes: :List(:Number integer between 0 and 9) max 4 default []\n  double: :Number computed by count * 2\n}\nprojection :CrateTag of :Crate as { label }\nhandle @Player of :Profile with id :Number integer between 0 and 255\nhandle @Lamp of :Spot with id :Number integer between 0 and 255\nhandle @Box of :Crate with id :Number integer between 0 and 255\nhandle @Marker with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Player\n  server owns @Lamp\n  server owns @Box\n  server owns @Marker\n}\n"], "root": "Crate", "parameters": {"maxCount": "8"}, "network": "Game", "handle": "Box", "changeBase": {"state": {"type": ":CrateTag", "entries": [{"key": "label", "value": {"type": ":Text", "value": "pen"}}]}, "field": "count"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "none"}
```
