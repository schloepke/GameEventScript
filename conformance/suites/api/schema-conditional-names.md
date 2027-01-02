---
formatVersion: 1
suiteId: api.schema-conditional-names
title: GES schema names with conditions
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES schema names with conditions

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies `or first` and `when t (#a, ...)` after `name in f` of [dependent fields](../../../specs/Schemas.md#dependent-fields): the schema check, the canonical form and hash, and the document check with its positions. Neither clause decides which alternative a union takes. *Since: 0.7.0.*

---

## Test: the canonical form of both clauses

`or first` and `when` follow the anchor, in this order, and the tags stand in written order without commas.

### Case description

```yaml
gesBlock: case
id: canonical
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot, #fill) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema View\nfield slots List(Slot) max 8 default []\nfield body Node\nschema Slot\nfield name Tag max 32 key\nfield type Type optional\nschema Node\nfield kind Tag(#row #slot #fill)\nfield slot Tag max 8 name in slots or first when kind (#slot #fill) optional\nfield children List(Node) max 16 depth 8 optional\n", "hash": "cb536dabf351e859"}
```

---

## Test: each clause alone, on a Text and on a Tag

Either clause may stand without the other, on a `:Text` as on an open `:Tag`, also in a List.

### Case description

```yaml
gesBlock: case
id: canonical-text
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  one: :Text max 8 name in names or first optional\n  two: :Text name in names when kind (#b)\n  three: :Tag name in names or first | :Boolean optional\n  four: :List(:Tag name in names when kind (#b, #a)) max 2\n}\nschema :Name as { name: :Text max 8 key }\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield names List(Name) max 4\nfield kind Tag(#a #b)\nfield one Text max 8 name in names or first optional\nfield two Text name in names when kind (#b)\nfield three Tag name in names or first | Boolean optional\nfield four List(Tag name in names when kind (#b #a)) max 2\nschema Name\nfield name Text max 8 key\n", "hash": "d37bbab87183f198"}
```

---

## Test: both clauses on their own lines

Line breaks and comments may precede each clause and stand between its parentheses; the hash is that of the first case.

### Case description

```yaml
gesBlock: case
id: own-lines
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8\n    name in slots\n    // the default slot\n    or first\n    when kind ( // only these\n      #slot,\n      #fill\n    )\n    optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema View\nfield slots List(Slot) max 8 default []\nfield body Node\nschema Slot\nfield name Tag max 32 key\nfield type Type optional\nschema Node\nfield kind Tag(#row #slot #fill)\nfield slot Tag max 8 name in slots or first when kind (#slot #fill) optional\nfield children List(Node) max 16 depth 8 optional\n", "hash": "cb536dabf351e859"}
```

---

## Test: a named type with both clauses

A named type keeps its clauses, and each schema that uses it gives its own Tag.

### Case description

```yaml
gesBlock: case
id: named-type
schemaApi: {"sources": ["type :SlotName as :Tag max 8 name in slots or first when kind (#slot)\nschema :View as { slots: :List(:Slot) max 8, kind: :Tag(#slot), slot: :SlotName optional, inner: :Inner }\nschema :Inner as { kind: :Tag(#slot, #row) default #row, slot: :SlotName optional }\nschema :Slot as { name: :Tag max 8 key }\n"], "root": "View", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema View\nfield slots List(Slot) max 8\nfield kind Tag(#slot)\nfield slot Tag max 8 name in slots or first when kind (#slot) optional\nfield inner Inner\nschema Slot\nfield name Tag max 8 key\nschema Inner\nfield kind Tag(#slot #row) default #row\nfield slot Tag max 8 name in slots or first when kind (#slot) optional\n", "hash": "19a2655cdab63a43"}
```

---

## Test: names where the clause applies and where it does not

A `slot` names a declared slot, with or without `#`, or leaves it out and means the first; a `fill` and a `row` take any tag, and a `slot` field may be left out or hold nothing there.

### Case description

```yaml
gesBlock: case
id: names
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #body], [name: #aside]]\nbody: row {\n  slot slot: #aside\n  slot slot: body\n  slot\n  slot slot: nothing\n  fill slot: #title\n  row slot: #other\n  row slot: nothing\n  fill\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: the same check in records

Explicit records and Maps are checked as blocks are, and the List may follow the values that name its entries.

### Case description

```yaml
gesBlock: case
id: names-records
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nbody: [kind: #row, children: [[kind: #slot], :Record(\"Node\", [slot: #aside, kind: #slot]), [slot: #nope, kind: #fill]]]\nslots: [[name: #body], [name: #aside]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: an undeclared name where the clause applies

### Case description

```yaml
gesBlock: case
id: unknown
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #body], [name: #aside]]\nbody: row {\n  fill slot: #nope\n  slot slot: #nope\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 5, "column": 14}}}
```

---

## Test: an undeclared bare name where the clause applies

### Case description

```yaml
gesBlock: case
id: unknown-bare
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #body], [name: #aside]]\nbody: slot slot: nope\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 18}}}
```

---

## Test: a bare name where the clause does not apply

There the value is one of the plain type, which takes no bare name, also one the List declares.

### Case description

```yaml
gesBlock: case
id: plain-bare
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #body], [name: #aside]]\nbody: fill slot: aside\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unquotedText", "line": 3, "column": 18}}}
```

---

## Test: a name too long for the plain type

The constraints of the type hold in every record.

### Case description

```yaml
gesBlock: case
id: plain-length
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #body], [name: #aside]]\nbody: fill slot: #farTooLong\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.outOfRange", "line": 3, "column": 18}}}
```

---

## Test: a name in a document without the List

A `slot` in a view that declares no slots is an error at the name; a default of the List does not count as a List the document holds.

### Case description

```yaml
gesBlock: case
id: missing-list
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nbody: row {\n  fill slot: #x\n  slot slot: #x\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.missingAnchor", "line": 4, "column": 14}}}
```

---

## Test: the first name in a document without the List

Where the name is left out, the error stands at the record.

### Case description

```yaml
gesBlock: case
id: missing-list-first
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nbody: row {\n  row\n  slot\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.missingAnchor", "line": 4, "column": 3}}}
```

---

## Test: the first name of an empty List

### Case description

```yaml
gesBlock: case
id: empty-list-first
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: []\nbody: row {\n  slot\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 4, "column": 3}}}
```

---

## Test: the first name of an empty List for nothing

A field that holds nothing is one left out; the error stands at `nothing`.

### Case description

```yaml
gesBlock: case
id: empty-list-nothing
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: []\nbody: row {\n  slot slot: nothing\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 4, "column": 14}}}
```

---

## Test: an empty List that nothing names

### Case description

```yaml
gesBlock: case
id: empty-list-unused
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nbody: row {\n  fill slot: #x\n  row\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a tag by default

A Tag the document leaves out holds its default.

### Case description

```yaml
gesBlock: case
id: tag-default
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  other: :Tag(#a, #b)\n  kind: :Tag(#a, #b) default #b\n  name: :Tag max 8 name in names when kind (#b) optional\n}\nschema :Name as { name: :Tag max 8 key }\n"], "root": "S", "bind": false, "document": ":Schema(:S)\nnames: [[name: #x]]\nother: #a\nname: #y\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 4, "column": 7}}}
```

---

## Test: a written tag in place of the default

### Case description

```yaml
gesBlock: case
id: tag-written
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  other: :Tag(#a, #b)\n  kind: :Tag(#a, #b) default #b\n  name: :Tag max 8 name in names when kind (#b) optional\n}\nschema :Name as { name: :Tag max 8 key }\n"], "root": "S", "bind": false, "document": ":Schema(:S)\nnames: [[name: #x]]\nother: #a\nname: #y\nkind: #a\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a tag by default from a sibling field

A default that names a sibling holds what the sibling holds.

### Case description

```yaml
gesBlock: case
id: tag-default-sibling
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  other: :Kind\n  kind: :Kind default other\n  name: :Tag max 8 name in names when kind (#b) optional\n}\nschema :Name as { name: :Tag max 8 key }\ntags :Kind as (#a, #b)\n"], "root": "S", "bind": false, "document": ":Schema(:S)\nnames: [[name: #x]]\nname: #y\nother: #b\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 7}}}
```

---

## Test: an optional tag the document leaves out

Without a tag the clause does not apply.

### Case description

```yaml
gesBlock: case
id: tag-absent
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  other: :Tag(#a, #b)\n  kind: :Tag(#a, #b) optional\n  name: :Tag max 8 name in names when kind (#b) optional\n}\nschema :Name as { name: :Tag max 8 key }\n"], "root": "S", "bind": false, "document": ":Schema(:S)\nnames: [[name: #x]]\nother: #a\nname: #y\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a tag written after the name

The Tag is read wherever the record writes it.

### Case description

```yaml
gesBlock: case
id: tag-order
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  other: :Tag(#a, #b)\n  kind: :Tag(#a, #b) \n  name: :Tag max 8 name in names when kind (#b) optional\n}\nschema :Name as { name: :Tag max 8 key }\n"], "root": "S", "bind": false, "document": ":Schema(:S)\nnames: [[name: #x]]\nname: #y\nother: #a\nkind: #b\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 7}}}
```

---

## Test: type at a name

`type at` takes the type of the named entry.

### Case description

```yaml
gesBlock: case
id: type-at
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#slot, #fill)\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  value: type at slot optional\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #size, type: :Number], [name: #title, type: :Text]]\nbody: [kind: #slot, slot: #title, value: 'a']\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: type at a name left out

Left out under `or first`, the name is the first, whose type the value takes.

### Case description

```yaml
gesBlock: case
id: type-at-first
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#slot, #fill)\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  value: type at slot optional\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #size, type: :Number], [name: #title, type: :Text]]\nbody: [value: 4, kind: #slot]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a value that does not fit the type of the first name

### Case description

```yaml
gesBlock: case
id: type-at-first-wrong
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#slot, #fill)\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  value: type at slot optional\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #size, type: :Number], [name: #title, type: :Text]]\nbody: [kind: #slot, value: 'a']\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 3, "column": 28}}}
```

---

## Test: type at a name where the clause does not apply

Such a name selects no type.

### Case description

```yaml
gesBlock: case
id: type-at-plain
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#slot, #fill)\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  value: type at slot optional\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #size, type: :Number], [name: #title, type: :Text]]\nbody: [kind: #fill, slot: #title, value: 'a']\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.missingAnchor", "line": 3, "column": 42}}}
```

---

## Test: type at a name left out where the clause does not apply

### Case description

```yaml
gesBlock: case
id: type-at-plain-absent
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#slot, #fill)\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  value: type at slot optional\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #size, type: :Number], [name: #title, type: :Text]]\nbody: [kind: #fill, value: 'a']\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.missingAnchor", "line": 3, "column": 28}}}
```

---

## Test: type at the first name of an empty List

The missing name is the error, not the value that takes its type.

### Case description

```yaml
gesBlock: case
id: type-at-empty
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#slot, #fill)\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  value: type at slot optional\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nbody: [kind: #slot, value: 'a']\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.missingAnchor", "line": 2, "column": 7}}}
```

---

## Test: an undeclared name chooses no alternative

The first alternative fits by type, so its undeclared name is an error; the second is not tried.

### Case description

```yaml
gesBlock: case
id: union-unknown
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  items: :List(:Strict | :Loose) max 8\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Strict as { kind: :Tag(#a, #b), slot: :Tag max 8 name in slots or first when kind (#a) optional, size: :Number optional }\nschema :Loose as { kind: :Tag(#a, #b), slot: :Tag max 32 optional, size: :Number | :Text optional }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #x]]\nitems: [[kind: #b, slot: #y], [kind: #a, slot: #y]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 48}}}
```

---

## Test: a missing first name chooses no alternative

### Case description

```yaml
gesBlock: case
id: union-first
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  items: :List(:Strict | :Loose) max 8\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Strict as { kind: :Tag(#a, #b), slot: :Tag max 8 name in slots or first when kind (#a) optional, size: :Number optional }\nschema :Loose as { kind: :Tag(#a, #b), slot: :Tag max 32 optional, size: :Number | :Text optional }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: []\nitems: [[kind: #b], [kind: #a]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 3, "column": 21}}}
```

---

## Test: an alternative that fails by type

A value of another type still leads to the next alternative, whose name is free; the undeclared name of the first is then no error.

### Case description

```yaml
gesBlock: case
id: union-plain
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  items: :List(:Strict | :Loose) max 8\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Strict as { kind: :Tag(#a, #b), slot: :Tag max 8 name in slots or first when kind (#a) optional, size: :Number optional }\nschema :Loose as { kind: :Tag(#a, #b), slot: :Tag max 32 optional, size: :Number | :Text optional }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #x]]\nitems: [[kind: #a, slot: #y, size: 'big'], [kind: #a, slot: #longerThanEight]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: an undeclared name without the clauses

Without `or first` and `when` a declared name is part of the choice, as before.

### Case description

```yaml
gesBlock: case
id: union-name-in
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  items: :List(:Strict | :Loose) max 8\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Strict as { kind: :Tag(#a, #b), slot: :Tag max 8 name in slots optional, size: :Number optional }\nschema :Loose as { kind: :Tag(#a, #b), slot: :Tag max 32 optional, size: :Number | :Text optional }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #x]]\nitems: [[kind: #a, slot: #y]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: an undeclared name inside nested unions

The first such error is reported once the outermost union has chosen.

### Case description

```yaml
gesBlock: case
id: union-nested
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  item: many: :List(:Strict | :Text) max 4 | one: :Strict\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Strict as { slot: :Tag max 8 name in slots or first optional, inner: :Boolean | :Strict2 optional }\nschema :Strict2 as { slot: :Tag max 8 name in slots or first }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #x]]\nitem: [[inner: [slot: #y], slot: #x], 'a', [slot: #z]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    errors:
      - {"code": "document.unknownName", "line": 3, "column": 23, "endLine": 3, "endColumn": 25}
      - {"code": "document.unknownName", "line": 3, "column": 51, "endLine": 3, "endColumn": 53}
```

---

## Test: an error of type after an undeclared name in a union

An error that decides the choice comes first.

### Case description

```yaml
gesBlock: case
id: union-nested-type
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  item: many: :List(:Strict | :Text) max 4 | one: :Strict\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Strict as { slot: :Tag max 8 name in slots or first optional, inner: :Boolean | :Strict2 optional }\nschema :Strict2 as { slot: :Tag max 8 name in slots or first }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #x]]\nitem: [[slot: #y], 4]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    error: {"code": "document.fieldType", "line": 3, "column": 20}
    errors:
      - {"code": "document.unknownName", "line": 3, "column": 15, "endLine": 3, "endColumn": 17}
      - {"code": "document.fieldType", "line": 3, "column": 20, "endLine": 3, "endColumn": 21}
```

---

## Test: a bare word before a block

A bare word takes the first alternative in source order that reads one, whether the clause applies or the List declares the word.

### Case description

```yaml
gesBlock: case
id: union-word
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  kind: :Tag(#a, #b)\n  item: name: :Tag max 8 name in slots when kind (#a) | row: :Row\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Row as { kind: :Tag(#row, #col) block word }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #x]]\nkind: #a\nitem: row\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 4, "column": 7}}}
```

---

## Test: a bare word before a block where the clause does not apply

### Case description

```yaml
gesBlock: case
id: union-word-plain
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  kind: :Tag(#a, #b)\n  item: name: :Tag max 8 name in slots when kind (#a) | row: :Row\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Row as { kind: :Tag(#row, #col) block word }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #x]]\nkind: #b\nitem: row\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unquotedText", "line": 4, "column": 7}}}
```

---

## Test: a bare word after a block

### Case description

```yaml
gesBlock: case
id: union-word-block
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8\n  kind: :Tag(#a, #b)\n  item: row: :Row | name: :Tag max 8 name in slots when kind (#a)\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Row as { kind: :Tag(#row, #col) block word }\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nslots: [[name: #x]]\nkind: #b\nitem: row\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: the first name inside an entry of the List

An entry without `follows` means the first entry, itself included.

### Case description

```yaml
gesBlock: case
id: own-list
schemaApi: {"sources": ["schema :View as { vars: :List(:Var) max 8 }\nschema :Var as {\n  name: :Text max 8 key\n  follows: :Text max 8 name in vars or first optional\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nvars: [[name: 'a'], [name: 'b', follows: 'c'], [name: 'c']]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: an undeclared name inside an entry of the List

### Case description

```yaml
gesBlock: case
id: own-list-unknown
schemaApi: {"sources": ["schema :View as { vars: :List(:Var) max 8 }\nschema :Var as {\n  name: :Text max 8 key\n  follows: :Text max 8 name in vars or first optional\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nvars: [[name: 'a'], [name: 'b', follows: 'd']]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 2, "column": 42}}}
```

---

## Test: names in a List

Each element is checked by the tag of the record that declares the field.

### Case description

```yaml
gesBlock: case
id: list-elements
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  uses: :List(:Text max 8 name in names when kind (#b)) max 4\n}\nschema :Name as { name: :Text max 8 key }\n"], "root": "S", "bind": false, "document": ":Schema(:S)\nnames: [[name: 'a']]\nkind: #b\nuses: ['a', 'b']\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 4, "column": 13}}}
```

---

## Test: a `when` without such a field

### Case description

```yaml
gesBlock: case
id: when-unknown
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when mode (#a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 5, "column": 37, "source": "schema0.gess"}}
```

---

## Test: a `when` of an open Tag

Only a closed Tag tells which tags there are.

### Case description

```yaml
gesBlock: case
id: when-open
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when open (#a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 5, "column": 37, "source": "schema0.gess"}}
```

---

## Test: a `when` of a field that is no Tag

### Case description

```yaml
gesBlock: case
id: when-boolean
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Boolean\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when kind (#a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 5, "column": 37, "source": "schema0.gess"}}
```

---

## Test: a `when` of a union

### Case description

```yaml
gesBlock: case
id: when-union
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b) | :Boolean\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when kind (#a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 5, "column": 37, "source": "schema0.gess"}}
```

---

## Test: a tag the field cannot hold

### Case description

```yaml
gesBlock: case
id: when-tag
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when kind (#a, #c)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 5, "column": 47, "source": "schema0.gess"}}
```

---

## Test: a tag listed twice

### Case description

```yaml
gesBlock: case
id: when-twice
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names or first when kind (#a, #b, #a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 5, "column": 60, "source": "schema0.gess"}}
```

---

## Test: `or first` with a default

A dependent field takes no default; the first name is no value of the field.

### Case description

```yaml
gesBlock: case
id: first-default
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names or first default \"a\"\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidDefault", "line": 5, "column": 41, "source": "schema0.gess"}}
```

---

## Test: `or first` without the List

The List is looked up whether or not the clause applies.

### Case description

```yaml
gesBlock: case
id: first-no-list
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in others or first when kind (#a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 5, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `or first` of a field that is no keyed List

### Case description

```yaml
gesBlock: case
id: first-no-key
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in kind or first\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoot", "line": 5, "column": 26, "source": "schema0.gess"}}
```

---

## Test: a `when` without its tags

### Case description

```yaml
gesBlock: case
id: syntax-parentheses
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when kind\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 5, "column": 41, "source": "schema0.gess"}}
```

---

## Test: a `when` with empty parentheses

### Case description

```yaml
gesBlock: case
id: syntax-empty
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when kind ()\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 5, "column": 43, "source": "schema0.gess"}}
```

---

## Test: a `when` with a name in place of a tag

### Case description

```yaml
gesBlock: case
id: syntax-tag
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when kind (a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 5, "column": 43, "source": "schema0.gess"}}
```

---

## Test: a word other than `first` after `or`

### Case description

```yaml
gesBlock: case
id: syntax-second
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names or second\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 5, "column": 32, "source": "schema0.gess"}}
```

---

## Test: `or first` after `when`

`or first` stands before `when`.

### Case description

```yaml
gesBlock: case
id: syntax-order
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when kind (#a) or first\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 5, "column": 47, "source": "schema0.gess"}}
```

---

## Test: a `when` after the marker

### Case description

```yaml
gesBlock: case
id: syntax-marker
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names optional when kind (#a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 5, "column": 41, "source": "schema0.gess"}}
```

---

## Test: `or first` after another anchor

The clauses follow only `name in f`.

### Case description

```yaml
gesBlock: case
id: syntax-other-anchor
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names\n  y: :Text argument of x or first\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 6, "column": 26, "source": "schema0.gess"}}
```

---

## Test: a line break inside `or first`

A clause stays on its line.

### Case description

```yaml
gesBlock: case
id: syntax-break-first
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names or\n    first\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 5, "column": 32, "source": "schema0.gess"}}
```

---

## Test: a line break before the parentheses of `when`

### Case description

```yaml
gesBlock: case
id: syntax-break-when
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names when kind\n    (#a)\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 5, "column": 41, "source": "schema0.gess"}}
```

---

## Test: a List of another entry

Before the dot stands a handle field, whose entry declares the List.

### Case description

```yaml
gesBlock: case
id: other-entry
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  open: :Tag max 8 optional\n  x: :Text max 8 name in names.other\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 5, "column": 26, "source": "schema0.gess"}}
```

---

## Test: a `when` of an enclosing record

`when` reads only the own record, never one around it.

### Case description

```yaml
gesBlock: case
id: when-enclosing
schemaApi: {"sources": ["schema :View as { names: :List(:Name) max 4, kind: :Tag(#a), item: :Item }\nschema :Item as { x: :Text max 8 name in names when kind (#a) }\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 2, "column": 53, "source": "schema0.gess"}}
```

---

## Test: a `when` of a named type

The error stands at the use.

### Case description

```yaml
gesBlock: case
id: when-named-type
schemaApi: {"sources": ["type :Use as :Text max 8 name in names when kind (#c)\nschema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  x: :Use\n}\nschema :Name as { name: :Text max 8 key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 5, "column": 6, "source": "schema0.gess"}}
```

---

## Test: a projection that leaves the Tag out

A projection takes the Tag its fields read.

### Case description

```yaml
gesBlock: case
id: when-projection
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  x: :Text max 8 name in names when kind (#a)\n}\nschema :Name as { name: :Text max 8 key }\nprojection :P of :S as { names, x }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 4, "column": 37, "source": "schema0.gess"}}
```

---

## Test: a projection that takes the Tag

### Case description

```yaml
gesBlock: case
id: when-projection-taken
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  kind: :Tag(#a, #b)\n  x: :Text max 8 name in names when kind (#a)\n}\nschema :Name as { name: :Text max 8 key }\nprojection :P of :S as { names, kind, x }\n"], "root": "P", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema P\nfield names List(Name) max 4\nfield kind Tag(#a #b)\nfield x Text max 8 name in names when kind (#a)\nschema Name\nfield name Text max 8 key\n", "hash": "8bc0f55640360dea"}
```

---

## Test: names in the entries of a store

Each entry is checked against its own List only.

### Case description

```yaml
gesBlock: case
id: store
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [slots: [[name: #body]], body: slot slot: #body]\nplace: [slots: [[name: #extra]], body: slot slot: #body]\nempty: [body: row { slot }]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 51}, "fieldPath": "body.slot"}, {"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 21}, "fieldPath": "body.children[].slot"}]}}
```

---

## Test: names under when keep their explicit form in blocks

A name is printed as `#body`, which reads back wherever the clause applies and where it does not; a value left out stays out.

### Case description

```yaml
gesBlock: case
id: print-blocks
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "readDocument": {"text": ":Schema(:View)\nslots: [[name: #body], [name: #aside]]\nbody: row {\n  slot slot: body\n  slot\n  fill slot: #title\n}\n", "expected": ["View"], "print": {"blocks": true}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Map", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}, {"key": "slot", "value": {"type": ":Tag", "value": "body"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "fill"}}, {"key": "slot", "value": {"type": ":Tag", "value": "title"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "body"}}]}, {"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "aside"}}]}]}}]}, "printed": ":Schema(:View)\nbody: row {\n  slot slot: #body\n  slot\n  fill slot: #title\n}\nslots: [[name: #body], [name: #aside]]\n"}}
```

---

## Test: names under when keep their explicit form in Maps

### Case description

```yaml
gesBlock: case
id: print-records
schemaApi: {"sources": ["schema :View as {\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Slot as { name: :Tag max 32 key, type: :Type optional }\nschema :Node as {\n  kind: :Tag(#row, #slot, #fill) block word\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n  children: :List(:Node) max 16 depth 8 optional block body\n}\n"], "readDocument": {"text": ":Schema(:View)\nslots: [[name: #body], [name: #aside]]\nbody: row {\n  slot slot: body\n  slot\n  fill slot: #title\n}\n", "expected": ["View"], "print": true}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Map", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}, {"key": "slot", "value": {"type": ":Tag", "value": "body"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "fill"}}, {"key": "slot", "value": {"type": ":Tag", "value": "title"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "body"}}]}, {"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "aside"}}]}]}}]}, "printed": ":Schema(:View)\nbody: [\n  children: [[kind: #slot, slot: #body], [kind: #slot], [kind: #fill, slot: #title]]\n  kind: #row\n]\nslots: [[name: #body], [name: #aside]]\n"}}
```

---

## Test: names under when keep their explicit form in stores

The printed store reads back, and a name under `or first` alone stays bare.

### Case description

```yaml
gesBlock: case
id: store-print
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  slots: :List(:Slot) max 8\n  kind: :Tag(#slot, #fill)\n  when: :Tag max 8 name in slots when kind (#slot) optional\n  first: :Tag max 8 name in slots or first\n}\nschema :Slot as { name: :Tag max 8 key }\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [slots: [[name: #body], [name: #extra]], kind: #fill, when: #body, first: extra]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}], "print": true}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "card", "handle": "@View:card", "origin": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}, "value": {"type": ":View", "entries": [{"key": "first", "value": {"type": ":Tag", "value": "extra"}}, {"key": "kind", "value": {"type": ":Tag", "value": "fill"}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "body"}}]}, {"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "extra"}}]}]}}, {"key": "when", "value": {"type": ":Tag", "value": "body"}}]}}], "printed": ":Store(@View)\ncard: [first: extra, kind: #fill, slots: [[name: #body], [name: #extra]], when: #body]\n"}}
```

---

## Test: a value that names nothing

The check belongs to documents: a value is encoded as its Tag, whatever the List declares.

### Case description

```yaml
gesBlock: case
id: wire
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 2\n  kind: :Tag(#a, #b)\n  x: :Tag max 8 name in names or first when kind (#a) optional\n}\nschema :Name as { name: :Tag max 8 key }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "a"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "x", "value": {"type": ":Tag", "value": "q"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "1871"}}
```
