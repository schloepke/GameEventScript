---
formatVersion: 1
suiteId: api.schema-blocks
title: GES schema block markers
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES schema block markers

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the block markers `block word`, `block value` and `block body` of schema sources: reading, the
rules of a block form, head words in unions, their description, and that markers change no canonical form or hash. Its
document and store cases verify that a block, or a lone head word, where a schema with a block form is expected stands
for the record it spells, and the errors of blocks elsewhere.

---

## Test: markers are read and described

A field carries its marker in the description; a field without one has none.

### Case description

```yaml
gesBlock: case
id: blocks-description
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text)\ntype :Kind as :UI_Kind\nschema :UI_Node as {\n  kind: :Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\n"], "root": "UI_Node", "bind": false, "describe": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"description": {"name": "UI_Node", "kind": "Schema", "fields": [{"name": "kind", "alternatives": [{"kind": "Tag", "tags": ["column", "row", "text"]}], "block": "Word"}, {"name": "path", "alternatives": [{"kind": "Text", "max": 32}], "optional": true, "block": "Value"}, {"name": "children", "alternatives": [{"kind": "List", "max": 8, "element": [{"kind": "Reference", "schema": "UI_Node"}], "depth": 4}], "optional": true, "block": "Body"}, {"name": "gap", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}], "optional": true}]}}
```

---

## Test: markers do not change the hash a

The canonical form leaves markers out, like roles.

### Case description

```yaml
gesBlock: case
id: blocks-hash-marked
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text)\ntype :Kind as :UI_Kind\nschema :UI_Node as {\n  kind: :Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\n"], "root": "UI_Node", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema UI_Node\nfield kind Tag(#column #row #text)\nfield path Text max 32 optional\nfield children List(UI_Node) max 8 depth 4 optional\nfield gap Number integer between 0e0 8e0 optional\n", "hash": "805f3ce5199a0a35"}
```

---

## Test: markers do not change the hash b

The same schema without markers has the same canonical form and hash.

### Case description

```yaml
gesBlock: case
id: blocks-hash-plain
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text)\ntype :Kind as :UI_Kind\nschema :UI_Node as {\n  kind: :Kind\n  path: :Text max 32 optional\n  children: :List(:UI_Node) max 8 depth 4 optional\n  gap: :Number integer between 0 and 8 optional\n}\n"], "root": "UI_Node", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema UI_Node\nfield kind Tag(#column #row #text)\nfield path Text max 32 optional\nfield children List(UI_Node) max 8 depth 4 optional\nfield gap Number integer between 0e0 8e0 optional\n", "hash": "805f3ce5199a0a35"}
```

---

## Test: marker words stay names

`block`, `word`, `value` and `body` remain field names; a marker stands after `optional` or `key` and before `default`.

### Case description

```yaml
gesBlock: case
id: blocks-names
schemaApi: {"sources": ["schema :B as {\n  block: :Tag(#a, #b) key block word\n  word: :Number optional\n  value: :Number block value default 1\n  body: :List(:Number) max 3 block body default []\n}\n"], "root": "B", "bind": false, "describe": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"description": {"name": "B", "kind": "Schema", "fields": [{"name": "block", "alternatives": [{"kind": "Tag", "tags": ["a", "b"]}], "key": true, "block": "Word"}, {"name": "word", "alternatives": [{"kind": "Number"}], "optional": true}, {"name": "value", "alternatives": [{"kind": "Number"}], "block": "Value", "default": {"kind": "Number", "value": "1e0"}}, {"name": "body", "alternatives": [{"kind": "List", "max": 3, "element": [{"kind": "Number"}]}], "block": "Body", "default": {"kind": "Empty"}}]}}
```

---

## Test: a positional value needs a head word

`block value` in a schema without `block word` is `schema.invalidBlock` at the marker.

### Case description

```yaml
gesBlock: case
id: blocks-value-without-word
schemaApi: {"sources": ["schema :S as {\n  a: :Number block value\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 2, "column": 14}}
```

---

## Test: a body needs a head word

`block body` in a schema without `block word` is `schema.invalidBlock` at the marker.

### Case description

```yaml
gesBlock: case
id: blocks-body-without-word
schemaApi: {"sources": ["schema :S as {\n  a: :Number\n  b: :List(:Number) max 4 block body\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 3, "column": 27}}
```

---

## Test: one head word

A second `block word` is `schema.invalidBlock` at the later marker.

### Case description

```yaml
gesBlock: case
id: blocks-second-word
schemaApi: {"sources": ["schema :S as {\n  a: :Tag(#x) block word\n  b: :Tag(#y) block word\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 3, "column": 15}}
```

---

## Test: one body

A second `block body` is `schema.invalidBlock` at the later marker.

### Case description

```yaml
gesBlock: case
id: blocks-second-body
schemaApi: {"sources": ["schema :S as {\n  a: :Tag(#x) block word\n  b: :List(:Number) max 2 block body\n  c: :List(:Text max 4) max 2 block body\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 4, "column": 31}}
```

---

## Test: a second value through with

A marker that only composition repeats is `schema.invalidBlock` at the `with`.

### Case description

```yaml
gesBlock: case
id: blocks-second-value-with
schemaApi: {"sources": ["abstract schema :Base as {\n  kind: :Tag(#x) block word\n  v: :Number block value\n}\nschema :S as {\n  w: :Number block value\n  with :Base\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 7, "column": 3}}
```

---

## Test: a head word needs a closed Tag

`block word` on an open `:Tag` is `schema.invalidBlock`.

### Case description

```yaml
gesBlock: case
id: blocks-word-open-tag
schemaApi: {"sources": ["schema :S as {\n  a: :Tag block word\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 2, "column": 11}}
```

---

## Test: a head word needs a closed Tag b

`block word` on `:Tag max n` is `schema.invalidBlock`.

### Case description

```yaml
gesBlock: case
id: blocks-word-tag-max
schemaApi: {"sources": ["schema :S as {\n  a: :Tag max 8 block word\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 2, "column": 17}}
```

---

## Test: a head word is no union

`block word` on a union is `schema.invalidBlock`.

### Case description

```yaml
gesBlock: case
id: blocks-word-union
schemaApi: {"sources": ["schema :S as {\n  a: :Tag(#x) | :Number block word\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 2, "column": 25}}
```

---

## Test: a head word is a Tag

`block word` on a Text is `schema.invalidBlock`.

### Case description

```yaml
gesBlock: case
id: blocks-word-text
schemaApi: {"sources": ["schema :S as {\n  a: :Text max 8 block word\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 2, "column": 18}}
```

---

## Test: literal words are no head words

A tag set holding `#true`, `#false` or `#nothing` cannot give head words.

### Case description

```yaml
gesBlock: case
id: blocks-word-literal
schemaApi: {"sources": ["tags :K as (#row, #nothing)\nschema :S as {\n  a: :K block word\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 3, "column": 9}}
```

---

## Test: a body is a List

`block body` on another type is `schema.invalidBlock`.

### Case description

```yaml
gesBlock: case
id: blocks-body-not-list
schemaApi: {"sources": ["schema :S as {\n  k: :Tag(#x) block word\n  b: :Number block body\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 3, "column": 14}}
```

---

## Test: a body is a single List

`block body` on a union of Lists is `schema.invalidBlock`.

### Case description

```yaml
gesBlock: case
id: blocks-body-union
schemaApi: {"sources": ["schema :S as {\n  k: :Tag(#x) block word\n  b: :List(:Number) max 2 | :Nothing block body\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 3, "column": 38}}
```

---

## Test: a computed field takes no marker

A marker on a computed field is `schema.invalidBlock` at the marker.

### Case description

```yaml
gesBlock: case
id: blocks-computed
schemaApi: {"sources": ["schema :S as {\n  k: :Tag(#x) block word\n  a: :Number\n  b: :Number block value computed by a\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 4, "column": 14}}
```

---

## Test: a marker names a part

`block` followed by another word is `schema.syntax`.

### Case description

```yaml
gesBlock: case
id: blocks-marker-word
schemaApi: {"sources": ["schema :S as {\n  k: :Tag(#x) block head\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 2, "column": 21}}
```

---

## Test: an argument takes no marker

A message argument has no marker slot: `schema.syntax`.

### Case description

```yaml
gesBlock: case
id: blocks-argument
schemaApi: {"sources": ["message Hit(kind: :Tag(#x) block word)\n"], "root": "Hit", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 28}}
```

---

## Test: with lends a block form

`with` copies markers with the fields, also under `all optional`.

### Case description

```yaml
gesBlock: case
id: blocks-with
schemaApi: {"sources": ["abstract schema :Base as {\n  kind: :Tag(#row, #column) block word\n  children: :List(:Number) max 4 block body\n}\nschema :S as {\n  with :Base all optional\n  gap: :Number integer between 0 and 8 block value\n}\n"], "root": "S", "bind": false, "describe": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"description": {"name": "S", "kind": "Schema", "takes": [{"schema": "Base", "allOptional": true}], "fields": [{"name": "kind", "alternatives": [{"kind": "Tag", "tags": ["row", "column"]}], "optional": true, "block": "Word"}, {"name": "children", "alternatives": [{"kind": "List", "max": 4, "element": [{"kind": "Number"}]}], "optional": true, "block": "Body"}, {"name": "gap", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "8e0"}], "block": "Value"}]}}
```

---

## Test: without removes the head word

A schema that takes a body but leaves out the word field is `schema.invalidBlock` at the `with`.

### Case description

```yaml
gesBlock: case
id: blocks-without-word
schemaApi: {"sources": ["abstract schema :Base as {\n  kind: :Tag(#row) block word\n  children: :List(:Number) max 4 block body\n}\nschema :S as {\n  with :Base without (kind)\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidBlock", "line": 6, "column": 3}}
```

---

## Test: a projection has no block form

A projection's fields carry no marker.

### Case description

```yaml
gesBlock: case
id: blocks-projection
schemaApi: {"sources": ["schema :N as {\n  kind: :Tag(#row) block word\n  path: :Text max 8 block value\n}\nprojection :P of :N as { kind, path }\n"], "root": "P", "bind": false, "describe": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"description": {"name": "P", "kind": "Schema", "fields": [{"name": "kind", "alternatives": [{"kind": "Tag", "tags": ["row"]}]}, {"name": "path", "alternatives": [{"kind": "Text", "max": 8}]}]}}
```

---

## Test: two block forms share a head word

A union with two block-form alternatives that share a head word is `schema.invalidUnion` at the later one.

### Case description

```yaml
gesBlock: case
id: blocks-union-overlap
schemaApi: {"sources": ["schema :A as { k: :Tag(#row, #text) block word }\nschema :B as { k: :Tag(#icon, #text) block word }\nschema :S as {\n  n: :A | :B\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 4, "column": 11}}
```

---

## Test: head words in a List element

The rule holds for the element union of a List.

### Case description

```yaml
gesBlock: case
id: blocks-union-overlap-list
schemaApi: {"sources": ["schema :A as { k: :Tag(#row) block word }\nschema :B as { k: :Tag(#row) block word }\nschema :S as {\n  n: :List(a: :A | b: :B) max 4\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 4, "column": 23}}
```

---

## Test: head words through a named union

A named union is flattened where a field uses it, so the error stands at the field's type.

### Case description

```yaml
gesBlock: case
id: blocks-union-overlap-named
schemaApi: {"sources": ["schema :A as { k: :Tag(#row) block word }\nschema :B as { k: :Tag(#row) block word }\ntype :Node as :A | :B\nschema :S as {\n  n: :Node\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 5, "column": 6}}
```

---

## Test: head words lent by with

Head words are those of the composed schema.

### Case description

```yaml
gesBlock: case
id: blocks-union-overlap-with
schemaApi: {"sources": ["abstract schema :Base as { k: :Tag(#row) block word }\nschema :A as { with :Base }\nschema :B as { with :Base }\nschema :S as {\n  n: :A | :B\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 5, "column": 11}}
```

---

## Test: disjoint head words

Block forms with disjoint head words may share a union, also beside alternatives without block form.

### Case description

```yaml
gesBlock: case
id: blocks-union-disjoint
schemaApi: {"sources": ["schema :A as { k: :Tag(#row) block word }\nschema :B as { k: :Tag(#icon) block word }\nschema :C as { k: :Tag(#row) }\nschema :S as {\n  n: :List(a: :A | b: :B | c: :C | t: :Text max 4) max 4\n}\n"], "root": "S", "bind": false, "describe": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"description": {"name": "S", "kind": "Schema", "fields": [{"name": "n", "alternatives": [{"kind": "List", "max": 4, "element": [{"kind": "Reference", "schema": "A"}, {"kind": "Reference", "schema": "B"}, {"kind": "Reference", "schema": "C"}, {"kind": "Text", "max": 4}]}]}]}}
```

---

## Test: a block with a body is a record

A block where a schema with a block form is expected stands for the record it spells; its body fills the body field.

### Case description

```yaml
gesBlock: case
id: blocks-reading-body
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: column {\n  text 'a'\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a block with a label is a record

A labelled value after the head word fills the field it names.

### Case description

```yaml
gesBlock: case
id: blocks-reading-label
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: row gap: 2\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a block with a positional value is a record

A positional value after the head word fills the field marked `block value`.

### Case description

```yaml
gesBlock: case
id: blocks-reading-positional
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: text 'a'\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a later reading error comes before a block's check

Blocks are checked after reading, so a reading error later in the text is reported first.

### Case description

```yaml
gesBlock: case
id: blocks-reading-first
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: row {\n}\nother: [1,\n"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  document:
    error: {"code": "document.unclosedBracket", "line": 4, "column": 8}
    errors:
      - {"code": "document.unknownField", "line": 4, "column": 1, "endLine": 4, "endColumn": 6}
      - {"code": "document.unclosedBracket", "line": 4, "column": 8, "endLine": 4, "endColumn": 9}
```

---

## Test: a brace directly after the head word opens the body

`row{}` is the record of a row with an empty List of children.

### Case description

```yaml
gesBlock: case
id: blocks-reading-adjacent-brace
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"
  readDocument:
    text: ":Schema(:View)\nroot: row{}\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "View"
    value:
      type: ":View"
      entries:
        - key: "root"
          value:
            type: ":Map"
            entries:
              - key: "children"
                value:
                  type: ":List"
                  items: []
              - key: "kind"
                value:
                  type: ":Tag"
                  value: "row"
```

---

## Test: a malformed block reports its own reading error

The token after the parts is the reading error, not the token after the head word.

### Case description

```yaml
gesBlock: case
id: blocks-reading-malformed
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: row gap: 2 extra\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 18}}}
```

---

## Test: a block in a List is a record

A block may stand as a List item of a record written as a Map.

### Case description

```yaml
gesBlock: case
id: blocks-reading-list
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: [kind: #row, children: [text 'a']]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a lone word is a leaf block

A lone head word where a schema with a block form is expected is the record that holds only the head word.

### Case description

```yaml
gesBlock: case
id: blocks-reading-leaf
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"
  readDocument:
    text: ":Schema(:View)\nroot: spacer\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "root", "value": {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}}]}}}
```

---

## Test: the record spelling of a block form passes

A schema with a block form still reads its records written as Maps.

### Case description

```yaml
gesBlock: case
id: blocks-reading-records
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: [kind: #column, children: [[kind: #text, path: 'a'], [kind: #spacer]]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: blocks in a store are records, an entry's value stays a Map

A block inside an entry's Map is a record; an entry's value is a Map literal, so a block there keeps the error at the value.

### Case description

```yaml
gesBlock: case
id: blocks-reading-store
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"
  store:
    files:
      - root: "a"
        path: "nested.gesd"
        text: ":Store(@V)\nmain: [root: row { text 'a' }]\n"
      - root: "b"
        path: "entry.gesd"
        text: ":Store(@V)\nmain: row {\n}\n"
    stores:
      - type: "V"
        roots:
          - name: "a"
            path: "nested.gesd"
          - name: "b"
            path: "entry.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "store.duplicateId", "location": {"root": "b", "path": "entry.gesd", "line": 2, "column": 1}, "other": {"root": "a", "path": "nested.gesd", "line": 2, "column": 1}}, {"code": "document.unexpectedToken", "location": {"root": "b", "path": "entry.gesd", "line": 2, "column": 7}}]}}
```

---

## Test: a view written with blocks

Head words, positional paths, labelled values continued after a comma on the next line, a positional bare name before a body, leaf words in a union with a handle, a complete handle and a Map beside blocks in a body, and paths relative to the enclosing node.

### Case description

```yaml
gesBlock: case
id: blocks-doctrine-view
schemaApi: {"sources": ["schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"], "document": ":Schema(:UI_View)\nsource: @Generator\nstate: [[name: #showAll, type: :Boolean, initial: false], [name: #addBefore, type: :Boolean]]\nbody: column gap: 2,\n  // the role continues the parts after the comma\n  role: #main {\n  text level, size: 12\n  row rows, set: showAll,\n    value: true {\n    text label, at: value\n    spacer\n  }\n  when addBefore {\n    icon level\n  }\n  @UI_View:sampleRow\n  [kind: #badge, path: level]\n  spacer\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: blocks read to the value of their record spelling

The document reads to the same value as the next case, which writes the records as Maps.

### Case description

```yaml
gesBlock: case
id: blocks-view-blocks
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  readDocument:
    text: ":Schema(:UI_View)\nsource: @Generator\nstate: [[name: #addBefore, type: :Boolean]]\nbody: column gap: 2,\n  role: #main {\n  row rows {\n    text label\n    spacer\n  }\n  when addBefore {}\n}\n"
    expected:
      - "UI_View"
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "UI_View"
    value:
      type: ":UI_View"
      entries:
        - key: "body"
          value:
            type: ":Map"
            entries:
              - key: "children"
                value:
                  type: ":List"
                  items:
                    - type: ":UI_Node"
                      entries:
                        - key: "children"
                          value:
                            type: ":List"
                            items:
                              - type: ":UI_Node"
                                entries:
                                  - key: "kind"
                                    value:
                                      type: ":Tag"
                                      value: "text"
                                  - key: "path"
                                    value:
                                      type: ":Text"
                                      value: "label"
                              - type: ":UI_Node"
                                entries:
                                  - key: "kind"
                                    value:
                                      type: ":Tag"
                                      value: "spacer"
                        - key: "kind"
                          value:
                            type: ":Tag"
                            value: "row"
                        - key: "path"
                          value:
                            type: ":Text"
                            value: "rows"
                    - type: ":UI_Node"
                      entries:
                        - key: "children"
                          value:
                            type: ":List"
                            items: []
                        - key: "kind"
                          value:
                            type: ":Tag"
                            value: "when"
                        - key: "path"
                          value:
                            type: ":Text"
                            value: "addBefore"
              - key: "gap"
                value:
                  type: ":Number.int64"
                  value: "2"
              - key: "kind"
                value:
                  type: ":Tag"
                  value: "column"
              - key: "role"
                value:
                  type: ":Tag"
                  value: "main"
        - key: "source"
          value:
            type: ":Type"
            value: "@Generator"
        - key: "state"
          value:
            type: ":List"
            items:
              - type: ":Map"
                entries:
                  - key: "name"
                    value:
                      type: ":Tag"
                      value: "addBefore"
                  - key: "type"
                    value:
                      type: ":Type"
                      value: ":Boolean"
```

---

## Test: the record spelling of the same view

The value the previous case reads to.

### Case description

```yaml
gesBlock: case
id: blocks-view-records
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  readDocument:
    text: ":Schema(:UI_View)\nsource: @Generator\nstate: [[name: #addBefore, type: :Boolean]]\nbody: [kind: #column, gap: 2, role: #main, children: [[kind: #row, path: rows, children: [[kind: #text, path: label], [kind: #spacer]]], [kind: #when, path: addBefore, children: []]]]\n"
    expected:
      - "UI_View"
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "UI_View"
    value:
      type: ":UI_View"
      entries:
        - key: "body"
          value:
            type: ":Map"
            entries:
              - key: "children"
                value:
                  type: ":List"
                  items:
                    - type: ":UI_Node"
                      entries:
                        - key: "children"
                          value:
                            type: ":List"
                            items:
                              - type: ":UI_Node"
                                entries:
                                  - key: "kind"
                                    value:
                                      type: ":Tag"
                                      value: "text"
                                  - key: "path"
                                    value:
                                      type: ":Text"
                                      value: "label"
                              - type: ":UI_Node"
                                entries:
                                  - key: "kind"
                                    value:
                                      type: ":Tag"
                                      value: "spacer"
                        - key: "kind"
                          value:
                            type: ":Tag"
                            value: "row"
                        - key: "path"
                          value:
                            type: ":Text"
                            value: "rows"
                    - type: ":UI_Node"
                      entries:
                        - key: "children"
                          value:
                            type: ":List"
                            items: []
                        - key: "kind"
                          value:
                            type: ":Tag"
                            value: "when"
                        - key: "path"
                          value:
                            type: ":Text"
                            value: "addBefore"
              - key: "gap"
                value:
                  type: ":Number.int64"
                  value: "2"
              - key: "kind"
                value:
                  type: ":Tag"
                  value: "column"
              - key: "role"
                value:
                  type: ":Tag"
                  value: "main"
        - key: "source"
          value:
            type: ":Type"
            value: "@Generator"
        - key: "state"
          value:
            type: ":List"
            items:
              - type: ":Map"
                entries:
                  - key: "name"
                    value:
                      type: ":Tag"
                      value: "addBefore"
                  - key: "type"
                    value:
                      type: ":Type"
                      value: ":Boolean"
```

---

## Test: a block without braces has no body

A leaf leaves the body field absent, where `{}` gives the empty List.

### Case description

```yaml
gesBlock: case
id: blocks-leaf-absent-body
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"
  readDocument:
    text: ":Schema(:View)\nroot: row\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "root", "value": {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}}]}}}
```

---

## Test: a key-only label is true

A label before the body's brace is a key-only label.

### Case description

```yaml
gesBlock: case
id: blocks-key-only-label
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"
  readDocument:
    text: ":Schema(:View)\nroot: row wrap: {\n  spacer\n}\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "View"
    value:
      type: ":View"
      entries:
        - key: "root"
          value:
            type: ":Map"
            entries:
              - key: "children"
                value:
                  type: ":List"
                  items:
                    - type: ":Map"
                      entries:
                        - key: "kind"
                          value:
                            type: ":Tag"
                            value: "spacer"
              - key: "kind"
                value:
                  type: ":Tag"
                  value: "row"
              - key: "wrap"
                value:
                  type: ":Boolean"
                  value: "true"
```

---

## Test: body elements are separated like List items

Commas and line breaks separate elements, which may be blocks, leaf words, Maps and explicit records.

### Case description

```yaml
gesBlock: case
id: blocks-body-mixed
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: column {\n  text 'a', spacer,\n  [kind: #row]\n  :Record(\"UI_Node\", [kind: #text])\n  row { text 'b' }, \n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a line break without a comma ends the parts

The label on the next line is the next root entry.

### Case description

```yaml
gesBlock: case
id: blocks-line-break-ends-parts
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: row gap: 2\n  wrap: true\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownField", "line": 3, "column": 3}}}
```

---

## Test: a second positional value

After the positional value only a comma and a label continue the parts.

### Case description

```yaml
gesBlock: case
id: blocks-second-positional
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: text 'a' spacer\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 16}}}
```

---

## Test: a head word the schema does not declare

The head is no head word of the expected schema.

### Case description

```yaml
gesBlock: case
id: blocks-unknown-head
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: grid {}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 2, "column": 7}}}
```

---

## Test: a lone word the schema does not declare

A lone word where only a schema with a block form is expected names a head word.

### Case description

```yaml
gesBlock: case
id: blocks-unknown-leaf
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: grid\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 2, "column": 7}}}
```

---

## Test: a positional value without a value field

A schema without `block value` takes no positional value.

### Case description

```yaml
gesBlock: case
id: blocks-positional-without-value
schemaApi: {"sources": ["tags :Kind as (#spacer, #rule)\nschema :Leaf as { kind: :Kind block word, size: :Number optional }\nschema :View as { leaf: :Leaf }\n"], "document": ":Schema(:View)\nleaf: rule 2\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.invalidBlock", "line": 2, "column": 12}}}
```

---

## Test: a body without a body field

A schema without `block body` takes no body.

### Case description

```yaml
gesBlock: case
id: blocks-body-without-body
schemaApi: {"sources": ["tags :Kind as (#spacer, #rule)\nschema :Leaf as { kind: :Kind block word, size: :Number optional }\nschema :View as { leaf: :Leaf }\n"], "document": ":Schema(:View)\nleaf: rule size: 2 {}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.invalidBlock", "line": 2, "column": 20}}}
```

---

## Test: a label that repeats the head word's field

The head word gives the word field already.

### Case description

```yaml
gesBlock: case
id: blocks-label-word
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: row kind: #text\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.duplicateKey", "line": 2, "column": 11}}}
```

---

## Test: a label that repeats the positional value's field

The positional value gives the value field already.

### Case description

```yaml
gesBlock: case
id: blocks-label-value
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: text 'a', path: 'b'\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.duplicateKey", "line": 2, "column": 17}}}
```

---

## Test: a label that repeats the body's field

The body gives the body field already; the body is the later of the two.

### Case description

```yaml
gesBlock: case
id: blocks-label-body
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: row children: [] {}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.duplicateKey", "line": 2, "column": 24}}}
```

---

## Test: a repeated label

A label repeated within one block is a reading error at the later label.

### Case description

```yaml
gesBlock: case
id: blocks-label-repeated
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: row gap: 1, gap: 2\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.duplicateKey", "line": 2, "column": 19}}}
```

---

## Test: a label that names no field

The label is reported with the path of the record.

### Case description

```yaml
gesBlock: case
id: blocks-label-unknown
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"
  readDocument:
    text: ":Schema(:View)\nroot: row colour: 1\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"error": {"code": "document.unknownField", "line": 2, "column": 11, "path": "root.colour"}}}
```

---

## Test: a label after a comma that the block took

After a comma a label continues the block's parts, so a field of the enclosing Map becomes a label of the block.

### Case description

```yaml
gesBlock: case
id: blocks-label-taken
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"
  readDocument:
    text: ":Schema(:View)\nslot: [node: text 'a', gap: 2, events: 1]\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"error": {"code": "document.unknownField", "line": 2, "column": 32, "path": "slot.node.events"}}}
```

---

## Test: no block with parts inside a labelled List

Inside a part, at any depth, a word starts no block, so a block with parts in a List that is a labelled value keeps the error reading reported before blocks were read.

### Case description

```yaml
gesBlock: case
id: blocks-part-list-block
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :Item as {\n  kind: :Tag(#item, #rule) block word\n  label: :Text max 16 optional block value\n  children: :List(:Item) max 4 depth 2 optional block body\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  extras: :List(:Item) max 4 optional\n  first: :Item optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :View as { root: :UI_Node }\n"
  readDocument:
    text: ":Schema(:View)\nroot: column extras: [item 'Open'] {\n  text 'x'\n}\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 28}}}
```

---

## Test: no block with a body inside a labelled List

A body inside a part's List is no block either.

### Case description

```yaml
gesBlock: case
id: blocks-part-list-body
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :Item as {\n  kind: :Tag(#item, #rule) block word\n  label: :Text max 16 optional block value\n  children: :List(:Item) max 4 depth 2 optional block body\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  extras: :List(:Item) max 4 optional\n  first: :Item optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :View as { root: :UI_Node }\n"
  readDocument:
    text: ":Schema(:View)\nroot: column extras: [item {}]\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 28}}}
```

---

## Test: no block inside a positional Map

Nor inside a Map that is a positional value.

### Case description

```yaml
gesBlock: case
id: blocks-part-positional-map
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row)\nschema :Item as {\n  kind: :Tag(#item, #rule) block word\n  label: :Text max 16 optional block value\n}\nschema :Holder as { item: :Item }\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  holder: :Holder optional block value\n}\nschema :View as { root: :UI_Node }\n"
  readDocument:
    text: ":Schema(:View)\nroot: column [item: item 'Open']\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 26}}}
```

---

## Test: lone words inside a labelled List

A lone word stays a leaf inside a part's List.

### Case description

```yaml
gesBlock: case
id: blocks-part-list-leaves
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :Item as {\n  kind: :Tag(#item, #rule) block word\n  label: :Text max 16 optional block value\n  children: :List(:Item) max 4 depth 2 optional block body\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  extras: :List(:Item) max 4 optional\n  first: :Item optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :View as { root: :UI_Node }\n"
  readDocument:
    text: ":Schema(:View)\nroot: column extras: [rule, [kind: #item, label: 'Open']], first: rule\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "root", "value": {"type": ":Map", "entries": [{"key": "extras", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "rule"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "item"}}, {"key": "label", "value": {"type": ":Text", "value": "Open"}}]}]}}, {"key": "first", "value": {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "rule"}}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}]}}]}}}
```

---

## Test: a misspelled label after a comma

A label after a comma that neither the block's schema nor the enclosing record declares is a plain unknown field of the block.

### Case description

```yaml
gesBlock: case
id: blocks-label-misspelled
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"
  readDocument:
    text: ":Schema(:View)\nslot: [node: text 'a', gap: 2, evnts: 1]\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"error": {"code": "document.unknownField", "line": 2, "column": 32, "path": "slot.node.evnts"}}}
```

---

## Test: a required field the block leaves out

A missing field is reported at the head word.

### Case description

```yaml
gesBlock: case
id: blocks-missing-field
schemaApi:
  sources:
    - "schema :Labelled as { kind: :Tag(#label) block word, text: :Text max 8 }\nschema :View as { item: :Labelled }\n"
  readDocument:
    text: ":Schema(:View)\nitem: label\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"error": {"code": "document.missingField", "line": 2, "column": 7, "path": "item.text"}}}
```

---

## Test: fields with defaults may be left out

A block leaves out a field with a default; the record takes the default.

### Case description

```yaml
gesBlock: case
id: blocks-defaults
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: row role: #main\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a block where no block form is expected

A schema without a block form keeps the error reading reported for the block's text before blocks were read.

### Case description

```yaml
gesBlock: case
id: blocks-misplaced
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nplain: row {}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 12}}}
```

---

## Test: a block with a label where no block form is expected

The error stands at the token after the head word.

### Case description

```yaml
gesBlock: case
id: blocks-misplaced-label
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nplain: row gap: 1\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 12}}}
```

---

## Test: a block in free Map data

Free data takes no blocks.

### Case description

```yaml
gesBlock: case
id: blocks-misplaced-free-map
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\ndata: [a: row {}]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 15}}}
```

---

## Test: a block in a List of numbers

A List element of another type takes no block.

### Case description

```yaml
gesBlock: case
id: blocks-misplaced-list
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nnumbers: [1, row {}]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 18}}}
```

---

## Test: a misplaced malformed block reports its own reading error

Reading reports the malformed part before any check.

### Case description

```yaml
gesBlock: case
id: blocks-misplaced-malformed
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nplain: row gap: 2 extra\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 19}}}
```

---

## Test: a lone word where no block form is expected

A lone word keeps its bare name's error.

### Case description

```yaml
gesBlock: case
id: blocks-misplaced-leaf
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nname: spacer\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unquotedText", "line": 2, "column": 7}}}
```

---

## Test: no blocks inside an explicit form

The arguments of an explicit form take no bare names and no blocks.

### Case description

```yaml
gesBlock: case
id: blocks-in-record-form
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: :Record(\"UI_Node\", [kind: #row, children: [text 'a']])\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unquotedText", "line": 2, "column": 50}}}
```

---

## Test: literal words are no head words

`true` keeps its literal meaning.

### Case description

```yaml
gesBlock: case
id: blocks-literal-head
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 default 0\n  wrap: :Boolean optional\n  role: :Tag(#title, #main) optional\n}\nschema :Plain as { name: :Text max 8 }\nschema :Slot as { node: :UI_Node, events: :Number optional }\nschema :View as {\n  root: :UI_Node optional\n  plain: :Plain optional\n  data: :Map optional\n  numbers: :List(:Number) max 4 optional\n  slot: :Slot optional\n  name: :Text max 8 optional\n}\n"], "document": ":Schema(:View)\nroot: true\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 7}}}
```

---

## Test: a union of two block forms

The head word chooses the block form.

### Case description

```yaml
gesBlock: case
id: blocks-union-forms
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:Menu_Item) max 8 optional block body\n}\nschema :Menu_Item as {\n  kind: :Tag(#item, #separator) block word\n  label: :Text max 16 optional block value\n  shortcut: :Text max 4 optional\n}\nschema :View as { items: :List(:UI_Node | :Menu_Item) max 8 }\n"], "document": ":Schema(:View)\nitems: [column {\n  item 'Open', shortcut: 'O'\n  separator\n}, row, item 'Quit']\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a head word no block form of a union declares

The head word is reported.

### Case description

```yaml
gesBlock: case
id: blocks-union-forms-unknown
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:Menu_Item) max 8 optional block body\n}\nschema :Menu_Item as {\n  kind: :Tag(#item, #separator) block word\n  label: :Text max 16 optional block value\n  shortcut: :Text max 4 optional\n}\nschema :View as { items: :List(:UI_Node | :Menu_Item) max 8 }\n"], "document": ":Schema(:View)\nitems: [grid {}]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 2, "column": 9}}}
```

---

## Test: the chosen form checks the labels

A label of the other form is no field of the chosen one.

### Case description

```yaml
gesBlock: case
id: blocks-union-forms-label
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:Menu_Item) max 8 optional block body\n}\nschema :Menu_Item as {\n  kind: :Tag(#item, #separator) block word\n  label: :Text max 16 optional block value\n  shortcut: :Text max 4 optional\n}\nschema :View as { items: :List(:UI_Node | :Menu_Item) max 8 }\n"
  readDocument:
    text: ":Schema(:View)\nitems: [row shortcut: 'O']\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"error": {"code": "document.unknownField", "line": 2, "column": 13, "path": "items[].shortcut"}}}
```

---

## Test: a lone word takes the first alternative that reads it

An earlier path alternative reads `label`; only `rule`, which is no path, is a leaf block.

### Case description

```yaml
gesBlock: case
id: blocks-leaf-source-order
schemaApi:
  sources:
    - "schema :Row as { label: :Text max 16, value: :Number }\nschema :N as { kind: :Tag(#label, #rule) block word }\nschema :View as { source: :Type schema, items: :List(path: :Text max 32 path in source | node: :N) max 4 }\n"
  readDocument:
    text: ":Schema(:View)\nsource: :Row\nitems: [label, rule]\n"
    expected:
      - "View"
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "View"
    value:
      type: ":View"
      entries:
        - key: "items"
          value:
            type: ":List"
            items:
              - type: ":Text"
                value: "label"
              - type: ":N"
                entries:
                  - key: "kind"
                    value:
                      type: ":Tag"
                      value: "rule"
        - key: "source"
          value:
            type: ":Type"
            value: ":Row"
```

---

## Test: a body deeper than the List's depth

The depth runs out at the brace of the first List that is one level too deep.

### Case description

```yaml
gesBlock: case
id: blocks-too-deep
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: row {\n  row {\n    row {\n      row {\n        row {\n          spacer\n        }\n      }\n    }\n  }\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.tooDeep", "line": 5, "column": 11}}}
```

---

## Test: a positional path continues the enclosing path

Inside `row rows`, `level` names no field of a row.

### Case description

```yaml
gesBlock: case
id: blocks-relative-path-unknown
schemaApi: {"sources": ["schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"], "document": ":Schema(:UI_View)\nsource: @Generator\nbody: row rows {\n  text level\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownName", "line": 4, "column": 8}}}
```

---

## Test: a dependent field inside a block

`value` takes the type of the variable `set` names.

### Case description

```yaml
gesBlock: case
id: blocks-dependent-value
schemaApi: {"sources": ["schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"], "document": ":Schema(:UI_View)\nsource: @Generator\nstate: [[name: #showAll, type: :Boolean]]\nbody: row set: showAll, value: 3\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 4, "column": 32}}}
```

---

## Test: nested blocks reach the depth limit like Maps

32 nested blocks read.

### Case description

```yaml
gesBlock: case
id: blocks-depth-blocks
schemaApi: {"sources": ["schema :N as { kind: :Tag(#n) block word, children: :List(:N) max 1 depth 40 optional block body }\nschema :View as { root: :N }\n"], "document": ":Schema(:View)\nroot: n {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: one more nested block exceeds the depth limit

33 nested blocks exceed it.

### Case description

```yaml
gesBlock: case
id: blocks-depth-blocks-over
schemaApi: {"sources": ["schema :N as { kind: :Tag(#n) block word, children: :List(:N) max 1 depth 40 optional block body }\nschema :View as { root: :N }\n"], "document": ":Schema(:View)\nroot: n {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn {\nn\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.limitExceeded", "line": 34, "column": 1}}}
```

---

## Test: nested Maps reach the depth limit at the same depth

The Map spelling of 32 nested blocks reads.

### Case description

```yaml
gesBlock: case
id: blocks-depth-maps
schemaApi: {"sources": ["schema :N as { kind: :Tag(#n) block word, children: :List(:N) max 1 depth 40 optional block body }\nschema :View as { root: :N }\n"], "document": ":Schema(:View)\nroot: [kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [n]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: one more nested Map exceeds the depth limit

The Map spelling of 33 nested blocks exceeds it.

### Case description

```yaml
gesBlock: case
id: blocks-depth-maps-over
schemaApi: {"sources": ["schema :N as { kind: :Tag(#n) block word, children: :List(:N) max 1 depth 40 optional block body }\nschema :View as { root: :N }\n"], "document": ":Schema(:View)\nroot: [kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [[kind: #n, children: [n]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.limitExceeded", "line": 2, "column": 711}}}
```

---

## Test: a store of views written with blocks

Labels after the positional path, references in labels and in the body, and leaf words; the entries equal those of the next case, which writes the records as Maps.

### Case description

```yaml
gesBlock: case
id: blocks-store-view
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@UI_View)\nsampleRow: [source: @Generator, body: row rows, template: @main {\n  text label\n}]\nmain: [\n  source: @Generator\n  body: column {\n    @sampleRow\n    spacer\n  }\n]\n"
    stores:
      - type: "UI_View"
        roots:
          - name: "content"
            path: "views.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "main"
        handle: "@UI_View:main"
        origin:
          root: "content"
          path: "views.gesd"
          line: 5
          column: 1
        value:
          type: ":UI_View"
          entries:
            - key: "body"
              value:
                type: ":UI_Node"
                entries:
                  - key: "children"
                    value:
                      type: ":List"
                      items:
                        - type: ":Handle"
                          value: "@UI_View:sampleRow"
                        - type: ":UI_Node"
                          entries:
                            - key: "gap"
                              value:
                                type: ":Number.int64"
                                value: "0"
                            - key: "kind"
                              value:
                                type: ":Tag"
                                value: "spacer"
                  - key: "gap"
                    value:
                      type: ":Number.int64"
                      value: "0"
                  - key: "kind"
                    value:
                      type: ":Tag"
                      value: "column"
            - key: "source"
              value:
                type: ":Type"
                value: "@Generator"
      - id: "sampleRow"
        handle: "@UI_View:sampleRow"
        origin:
          root: "content"
          path: "views.gesd"
          line: 2
          column: 1
        value:
          type: ":UI_View"
          entries:
            - key: "body"
              value:
                type: ":UI_Node"
                entries:
                  - key: "children"
                    value:
                      type: ":List"
                      items:
                        - type: ":UI_Node"
                          entries:
                            - key: "gap"
                              value:
                                type: ":Number.int64"
                                value: "0"
                            - key: "kind"
                              value:
                                type: ":Tag"
                                value: "text"
                            - key: "path"
                              value:
                                type: ":Text"
                                value: "label"
                  - key: "gap"
                    value:
                      type: ":Number.int64"
                      value: "0"
                  - key: "kind"
                    value:
                      type: ":Tag"
                      value: "row"
                  - key: "path"
                    value:
                      type: ":Text"
                      value: "rows"
                  - key: "template"
                    value:
                      type: ":Handle"
                      value: "@UI_View:main"
            - key: "source"
              value:
                type: ":Type"
                value: "@Generator"
    sources: []
    indexes: {}
```

---

## Test: the record spelling of the same store

The entries the previous case reads to, hashes included.

### Case description

```yaml
gesBlock: case
id: blocks-store-view-records
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@UI_View)\nsampleRow: [source: @Generator, body: [kind: #row, path: rows, template: @main, children: [[kind: #text, path: label]]]]\nmain: [\n  source: @Generator\n  body: [kind: #column, children: [@sampleRow, [kind: #spacer]]]\n]\n"
    stores:
      - type: "UI_View"
        roots:
          - name: "content"
            path: "views.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries:
      - id: "main"
        handle: "@UI_View:main"
        origin:
          root: "content"
          path: "views.gesd"
          line: 3
          column: 1
        value:
          type: ":UI_View"
          entries:
            - key: "body"
              value:
                type: ":UI_Node"
                entries:
                  - key: "children"
                    value:
                      type: ":List"
                      items:
                        - type: ":Handle"
                          value: "@UI_View:sampleRow"
                        - type: ":UI_Node"
                          entries:
                            - key: "gap"
                              value:
                                type: ":Number.int64"
                                value: "0"
                            - key: "kind"
                              value:
                                type: ":Tag"
                                value: "spacer"
                  - key: "gap"
                    value:
                      type: ":Number.int64"
                      value: "0"
                  - key: "kind"
                    value:
                      type: ":Tag"
                      value: "column"
            - key: "source"
              value:
                type: ":Type"
                value: "@Generator"
      - id: "sampleRow"
        handle: "@UI_View:sampleRow"
        origin:
          root: "content"
          path: "views.gesd"
          line: 2
          column: 1
        value:
          type: ":UI_View"
          entries:
            - key: "body"
              value:
                type: ":UI_Node"
                entries:
                  - key: "children"
                    value:
                      type: ":List"
                      items:
                        - type: ":UI_Node"
                          entries:
                            - key: "gap"
                              value:
                                type: ":Number.int64"
                                value: "0"
                            - key: "kind"
                              value:
                                type: ":Tag"
                                value: "text"
                            - key: "path"
                              value:
                                type: ":Text"
                                value: "label"
                  - key: "gap"
                    value:
                      type: ":Number.int64"
                      value: "0"
                  - key: "kind"
                    value:
                      type: ":Tag"
                      value: "row"
                  - key: "path"
                    value:
                      type: ":Text"
                      value: "rows"
                  - key: "template"
                    value:
                      type: ":Handle"
                      value: "@UI_View:main"
            - key: "source"
              value:
                type: ":Type"
                value: "@Generator"
    sources: []
    indexes: {}
```

---

## Test: a view prints as blocks

With blocks, each record of a schema with a block form prints as a block: the head word, the positional value, the other fields as labels in declared order and the body one element per line; a lone head word stays a word and an empty body is `{}`. The printed text reads back to the same value.

### Case description

```yaml
gesBlock: case
id: blocks-print-view
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  readDocument:
    text: ":Schema(:UI_View)\nsource: @Generator\nstate: [[name: #addBefore, type: :Boolean]]\nbody: column gap: 2,\n  role: #main {\n  row rows {\n    text label\n    spacer\n  }\n  when addBefore {}\n}\n"
    expected:
      - "UI_View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "UI_View"
    value: {"type": ":UI_View", "entries": [{"key": "body", "value": {"type": ":Map", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":UI_Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "text"}}, {"key": "path", "value": {"type": ":Text", "value": "label"}}]}, {"type": ":UI_Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}, {"key": "path", "value": {"type": ":Text", "value": "rows"}}]}, {"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": []}}, {"key": "kind", "value": {"type": ":Tag", "value": "when"}}, {"key": "path", "value": {"type": ":Text", "value": "addBefore"}}]}]}}, {"key": "gap", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}, {"key": "role", "value": {"type": ":Tag", "value": "main"}}]}}, {"key": "source", "value": {"type": ":Type", "value": "@Generator"}}, {"key": "state", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "addBefore"}}, {"key": "type", "value": {"type": ":Type", "value": ":Boolean"}}]}]}}]}
    printed: ":Schema(:UI_View)\nbody: column gap: 2, role: #main {\n  row rows {\n    text label\n    spacer\n  }\n  when addBefore {}\n}\nsource: @Generator\nstate: [[name: #addBefore, type: :Boolean]]\n"
```

---

## Test: records print as the same blocks

The record spelling of the previous view prints as the same blocks, so a view written as Maps converts to blocks once.

### Case description

```yaml
gesBlock: case
id: blocks-print-view-records
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  readDocument:
    text: ":Schema(:UI_View)\nsource: @Generator\nstate: [[name: #addBefore, type: :Boolean]]\nbody: [kind: #column, gap: 2, role: #main, children: [[kind: #row, path: rows, children: [[kind: #text, path: label], [kind: #spacer]]], [kind: #when, path: addBefore, children: []]]]\n"
    expected:
      - "UI_View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "UI_View"
    value: {"type": ":UI_View", "entries": [{"key": "body", "value": {"type": ":Map", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":UI_Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "text"}}, {"key": "path", "value": {"type": ":Text", "value": "label"}}]}, {"type": ":UI_Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}, {"key": "path", "value": {"type": ":Text", "value": "rows"}}]}, {"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": []}}, {"key": "kind", "value": {"type": ":Tag", "value": "when"}}, {"key": "path", "value": {"type": ":Text", "value": "addBefore"}}]}]}}, {"key": "gap", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}, {"key": "role", "value": {"type": ":Tag", "value": "main"}}]}}, {"key": "source", "value": {"type": ":Type", "value": "@Generator"}}, {"key": "state", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "addBefore"}}, {"key": "type", "value": {"type": ":Type", "value": ":Boolean"}}]}]}}]}
    printed: ":Schema(:UI_View)\nbody: column gap: 2, role: #main {\n  row rows {\n    text label\n    spacer\n  }\n  when addBefore {}\n}\nsource: @Generator\nstate: [[name: #addBefore, type: :Boolean]]\n"
```

---

## Test: records are printed without blocks

Without blocks, a view written with blocks prints its records as Maps.

### Case description

```yaml
gesBlock: case
id: blocks-print-off
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  readDocument:
    text: ":Schema(:UI_View)\nsource: @Generator\nstate: [[name: #addBefore, type: :Boolean]]\nbody: column gap: 2,\n  role: #main {\n  row rows {\n    text label\n    spacer\n  }\n  when addBefore {}\n}\n"
    expected:
      - "UI_View"
    print: {}
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "UI_View"
    value: {"type": ":UI_View", "entries": [{"key": "body", "value": {"type": ":Map", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":UI_Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "text"}}, {"key": "path", "value": {"type": ":Text", "value": "label"}}]}, {"type": ":UI_Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}, {"key": "path", "value": {"type": ":Text", "value": "rows"}}]}, {"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": []}}, {"key": "kind", "value": {"type": ":Tag", "value": "when"}}, {"key": "path", "value": {"type": ":Text", "value": "addBefore"}}]}]}}, {"key": "gap", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}, {"key": "role", "value": {"type": ":Tag", "value": "main"}}]}}, {"key": "source", "value": {"type": ":Type", "value": "@Generator"}}, {"key": "state", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Tag", "value": "addBefore"}}, {"key": "type", "value": {"type": ":Type", "value": ":Boolean"}}]}]}}]}
    printed: ":Schema(:UI_View)\nbody: [\n  children: [\n    [children: [[kind: #text, path: label], [kind: #spacer]], kind: #row, path: rows]\n    [children: [], kind: #when, path: addBefore]\n  ]\n  gap: 2\n  kind: #column\n  role: #main\n]\nsource: @Generator\nstate: [[name: #addBefore, type: :Boolean]]\n"
```

---

## Test: a lone word prints as a leaf

A record that holds only its head word prints as that word.

### Case description

```yaml
gesBlock: case
id: blocks-print-leaf
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"
  readDocument:
    text: ":Schema(:View)\nroot: spacer\n"
    expected:
      - "View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "View"
    value: {"type": ":View", "entries": [{"key": "root", "value": {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}}]}
    printed: ":Schema(:View)\nroot: spacer\n"
```

---

## Test: a lone word that an earlier alternative reads prints as a Map

An earlier path alternative of the union reads lone words, so the record `rule` prints as a Map; the path `label` stays a word.

### Case description

```yaml
gesBlock: case
id: blocks-print-leaf-source-order
schemaApi:
  sources:
    - "schema :Row as { label: :Text max 16, value: :Number }\nschema :N as { kind: :Tag(#label, #rule) block word }\nschema :View as { source: :Type schema, items: :List(path: :Text max 32 path in source | node: :N) max 4 }\n"
  readDocument:
    text: ":Schema(:View)\nsource: :Row\nitems: [label, rule]\n"
    expected:
      - "View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "View"
    value: {"type": ":View", "entries": [{"key": "items", "value": {"type": ":List", "items": [{"type": ":Text", "value": "label"}, {"type": ":N", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "rule"}}]}]}}, {"key": "source", "value": {"type": ":Type", "value": ":Row"}}]}
    printed: ":Schema(:View)\nitems: [label, [kind: #rule]]\nsource: :Row\n"
```

---

## Test: records of two block forms print as their blocks

Each head word chooses its form back; a positional value and a label of the chosen form print as parts.

### Case description

```yaml
gesBlock: case
id: blocks-print-union-forms
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:Menu_Item) max 8 optional block body\n}\nschema :Menu_Item as {\n  kind: :Tag(#item, #separator) block word\n  label: :Text max 16 optional block value\n  shortcut: :Text max 4 optional\n}\nschema :View as { items: :List(:UI_Node | :Menu_Item) max 8 }\n"
  readDocument:
    text: ":Schema(:View)\nitems: [column {\n  item 'Open', shortcut: 'O'\n  separator\n}, row, item 'Quit']\n"
    expected:
      - "View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  readDocument:
    schema: "View"
    value: {"type": ":View", "entries": [{"key": "items", "value": {"type": ":List", "items": [{"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "item"}}, {"key": "label", "value": {"type": ":Text", "value": "Open"}}, {"key": "shortcut", "value": {"type": ":Text", "value": "O"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "separator"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}]}, {"type": ":UI_Node", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "row"}}]}, {"type": ":Menu_Item", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "item"}}, {"key": "label", "value": {"type": ":Text", "value": "Quit"}}]}]}}]}
    printed: ":Schema(:View)\nitems: [\n  column {\n    item \"Open\", shortcut: \"O\"\n    separator\n  }\n  row\n  item \"Quit\"\n]\n"
```

---

## Test: a word an earlier block form reads keeps its quotes

A Text that an earlier block-form alternative would read as a lone word prints quoted, with blocks and without, and reads back as the Text.

### Case description

```yaml
gesBlock: case
id: blocks-print-text-before-leaf
schemaApi:
  sources:
    - "schema :Row as { label: :Text max 16, value: :Number }\nschema :N as { kind: :Tag(#label, #rule) block word }\nschema :View as { source: :Type schema, target: node: :N | path: :Text max 32 path in source }\n"
  readDocument:
    text: ":Schema(:View)\nsource: :Row\ntarget: 'label'\n"
    expected:
      - "View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "source", "value": {"type": ":Type", "value": ":Row"}}, {"key": "target", "value": {"type": ":Text", "value": "label"}}]}, "printed": ":Schema(:View)\nsource: :Row\ntarget: \"label\"\n"}}
```

---

## Test: a word an earlier block form reads keeps its quotes without blocks

Without blocks the Text keeps its quotes too, since reading takes the lone word for the block form either way.

### Case description

```yaml
gesBlock: case
id: blocks-print-text-before-leaf-off
schemaApi:
  sources:
    - "schema :Row as { label: :Text max 16, value: :Number }\nschema :N as { kind: :Tag(#label, #rule) block word }\nschema :View as { source: :Type schema, target: node: :N | path: :Text max 32 path in source }\n"
  readDocument:
    text: ":Schema(:View)\nsource: :Row\ntarget: 'label'\n"
    expected:
      - "View"
    print: {}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "source", "value": {"type": ":Type", "value": ":Row"}}, {"key": "target", "value": {"type": ":Text", "value": "label"}}]}, "printed": ":Schema(:View)\nsource: :Row\ntarget: \"label\"\n"}}
```

---

## Test: a word an earlier dependent alternative may read keeps its quotes

A dependent alternative before the path alternative tries the word first, with the types the document selects; here it
selects a block form whose head word is `label`, so a bare word would read back as that record and the Text prints quoted.

### Case description

```yaml
gesBlock: case
id: blocks-print-text-after-dependent
schemaApi:
  sources:
    - "schema :Row as { label: :Text max 16, value: :Number }\nschema :N as { kind: :Tag(#label, #rule) block word }\nschema :View as { source: :Type schema, shape: :Type schema, target: value of shape | :Text max 32 path in source }\n"
  readDocument:
    text: ":Schema(:View)\nsource: :Row\nshape: :N\ntarget: 'label'\n"
    expected:
      - "View"
    print: {}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "shape", "value": {"type": ":Type", "value": ":N"}}, {"key": "source", "value": {"type": ":Type", "value": ":Row"}}, {"key": "target", "value": {"type": ":Text", "value": "label"}}]}, "printed": ":Schema(:View)\nshape: :N\nsource: :Row\ntarget: \"label\"\n"}}
```

---

## Test: a word read before the block form prints bare

Where the path alternative comes first, the lone word reads as the Text, so it prints bare.

### Case description

```yaml
gesBlock: case
id: blocks-print-text-after-leaf
schemaApi:
  sources:
    - "schema :Row as { label: :Text max 16, value: :Number }\nschema :N as { kind: :Tag(#label, #rule) block word }\nschema :View as { source: :Type schema, target: path: :Text max 32 path in source | node: :N }\n"
  readDocument:
    text: ":Schema(:View)\nsource: :Row\ntarget: label\n"
    expected:
      - "View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "source", "value": {"type": ":Type", "value": ":Row"}}, {"key": "target", "value": {"type": ":Text", "value": "label"}}]}, "printed": ":Schema(:View)\nsource: :Row\ntarget: label\n"}}
```

---

## Test: a labelled List holds only lone words

Parts take lone words at any depth, so the records of a List that is a labelled value print as Maps or lone words, never as blocks with parts.

### Case description

```yaml
gesBlock: case
id: blocks-print-part-list
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :Item as {\n  kind: :Tag(#item, #rule) block word\n  label: :Text max 16 optional block value\n  children: :List(:Item) max 4 depth 2 optional block body\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  extras: :List(:Item) max 4 optional\n  first: :Item optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :View as { root: :UI_Node }\n"
  readDocument:
    text: ":Schema(:View)\nroot: [kind: #column, extras: [[kind: #item, label: 'Open'], [kind: #rule]], first: [kind: #item, label: 'New'], children: [[kind: #text, path: 'x']]]\n"
    expected:
      - "View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "root", "value": {"type": ":Map", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "text"}}, {"key": "path", "value": {"type": ":Text", "value": "x"}}]}]}}, {"key": "extras", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "item"}}, {"key": "label", "value": {"type": ":Text", "value": "Open"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "rule"}}]}]}}, {"key": "first", "value": {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "item"}}, {"key": "label", "value": {"type": ":Text", "value": "New"}}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}]}}]}, "printed": ":Schema(:View)\nroot: column extras: [[kind: #item, label: \"Open\"], rule], first: [kind: #item, label: \"New\"] {\n  text \"x\"\n}\n"}}
```

---

## Test: a long labelled List holds only lone words

A labelled List too long for one line prints one element per line, still without blocks.

### Case description

```yaml
gesBlock: case
id: blocks-print-part-list-long
schemaApi:
  sources:
    - "tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :Item as {\n  kind: :Tag(#item, #rule) block word\n  label: :Text max 16 optional block value\n  children: :List(:Item) max 4 depth 2 optional block body\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  extras: :List(:Item) max 4 optional\n  first: :Item optional\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n}\nschema :View as { root: :UI_Node }\n"
  readDocument:
    text: ":Schema(:View)\nroot: [kind: #column, extras: [[kind: #item, label: 'Open first file'], [kind: #item, label: 'Open second one'], [kind: #item, label: 'Save'], [kind: #rule]], children: [[kind: #text, path: 'x']]]\n"
    expected:
      - "View"
    print: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "View", "value": {"type": ":View", "entries": [{"key": "root", "value": {"type": ":Map", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "text"}}, {"key": "path", "value": {"type": ":Text", "value": "x"}}]}]}}, {"key": "extras", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "item"}}, {"key": "label", "value": {"type": ":Text", "value": "Open first file"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "item"}}, {"key": "label", "value": {"type": ":Text", "value": "Open second one"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "item"}}, {"key": "label", "value": {"type": ":Text", "value": "Save"}}]}, {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "rule"}}]}]}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}]}}]}, "printed": ":Schema(:View)\nroot: column extras: [\n  [kind: #item, label: \"Open first file\"]\n  [kind: #item, label: \"Open second one\"]\n  [kind: #item, label: \"Save\"]\n  rule\n] {\n  text \"x\"\n}\n"}}
```

---

## Test: a store prints its views as blocks

Entries stay Map literals and their fields print as blocks; references stand beside blocks in labels and bodies, and fields equal to their defaults are left out.

### Case description

```yaml
gesBlock: case
id: blocks-print-store
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@UI_View)\nsampleRow: [source: @Generator, body: row rows, template: @main {\n  text label\n}]\nmain: [\n  source: @Generator\n  body: column {\n    @sampleRow\n    spacer\n  }\n]\n"
    stores:
      - type: "UI_View"
        roots:
          - name: "content"
            path: "views.gesd"
    print: true
    format: {"blocks": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@UI_View)\nmain: [\n  body: column gap: 0 {\n    @UI_View:sampleRow\n    spacer gap: 0\n  }\n  source: @Generator\n]\nsampleRow: [\n  body: row rows, gap: 0, template: @UI_View:main {\n    text label, gap: 0\n  }\n  source: @Generator\n]\n"
```

---

## Test: a store prints its views as records by default

Without blocks, the same store prints its records as Maps.

### Case description

```yaml
gesBlock: case
id: blocks-print-store-off
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@UI_View)\nsampleRow: [source: @Generator, body: row rows, template: @main {\n  text label\n}]\nmain: [\n  source: @Generator\n  body: column {\n    @sampleRow\n    spacer\n  }\n]\n"
    stores:
      - type: "UI_View"
        roots:
          - name: "content"
            path: "views.gesd"
    print: true
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    printed: ":Store(@UI_View)\nmain: [\n  body: [children: [@UI_View:sampleRow, [gap: 0, kind: #spacer]], gap: 0, kind: #column]\n  source: @Generator\n]\nsampleRow: [\n  body: [\n    children: [[gap: 0, kind: #text, path: label]]\n    gap: 0\n    kind: #row\n    path: rows\n    template: @UI_View:main\n  ]\n  source: @Generator\n]\n"
```

---

## Test: printed blocks read back to the same entries

The text the store printed with blocks reads to the entries of the store it printed, values and hashes included.

### Case description

```yaml
gesBlock: case
id: blocks-print-store-reread
schemaApi:
  sources:
    - "schema :Fault as { text: :Text max 64, code: :Number integer between 0 and 99 }\nschema :Row as { label: :Text max 16, value: :Number }\nschema :GeneratorState as { level: :Percentage, fault: :Fault optional, rows: :List(:Row) max 4 }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\ntags :UI_Kind as (#column, #row, #text, #icon, #spacer, #badge, #when)\ntype :UI_Path as :Text max 128 path in source with roots state relative to enclosing path\ntype :UI_Value as number: :Number | path: :UI_Path\nschema :UI_View as {\n  source: :Type\n  state: :List(:UI_Variable) max 8 optional\n  body: :UI_Node\n}\nschema :UI_Variable as {\n  name: :Tag max 32 key\n  type: :Type\n  initial: value of type optional\n}\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :UI_Path optional block value\n  at: :UI_Path optional\n  size: :UI_Value optional\n  set: :Tag max 32 name in state optional\n  value: type at set optional\n  gap: :Number integer between 0 and 8 default 0\n  role: :Tag(#title, #main) optional\n  template: @UI_View optional\n  children: :List(view: @UI_View | node: :UI_Node) max 8 depth 4 optional block body\n}\nhandle @UI_View of :UI_View with id :Text max 32\n"
  store:
    files:
      - root: "content"
        path: "views.gesd"
        text: ":Store(@UI_View)\nmain: [\n  body: column gap: 0 {\n    @UI_View:sampleRow\n    spacer gap: 0\n  }\n  source: @Generator\n]\nsampleRow: [\n  body: row rows, gap: 0, template: @UI_View:main {\n    text label, gap: 0\n  }\n  source: @Generator\n]\n"
    stores:
      - type: "UI_View"
        roots:
          - name: "content"
            path: "views.gesd"
```

### Expectation

```yaml
gesBlock: expect
schema:
  store:
    entries: [{"id": "main", "handle": "@UI_View:main", "origin": {"root": "content", "path": "views.gesd", "line": 2, "column": 1}, "value": {"type": ":UI_View", "entries": [{"key": "body", "value": {"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@UI_View:sampleRow"}, {"type": ":UI_Node", "entries": [{"key": "gap", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "kind", "value": {"type": ":Tag", "value": "spacer"}}]}]}}, {"key": "gap", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "kind", "value": {"type": ":Tag", "value": "column"}}]}}, {"key": "source", "value": {"type": ":Type", "value": "@Generator"}}]}}, {"id": "sampleRow", "handle": "@UI_View:sampleRow", "origin": {"root": "content", "path": "views.gesd", "line": 9, "column": 1}, "value": {"type": ":UI_View", "entries": [{"key": "body", "value": {"type": ":UI_Node", "entries": [{"key": "children", "value": {"type": ":List", "items": [{"type": ":UI_Node", "entries": [{"key": "gap", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "kind", "value": {"type": ":Tag", "value": "text"}}, {"key": "path", "value": {"type": ":Text", "value": "label"}}]}]}}, {"key": "gap", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "kind", "value": {"type": ":Tag", "value": "row"}}, {"key": "path", "value": {"type": ":Text", "value": "rows"}}, {"key": "template", "value": {"type": ":Handle", "value": "@UI_View:main"}}]}}, {"key": "source", "value": {"type": ":Type", "value": "@Generator"}}]}}]
    sources: []
    indexes: {}
```
