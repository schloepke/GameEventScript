---
formatVersion: 1
suiteId: api.schema-restricted-handles
title: GES schema handles restricted by their entry
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas, documents, handles]
---

# GES schema handles restricted by their entry

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies [`@X in :P`](../../../specs/Schemas.md#restricted-handles): the schema check, the canonical form and hash, and the [last step of reading a store](../../../specs/Documents.md#reading-a-store), which tests the rule of the filtered projection on the entry each handle names. *Since: 0.7.0.*

---

## Test: the canonical form of a restricted handle

The projection follows the type by its name, then `when` with its tags in written order. The rule is not written, so it belongs only to the hash of the projection.

### Case description

```yaml
gesBlock: case
id: canonical
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  one: @View in :Page\n  two: @View in :Page optional\n  three: page: @View in :Small when kind (#b, #a) | other: @Bare optional\n  four: :List(view: @View in :Page | :Number) max 4\n  five: :Map(@Bare → @View in :Page when kind (#a)) max 4\n  six: @View(:Head) in :Page\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield kind Tag(#a #b)\nfield one @View in Page\nfield two @View in Page optional\nfield three @View in Small when kind (#b #a) | @Bare optional\nfield four List(@View in Page | Number) max 4\nfield five Map(@Bare -> @View in Page when kind (#a)) max 4\nfield six @View(Head) in Page\nhandle View\nid Text max 16\nversion none\nhandle Bare\nstateless\nid Text max 16\nversion none\n", "hash": "0d2c02e06ae1517d"}
```

---

## Test: a restricted handle with a version and a view

Both stand before `in`, which restricts only the entry a document names.

### Case description

```yaml
gesBlock: case
id: versioned
schemaApi: {"sources": ["handle @Unit of :Unit with id :Text max 16 versioned by hash(#ges)\nschema :Unit as { name: :Text max 16, size: :Number default 0 }\nprojection :Name of :Unit as { name }\nprojection :Large of :Unit where size > 10\nschema :S as { one: @Unit~ in :Large, two: @Unit(:Name)~ in :Large }\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield one @Unit~ in Large\nfield two @Unit(Name)~ in Large\nhandle Unit\nid Text max 16\nversion hash(#ges)\n", "hash": "9f10b24967d72680"}
```

---

## Test: another rule under the same name

The hash is that of the first case: a schema that names a projection does not write its rule.

### Case description

```yaml
gesBlock: case
id: rule-change
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] < 2\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  one: @View in :Page\n  two: @View in :Page optional\n  three: page: @View in :Small when kind (#b, #a) | other: @Bare optional\n  four: :List(view: @View in :Page | :Number) max 4\n  five: :Map(@Bare → @View in :Page when kind (#a)) max 4\n  six: @View(:Head) in :Page\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield kind Tag(#a #b)\nfield one @View in Page\nfield two @View in Page optional\nfield three @View in Small when kind (#b #a) | @Bare optional\nfield four List(@View in Page | Number) max 4\nfield five Map(@Bare -> @View in Page when kind (#a)) max 4\nfield six @View(Head) in Page\nhandle View\nid Text max 16\nversion none\nhandle Bare\nstateless\nid Text max 16\nversion none\n", "hash": "0d2c02e06ae1517d"}
```

---

## Test: `when` on its own line

Line breaks and comments may precede `when` and stand between its parentheses; `in :P` stays on the line of the type.

### Case description

```yaml
gesBlock: case
id: own-line
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  one: @View in :Page\n  two: @View in :Page optional\n  three: page: @View in :Small\n    // which nodes\n    when kind (\n      #b, #a\n    ) | other: @Bare optional\n  four: :List(view: @View in :Page | :Number) max 4\n  five: :Map(@Bare → @View in :Page when kind (#a)) max 4\n  six: @View(:Head) in :Page\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield kind Tag(#a #b)\nfield one @View in Page\nfield two @View in Page optional\nfield three @View in Small when kind (#b #a) | @Bare optional\nfield four List(@View in Page | Number) max 4\nfield five Map(@Bare -> @View in Page when kind (#a)) max 4\nfield six @View(Head) in Page\nhandle View\nid Text max 16\nversion none\nhandle Bare\nstateless\nid Text max 16\nversion none\n", "hash": "0d2c02e06ae1517d"}
```

---

## Test: a named type with `in`

A named type keeps the projection and the condition, and each schema that uses it gives its own Tag.

### Case description

```yaml
gesBlock: case
id: named-type
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\ntype :Pages as @View in :Page when kind (#a)\nschema :S as { kind: :Tag(#a, #b), page: :Pages optional, pages: :List(:Pages) max 4, inner: :Inner }\nschema :Inner as { kind: :Tag(#a), page: :Pages }\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield kind Tag(#a #b)\nfield page @View in Page when kind (#a) optional\nfield pages List(@View in Page when kind (#a)) max 4\nfield inner Inner\nhandle View\nid Text max 16\nversion none\nschema Inner\nfield kind Tag(#a)\nfield page @View in Page when kind (#a)\n", "hash": "62065628340e0adb"}
```

---

## Test: fields named like the word

A word before `:` at the start of a line is the next field, also `in`.

### Case description

```yaml
gesBlock: case
id: fields
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  view: @View\n  in: :Number\n  within: @View in :Page\n  when: :Number\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield view @View\nfield in Number\nfield within @View in Page\nfield when Number\nhandle View\nid Text max 16\nversion none\n", "hash": "959f3bb902880faf"}
```

---

## Test: a handle type with a root

A filtered projection of a state with a root restricts its handles as well, although no handle reads through it.

### Case description

```yaml
gesBlock: case
id: rooted
schemaApi: {"sources": ["handle @Unit with id :Text max 16\nhandle @Place of :Place attached to @Unit\nschema :Place as { x: :Number }\nprojection :East of :Place where x > 0\nschema :S as { place: @Place in :East }\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield place @Place in East\nhandle Place attached Unit\nhandle Unit\nstateless\nid Text max 16\nversion none\n", "hash": "f6353293e8498f44"}
```

---

## Test: a projection that is not declared

### Case description

```yaml
gesBlock: case
id: unknown
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :Nowhere\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 13, "column": 18, "source": "schema0.gess"}}
```

---

## Test: a schema that is no projection

### Case description

```yaml
gesBlock: case
id: schema
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :View\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 13, "column": 18, "source": "schema0.gess"}}
```

---

## Test: a tag set

### Case description

```yaml
gesBlock: case
id: tag-set
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :Kinds\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 13, "column": 18, "source": "schema0.gess"}}
```

---

## Test: a projection without a rule

It takes fields of the state, but every entry passes it.

### Case description

```yaml
gesBlock: case
id: no-rule
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :Head\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 13, "column": 18, "source": "schema0.gess"}}
```

---

## Test: a filtered projection of another schema

### Case description

```yaml
gesBlock: case
id: another-schema
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :Other\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 13, "column": 18, "source": "schema0.gess"}}
```

---

## Test: a handle type without a state

### Case description

```yaml
gesBlock: case
id: stateless
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @Bare in :Page\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 13, "column": 18, "source": "schema0.gess"}}
```

---

## Test: a `when` whose field is not declared

### Case description

```yaml
gesBlock: case
id: when-unknown
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :Page when nothing (#a)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 13, "column": 29, "source": "schema0.gess"}}
```

---

## Test: a `when` of an open Tag

### Case description

```yaml
gesBlock: case
id: when-open
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  pages: :List(@View in :Page when free (#a)) max 4\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 13, "column": 36, "source": "schema0.gess"}}
```

---

## Test: a tag the Tag cannot hold

### Case description

```yaml
gesBlock: case
id: when-tag
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :Page when kind (#a, #c)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 13, "column": 39, "source": "schema0.gess"}}
```

---

## Test: a tag listed twice

### Case description

```yaml
gesBlock: case
id: when-twice
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :Page when kind (#a, #a)\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAnchor", "line": 13, "column": 39, "source": "schema0.gess"}}
```

---

## Test: a handle type beside its restricted form

The type name alone tells alternatives apart, so a union holds each handle type once, restricted or not.

### Case description

```yaml
gesBlock: case
id: union
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in :Page | all: @View\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 13, "column": 31, "source": "schema0.gess"}}
```

---

## Test: a Map key

### Case description

```yaml
gesBlock: case
id: map-key
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  pages: :Map(@View in :Page → :Number) max 4\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidProjection", "line": 13, "column": 24, "source": "schema0.gess"}}
```

---

## Test: a projection without its colon

### Case description

```yaml
gesBlock: case
id: no-colon
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View in Page\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 13, "column": 18, "source": "schema0.gess"}}
```

---

## Test: `when` before `in`

### Case description

```yaml
gesBlock: case
id: no-space
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: @View when kind (#a) in :Page\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 13, "column": 15, "source": "schema0.gess"}}
```

---

## Test: a type value

`:Type of @View` names the type, whose entries no rule restricts.

### Case description

```yaml
gesBlock: case
id: type-of
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nschema :S as {\n  kind: :Tag(#a, #b)\n  free: :Tag max 8 optional\n  page: :Type of @View in :Page\n}\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 13, "column": 24, "source": "schema0.gess"}}
```

---

## Test: a party value

A connection gives a party value, no document.

### Case description

```yaml
gesBlock: case
id: party
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Bare with id :Text max 16\ntags :Kinds as (#a, #b)\nschema :View as { slots: :List(:Slot) max 8 default [], size: :Number default 0, open: :Boolean optional, body: :S optional }\nschema :Slot as { name: :Tag max 8 key, optional: :Boolean default false }\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\nprojection :Small of :Page as { slots }\nprojection :Head of :View as { size }\nprojection :Other of :Slot as { name } where optional\nwire schema :S as { a: :Boolean }\nnetwork :Net as { party viewer: @View in :Page\n  client sends :S reliable }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 11, "column": 33, "source": "schema0.gess"}}
```

---

## Test: each place of a restricted handle

A route, a target, an effect, a list and a bare handle among children name entries that fail the rule. The error stands at the `@`, and the second position is the entry the handle names.

### Case description

```yaml
gesBlock: case
id: example
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nhome: [\n  body: row {\n    @card, @notice, @display\n    list view: @card, children: [@notice]\n    row open: @card\n    row open: @notice\n    row navigate: @card\n    row navigate: @notice, passing: [[name: #tone, value: \"x\"]]\n  }\n]\n"}, {"root": "routes", "path": "routes.gesd", "text": ":Store(@Route)\ncard: [path: \"card\", view: @card]\nnotice: [path: \"notice\", view: @notice]\nhome: [path: \"\", view: @home]\n"}], "stores": [{"types": ["View", "Route"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}, {"name": "routes", "path": "routes.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 5}, "fieldPath": "body.children[]", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 12}, "fieldPath": "body.children[]", "other": {"root": "components", "path": "Components.gesd", "line": 6, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 16}, "fieldPath": "body.children[].view", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 34}, "fieldPath": "body.children[].children[]", "other": {"root": "components", "path": "Components.gesd", "line": 6, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 6, "column": 15}, "fieldPath": "body.children[].open", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 7, "column": 15}, "fieldPath": "body.children[].open", "other": {"root": "components", "path": "Components.gesd", "line": 6, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 8, "column": 19}, "fieldPath": "body.children[].navigate", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "routes", "path": "routes.gesd", "line": 2, "column": 28}, "fieldPath": "view", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: handles that pass

A view needs its slots filled, not restricted: `view view: @card` fills the required one. Values are those of plain handles.

### Case description

```yaml
gesBlock: case
id: fits
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nhome: [body: row { @display, list view: @notice, arguments: [[name: #tone, value: \"x\"]], view view: @card { @display } }]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "card", "handle": "@View:card", "origin": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}, {"key": "slot", "value": {"type": ":Tag", "value": "body"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "body"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "false"}}]}, {"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "aside"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}]}}, {"id": "display", "handle": "@View:display", "origin": {"root": "components", "path": "Components.gesd", "line": 7, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": [{"type": ":Parameter", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "size"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "foot"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}]}}, {"id": "home", "handle": "@View:home", "origin": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@View:display"}, {"type": ":Node", "entries": [{"key": "arguments", "value": {"type": ":List", "items": [{"type": ":Argument", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "tone"}}, {"key": "value", "value": {"type": ":Text", "value": "x"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "list"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:notice"}}]}, {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@View:display"}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "view"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:card"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}, {"id": "notice", "handle": "@View:notice", "origin": {"root": "components", "path": "Components.gesd", "line": 6, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": [{"type": ":Parameter", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "tone"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "false"}}]}]}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}], "sources": [], "indexes": {}}}
```

---

## Test: two sums joined by `and`

Either sum alone fails `:Plain`, which a required slot and a required parameter break.

### Case description

```yaml
gesBlock: case
id: both-rules
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nslot: [slots: [[name: #a, optional: true], [name: #b]], body: row]\nparameter: [parameters: [[name: #a], [name: #b, optional: true]], body: row]\nneither: [parameters: [[name: #a, optional: true]], slots: [[name: #a, optional: true]], body: row]\nhome: [body: row { @slot, @parameter, @neither }]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 20}, "fieldPath": "body.children[]", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 27}, "fieldPath": "body.children[]", "other": {"root": "content", "path": "views.gesd", "line": 3, "column": 1}}]}}
```

---

## Test: `when` reads the record of the field

Only a `#list` names a page; any other node names every view.

### Case description

```yaml
gesBlock: case
id: when
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: list view: @card]\nb: [body: view view: @card { spacer }]\nc: [body: fill view: @card { spacer }]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 22}, "fieldPath": "body.view", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: entries that name each other and themselves

The rule is tested once every entry is read, so a circle is fine and an entry may fail its own rule.

### Case description

```yaml
gesBlock: case
id: circle
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: row { @b }]\nb: [body: row { @a, @b }]\nc: [slots: [[name: #body]], body: row { @c, slot }]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 41}, "fieldPath": "body.children[]", "other": {"root": "content", "path": "views.gesd", "line": 4, "column": 1}}]}}
```

---

## Test: a handle that is absent or no handle

Nothing is tested where the document names no entry.

### Case description

```yaml
gesBlock: case
id: absent
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: list]\nb: [body: list view: nothing, navigate: #back]\nc: [body: row navigate: \"settings\"]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "a", "handle": "@View:a", "origin": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "list"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}, {"id": "b", "handle": "@View:b", "origin": {"root": "content", "path": "views.gesd", "line": 3, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "list"}}, {"key": "navigate", "value": {"type": ":Tag", "value": "back"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}, {"id": "c", "handle": "@View:c", "origin": {"root": "content", "path": "views.gesd", "line": 4, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "row"}}, {"key": "navigate", "value": {"type": ":Text", "value": "settings"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}, {"id": "card", "handle": "@View:card", "origin": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "slot"}}, {"key": "slot", "value": {"type": ":Tag", "value": "body"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": []}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "body"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "false"}}]}, {"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "aside"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}]}}, {"id": "display", "handle": "@View:display", "origin": {"root": "components", "path": "Components.gesd", "line": 7, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": [{"type": ":Parameter", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "size"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}, {"key": "slots", "value": {"type": ":List", "items": [{"type": ":Slot", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "foot"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "true"}}]}]}}]}}, {"id": "notice", "handle": "@View:notice", "origin": {"root": "components", "path": "Components.gesd", "line": 6, "column": 1}, "value": {"type": ":View", "entries": [{"key": "body", "value": {"type": ":Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}, {"key": "parameters", "value": {"type": ":List", "items": [{"type": ":Parameter", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "tone"}}, {"key": "optional", "value": {"type": ":Boolean", "value": "false"}}]}]}}, {"key": "slots", "value": {"type": ":List", "items": []}}]}}], "sources": [], "indexes": {}}}
```

---

## Test: a complete handle without an entry

A complete handle may name an entry that the store lacks, which is not tested; a short one may not.

### Case description

```yaml
gesBlock: case
id: missing
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: row { @View:gone }]\nb: [body: row open: @gone]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "store.unknownReference", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 21}}]}}
```

---

## Test: an entry with an error of its own

It is neither tested nor are its handles; the other errors are reported beside it.

### Case description

```yaml
gesBlock: case
id: failed-entry
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nbroken: [slots: [[name: #body, required: true]], body: row { @card }]\na: [body: row { @broken, @card }]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.unknownField", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 32}, "fieldPath": "slots[].required"}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 62}, "fieldPath": "body.children[]", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 26}, "fieldPath": "body.children[]", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a bare handle in the slot of another view

It stands for the first slot, as any child without a name does, and passes the rule of its place too.

### Case description

```yaml
gesBlock: case
id: default-slot
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: view view: @card { @card }]\nb: [body: view view: @card { fill slot: #body, @card }]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 30}, "fieldPath": "body.children[]", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 48}, "fieldPath": "body.children[]", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.duplicateArgument", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 48}, "fieldPath": "body.children[]", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: two rules about one handle

Errors at one position follow the fields of their record.

### Case description

```yaml
gesBlock: case
id: order
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: list view: @both]\nboth: [parameters: [[name: #p]], slots: [[name: #s]], body: row]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 22}, "fieldPath": "body.view", "other": {"root": "content", "path": "views.gesd", "line": 3, "column": 1}}, {"code": "document.missingArgument", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 22}, "fieldPath": "body.arguments", "other": {"root": "content", "path": "views.gesd", "line": 3, "column": 1}}]}}
```

---

## Test: complete handles, Maps and forms

Every spelling of a record and a handle is tested alike.

### Case description

```yaml
gesBlock: case
id: complete
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\na: [body: [kind: #row, children: [@View:card, [kind: #row, open: @card]]]]\nb: [body: :Record(\"Node\", [kind: #list, view: @View:card])]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 35}, "fieldPath": "body.children[]", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 2, "column": 66}, "fieldPath": "body.children[].open", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 47}, "fieldPath": "body.view", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a state document against stores

A document read alone is tested against the stores given, its own type's included.

### Case description

```yaml
gesBlock: case
id: state
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nhome: [body: row]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}], "state": {"type": "Route", "text": ":Schema(:Route)\npath: \"card\"\nview: @card\n"}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "", "path": "", "line": 3, "column": 7}, "fieldPath": "view", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a state document that passes

### Case description

```yaml
gesBlock: case
id: state-fits
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nhome: [body: row]\n"}], "stores": [{"types": ["View"], "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}], "state": {"type": "Route", "text": ":Schema(:Route)\npath: \"home\"\nview: @home\n"}}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"state": {"type": ":Route", "entries": [{"key": "path", "value": {"type": ":Text", "value": "home"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:home"}}]}}}
```

---

## Test: entries of a store that was read before

A later read tests the handles against the store it is given, whose entries keep their places.

### Case description

```yaml
gesBlock: case
id: given-store
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nhome: [body: row]\n"}, {"root": "routes", "path": "routes.gesd", "text": ":Store(@Route)\ncard: [path: \"card\", view: @card]\n"}], "stores": [{"type": "View", "roots": [{"name": "components", "path": "Components.gesd"}, {"name": "content", "path": "views.gesd"}]}, {"type": "Route", "roots": [{"name": "routes", "path": "routes.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "routes", "path": "routes.gesd", "line": 2, "column": 28}, "fieldPath": "view", "other": {"root": "components", "path": "Components.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a type whose store is not read

A complete handle of it is not tested.

### Case description

```yaml
gesBlock: case
id: no-store
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "store": {"files": [{"root": "components", "path": "Components.gesd", "text": ":Store(@View)\ncard: [\n  slots: [[name: #body], [name: #aside, optional: true]]\n  body: row { slot slot: #body }\n]\nnotice: [parameters: [[name: #tone]], body: row]\ndisplay: [parameters: [[name: #size, optional: true]], slots: [[name: #foot, optional: true]], body: row]\n"}, {"root": "content", "path": "views.gesd", "text": ":Store(@View)\nhome: [body: row]\n"}, {"root": "routes", "path": "routes.gesd", "text": ":Store(@Route)\ncard: [path: \"card\", view: @View:card]\n"}], "stores": [{"type": "Route", "roots": [{"name": "routes", "path": "routes.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "card", "handle": "@Route:card", "origin": {"root": "routes", "path": "routes.gesd", "line": 2, "column": 1}, "value": {"type": ":Route", "entries": [{"key": "path", "value": {"type": ":Text", "value": "card"}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:card"}}]}}], "sources": [], "indexes": {}}}
```

---

## Test: a failing rule never chooses an alternative

`:Strict` takes the first value by its type, and `:Loose` would take it too, but the rule only reports its error. The second value has a field only `:Loose` declares.

### Case description

```yaml
gesBlock: case
id: alternative
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as { size: :Number default 0, limit: :Number optional, big: :Boolean computed by size > 10, pick: :Strict | :Loose optional, views: :Map(@View → @View in :Tight | :Number) max 4 optional, named: :List(:Bigs) max 4 optional }\nschema :Strict as { view: @View in :Big }\nschema :Loose as { view: @View, note: :Text max 8 optional }\nprojection :Big of :View where big\nprojection :Sized of :Big as { size, limit }\nprojection :Tight of :Sized where (limit default 100) < 50\ntype :Bigs as @View in :Big\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\nsmall: [size: 5]\na: [pick: [view: @small]]\nb: [pick: [view: @small, note: \"x\"]]\nc: [size: 20, pick: [view: @c]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 18}, "fieldPath": "pick.view", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: the rules of every source

`:Tight` selects from `:Big` through `:Sized`, so an entry passes both rules. They read defaults and computed fields.

### Case description

```yaml
gesBlock: case
id: chain
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as { size: :Number default 0, limit: :Number optional, big: :Boolean computed by size > 10, pick: :Strict | :Loose optional, views: :Map(@View → @View in :Tight | :Number) max 4 optional, named: :List(:Bigs) max 4 optional }\nschema :Strict as { view: @View in :Big }\nschema :Loose as { view: @View, note: :Text max 8 optional }\nprojection :Big of :View where big\nprojection :Sized of :Big as { size, limit }\nprojection :Tight of :Sized where (limit default 100) < 50\ntype :Bigs as @View in :Big\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\nsmall: [limit: 1]\nopen: [size: 20]\nboth: [size: 20, limit: 10]\na: [views: [@small: @small, @open: @open, @both: @both, @a: 7]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 21}, "fieldPath": "views[].value", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 5, "column": 36}, "fieldPath": "views[].value", "other": {"root": "content", "path": "views.gesd", "line": 3, "column": 1}}]}}
```

---

## Test: a named type and a List

### Case description

```yaml
gesBlock: case
id: named
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as { size: :Number default 0, limit: :Number optional, big: :Boolean computed by size > 10, pick: :Strict | :Loose optional, views: :Map(@View → @View in :Tight | :Number) max 4 optional, named: :List(:Bigs) max 4 optional }\nschema :Strict as { view: @View in :Big }\nschema :Loose as { view: @View, note: :Text max 8 optional }\nprojection :Big of :View where big\nprojection :Sized of :Big as { size, limit }\nprojection :Tight of :Sized where (limit default 100) < 50\ntype :Bigs as @View in :Big\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\nsmall: [size: 1]\nbig: [size: 11]\na: [named: [@big, @small, @big]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 4, "column": 19}, "fieldPath": "named[]", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a value for a field of another record

A `type at` value takes the type of the field it names, with its projection. `when` would read the record that declares that field, which the document does not hold there, so the rule is not tested.

### Case description

```yaml
gesBlock: case
id: type-at
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as { size: :Number default 0, node: :Node optional, sets: :List(:Set) max 4 default [] }\nschema :Node as { kind: :Tag(#a, #b), target: @View in :Big, other: @View in :Big when kind (#a) }\nschema :Set as { kind: :Tag(#a, #b) default #a, source: :Type, path: :Text max 32 path in source, value: type at path }\nprojection :Big of :View where size > 10\n"], "store": {"files": [{"root": "content", "path": "views.gesd", "text": ":Store(@View)\nsmall: [size: 5]\na: [sets: [[source: :Node, path: target, value: @small], [source: :Node, path: other, value: @small]]]\n"}], "stores": [{"type": "View", "roots": [{"name": "content", "path": "views.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "views.gesd", "line": 3, "column": 49}, "fieldPath": "sets[].value", "other": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: a document checked alone

A document checked against its schema knows no other entry.

### Case description

```yaml
gesBlock: case
id: document
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nhandle @Route of :Route with id :Text max 16\nschema :View as {\n  parameters: :List(:Parameter) max 8 default []\n  slots: :List(:Slot) max 8 default []\n  body: :Node\n}\nschema :Parameter as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Slot as { name: :Tag max 32 key, optional: :Boolean default false }\nschema :Argument as { name: :Tag max 32, value: :Text max 64 }\nschema :Node as {\n  kind: :Tag(#view, #fill, #slot, #row, #list, #spacer) block word\n  view: @View in :Page when kind (#list) optional\n  arguments: :List(:Argument) max 8 covering view.parameters by name unless optional optional\n  slot: :Tag max 32 name in slots or first when kind (#slot) optional\n  open: @View in :Plain optional\n  navigate: view: @View in :Page | path: :Text max 32 | back: :Tag(#back) optional\n  passing: :List(:Argument) max 8 covering navigate.parameters by name unless optional optional\n  children: :List(view: @View in :Plain | node: :Node) max 64 depth 8\n    covering view.slots by kind (#fill: slot) or first unless optional when kind (#view)\n    optional\n    block body\n}\nschema :Route as { path: :Text max 32 key, view: @View in :Page }\n// Needs no slot filled.\nprojection :Page of :View as { slots } where slots[:sum s => 0 when s.optional, otherwise 1] = 0\n// Needs neither a slot nor an argument.\nprojection :Plain of :View as { slots, parameters } where\n  slots[:sum s => 0 when s.optional, otherwise 1] = 0 and\n  parameters[:sum p => 0 when p.optional, otherwise 1] = 0\n"], "root": "Route", "bind": false, "document": ":Schema(:Route)\npath: \"card\"\nview: @View:card\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Route\nfield path Text max 32 key\nfield view @View in Page\nhandle View\nid Text max 16\nversion none\n", "hash": "9b8e55c664c45348", "document": {"ok": true}}
```

---

## Test: the encoding and description of a restricted handle

The bytes are those of the next case, whose handles are plain; a writer tests no rule.

### Case description

```yaml
gesBlock: case
id: wire
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as { size: :Number default 0 }\nprojection :Big of :View where size > 10\nwire schema :S as { kind: :Tag(#a, #b), view: @View in :Big when kind (#a), more: :List(@View in :Big) max 3 }\n"], "root": "S", "describe": true, "encode": {"type": ":S", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "a"}}, {"key": "more", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@View:b"}]}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:a"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield kind Tag(#a #b)\nfield view @View in Big when kind (#a)\nfield more List(@View in Big) max 3\nhandle View\nid Text max 16\nversion none\n", "hash": "9b34b0e3bf9fb7e9", "description": {"name": "S", "kind": "Schema", "wireGroup": "default", "fields": [{"name": "kind", "alternatives": [{"kind": "Tag", "tags": ["a", "b"]}]}, {"name": "view", "alternatives": [{"kind": "Handle", "within": "Big"}]}, {"name": "more", "alternatives": [{"kind": "List", "max": 3, "element": [{"kind": "Handle", "within": "Big"}]}]}]}, "bindingHash": "0212c0dc307c3921", "maxByteCount": 68, "encoded": {"bytes": "4258410c"}}
```

---

## Test: the same schema with plain handles

### Case description

```yaml
gesBlock: case
id: wire-plain
schemaApi: {"sources": ["handle @View of :View with id :Text max 16\nschema :View as { size: :Number default 0 }\nprojection :Big of :View where size > 10\nwire schema :S as { kind: :Tag(#a, #b), view: @View, more: :List(@View) max 3 }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "a"}}, {"key": "more", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@View:b"}]}}, {"key": "view", "value": {"type": ":Handle", "value": "@View:a"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield kind Tag(#a #b)\nfield view @View\nfield more List(@View) max 3\nhandle View\nid Text max 16\nversion none\n", "hash": "bf874f25f96d4ea2", "bindingHash": "a6ad60b5dd633436", "maxByteCount": 68, "encoded": {"bytes": "4258410c"}}
```
