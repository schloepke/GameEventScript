---
formatVersion: 1
suiteId: api.schema-entry-names
title: GES schema names in other entries
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas, documents, handles]
---

# GES schema names in other entries

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies `name in h.l` and `covering h.l by …` of [dependent fields](../../../specs/Schemas.md#names-in-another-entry): the schema check, the canonical form and hash, and the [last step of reading a store](../../../specs/Documents.md#reading-a-store), which compares the names a document gives with the entries its handles name. *Since: 0.7.0.*

---

## Test: the canonical form of both clauses

The List follows the handle field after a dot; the clauses follow in their order, and pairs and tags stand in written order without marks.

### Case description

```yaml
gesBlock: case
id: canonical
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "root": "View", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema View\nfield parameters List(Parameter) max 8 default []\nfield slots List(Slot) max 8 default []\nfield body Node\nschema Parameter\nfield name Tag max 32 key\nfield optional Boolean default false\nschema Slot\nfield name Tag max 32 key\nfield optional Boolean default false\nschema Node\nfield kind Tag(#view #fill #slot #row #column #spacer #text)\nfield view @View optional\nfield arguments List(Argument) max 8 covering view.parameters by name unless optional optional\nfield number Tag max 32 name in view.parameters optional\nfield slot Tag max 32 name in slots or first when kind (#slot) optional\nfield text Text max 64 optional\nfield children List(@View | Node) max 64 depth 8 covering view.slots by kind (#fill slot) or first unless optional when kind (#view) optional\nhandle View\nid Text max 16\nversion none\nschema Argument\nfield name Tag max 32\nfield value Text max 64\n", "hash": "99693d2710ed1b30"}
```

---

## Test: the clauses on their own lines

Line breaks and comments may precede `covering`, `or first`, `unless` and `when` and stand between the parentheses; the hash is that of the first case.

### Case description

```yaml
gesBlock: case
id: own-lines
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 \n    covering view.parameters by name\n    unless optional optional\n  number: :Tag max 32 \n    name in view.parameters\n    optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind ( // how a child names its slot\n      #fill: slot\n    )\n    // the default slot\n    or first\n\n    unless optional\n    when kind (\n      #view\n    )\n    optional\n    block body\n}\n"], "root": "View", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema View\nfield parameters List(Parameter) max 8 default []\nfield slots List(Slot) max 8 default []\nfield body Node\nschema Parameter\nfield name Tag max 32 key\nfield optional Boolean default false\nschema Slot\nfield name Tag max 32 key\nfield optional Boolean default false\nschema Node\nfield kind Tag(#view #fill #slot #row #column #spacer #text)\nfield view @View optional\nfield arguments List(Argument) max 8 covering view.parameters by name unless optional optional\nfield number Tag max 32 name in view.parameters optional\nfield slot Tag max 32 name in slots or first when kind (#slot) optional\nfield text Text max 64 optional\nfield children List(@View | Node) max 64 depth 8 covering view.slots by kind (#fill slot) or first unless optional when kind (#view) optional\nhandle View\nid Text max 16\nversion none\nschema Argument\nfield name Tag max 32\nfield value Text max 64\n", "hash": "99693d2710ed1b30"}
```

---

## Test: each form of the clauses

A name on a Text, in a List and in a union, and a covering List by a plain field, with and without the other clauses.

### Case description

```yaml
gesBlock: case
id: canonical-forms
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  one: :Text max 8 name in view.texts optional\n  three: :List(:Tag max 8 name in view.names or first when kind (#b, #a)) max 4\n  four: :Boolean | :Tag name in view.names or first\n  five: :List(:Item) max 4 covering view.texts by label\n  six: :List(:Item | :Number) max 4 covering view.names by kind (#a: name, #c: other) or first\n  seven: :List(:Other | :Item) max 4 covering view.names by other when kind (#a) optional\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield view @View optional\nfield two @View | @Bare optional\nfield bare @Bare optional\nfield word Text max 8 optional\nfield kind Tag(#a #b)\nfield one Text max 8 name in view.texts optional\nfield three List(Tag max 8 name in view.names or first when kind (#b #a)) max 4\nfield four Boolean | Tag name in view.names or first\nfield five List(Item) max 4 covering view.texts by label\nfield six List(Item | Number) max 4 covering view.names by kind (#a name #c other) or first\nfield seven List(Other | Item) max 4 covering view.names by other when kind (#a) optional\nhandle View\nid Text max 16\nversion none\nhandle Bare\nstateless\nid Text max 16\nversion none\nschema Item\nfield kind Tag(#a #b #c)\nfield name Tag max 8 optional\nfield other Tag max 8\nfield label Text max 8\nfield free Tag max 8\nschema Other\nfield other Tag max 8\n", "hash": "43837d29559cf48a"}
```

---

## Test: named types with the clauses

A named type keeps its clauses, and each schema that uses it gives its own handle.

### Case description

```yaml
gesBlock: case
id: named-types
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\ntype :Uses as :Tag max 8 name in view.names or first\ntype :Covers as :List(:Other) max 4 covering view.names by other unless optional\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  one: :Uses optional\n  inner: :Inner\n  many: :Covers optional\n}\nschema :Inner as { view: @View, use: :Uses }\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield view @View optional\nfield two @View | @Bare optional\nfield bare @Bare optional\nfield word Text max 8 optional\nfield kind Tag(#a #b)\nfield one Tag max 8 name in view.names or first optional\nfield inner Inner\nfield many List(Other) max 4 covering view.names by other unless optional optional\nhandle View\nid Text max 16\nversion none\nhandle Bare\nstateless\nid Text max 16\nversion none\nschema Inner\nfield view @View\nfield use Tag max 8 name in view.names or first\nschema Other\nfield other Tag max 8\n", "hash": "d40a7063c1a5918d"}
```

---

## Test: a handle field of an enclosing record

The handle is looked up from the own record outward, as every anchor is; `when` reads the own record.

### Case description

```yaml
gesBlock: case
id: enclosing-handle
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  inner: :Inner optional\n}\nschema :Inner as { name: :Tag max 8 name in view.names, rest: :List(:Other) max 4 covering view.names by other\n}\n"], "bind": false, "root": "S"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield view @View optional\nfield two @View | @Bare optional\nfield bare @Bare optional\nfield word Text max 8 optional\nfield kind Tag(#a #b)\nfield inner Inner optional\nhandle View\nid Text max 16\nversion none\nhandle Bare\nstateless\nid Text max 16\nversion none\nschema Inner\nfield name Tag max 8 name in view.names\nfield rest List(Other) max 4 covering view.names by other\nschema Other\nfield other Tag max 8\n", "hash": "46da594df389fac3"}
```

---

## Test: a handle field that is not declared

### Case description

```yaml
gesBlock: case
id: no-handle-field
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in target.names optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 14, "column": 28, "source": "schema0.gess"}}
```

---

## Test: a List that the state does not declare

### Case description

```yaml
gesBlock: case
id: no-list-field
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in view.named optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 14, "column": 33, "source": "schema0.gess"}}
```

---

## Test: a field that is no handle

### Case description

```yaml
gesBlock: case
id: no-handle
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in word.names optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 28, "source": "schema0.gess"}}
```

---

## Test: a field of two handle types

### Case description

```yaml
gesBlock: case
id: two-handles
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in two.names optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 28, "source": "schema0.gess"}}
```

---

## Test: a handle type without a state

### Case description

```yaml
gesBlock: case
id: no-state
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in bare.names optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 28, "source": "schema0.gess"}}
```

---

## Test: a List without keys

### Case description

```yaml
gesBlock: case
id: no-keyed-list
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in view.plain optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoot", "line": 14, "column": 33, "source": "schema0.gess"}}
```

---

## Test: a field of the state that is no List

### Case description

```yaml
gesBlock: case
id: no-list
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.body by other optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoot", "line": 14, "column": 43, "source": "schema0.gess"}}
```

---

## Test: a type taken from such a name

The name selects no type, so `type at` it is an error.

### Case description

```yaml
gesBlock: case
id: type-at
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in view.names\n  value: type at name\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 15, "column": 18, "source": "schema0.gess"}}
```

---

## Test: a field that no element has

### Case description

```yaml
gesBlock: case
id: covering-no-field
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names by label\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 14, "column": 52, "source": "schema0.gess"}}
```

---

## Test: a field that only some elements have

Without `or first` each element names an entry.

### Case description

```yaml
gesBlock: case
id: covering-some-field
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other | :Item) max 4 covering view.names by free\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 60, "source": "schema0.gess"}}
```

---

## Test: an element that is no schema

### Case description

```yaml
gesBlock: case
id: covering-no-schema
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other | :Number) max 4 covering view.names by other\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 62, "source": "schema0.gess"}}
```

---

## Test: a List without a schema

With `or first` an element may name nothing, but some element must be able to.

### Case description

```yaml
gesBlock: case
id: covering-only-values
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Number) max 4 covering view.names by other or first\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 53, "source": "schema0.gess"}}
```

---

## Test: a field of another kind than the key

A `:Text` field names no Tag.

### Case description

```yaml
gesBlock: case
id: covering-kind
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Item) max 4 covering view.names by label\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 51, "source": "schema0.gess"}}
```

---

## Test: a field that may be absent

Without `or first` a missing name would mean nothing.

### Case description

```yaml
gesBlock: case
id: covering-optional
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Item) max 4 covering view.names by name\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 51, "source": "schema0.gess"}}
```

---

## Test: a field under a tag that may be absent

### Case description

```yaml
gesBlock: case
id: covering-optional-tag
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Item) max 4 covering view.names by kind (#a: name)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 61, "source": "schema0.gess"}}
```

---

## Test: a Tag that is open

### Case description

```yaml
gesBlock: case
id: covering-open-tag
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Item) max 4 covering view.names by free (#a: other)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 51, "source": "schema0.gess"}}
```

---

## Test: a tag the Tag cannot hold

### Case description

```yaml
gesBlock: case
id: covering-no-tag
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Item) max 4 covering view.names by kind (#a: other, #d: other)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 68, "source": "schema0.gess"}}
```

---

## Test: a tag listed twice

### Case description

```yaml
gesBlock: case
id: covering-twice
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Item) max 4 covering view.names by kind (#a: other, #a: free)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 68, "source": "schema0.gess"}}
```

---

## Test: a field under a tag that is not declared

### Case description

```yaml
gesBlock: case
id: covering-tag-field
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Item) max 4 covering view.names by kind (#a: others)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 14, "column": 61, "source": "schema0.gess"}}
```

---

## Test: a Boolean the entries do not declare

### Case description

```yaml
gesBlock: case
id: unless-no-field
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names by other unless missing\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 14, "column": 65, "source": "schema0.gess"}}
```

---

## Test: a field that is no Boolean

### Case description

```yaml
gesBlock: case
id: unless-no-boolean
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names by other unless count\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 65, "source": "schema0.gess"}}
```

---

## Test: a `when` of a covering List

The Tag must be a closed one of the own record.

### Case description

```yaml
gesBlock: case
id: when-enclosing
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names by other when word (#a)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 14, "column": 63, "source": "schema0.gess"}}
```

---

## Test: a List behind two dots

A name follows no further than one handle.

### Case description

```yaml
gesBlock: case
id: syntax-deeper
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in view.names.name optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 14, "column": 38, "source": "schema0.gess"}}
```

---

## Test: a space before the dot

The dot follows the handle field directly.

### Case description

```yaml
gesBlock: case
id: syntax-space
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in view .names optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 14, "column": 33, "source": "schema0.gess"}}
```

---

## Test: a covering List of another entry without `by`

### Case description

```yaml
gesBlock: case
id: syntax-no-by
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 14, "column": 49, "source": "schema0.gess"}}
```

---

## Test: a line break before `by`

`by` belongs to the clause before it.

### Case description

```yaml
gesBlock: case
id: syntax-break-by
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names\n    by other\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 14, "column": 48, "source": "schema0.gess"}}
```

---

## Test: `by` after a List that covers a handler

### Case description

```yaml
gesBlock: case
id: syntax-by-own
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view by other\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 14, "column": 43, "source": "schema0.gess"}}
```

---

## Test: `unless` before `or first`

### Case description

```yaml
gesBlock: case
id: syntax-order
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names by other unless optional or first\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 14, "column": 74, "source": "schema0.gess"}}
```

---

## Test: a tag without its field

### Case description

```yaml
gesBlock: case
id: syntax-no-pair
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names by kind (#a)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 14, "column": 60, "source": "schema0.gess"}}
```

---

## Test: `unless` after a name

### Case description

```yaml
gesBlock: case
id: syntax-unless-name
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  name: :Tag max 8 name in view.names unless optional\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 14, "column": 39, "source": "schema0.gess"}}
```

---

## Test: fields named like the clauses

A line that starts with `unless` or `by` before `:` is the next field.

### Case description

```yaml
gesBlock: case
id: field-names
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\nschema :View as { names: :List(:Name) max 8 optional, texts: :List(:Label) max 8 default [], plain: :List(:Text) max 8 optional, body: :S optional }\nschema :Name as { name: :Tag max 8 key, optional: :Boolean default false, count: :Number optional }\nschema :Label as { label: :Text max 8 key }\nschema :Item as { kind: :Tag(#a, #b, #c), name: :Tag max 8 optional, other: :Tag max 8, label: :Text max 8, free: :Tag max 8 }\nschema :Other as { other: :Tag max 8 }\nschema :S as {\n  view: @View optional\n  two: @View | @Bare optional\n  bare: @Bare optional\n  word: :Text max 8 optional\n  kind: :Tag(#a, #b)\n  rest: :List(:Other) max 4 covering view.names by other\n  unless: :Boolean\n  by: :Number\n  more: :List(:Other) max 4 covering view.names by other\n    unless optional\n}\n"], "bind": false, "root": "S"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield view @View optional\nfield two @View | @Bare optional\nfield bare @Bare optional\nfield word Text max 8 optional\nfield kind Tag(#a #b)\nfield rest List(Other) max 4 covering view.names by other\nfield unless Boolean\nfield by Number\nfield more List(Other) max 4 covering view.names by other unless optional\nhandle View\nid Text max 16\nversion none\nhandle Bare\nstateless\nid Text max 16\nversion none\nschema Other\nfield other Tag max 8\n", "hash": "bfa50696d55dc5af"}
```

---

## Test: every error at its position

Each misfit of an entry is reported: an unknown and a repeated name at its value, a missing one at the handle that asks for it, and the second position is the entry the handle names.

### Case description

```yaml
gesBlock: case
id: example
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\nnoticeBar: [\n  parameters: [[name: #tone]]\n  slots: [[name: #body], [name: #actions, optional: true]]\n  body: row { slot slot: #body, slot slot: #actions }\n]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nassignments: [\n  body: view view: @card, arguments: [[name: #titel, value: \"assignments.title\"]] {\n    fill slot: #asid { text text: \"assignments.levels\" }\n    row { fill slot: #aside { spacer } }\n  }\n]\nbars: [\n  body: column {\n    view view: @noticeBar { fill slot: #actions { spacer } }\n    view view: @card { spacer, fill slot: #body { spacer } }\n  }\n]\nplace: [\n  body: column { slot slot: #extra }\n]\n"}], "stores": [{"type": "View", "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 46}, "fieldPath": "body.arguments[].name", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 16}, "fieldPath": "body.children[].slot", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 22}, "fieldPath": "body.children[].children[].slot"}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 10, "column": 16}, "fieldPath": "body.children[].arguments", "other": {"root": "components", "path": "Components.gesd", "line": 7, "column": 1}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 10, "column": 16}, "fieldPath": "body.children[].children", "other": {"root": "components", "path": "Components.gesd", "line": 7, "column": 1}}, {"code": "document.duplicateArgument", "location": {"root": "content", "path": "views.gesd", "line": 11, "column": 43}, "fieldPath": "body.children[].children[].slot", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 15, "column": 29}, "fieldPath": "body.children[].slot"}]}}
```

---

## Test: the same errors in one file

Neither the files nor the order of the entries matter.

### Case description

```yaml
gesBlock: case
id: example-one-file
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\nassignments: [\n  body: view view: @card, arguments: [[name: #titel, value: \"assignments.title\"]] {\n    fill slot: #asid { text text: \"assignments.levels\" }\n    row { fill slot: #aside { spacer } }\n  }\n]\nbars: [\n  body: column {\n    view view: @noticeBar { fill slot: #actions { spacer } }\n    view view: @card { spacer, fill slot: #body { spacer } }\n  }\n]\nplace: [\n  body: column { slot slot: #extra }\n]\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\nnoticeBar: [\n  parameters: [[name: #tone]]\n  slots: [[name: #body], [name: #actions, optional: true]]\n  body: row { slot slot: #body, slot slot: #actions }\n]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 46}, "fieldPath": "body.arguments[].name", "other": {"root": "content", "path": "views.gesd", "line": 17, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 16}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 17, "column": 1}}, {"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 22}, "fieldPath": "body.children[].children[].slot"}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 10, "column": 16}, "fieldPath": "body.children[].arguments", "other": {"root": "content", "path": "views.gesd", "line": 22, "column": 1}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 10, "column": 16}, "fieldPath": "body.children[].children", "other": {"root": "content", "path": "views.gesd", "line": 22, "column": 1}}, {"code": "document.duplicateArgument", "location": {"root": "content", "path": "views.gesd", "line": 11, "column": 43}, "fieldPath": "body.children[].children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 17, "column": 1}}, {"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 15, "column": 29}, "fieldPath": "body.children[].slot"}]}}
```

---

## Test: names that fit

Loose children stand for the first slot together, an optional name may be left out, and a view without names needs none.

### Case description

```yaml
gesBlock: case
id: valid
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\nnoticeBar: [\n  parameters: [[name: #tone]]\n  slots: [[name: #body], [name: #actions, optional: true]]\n  body: row { slot slot: #body, slot slot: #actions }\n]\nhome: [\n  body: column {\n    view view: @card, arguments: [[name: #overline, value: \"a\"]] {\n      spacer\n      row { spacer }\n      fill slot: #aside { text text: \"b\" }\n    }\n    view view: @noticeBar, arguments: [[name: #tone, value: \"c\"]] { fill { spacer } }\n    view view: @empty\n    row arguments: [] { spacer, fill }\n  }\n]\nempty: [body: spacer]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}], "print": true}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "card", "handle": "@View:card", "origin": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}, {"key": "slot", "value": {"type": ":Tag", "value": "body"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": [{"type": ":Parameter", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "title"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}, {"type": ":Parameter", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "overline"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}, {"type": ":Parameter", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "caption"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "body"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "false"}}]}, {"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "heading"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}, {"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "aside"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}]}}, {"id": "empty", "handle": "@View:empty", "origin": {"root": "content", "path": "views.gesd", "line": 24, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}, {"id": "home", "handle": "@View:home", "origin": {"root": "content", "path": "views.gesd", "line": 12, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "arguments", "value": {"type": ":List", "items": [{"type": ":Argument", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "overline"}}, {"key": "value", "value": {"type": ":Text", "value": "a"}}]}]}}, {"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}, {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}, {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "text"}}, {"key": "text", "value": {"type": ":Text", "value": "b"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "fill"}}, {"key": "slot", "value": {"type": ":Tag", "value": "aside"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "view"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:card"}}]}, {"type": ":Node", "entries": [{"key": "arguments", "value": {"type": ":List", "items": [{"type": ":Argument", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "tone"}}, {"key": "value", "value": {"type": ":Text", "value": "c"}}]}]}}, {"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "fill"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "view"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:noticeBar"}}]}, {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "view"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:empty"}}]}, {"type": ":Node", "entries": [{"key": "arguments", "value": {"type": ":List", "items": []}}, {"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}, {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "fill"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}, {"id": "noticeBar", "handle": "@View:noticeBar", "origin": {"root": "content", "path": "views.gesd", "line": 7, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}, {"key": "slot", "value": {"type": ":Tag", "value": "body"}}]}, {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}, {"key": "slot", "value": {"type": ":Tag", "value": "actions"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": [{"type": ":Parameter", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "tone"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "false"}}]}]}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "body"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "false"}}]}, {"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "actions"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}]}}], "sources": [], "indexes": {}, "printed": ":Store(@View)\ncard: [\n  body: [children: [[kind: #slot, slot: #body]], kind: #column]\n  parameters: [\n    [name: #title, optional: true]\n    [name: #overline, optional: true]\n    [name: #caption, optional: true]\n  ]\n  slots: [\n    [name: #body, optional: false]\n    [name: #heading, optional: true]\n    [name: #aside, optional: true]\n  ]\n]\nempty: [body: [kind: #spacer]]\nhome: [\n  body: [\n    children: [\n      [\n        arguments: [[name: #overline, value: \"a\"]]\n        children: [\n          [kind: #spacer]\n          [children: [[kind: #spacer]], kind: #row]\n          [children: [[kind: #text, text: \"b\"]], kind: #fill, slot: #aside]\n        ]\n        kind: #view\n        view: @View:card\n      ]\n      [\n        arguments: [[name: #tone, value: \"c\"]]\n        children: [[children: [[kind: #spacer]], kind: #fill]]\n        kind: #view\n        view: @View:noticeBar\n      ]\n      [kind: #view, view: @View:empty]\n      [arguments: [], children: [[kind: #spacer], [kind: #fill]], kind: #row]\n    ]\n    kind: #column\n  ]\n]\nnoticeBar: [\n  body: [children: [[kind: #slot, slot: #body], [kind: #slot, slot: #actions]], kind: #row]\n  parameters: [[name: #tone, optional: false]]\n  slots: [[name: #body, optional: false], [name: #actions, optional: true]]\n]\n"}}
```

---

## Test: entries that use each other

The check runs after every entry, so a circle of entries is compared in both directions.

### Case description

```yaml
gesBlock: case
id: circle
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [slots: [[name: #one]], body: view view: @b { fill slot: #two }]\nb: [slots: [[name: #two]], body: view view: @a { fill slot: #two }]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 45}, "fieldPath": "body.children", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 61}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: an entry that uses itself

### Case description

```yaml
gesBlock: case
id: itself
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [parameters: [[name: #x]], body: view view: @a, arguments: [[name: #y, value: \"1\"]]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 48}, "fieldPath": "body.arguments", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 71}, "fieldPath": "body.arguments[].name", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a missing first name

An entry whose List is left out has no first name, so a loose child has nothing to stand for.

### Case description

```yaml
gesBlock: case
id: default-first
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: spacer]\nb: [body: view view: @a { spacer, spacer }]\nc: [body: view view: @a, number: #x]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 27}, "fieldPath": "body.children[]", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 34}, "fieldPath": "body.number", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a List the document leaves out

A List left out counts as empty, also in an explicit record.

### Case description

```yaml
gesBlock: case
id: absent-list
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\nnoticeBar: [\n  parameters: [[name: #tone]]\n  slots: [[name: #body], [name: #actions, optional: true]]\n  body: row { slot slot: #body, slot slot: #actions }\n]\na: [body: view view: @noticeBar]\nb: [body: [kind: #view, view: @noticeBar, arguments: nothing, children: nothing]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 22}, "fieldPath": "body.arguments", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 22}, "fieldPath": "body.children", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 8, "column": 31}, "fieldPath": "body.arguments", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 8, "column": 31}, "fieldPath": "body.children", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: names without a handle

Without its handle a name is document.missingAnchor, and an element that names nothing is fine.

### Case description

```yaml
gesBlock: case
id: absent-handle
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: view arguments: [[name: #x, value: \"1\"]] { spacer, fill, fill slot: #y }]\nb: [body: row number: #z]\nc: [body: view { spacer }]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 35}, "fieldPath": "body.arguments[].name"}, {"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 79}, "fieldPath": "body.children[].slot"}, {"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 23}, "fieldPath": "body.number"}]}}
```

---

## Test: blocks, Maps and records

The positions of names in a block, in a Map and in an explicit record.

### Case description

```yaml
gesBlock: case
id: spellings
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\na: [body: [kind: #view, view: @card, children: [[kind: #fill, slot: #x], :Record(\"Node\", [kind: #fill, slot: #body]), fill slot: #body, @card, spacer]]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 69}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.duplicateArgument", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 130}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.duplicateArgument", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 137}, "fieldPath": "body.children[]", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a handle among the children

A handle names no slot, so it stands for the first one.

### Case description

```yaml
gesBlock: case
id: loose-handle
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\na: [body: view view: @card { fill slot: #heading, @card }]\nb: [body: view view: @card { fill slot: #body, @card }]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.duplicateArgument", "location": {"root": "content", "path": "views.gesd", "line": 8, "column": 48}, "fieldPath": "body.children[]", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: an entry with an error of its own

An entry that fails its own check is neither compared nor compared with; the others are.

### Case description

```yaml
gesBlock: case
id: entry-with-error
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\nbroken: [slots: [[name: #one]], body: view view: @card { fill slot: #x }, extra: 1]\nuses: [body: view view: @broken]\nother: [body: view view: @card { fill slot: #x, spacer }]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 50}, "fieldPath": "body.children", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 69}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.unknownField", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 75}, "fieldPath": "extra"}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 9, "column": 45}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a complete handle without an entry

A complete handle may name a missing entry, which is not compared; a short reference may not.

### Case description

```yaml
gesBlock: case
id: missing-entry
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: view view: @View:gone { fill slot: #x }]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "a", "handle": "@View:a", "origin": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "fill"}}, {"key": "slot", "value": {"type": ":Tag", "value": "x"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "view"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:gone"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}], "sources": [], "indexes": {}}}
```

---

## Test: a broken reference beside a name that does not fit

The last step also runs when some entries failed.

### Case description

```yaml
gesBlock: case
id: reference-error
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\na: [body: view view: @gone]\nb: [body: view view: @card]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "store.unknownReference", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 22}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 8, "column": 22}, "fieldPath": "body.children", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a file that does not read

A reading error stands beside the errors of the later steps in other entries.

### Case description

```yaml
gesBlock: case
id: reading-error
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\nb: [body: view view: @card]\n"}, {"root": "more", "path": "more.gesd", "text": ":Store(@View)\nc: [body: }\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}, {"name": "more", "path": "more.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 22}, "fieldPath": "body.children", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.unclosedBracket", "location": {"root": "more", "path": "more.gesd", "line": 2, "column": 4}}, {"code": "document.invalidLiteral", "location": {"root": "more", "path": "more.gesd", "line": 2, "column": 11}}]}}
```

---

## Test: a name the List of the entry repeats

The List declares a name twice where no value of its own entry looks it up; it counts once.

### Case description

```yaml
gesBlock: case
id: declared-twice
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [parameters: [[name: #x], [name: #x], [name: #y]], body: spacer]\nb: [body: view view: @a, arguments: [[name: #x, value: \"1\"]]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 22}, "fieldPath": "body.arguments", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: names of an entry beyond eight

### Case description

```yaml
gesBlock: case
id: many-names
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [slots: [[name: #s1, optional: true], [name: #s2, optional: true], [name: #s3, optional: true], [name: #s4, optional: true], [name: #s5, optional: true], [name: #s6, optional: true], [name: #s7, optional: true], [name: #s8, optional: true]], body: spacer]\nb: [body: view view: @a { fill slot: #x }]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 38}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a pinned handle

A handle with its version names the same entry.

### Case description

```yaml
gesBlock: case
id: pinned
schemaApi: {"sources": ["handle @View of :View with id :Text max 16 versioned by hash(#ges)\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View~ optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [slots: [[name: #x]], body: spacer]\nb: [body: view view: @a~ { fill slot: #y }]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 22}, "fieldPath": "body.children", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 39}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a state document against stores

A document read alone is compared with the stores given, its own type's included.

### Case description

```yaml
gesBlock: case
id: state
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}], "state": {"type": "View", "text": ":Schema(:View)\nbody: view view: @card {\n  fill slot: #asid\n}\n"}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "", "path": "", "line": 2, "column": 18}, "fieldPath": "body.children", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.unknownName", "location": {"root": "", "path": "", "line": 3, "column": 14}, "fieldPath": "body.children[].slot", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a state document that fits

### Case description

```yaml
gesBlock: case
id: state-valid
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\ncard: [\n  parameters: [[name: #title, optional: true], [name: #overline, optional: true], [name: #caption, optional: true]]\n  slots: [[name: #body], [name: #heading, optional: true], [name: #aside, optional: true]]\n  body: column { slot slot: #body }\n]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}], "state": {"type": "View", "text": ":Schema(:View)\nbody: view view: @card { spacer }\n"}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"state": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "view"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:card"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}}
```

---

## Test: names in the entries of another type

A `:Text` names a `:Text` key, a name may come from a default, and an integer names an entry.

### Case description

```yaml
gesBlock: case
id: other-type
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Theme of :Theme with id :Number integer between 0 and 99\nschema :View as { path: :Path }\nschema :Back as { steps: :Number }\nschema :Path as {\n  go: view: @Theme | back: :Tag(#back) optional\n  kind: :Tag(#plain, #themed) default #themed\n  color: :Text max 8 name in go.colors or first when kind (#themed) optional\n  either: :Boolean | :Text max 8 name in go.colors optional\n  shades: :List(:Shade) max 4 covering go.colors by color unless optional when kind (#themed) optional\n}\nschema :Shade as { own: :Text max 8 default 'red', color: :Text max 8 default own }\nschema :Theme as { colors: :List(:Color) max 4 optional }\nschema :Color as { color: :Text max 8 key, optional: :Boolean optional }\n"], "store": {"files": [{"root": "themes", "path": "themes.gesd", "text": ":Store(@Theme)\n1: [colors: [[color: \"red\"], [color: \"blue\", optional: true]]]\n2: [colors: [[color: \"green\"]]]\n3: [:]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [path: [go: @Theme:1, color: \"blue\", shades: [[:]]]]\nb: [path: [go: @Theme:2, color: \"red\", either: \"red\"]]\nc: [path: [go: @Theme:1, shades: [[color: \"blue\"], [color: \"pink\"]]]]\n"}], "stores": [{"type": "Theme", "roots": [{"name": "themes", "path": "themes.gesd"}]}, {"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 16}, "fieldPath": "path.shades", "other": {"root": "themes", "path": "themes.gesd", "line": 3, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 33}, "fieldPath": "path.color", "other": {"root": "themes", "path": "themes.gesd", "line": 3, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 48}, "fieldPath": "path.either", "other": {"root": "themes", "path": "themes.gesd", "line": 3, "column": 1}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 16}, "fieldPath": "path.shades", "other": {"root": "themes", "path": "themes.gesd", "line": 2, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 60}, "fieldPath": "path.shades[].color", "other": {"root": "themes", "path": "themes.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: defaults that do not fit

The first name of a List left out is missing at the record, and a name by default stands at its element.

### Case description

```yaml
gesBlock: case
id: other-type-defaults
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Theme of :Theme with id :Number integer between 0 and 99\nschema :View as { path: :Path }\nschema :Back as { steps: :Number }\nschema :Path as {\n  go: view: @Theme | back: :Tag(#back) optional\n  kind: :Tag(#plain, #themed) default #themed\n  color: :Text max 8 name in go.colors or first when kind (#themed) optional\n  either: :Boolean | :Text max 8 name in go.colors optional\n  shades: :List(:Shade) max 4 covering go.colors by color unless optional when kind (#themed) optional\n}\nschema :Shade as { own: :Text max 8 default 'red', color: :Text max 8 default own }\nschema :Theme as { colors: :List(:Color) max 4 optional }\nschema :Color as { color: :Text max 8 key, optional: :Boolean optional }\n"], "store": {"files": [{"root": "themes", "path": "themes.gesd", "text": ":Store(@Theme)\n1: [colors: [[color: \"red\"], [color: \"blue\", optional: true]]]\n2: [colors: [[color: \"green\"]]]\n3: [:]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [path: [go: @Theme:3, shades: [[:]]]]\nb: [path: [go: @Theme:2, shades: [[:]]]]\nc: [path: [go: @Theme:3, color: nothing]]\n"}], "stores": [{"type": "Theme", "roots": [{"name": "themes", "path": "themes.gesd"}]}, {"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 11}, "fieldPath": "path.color", "other": {"root": "themes", "path": "themes.gesd", "line": 4, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 35}, "fieldPath": "path.shades[].color", "other": {"root": "themes", "path": "themes.gesd", "line": 4, "column": 1}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 16}, "fieldPath": "path.shades", "other": {"root": "themes", "path": "themes.gesd", "line": 3, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 35}, "fieldPath": "path.shades[].color", "other": {"root": "themes", "path": "themes.gesd", "line": 3, "column": 1}}, {"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 33}, "fieldPath": "path.color", "other": {"root": "themes", "path": "themes.gesd", "line": 4, "column": 1}}]}}
```

---

## Test: a value other than a handle

What `#back` opens is known only when the program runs, so nothing is compared, nor where `when` does not apply.

### Case description

```yaml
gesBlock: case
id: no-entry-known
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Theme of :Theme with id :Number integer between 0 and 99\nschema :View as { path: :Path }\nschema :Back as { steps: :Number }\nschema :Path as {\n  go: view: @Theme | back: :Tag(#back) optional\n  kind: :Tag(#plain, #themed) default #themed\n  color: :Text max 8 name in go.colors or first when kind (#themed) optional\n  either: :Boolean | :Text max 8 name in go.colors optional\n  shades: :List(:Shade) max 4 covering go.colors by color unless optional when kind (#themed) optional\n}\nschema :Shade as { own: :Text max 8 default 'red', color: :Text max 8 default own }\nschema :Theme as { colors: :List(:Color) max 4 optional }\nschema :Color as { color: :Text max 8 key, optional: :Boolean optional }\n"], "store": {"files": [{"root": "themes", "path": "themes.gesd", "text": ":Store(@Theme)\n1: [colors: [[color: \"red\"], [color: \"blue\", optional: true]]]\n2: [colors: [[color: \"green\"]]]\n3: [:]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [path: [go: #back, color: \"pink\", either: \"pink\", shades: [[color: \"pink\"]]]]\nb: [path: [go: @Theme:1, kind: #plain, color: \"pink\"]]\nc: [path: [go: @Theme:1, kind: #plain, shades: [[color: \"red\"]]]]\n"}], "stores": [{"type": "Theme", "roots": [{"name": "themes", "path": "themes.gesd"}]}, {"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.missingAnchor", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 57}, "fieldPath": "path.shades[].color"}]}}
```

---

## Test: a name never chooses an alternative

A name that does not fit is an error of its alternative, not of the union.

### Case description

```yaml
gesBlock: case
id: no-choice
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Theme of :Theme with id :Number integer between 0 and 99\nschema :View as { path: :Path }\nschema :Back as { steps: :Number }\nschema :Path as {\n  go: view: @Theme | back: :Tag(#back) optional\n  kind: :Tag(#plain, #themed) default #themed\n  color: :Text max 8 name in go.colors or first when kind (#themed) optional\n  either: :Boolean | :Text max 8 name in go.colors optional\n  shades: :List(:Shade) max 4 covering go.colors by color unless optional when kind (#themed) optional\n}\nschema :Shade as { own: :Text max 8 default 'red', color: :Text max 8 default own }\nschema :Theme as { colors: :List(:Color) max 4 optional }\nschema :Color as { color: :Text max 8 key, optional: :Boolean optional }\n"], "store": {"files": [{"root": "themes", "path": "themes.gesd", "text": ":Store(@Theme)\n1: [colors: [[color: \"red\"], [color: \"blue\", optional: true]]]\n2: [colors: [[color: \"green\"]]]\n3: [:]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [path: [go: @Theme:1, shades: [[:]], either: \"pink\"]]\n"}], "stores": [{"type": "Theme", "roots": [{"name": "themes", "path": "themes.gesd"}]}, {"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownName", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 49}, "fieldPath": "path.either", "other": {"root": "themes", "path": "themes.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a type whose store is not read

Handles of a type without a known store are not compared.

### Case description

```yaml
gesBlock: case
id: no-store
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Theme of :Theme with id :Number integer between 0 and 99\nschema :View as { path: :Path }\nschema :Back as { steps: :Number }\nschema :Path as {\n  go: view: @Theme | back: :Tag(#back) optional\n  kind: :Tag(#plain, #themed) default #themed\n  color: :Text max 8 name in go.colors or first when kind (#themed) optional\n  either: :Boolean | :Text max 8 name in go.colors optional\n  shades: :List(:Shade) max 4 covering go.colors by color unless optional when kind (#themed) optional\n}\nschema :Shade as { own: :Text max 8 default 'red', color: :Text max 8 default own }\nschema :Theme as { colors: :List(:Color) max 4 optional }\nschema :Color as { color: :Text max 8 key, optional: :Boolean optional }\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [path: [go: @Theme:1, color: \"pink\"]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "a", "handle": "@View:a", "origin": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}, "value": {"type": ":View", "entries": [{"key": "path", "value": {"type": ":Path", "entries": [{"key": "color", "value": {"type": ":Text", "value": "pink"}}, {"key": "go", "value": {"type": ":Handle", "value": "@Theme:1"}}, {"key": "kind", "value": {"type": ":Tag", "value": "themed"}}]}}]}}], "sources": [], "indexes": {}}}
```

---

## Test: a document checked alone

A document checked against its schema knows no other entry, so only the rules of its own entry hold.

### Case description

```yaml
gesBlock: case
id: document
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #column, #spacer, #text) block word\n  view: @View optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  number: :Tag max 32 name in view.parameters optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  text: :Text max 64 optional\n  children: :List(view: @View | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\n"], "root": "View", "bind": false, "document": ":Schema(:View)\nbody: view view: @View:card { fill slot: #nope, spacer, spacer }\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema View\nfield parameters List(Parameter) max 8 default []\nfield slots List(Slot) max 8 default []\nfield body Node\nschema Parameter\nfield name Tag max 32 key\nfield optional Boolean default false\nschema Slot\nfield name Tag max 32 key\nfield optional Boolean default false\nschema Node\nfield kind Tag(#view #fill #slot #row #column #spacer #text)\nfield view @View optional\nfield arguments List(Argument) max 8 covering view.parameters by name unless optional optional\nfield number Tag max 32 name in view.parameters optional\nfield slot Tag max 32 name in slots or first when kind (#slot) optional\nfield text Text max 64 optional\nfield children List(@View | Node) max 64 depth 8 covering view.slots by kind (#fill slot) or first unless optional when kind (#view) optional\nhandle View\nid Text max 16\nversion none\nschema Argument\nfield name Tag max 32\nfield value Text max 64\n", "hash": "99693d2710ed1b30", "document": {"ok": true}}
```
