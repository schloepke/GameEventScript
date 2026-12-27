---
formatVersion: 1
suiteId: api.schema-added-fields
title: Fields added to open schemas
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# Fields added to open schemas

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies `open schema` and the `extend schema` blocks of schema sources: their grammar and rules, the description, the
hashes that leave added fields out and the extension hash that covers them, documents, content hashes, change bases, and that an
extended schema is never encoded. *Since: Unreleased.*

---

## Test: the contract alone

`open` is no part of the canonical form; a schema without added fields has no extension hash.

### Case description

```yaml
gesBlock: case
id: added-plain
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n"], "root": "Components", "handle": "Composition", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "90aaba9cc568120d", "description": {"name": "Components", "kind": "Schema", "modelGroup": "data", "open": true, "fields": [{"name": "heat", "alternatives": [{"kind": "Reference", "schema": "Heat"}], "optional": true}, {"name": "slots", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}]}]}, "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c"}}
```

---

## Test: the same contract without the word

The hashes are those of the open schema.

### Case description

```yaml
gesBlock: case
id: added-plain-closed
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n"], "root": "Components", "handle": "Composition", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "90aaba9cc568120d", "description": {"name": "Components", "kind": "Schema", "modelGroup": "data", "fields": [{"name": "heat", "alternatives": [{"kind": "Reference", "schema": "Heat"}], "optional": true}, {"name": "slots", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}]}]}, "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c"}}
```

---

## Test: two blocks in two sources

Hash and canonical form stay; the added fields follow the declared ones in source order, each with the place of its block.

### Case description

```yaml
gesBlock: case
id: added-describe
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "root": "Components", "handle": "Composition", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "90aaba9cc568120d", "description": {"name": "Components", "kind": "Schema", "modelGroup": "data", "open": true, "extensionHash": "ecb5d2cae1dd6edf", "fields": [{"name": "heat", "alternatives": [{"kind": "Reference", "schema": "Heat"}], "optional": true}, {"name": "slots", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}]}, {"name": "repairKit", "alternatives": [{"kind": "Reference", "schema": "Spare"}], "optional": true, "addedBy": {"source": "schema1.gess", "line": 3, "column": 1}}, {"name": "depot", "alternatives": [{"kind": "Handle"}], "optional": true, "addedBy": {"source": "schema1.gess", "line": 3, "column": 1}}, {"name": "tow", "alternatives": [{"kind": "Tag", "tags": ["rope", "chain"]}, {"kind": "Boolean"}], "optional": true, "addedBy": {"source": "schema2.gess", "line": 1, "column": 1}}]}, "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}}
```

---

## Test: the sources and blocks in another order

Only the order of the described fields follows the sources; the extension hash does not.

### Case description

```yaml
gesBlock: case
id: added-order
schemaApi: {"sources": ["extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  depot: @Depot optional\n  repairKit: :Spare optional\n}\n", "schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n"], "root": "Components", "handle": "Composition", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "90aaba9cc568120d", "description": {"name": "Components", "kind": "Schema", "modelGroup": "data", "open": true, "extensionHash": "ecb5d2cae1dd6edf", "fields": [{"name": "heat", "alternatives": [{"kind": "Reference", "schema": "Heat"}], "optional": true}, {"name": "slots", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}]}, {"name": "tow", "alternatives": [{"kind": "Tag", "tags": ["rope", "chain"]}, {"kind": "Boolean"}], "optional": true, "addedBy": {"source": "schema0.gess", "line": 1, "column": 1}}, {"name": "depot", "alternatives": [{"kind": "Handle"}], "optional": true, "addedBy": {"source": "schema1.gess", "line": 3, "column": 1}}, {"name": "repairKit", "alternatives": [{"kind": "Reference", "schema": "Spare"}], "optional": true, "addedBy": {"source": "schema1.gess", "line": 3, "column": 1}}]}, "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}}
```

---

## Test: the fields in blocks of their own

How fields are spread over blocks changes no hash.

### Case description

```yaml
gesBlock: case
id: added-split
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with { depot: @Depot optional }\nextend schema :Components with { repairKit: :Spare optional }\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "root": "Components", "handle": "Composition", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "90aaba9cc568120d", "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}}
```

---

## Test: a schema that reaches the extended one

The extension hash of an outer schema covers the added fields of the schemas it reaches; its own fields carry no `addedBy`.

### Case description

```yaml
gesBlock: case
id: added-nested-hash
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n"], "root": "Composition", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Composition\nfield name Text max 16\nfield parts List(Components) max 4\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "166abe857e7d89fc", "description": {"name": "Composition", "kind": "Schema", "extensionHash": "4feda3255fdec0ff", "fields": [{"name": "name", "alternatives": [{"kind": "Text", "max": 16}]}, {"name": "parts", "alternatives": [{"kind": "List", "max": 4, "element": [{"kind": "Reference", "schema": "Components"}]}]}]}}
```

---

## Test: another added field

A changed added type changes the extension hash alone.

### Case description

```yaml
gesBlock: case
id: added-content-differs
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 10 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n"], "root": "Composition", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Composition\nfield name Text max 16\nfield parts List(Components) max 4\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "166abe857e7d89fc", "description": {"name": "Composition", "kind": "Schema", "extensionHash": "25af164899f6d886", "fields": [{"name": "name", "alternatives": [{"kind": "Text", "max": 16}]}, {"name": "parts", "alternatives": [{"kind": "List", "max": 4, "element": [{"kind": "Reference", "schema": "Components"}]}]}]}}
```

---

## Test: a schema that does not reach the extended one

Its extension hash is 0.

### Case description

```yaml
gesBlock: case
id: added-unreached
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n"], "root": "Heat", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "54ee69071cd6a3d2", "description": {"name": "Heat", "kind": "Schema", "fields": [{"name": "limit", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "1e2"}]}]}}
```

---

## Test: an added field reaches another open schema

The extension hash covers every schema only added fields reach, and what other blocks add to it.

### Case description

```yaml
gesBlock: case
id: added-within-added
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "open schema :Spare as { charges: :Number integer between 0 and 9 }\nextend schema :Components with { repairKit: :Spare optional }\nextend schema :Spare with { label: :Text max 8 optional }\n"], "root": "Composition", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Composition\nfield name Text max 16\nfield parts List(Components) max 4\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "166abe857e7d89fc", "description": {"name": "Composition", "kind": "Schema", "extensionHash": "4838bf4670b7c073", "fields": [{"name": "name", "alternatives": [{"kind": "Text", "max": 16}]}, {"name": "parts", "alternatives": [{"kind": "List", "max": 4, "element": [{"kind": "Reference", "schema": "Components"}]}]}]}}
```

---

## Test: a parameter and a constant of the block's own file

An added field uses the constants and parameters of its file; the parameter belongs to what the schema reaches.

### Case description

```yaml
gesBlock: case
id: added-parameter
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "constant $most be 5\nparameter load: :Quantity(kg)\nextend schema :Components with {\n  mass: :Quantity(kg) between 0kg and load step 1kg optional\n  count: :Number integer between 0 and $most optional\n}\n"], "root": "Components", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "90aaba9cc568120d", "description": {"name": "Components", "kind": "Schema", "modelGroup": "data", "open": true, "extensionHash": "d7b33f118a1033d9", "parameters": [{"name": "load", "kind": "Quantity", "unit": "kilogram"}], "fields": [{"name": "heat", "alternatives": [{"kind": "Reference", "schema": "Heat"}], "optional": true}, {"name": "slots", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}]}, {"name": "mass", "alternatives": [{"kind": "Quantity", "unit": "kilogram", "lower": "0e0", "upper": "parameter load", "step": "1e0"}], "optional": true, "addedBy": {"source": "schema1.gess", "line": 3, "column": 1}}, {"name": "count", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "5e0"}], "optional": true, "addedBy": {"source": "schema1.gess", "line": 3, "column": 1}}]}}
```

---

## Test: `with` and projections take declared fields

`with` copies and a projection selects what a schema declares; a projection that takes a whole record keeps the added fields inside it.

### Case description

```yaml
gesBlock: case
id: added-with
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nschema :Copy as { with :Components, own: :Boolean }\nprojection :View of :Components as { heat, slots }\nprojection :Outer of :Composition as { parts }\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n"], "root": "Copy", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Copy\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nfield own Boolean\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "8cc0e0b7827f3d6e", "description": {"name": "Copy", "kind": "Schema", "takes": [{"schema": "Components"}], "fields": [{"name": "heat", "alternatives": [{"kind": "Reference", "schema": "Heat"}], "optional": true}, {"name": "slots", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}]}, {"name": "own", "alternatives": [{"kind": "Boolean"}]}]}}
```

---

## Test: a projection of an extended schema

It lists only declared fields.

### Case description

```yaml
gesBlock: case
id: added-projection
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nprojection :View of :Components as { heat, slots }\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n"], "root": "View", "describe": true, "bind": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema View\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "02274a76fd655b18", "description": {"name": "View", "kind": "Schema", "fields": [{"name": "heat", "alternatives": [{"kind": "Reference", "schema": "Heat"}], "optional": true}, {"name": "slots", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}]}]}, "bindingHash": "60651c8a9eac4a17", "maxByteCount": 2}
```

---

## Test: a projection that takes the extended record

Its extension hash is that of the record it takes.

### Case description

```yaml
gesBlock: case
id: added-projection-outer
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nprojection :Outer of :Composition as { parts }\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n"], "root": "Outer", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Outer\nfield parts List(Components) max 4\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "ba6a788145ab9932", "description": {"name": "Outer", "kind": "Schema", "extensionHash": "4feda3255fdec0ff", "fields": [{"name": "parts", "alternatives": [{"kind": "List", "max": 4, "element": [{"kind": "Reference", "schema": "Components"}]}]}]}}
```

---

## Test: the words as names

`open` and `extend` are ordinary names of fields, messages and handles, also of an open schema and in a block.

### Case description

```yaml
gesBlock: case
id: added-names-elsewhere
schemaApi: {"sources": ["open schema :Door as { open: :Boolean, extend: :Boolean, schema: :Boolean }\nmessage Open(open: :Boolean, extend: :Boolean)\nextend schema :Door with { with: :Boolean optional }\n"], "root": "Door", "describe": true, "format": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"formatted": ["open schema :Door as {\n  open: :Boolean\n  extend: :Boolean\n  schema: :Boolean\n}\n\nmessage Open(open: :Boolean, extend: :Boolean)\n\nextend schema :Door with {\n  with: :Boolean optional\n}\n"], "canonical": "gess1\nschema Door\nfield open Boolean\nfield extend Boolean\nfield schema Boolean\n", "hash": "c5f049b008049848", "description": {"name": "Door", "kind": "Schema", "open": true, "extensionHash": "71e711889f28af20", "fields": [{"name": "open", "alternatives": [{"kind": "Boolean"}]}, {"name": "extend", "alternatives": [{"kind": "Boolean"}]}, {"name": "schema", "alternatives": [{"kind": "Boolean"}]}, {"name": "with", "alternatives": [{"kind": "Boolean"}], "optional": true, "addedBy": {"source": "schema0.gess", "line": 3, "column": 1}}]}}
```

---

## Test: the recommended layout

`open` stands after the roles and before `schema`.

### Case description

```yaml
gesBlock: case
id: added-format
schemaApi: {"sources": ["wire(sea)   model open schema :Boat as { id: :Text max 4 }\nextend   schema :Crew with {name: :Text max 8 optional,\n\n  rank: :Tag(#a, #b) optional}\nopen schema :Crew as { }\n"], "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"formatted": ["wire(sea) model open schema :Boat as {\n  id: :Text max 4\n}\n\nextend schema :Crew with {\n  name: :Text max 8 optional\n  rank: :Tag(#a, #b) optional\n}\n\nopen schema :Crew as {\n}\n"]}
```

---

## Test: a computed field of an open schema

It reads declared fields as before.

### Case description

```yaml
gesBlock: case
id: added-computed-reads-declared
schemaApi: {"sources": ["open schema :Tank as { level: :Number integer between 0 and 10, half: :Number computed by level / 2 }\nextend schema :Tank with { valve: :Boolean optional }\n"], "root": "Tank", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Tank\nfield level Number integer between 0e0 1e1\ncomputed half Number (divide (field level) (number 2e0))\n", "hash": "cd27fa41bb0e3c5b", "description": {"name": "Tank", "kind": "Schema", "open": true, "extensionHash": "8cabf9d1ef476bfa", "fields": [{"name": "level", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "1e1"}]}, {"name": "valve", "alternatives": [{"kind": "Boolean"}], "optional": true, "addedBy": {"source": "schema0.gess", "line": 2, "column": 1}}], "computed": [{"name": "half", "kind": "Number", "expression": "(divide (field level) (number 2e0))"}]}}
```

---

## Test: a document with added fields

An added field is written and checked like any other.

### Case description

```yaml
gesBlock: case
id: added-document
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "document": ":Schema(:Composition)\nname: \"a\"\nparts: [[slots: 2, repairKit: [charges: 3], depot: @Depot:x, tow: #rope], [slots: 1]]"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a document without them

Every document of the contract stays valid.

### Case description

```yaml
gesBlock: case
id: added-document-absent
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "document": ":Schema(:Composition)\nname: \"a\"\nparts: [[slots: 2, heat: [limit: 3]]]"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: an added field that holds nothing

`nothing` stands for an absent optional field.

### Case description

```yaml
gesBlock: case
id: added-document-nothing
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "document": ":Schema(:Components)\nslots: 2\nrepairKit: nothing"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a value that breaks an added field

The error stands at the value.

### Case description

```yaml
gesBlock: case
id: added-document-wrong
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "document": ":Schema(:Components)\nslots: 2\nrepairKit: [charges: 30]"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.outOfRange", "line": 3, "column": 22}}}
```

---

## Test: the contract without the block

Only a set with the block knows the field.

### Case description

```yaml
gesBlock: case
id: added-document-unknown
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n"], "document": ":Schema(:Components)\nslots: 2\nrepairKit: [charges: 3]"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownField", "line": 3, "column": 1}}}
```

---

## Test: an added field makes a record fit an earlier alternative

A document that names no type takes the first alternative that holds; an added field may let an earlier one hold.

### Case description

```yaml
gesBlock: case
id: added-document-union
schemaApi: {"sources": ["open schema :A as { x: :Boolean }\nschema :B as { x: :Boolean, y: :Boolean }\nschema :S as { v: a: :A | b: :B }\nextend schema :A with { y: :Boolean optional }\n"], "document": ":Schema(:S)\nv: [x: true, y: true]", "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield v A | B\nschema A\nfield x Boolean\nschema B\nfield x Boolean\nfield y Boolean\n", "hash": "cb188f2b242351bf", "document": {"ok": true}}
```

---

## Test: an added field with an anchor

Its anchor is a field its schema declares.

### Case description

```yaml
gesBlock: case
id: added-anchor-declared
schemaApi: {"sources": ["schema :Part as { id: :Text max 8 key, type: :Type }\nopen schema :Doc as { parts: :List(:Part) max 4, ref: :Text name in parts }\n", "extend schema :Doc with { second: :Text name in parts optional }\n"], "document": ":Schema(:Doc)\nparts: [[id: \"a\", type: :Boolean]]\nref: a\nsecond: a"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: an added name that no entry declares

The added field is checked like a declared one.

### Case description

```yaml
gesBlock: case
id: added-anchor-wrong
schemaApi: {"sources": ["schema :Part as { id: :Text max 8 key, type: :Type }\nopen schema :Doc as { parts: :List(:Part) max 4, ref: :Text name in parts }\n", "extend schema :Doc with { second: :Text name in parts optional }\n"], "document": ":Schema(:Doc)\nparts: [[id: \"a\", type: :Boolean]]\nref: a\nsecond: b"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 4, "column": 9}}}
```

---

## Test: an anchor that another added field would be

A name in a schema source means a declared field, so an added one anchors nothing.

### Case description

```yaml
gesBlock: case
id: added-anchor-added
schemaApi: {"sources": ["schema :Part as { id: :Text max 8 key, type: :Type }\nopen schema :Doc as { parts: :List(:Part) max 4, ref: :Text name in parts }\n", "extend schema :Doc with {\n  more: :List(:Part) max 4 optional\n  third: :Text name in more optional\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema1.gess", "line": 3, "column": 24}}
```

---

## Test: an added field between a name and its List

It has the name of the List outside it and captures no lookup of the contract.

### Case description

```yaml
gesBlock: case
id: added-anchor-capture
schemaApi: {"sources": ["schema :Part as { id: :Text max 8 key }\nschema :Leaf as { ref: :Text name in parts }\nopen schema :Middle as { leaf: :Leaf }\nschema :Top as { parts: :List(:Part) max 4, middle: :Middle }\n", "extend schema :Middle with { parts: :List(:Part) max 4 optional }\n"], "document": ":Schema(:Top)\nparts: [[id: \"a\"]]\nmiddle: [leaf: [ref: a], parts: [[id: \"b\"]]]"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a name only the added List has

The lookup passes the added field by.

### Case description

```yaml
gesBlock: case
id: added-anchor-capture-wrong
schemaApi: {"sources": ["schema :Part as { id: :Text max 8 key }\nschema :Leaf as { ref: :Text name in parts }\nopen schema :Middle as { leaf: :Leaf }\nschema :Top as { parts: :List(:Part) max 4, middle: :Middle }\n", "extend schema :Middle with { parts: :List(:Part) max 4 optional }\n"], "document": ":Schema(:Top)\nparts: [[id: \"a\"]]\nmiddle: [leaf: [ref: b], parts: [[id: \"b\"]]]"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 22}}}
```

---

## Test: a path into an added field

A path names what a value of the type may hold, so it sees added fields.

### Case description

```yaml
gesBlock: case
id: added-path
schemaApi: {"sources": ["open schema :Ship as { hull: :Number }\nschema :Read as { type: :Type, path: :Text path in type }\n", "schema :Kit as { charges: :Number }\nextend schema :Ship with { kit: :Kit optional }\n"], "document": ":Schema(:Read)\ntype: :Ship\npath: kit.charges"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: the same path without the block

### Case description

```yaml
gesBlock: case
id: added-path-unknown
schemaApi: {"sources": ["open schema :Ship as { hull: :Number }\nschema :Read as { type: :Type, path: :Text path in type }\n"], "document": ":Schema(:Read)\ntype: :Ship\npath: kit.charges"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 7}}}
```

---

## Test: a schema that is not open

The error stands at the name in the block and names the schema's place.

### Case description

```yaml
gesBlock: case
id: added-not-open
schemaApi: {"sources": ["extend schema :Boat with { x: :Boolean optional }\n", "schema :Boat as { id: :Text max 4 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 1, "column": 15, "other": {"source": "schema1.gess", "line": 1, "column": 1}}}
```

---

## Test: an undeclared schema

### Case description

```yaml
gesBlock: case
id: added-undeclared
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Ship with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema0.gess", "line": 2, "column": 15}}
```

---

## Test: a message is no schema

### Case description

```yaml
gesBlock: case
id: added-target-message
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nmessage Go(id: :Text)\nextend schema :Go with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 15}}
```

---

## Test: a tag set is no schema

### Case description

```yaml
gesBlock: case
id: added-target-tags
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\ntags :Go as (#a, #b)\nextend schema :Go with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 15}}
```

---

## Test: a named type is no schema

### Case description

```yaml
gesBlock: case
id: added-target-type
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\ntype :Go as :Number\nextend schema :Go with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 15}}
```

---

## Test: a projection

It is never extended; its source is.

### Case description

```yaml
gesBlock: case
id: added-target-projection
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nprojection :View of :Boat as { id }\nextend schema :View with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 3, "column": 15, "other": {"source": "schema0.gess", "line": 2, "column": 1}}}
```

---

## Test: a required field

An added field is optional.

### Case description

```yaml
gesBlock: case
id: added-required
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with {\n  x: :Boolean optional\n  y: :Boolean\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 4, "column": 3}}
```

---

## Test: a union with Nothing instead of `optional`

### Case description

```yaml
gesBlock: case
id: added-nothing-union
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { x: :Boolean | :Nothing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 28}}
```

---

## Test: a default

### Case description

```yaml
gesBlock: case
id: added-default
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { x: :Boolean default true }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 28}}
```

---

## Test: a key

### Case description

```yaml
gesBlock: case
id: added-key
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { x: :Text max 4 key }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 28}}
```

---

## Test: a computed field

### Case description

```yaml
gesBlock: case
id: added-computed
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { x: :Number computed by 3 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 28}}
```

---

## Test: a block marker

### Case description

```yaml
gesBlock: case
id: added-block
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { x: :Tag(#a) optional block word }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 28}}
```

---

## Test: a let

### Case description

```yaml
gesBlock: case
id: added-let
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { let x be 3 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 28}}
```

---

## Test: `with` in a block

### Case description

```yaml
gesBlock: case
id: added-with-inside
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { with :Boat }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 28}}
```

---

## Test: a block without a field

### Case description

```yaml
gesBlock: case
id: added-empty
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 28}}
```

---

## Test: a block without `with`

### Case description

```yaml
gesBlock: case
id: added-no-with
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 21}}
```

---

## Test: a block with a role

### Case description

```yaml
gesBlock: case
id: added-role
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nwire extend schema :Boat with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRole", "source": "schema0.gess", "line": 2, "column": 1}}
```

---

## Test: a declared name

### Case description

```yaml
gesBlock: case
id: added-duplicate
schemaApi: {"sources": ["extend schema :Boat with { name: :Boolean optional }\n", "open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "source": "schema0.gess", "line": 1, "column": 28, "other": {"source": "schema1.gess", "line": 1, "column": 45}}}
```

---

## Test: the name of a let

### Case description

```yaml
gesBlock: case
id: added-duplicate-let
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { deck: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "source": "schema0.gess", "line": 2, "column": 28, "other": {"source": "schema0.gess", "line": 1, "column": 73}}}
```

---

## Test: the name of a computed field

### Case description

```yaml
gesBlock: case
id: added-duplicate-computed
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { twice: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "source": "schema0.gess", "line": 2, "column": 28, "other": {"source": "schema0.gess", "line": 1, "column": 88}}}
```

---

## Test: the name of a field taken with `with`

The other place is the field where it is written.

### Case description

```yaml
gesBlock: case
id: added-duplicate-taken
schemaApi: {"sources": ["schema :Base as { hull: :Boolean }\nopen schema :Boat as { with :Base }\nextend schema :Boat with { hull: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "source": "schema0.gess", "line": 3, "column": 28, "other": {"source": "schema0.gess", "line": 1, "column": 19}}}
```

---

## Test: the same name in two blocks

The later block in source order is wrong.

### Case description

```yaml
gesBlock: case
id: added-duplicate-blocks
schemaApi: {"sources": ["extend schema :Boat with { x: :Boolean optional }\n", "open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\n", "extend schema :Boat with { y: :Boolean optional, x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "other": {"source": "schema0.gess", "line": 1, "column": 28}, "source": "schema2.gess", "line": 1, "column": 50}}
```

---

## Test: the same name twice in one block

### Case description

```yaml
gesBlock: case
id: added-duplicate-block
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 key, name: :Text max 8 optional, let deck be 3, twice: :Number computed by deck * 2 }\nextend schema :Boat with { x: :Boolean optional, x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "source": "schema0.gess", "line": 2, "column": 50, "other": {"source": "schema0.gess", "line": 2, "column": 28}}}
```

---

## Test: an added field that leads back

### Case description

```yaml
gesBlock: case
id: added-cycle
schemaApi: {"sources": ["open schema :Boat as { id: :Text }\nschema :Fleet as { boat: :Boat }\n", "extend schema :Boat with { fleet: :List(:Fleet) optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.cycle", "source": "schema1.gess", "line": 1, "column": 28}}
```

---

## Test: a List with depth

A block makes no schema recursive.

### Case description

```yaml
gesBlock: case
id: added-recursive
schemaApi: {"sources": ["open schema :Node as { id: :Text }\nextend schema :Node with { nodes: :List(:Node) max 4 depth 3 optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 54}}
```

---

## Test: an open schema with a List with depth

### Case description

```yaml
gesBlock: case
id: open-recursive
schemaApi: {"sources": ["open schema :Node as { nodes: :List(:Node) max 4 depth 3 optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 1, "column": 50}}
```

---

## Test: open and abstract

### Case description

```yaml
gesBlock: case
id: open-abstract
schemaApi: {"sources": ["open abstract schema :A as { a: :Boolean }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 1, "column": 1}}
```

---

## Test: abstract and open

### Case description

```yaml
gesBlock: case
id: abstract-open
schemaApi: {"sources": ["abstract open schema :A as { a: :Boolean }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 1, "column": 10}}
```

---

## Test: open and packed

### Case description

```yaml
gesBlock: case
id: open-packed
schemaApi: {"sources": ["open packed schema :A as { a: :Boolean }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 1, "column": 1}}
```

---

## Test: packed and open

### Case description

```yaml
gesBlock: case
id: packed-open
schemaApi: {"sources": ["packed(16) open schema :A as { a: :Boolean }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 1, "column": 12}}
```

---

## Test: an open projection

### Case description

```yaml
gesBlock: case
id: open-projection
schemaApi: {"sources": ["schema :A as { a: :Boolean }\nopen projection :B of :A\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 1}}
```

---

## Test: an open message

### Case description

```yaml
gesBlock: case
id: open-message
schemaApi: {"sources": ["open message Go(a: :Boolean)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 6}}
```

---

## Test: an open schema as an id

An added field would change the text of every id.

### Case description

```yaml
gesBlock: case
id: open-id
schemaApi: {"sources": ["open schema :Key as { a: :Text max 4 }\nschema :A as { a: :Boolean }\nhandle @A of :A with id :Key\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 3, "column": 25}}
```

---

## Test: a built-in name

A block extends only a schema of the set, and none of the built-in schemas is in it.

### Case description

```yaml
gesBlock: case
id: added-reserved
schemaApi: {"sources": ["extend schema :GesBuild with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 15}}
```

---

## Test: a constant of the contract's file

A block uses the constants of its own file and shared ones.

### Case description

```yaml
gesBlock: case
id: added-constant-foreign
schemaApi: {"sources": ["constant $n be 3\nopen schema :Boat as { id: :Number integer between 0 and $n }\n", "extend schema :Boat with { x: :Number integer between 0 and $n optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema1.gess", "line": 1, "column": 61}}
```

---

## Test: a let of the extended schema

### Case description

```yaml
gesBlock: case
id: added-let-foreign
schemaApi: {"sources": ["open schema :Boat as { let n be 3, id: :Number integer between 0 and n }\nextend schema :Boat with { x: :Number integer between 0 and n optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema0.gess", "line": 2, "column": 61}}
```

---

## Test: a computed field that reads an added one

A name in a schema source means a declared field.

### Case description

```yaml
gesBlock: case
id: added-computed-read
schemaApi: {"sources": ["open schema :Tank as { half: :Number computed by level / 2 }\nextend schema :Tank with { level: :Number integer between 0 and 9 optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 50}}
```

---

## Test: a projection that takes an added field

### Case description

```yaml
gesBlock: case
id: added-filter-read
schemaApi: {"sources": ["open schema :Tank as { level: :Number }\nprojection :View of :Tank as { valve }\nextend schema :Tank with { valve: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "source": "schema0.gess", "line": 2, "column": 32}}
```

---

## Test: a block in an added union

The rules of unions hold for added fields too.

### Case description

```yaml
gesBlock: case
id: added-block-union
schemaApi: {"sources": ["schema :A as { w: :Tag(#on) block word }\nschema :B as { w: :Tag(#on) block word }\nopen schema :S as { a: :Boolean }\nextend schema :S with { u: a: :A | b: :B optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "source": "schema0.gess", "line": 4, "column": 39}}
```

---

## Test: a wire root that reaches an extended schema

The error stands at the block and names the schema's place.

### Case description

```yaml
gesBlock: case
id: added-wire
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 }\nwire schema :Tick as { boat: :Boat }\n", "extend schema :Boat with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "other": {"source": "schema0.gess", "line": 1, "column": 1}, "source": "schema1.gess", "line": 1, "column": 1}}
```

---

## Test: an extended wire root

### Case description

```yaml
gesBlock: case
id: added-wire-self
schemaApi: {"sources": ["wire open schema :Boat as { id: :Text max 4 }\n", "extend schema :Boat with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "other": {"source": "schema0.gess", "line": 1, "column": 1}, "source": "schema1.gess", "line": 1, "column": 1}}
```

---

## Test: a message set whose member reaches one

### Case description

```yaml
gesBlock: case
id: added-wire-set
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 }\nmessage Go(boat: :Boat)\nwire messages Moves as (Go)\n", "extend schema :Boat with { x: :Boolean optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "other": {"source": "schema0.gess", "line": 1, "column": 1}, "source": "schema1.gess", "line": 1, "column": 1}}
```

---

## Test: a network with a store of an extended state

A store encodes its entries, so the set fails to read.

### Case description

```yaml
gesBlock: case
id: added-network
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 }\nhandle @Boat of :Boat with id :Text max 4 versioned by revision\nprojection :Small of :Boat as { id }\nwire message Go(boat: @Boat)\nnetwork :Sea as {\n  server owns @Boat\n  client sends Go reliable\n}\n", "extend schema :Boat with { x: :Boolean optional }\n"], "network": "Sea"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "other": {"source": "schema0.gess", "line": 1, "column": 1}, "source": "schema1.gess", "line": 1, "column": 1}}
```

---

## Test: a network with a store of declared fields

The store of a projection encodes only what it takes, and a handle is encoded whatever its state holds; the hash is that of the contract.

### Case description

```yaml
gesBlock: case
id: added-network-projection
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 }\nhandle @Boat of :Boat with id :Text max 4 versioned by revision\nprojection :Small of :Boat as { id }\nwire message Go(boat: @Boat)\nnetwork :Sea as {\n  server owns @Boat as :Small\n  client sends Go reliable\n}\n", "extend schema :Boat with { x: :Boolean optional }\n"], "network": "Sea"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Sea\nroute client sends Go reliable 0 877dcfcc542e5be3\nowns server Boat b3eb01e54097f30c ac17aeef911d65ff as Small 7425f90593b3ffe2\nstore Boat server Small 931287d5516eea35\n", "hash": "657b6de174c4e373"}}
```

---

## Test: the same network without the block

### Case description

```yaml
gesBlock: case
id: added-network-projection-plain
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 }\nhandle @Boat of :Boat with id :Text max 4 versioned by revision\nprojection :Small of :Boat as { id }\nwire message Go(boat: @Boat)\nnetwork :Sea as {\n  server owns @Boat as :Small\n  client sends Go reliable\n}\n"], "network": "Sea"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Sea\nroute client sends Go reliable 0 877dcfcc542e5be3\nowns server Boat b3eb01e54097f30c ac17aeef911d65ff as Small 7425f90593b3ffe2\nstore Boat server Small 931287d5516eea35\n", "hash": "657b6de174c4e373"}}
```

---

## Test: an attached type with an extended state

### Case description

```yaml
gesBlock: case
id: added-network-attached
schemaApi: {"sources": ["schema :Boat as { id: :Text max 4 }\nhandle @Boat of :Boat with id :Text max 4 versioned by revision\nopen schema :Log as { text: :Text max 4 }\nhandle @Log of :Log attached to @Boat\nwire message Go(log: @Log)\nnetwork :Sea as {\n  server owns @Boat\n  server sends Go reliable\n}\n", "extend schema :Log with { x: :Boolean optional }\n"], "network": "Sea"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "other": {"source": "schema0.gess", "line": 3, "column": 1}, "source": "schema1.gess", "line": 1, "column": 1}}
```

---

## Test: a schema bound for encoding

### Case description

```yaml
gesBlock: case
id: added-bind
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 }\nschema :Fleet as { boats: :List(:Boat) max 4 }\n", "extend schema :Boat with { x: :Boolean optional }\n"], "root": "Fleet", "bind": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "other": {"source": "schema0.gess", "line": 1, "column": 1}, "source": "schema1.gess", "line": 1, "column": 1}}
```

---

## Test: a schema with a handle to an extended state

A handle is encoded whatever its state holds.

### Case description

```yaml
gesBlock: case
id: added-bind-handle
schemaApi: {"sources": ["open schema :Boat as { id: :Text max 4 }\nhandle @Boat of :Boat with id :Text max 4\nschema :Trip as { boat: @Boat }\n", "extend schema :Boat with { x: :Boolean optional }\n"], "root": "Trip", "bind": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Trip\nfield boat @Boat\nhandle Boat\nid Text max 4\nversion none\n", "hash": "f1e0f94feee6d794", "bindingHash": "6739f27229abbc57", "maxByteCount": 5}
```

---

## Test: a state without added fields under the contract

### Case description

```yaml
gesBlock: case
id: added-version-plain-plain
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n"], "handle": "Composition", "contentHash": {"type": ":Composition", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c"}, "contentHash": "a9f8a301f76e7c239fe68f96c600db1847dfb7febd8c4f97d9506b7a8fdf7a54"}
```

---

## Test: a change base of a state without added fields under the contract

### Case description

```yaml
gesBlock: case
id: added-base-plain-plain
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "wire message Go(boat: @Composition)\nnetwork :Sea as { client sends Go reliable }\n"], "handle": "Composition", "network": "Sea", "root": "Composition", "changeBase": {"state": {"type": ":Composition", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}]}}]}}, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Composition\nfield name Text max 16\nfield parts List(Components) max 4\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "166abe857e7d89fc", "network": {"canonical": "gesn1\nnetwork Sea\nroute client sends Go reliable 0 fcb1df5f9e8a2d30\n", "hash": "2ba1e625aec277ca"}, "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c"}, "changeBase": "bytes:212c04"}
```

---

## Test: the same state under the extended set

An entry without an added field keeps its version.

### Case description

```yaml
gesBlock: case
id: added-version-plain-extended
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "handle": "Composition", "contentHash": {"type": ":Composition", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}, "contentHash": "a9f8a301f76e7c239fe68f96c600db1847dfb7febd8c4f97d9506b7a8fdf7a54"}
```

---

## Test: a change base of the same state under the extended set

With added fields the base hashes the JSON of the state, so both sides of a change need the same set.

### Case description

```yaml
gesBlock: case
id: added-base-plain-extended
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n", "wire message Go(boat: @Composition)\nnetwork :Sea as { client sends Go reliable }\n"], "handle": "Composition", "network": "Sea", "root": "Composition", "changeBase": {"state": {"type": ":Composition", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}]}}]}}, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Composition\nfield name Text max 16\nfield parts List(Components) max 4\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "166abe857e7d89fc", "network": {"canonical": "gesn1\nnetwork Sea\nroute client sends Go reliable 0 fcb1df5f9e8a2d30\n", "hash": "2ba1e625aec277ca"}, "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}, "changeBase": "hash:4364aefa6b480d30"}
```

---

## Test: a state with an added field

The content hash covers it.

### Case description

```yaml
gesBlock: case
id: added-version-extended-extended
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "handle": "Composition", "contentHash": {"type": ":Composition", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "repairKit", "value": {"type": ":Spare", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "3"}}]}}]}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}, "contentHash": "c3e662be3787f428d3829d0f5a3f205d39b76a62151f964133b737ea309b9103"}
```

---

## Test: a change base of a state with an added field

With added fields the base hashes the JSON of the state, so both sides of a change need the same set.

### Case description

```yaml
gesBlock: case
id: added-base-extended-extended
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n", "wire message Go(boat: @Composition)\nnetwork :Sea as { client sends Go reliable }\n"], "handle": "Composition", "network": "Sea", "root": "Composition", "changeBase": {"state": {"type": ":Composition", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "repairKit", "value": {"type": ":Spare", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "3"}}]}}]}]}}]}}, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Composition\nfield name Text max 16\nfield parts List(Components) max 4\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "166abe857e7d89fc", "network": {"canonical": "gesn1\nnetwork Sea\nroute client sends Go reliable 0 fcb1df5f9e8a2d30\n", "hash": "2ba1e625aec277ca"}, "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}, "changeBase": "hash:7f1510d7304f28ac"}
```

---

## Test: an added field that holds nothing

It is absent, so the version is that of the plain state.

### Case description

```yaml
gesBlock: case
id: added-version-extended-nothing
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n"], "handle": "Composition", "contentHash": {"type": ":Composition", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "repairKit", "value": {"type": ":Nothing"}}]}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}, "contentHash": "a9f8a301f76e7c239fe68f96c600db1847dfb7febd8c4f97d9506b7a8fdf7a54"}
```

---

## Test: a change base of an added field that holds nothing

With added fields the base hashes the JSON of the state, so both sides of a change need the same set.

### Case description

```yaml
gesBlock: case
id: added-base-extended-nothing
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nmodel(data) open schema :Components as {\n  heat: :Heat optional\n  slots: :Number integer between 0 and 8\n}\nschema :Composition as { name: :Text max 16, parts: :List(:Components) max 4 }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\n", "schema :Spare as { charges: :Number integer between 0 and 9 }\nhandle @Depot with id :Text max 8\nextend schema :Components with {\n  repairKit: :Spare optional\n  depot: @Depot optional\n}\n", "extend schema :Components with { tow: :Tag(#rope, #chain) | :Boolean optional }\n", "wire message Go(boat: @Composition)\nnetwork :Sea as { client sends Go reliable }\n"], "handle": "Composition", "network": "Sea", "root": "Composition", "changeBase": {"state": {"type": ":Composition", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "repairKit", "value": {"type": ":Nothing"}}]}]}}]}}, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Composition\nfield name Text max 16\nfield parts List(Components) max 4\nschema Components\nfield heat Heat optional\nfield slots Number integer between 0e0 8e0\nschema Heat\nfield limit Number integer between 0e0 1e2\n", "hash": "166abe857e7d89fc", "network": {"canonical": "gesn1\nnetwork Sea\nroute client sends Go reliable 0 fcb1df5f9e8a2d30\n", "hash": "2ba1e625aec277ca"}, "handle": {"canonical": "gess1\nhandle Composition\nid Text max 16\nversion hash(#ges)\n", "hash": "35565e51301aa45c", "extensionHash": "ecb5d2cae1dd6edf"}, "changeBase": "hash:4364aefa6b480d30"}
```

---

## Test: the example of the specification

Its extension hash is written out in [Schemas](../../../specs/Schemas.md#extension-hash).

### Case description

```yaml
gesBlock: case
id: added-specification
schemaApi: {"sources": ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional }\nschema :Composition as { name: :Text max 32, components: :Components }\nhandle @Composition of :Composition with id :Text max 64 versioned by hash(#ges)\n", "schema :RepairKit as { charges: :Number integer between 0 and 9 }\nextend schema :Components with { repairKit: :RepairKit optional }\n"], "handle": "Composition"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle Composition\nid Text max 64\nversion hash(#ges)\n", "hash": "3892d371ba8f60d5", "extensionHash": "8349443bb39d7141"}}
```

---

## Test: an open schema encodes as any other

A computed field is left out as ever, and so is another one that holds nothing.

### Case description

```yaml
gesBlock: case
id: added-encode-plain
schemaApi: {"sources": ["open schema :Components as {\n  heat: :Number integer between 0 and 3\n  room: :Number integer computed by 3 - heat\n}\nschema :Composition as { parts: :List(:Components) max 3, main: :Components }\n"], "root": "Composition", "encode": {"type": ":Composition", "entries": [{"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "heat", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "room", "value": {"type": ":Number.int64", "value": "1"}}]}]}}, {"key": "main", "value": {"type": ":Components", "entries": [{"key": "heat", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "tow", "value": {"type": ":Nothing"}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "19"}}
```

---

## Test: a value with an added field has no encoding

The plain set does not know the field, but it may not lose it either; the error names it.

### Case description

```yaml
gesBlock: case
id: added-encode-refused
schemaApi: {"sources": ["open schema :Components as {\n  heat: :Number integer between 0 and 3\n  room: :Number integer computed by 3 - heat\n}\nschema :Composition as { parts: :List(:Components) max 3, main: :Components }\n"], "root": "Composition", "encode": {"type": ":Composition", "entries": [{"key": "parts", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "heat", "value": {"type": ":Number.int64", "value": "2"}}]}, {"type": ":Components", "entries": [{"key": "heat", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "tow", "value": {"type": ":Number.int64", "value": "1"}}]}]}}, {"key": "main", "value": {"type": ":Components", "entries": [{"key": "heat", "value": {"type": ":Number.int64", "value": "1"}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.typeMismatch", "path": "parts[].tow"}}}
```

---

## Test: a root with an added field has no encoding

The same at the root.

### Case description

```yaml
gesBlock: case
id: added-encode-refused-root
schemaApi: {"sources": ["open schema :Components as {\n  heat: :Number integer between 0 and 3\n  room: :Number integer computed by 3 - heat\n}\nschema :Composition as { parts: :List(:Components) max 3, main: :Components }\n"], "root": "Components", "encode": {"type": ":Components", "entries": [{"key": "heat", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "tow", "value": {"type": ":Number.int64", "value": "1"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.typeMismatch", "path": "tow"}}}
```

---

## Test: a Map with an added field has no encoding

A Map that names no schema is a value of the field's schema too.

### Case description

```yaml
gesBlock: case
id: added-encode-refused-map
schemaApi: {"sources": ["open schema :Components as {\n  heat: :Number integer between 0 and 3\n  room: :Number integer computed by 3 - heat\n}\nschema :Composition as { parts: :List(:Components) max 3, main: :Components }\n"], "root": "Composition", "encode": {"type": ":Composition", "entries": [{"key": "parts", "value": {"type": ":List", "items": []}}, {"key": "main", "value": {"type": ":Map", "entries": [{"key": "heat", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "tow", "value": {"type": ":Number.int64", "value": "1"}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.typeMismatch", "path": "main.tow"}}}
```
