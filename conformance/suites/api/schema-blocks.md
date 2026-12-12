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
rules of a block form, head words in unions, their description, and that markers change no canonical form or hash.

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

## Test: a block with a body reports the error reading reported before blocks

Until a schema check gives blocks their records, a block reports the error reading reported for its text before blocks were read: `document.unexpectedToken` at the token after the head word.

### Case description

```yaml
gesBlock: case
id: blocks-reading-body
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: column {\n  text 'a'\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 14}}}
```

---

## Test: a block with a label reports the token after its head

A labelled value after the head word is that token.

### Case description

```yaml
gesBlock: case
id: blocks-reading-label
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: row gap: 2\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 11}}}
```

---

## Test: a block with a positional value reports the token after its head

A positional value after the head word is that token.

### Case description

```yaml
gesBlock: case
id: blocks-reading-positional
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: text 'a'\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 12}}}
```

---

## Test: the first block's error comes before a later reading error

A later reading error, here an unclosed List, does not replace the first block's error.

### Case description

```yaml
gesBlock: case
id: blocks-reading-first
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: row {\n}\nother: [1,\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 11}}}
```

---

## Test: a head word that a brace follows directly keeps its plain error

`row{}` is no bare name, so its error stays the one plain reading reports.

### Case description

```yaml
gesBlock: case
id: blocks-reading-adjacent-brace
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: row{}\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unquotedText", "line": 2, "column": 7}}}
```

---

## Test: a malformed block reports the token after its head

The error inside the block, at `extra`, is not reported before blocks are checked.

### Case description

```yaml
gesBlock: case
id: blocks-reading-malformed
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: row gap: 2 extra\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 11}}}
```

---

## Test: a block in a List reports the token after its head

A block may stand as a List item.

### Case description

```yaml
gesBlock: case
id: blocks-reading-list
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: [kind: #row, children: [text 'a']]\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unexpectedToken", "line": 2, "column": 36}}}
```

---

## Test: a lone word stays a bare name

A lone word is a bare name; where no field takes names it keeps its pending error.

### Case description

```yaml
gesBlock: case
id: blocks-reading-leaf
schemaApi: {"sources": ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"], "document": ":Schema(:View)\nroot: spacer\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unquotedText", "line": 2, "column": 7}}}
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

## Test: blocks in a store report the error reading reported before blocks

A block inside an entry's Map reports `document.unexpectedToken` at the token after its head word; an entry's value is a
Map literal, so a block there keeps the error at the value.

### Case description

```yaml
gesBlock: case
id: blocks-reading-store
schemaApi:
  sources: ["tags :UI_Kind as (#column, #row, #text, #spacer)\nschema :UI_Node as {\n  kind: :UI_Kind block word\n  path: :Text max 32 optional block value\n  children: :List(:UI_Node) max 8 depth 4 optional block body\n  gap: :Number integer between 0 and 8 optional\n}\nschema :View as { root: :UI_Node }\nhandle @V of :View with id :Text max 16\n"]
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
schema:
  store:
    errors:
      - code: "document.unexpectedToken"
        location:
          root: "a"
          path: "nested.gesd"
          line: 2
          column: 18
      - code: "document.unexpectedToken"
        location:
          root: "b"
          path: "entry.gesd"
          line: 2
          column: 7
```
