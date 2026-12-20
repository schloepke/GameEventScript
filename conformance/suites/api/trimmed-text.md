---
formatVersion: 1
suiteId: api.trimmed-text
title: GES trimmed and untrimmed Text
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES trimmed and untrimmed Text

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the declaration of [untrimmed Text](../../../specs/Schemas.md#untrimmed-text) and of the network line
[`trim text from client`](../../../specs/Network.md#trimmed-text): canonical forms, hashes and errors. *Since: Unreleased.*

---

## Test: a Text that keeps its edges

`untrimmed` follows `max` in the source and in the canonical form; the Text beside it stays as it is.

### Case description

```yaml
gesBlock: case
id: untrimmed
schemaApi: {"sources": ["schema :S as { chat: :Text max 128 untrimmed, name: :Text max 24 optional }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield chat Text max 128 untrimmed\nfield name Text max 24 optional\n", "hash": "9f0438e30347aef1"}
```

---

## Test: the same schema without the word

Without `untrimmed` the canonical form has no mark, so the hash of every existing schema stays.

### Case description

```yaml
gesBlock: case
id: without-untrimmed
schemaApi: {"sources": ["schema :S as { chat: :Text max 128, name: :Text max 24 optional }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield chat Text max 128\nfield name Text max 24 optional\n", "hash": "5705341c9fc84f34"}
```

---

## Test: untrimmed on its own line

Without `:` after it, `untrimmed` at the start of a line is the clause; the canonical form and hash are those of one line.

### Case description

```yaml
gesBlock: case
id: untrimmed-line
schemaApi: {"sources": ["schema :S as {\n  chat: :Text\n    max 128\n    untrimmed // keeps its edges\n  name: :Text max 24\n    optional\n}"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield chat Text max 128 untrimmed\nfield name Text max 24 optional\n", "hash": "9f0438e30347aef1"}
```

---

## Test: fields named untrimmed, trim and text

With `:` after it, `untrimmed` at the start of a line names a field; `trim` and `text` are ordinary names too.

### Case description

```yaml
gesBlock: case
id: untrimmed-field-name
schemaApi: {"sources": ["schema :S as {\n  a: :Text max 8\n  untrimmed: :Boolean\n  trim: :Text max 8\n  text: :Number\n}"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield a Text max 8\nfield untrimmed Boolean\nfield trim Text max 8\nfield text Number\n", "hash": "8a9bbc5a4d658de2"}
```

---

## Test: untrimmed without a maximum

A Text without `max` may be untrimmed.

### Case description

```yaml
gesBlock: case
id: untrimmed-unbounded
schemaApi: {"sources": ["schema :S as { note: :Text untrimmed default \"x\" }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield note Text untrimmed default \"x\"\n", "hash": "cb9d299c9f4f630d"}
```

---

## Test: untrimmed inside collections and unions

The clause belongs to the Text where it stands: the element of a List, the value of a Map, an alternative of a union.

### Case description

```yaml
gesBlock: case
id: untrimmed-nested
schemaApi: {"sources": ["schema :A as { a: :Boolean }\nhandle @U of :A with id :Text max 8\nschema :S as {\n  lines: :List(:Text max 80 untrimmed) max 4\n  marks: :Map(@U → :Text max 8 untrimmed) max 2\n  either: :Text max 9 untrimmed | :Boolean\n}"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield lines List(Text max 80 untrimmed) max 4\nfield marks Map(@U -> Text max 8 untrimmed) max 2\nfield either Text max 9 untrimmed | Boolean\nhandle U\nid Text max 8\nversion none\n", "hash": "7f18e9dde2ebb7d8"}
```

---

## Test: a default that differs only in untrimmed

A sibling default may name a field whose type differs only in `untrimmed`, since both hold the same values.

### Case description

```yaml
gesBlock: case
id: untrimmed-sibling-default
schemaApi: {"sources": ["schema :S as { label: :Text max 24, draft: :Text max 24 untrimmed default label }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield label Text max 24\nfield draft Text max 24 untrimmed default field label\n", "hash": "f1601c3e1ac1092f"}
```

---

## Test: untrimmed through two named types

The declared type decides: a field of a named type carries the mark of the Text the name stands for, also through a second name.

### Case description

```yaml
gesBlock: case
id: untrimmed-named
schemaApi: {"sources": ["type :Raw as :Text max 64 untrimmed\ntype :Comment as :Raw\nschema :S as { comment: :Comment }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield comment Text max 64 untrimmed\n", "hash": "ef131247d57f5e13"}
```

---

## Test: untrimmed before path in, name in and argument of

The clause stands before the anchor clauses of a Text.

### Case description

```yaml
gesBlock: case
id: untrimmed-anchors
schemaApi: {"sources": ["schema :N as { name: :Text max 8 key, type: :Type }\nschema :A as { name: :Text max 8 untrimmed argument of send, value: :Number }\nschema :S as {\n  source: :Type schema\n  names: :List(:N) max 4\n  set: :HandlerSet\n  send: :Handler in set\n  arguments: :List(:A) max 4\n  p: :Text max 64 untrimmed path in source\n  n: :Text max 8 untrimmed name in names\n}"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield source Type schema\nfield names List(N) max 4\nfield set HandlerSet\nfield send Handler in set\nfield arguments List(A) max 4\nfield p Text max 64 untrimmed path in source\nfield n Text max 8 untrimmed name in names\nschema N\nfield name Text max 8 key\nfield type Type\nschema A\nfield name Text max 8 untrimmed argument of send\nfield value Number\n", "hash": "1db0a29d94ba2590"}
```

---

## Test: an untrimmed named type as a handle id

An id is never trimmed, so an untrimmed named type may be an id too, and the mark stays in the canonical form.

### Case description

```yaml
gesBlock: case
id: untrimmed-named-id
schemaApi: {"sources": ["type :Key as :Text max 8 untrimmed\nschema :A as { a: :Boolean }\nhandle @U of :A with id :Key\nschema :S as { u: @U }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield u @U\nhandle U\nid Text max 8 untrimmed\nversion none\n", "hash": "8401e5b4036ee5ac"}
```

---

## Test: untrimmed on an id written in place

The id of a handle is never trimmed, so its own Text does not offer the word.

### Case description

```yaml
gesBlock: case
id: untrimmed-id-in-place
schemaApi: {"sources": ["schema :A as { a: :Boolean }\nhandle @U of :A with id :Text max 8 untrimmed\nschema :S as { u: @U }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 2, "column": 25}}
```

---

## Test: untrimmed on a number

Only a Text is untrimmed.

### Case description

```yaml
gesBlock: case
id: untrimmed-number
schemaApi: {"sources": ["schema :S as { n: :Number integer untrimmed }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 35}}
```

---

## Test: untrimmed on a Tag

A Tag is no Text, also with a maximum.

### Case description

```yaml
gesBlock: case
id: untrimmed-tag
schemaApi: {"sources": ["schema :S as { t: :Tag max 8 untrimmed }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 30}}
```

---

## Test: untrimmed after a List

The word belongs to the Text inside the parentheses, not to the List.

### Case description

```yaml
gesBlock: case
id: untrimmed-list
schemaApi: {"sources": ["schema :S as { l: :List(:Text max 8) max 4 untrimmed }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 44}}
```

---

## Test: untrimmed after a named type

A use of a named type takes no clause of its Text; the named type says it.

### Case description

```yaml
gesBlock: case
id: untrimmed-named-use
schemaApi: {"sources": ["type :Raw as :Text max 8\nschema :S as { r: :Raw untrimmed }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 2, "column": 24}}
```

---

## Test: untrimmed twice

The word stands once.

### Case description

```yaml
gesBlock: case
id: untrimmed-twice
schemaApi: {"sources": ["schema :S as { t: :Text max 8 untrimmed untrimmed }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 41}}
```

---

## Test: untrimmed before max

The word follows the maximum.

### Case description

```yaml
gesBlock: case
id: untrimmed-before-max
schemaApi: {"sources": ["schema :S as { t: :Text untrimmed max 8 }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 35}}
```

---

## Test: untrimmed after an anchor clause

The word stands before `path in`, `name in` and `argument of`.

### Case description

```yaml
gesBlock: case
id: untrimmed-after-anchor
schemaApi: {"sources": ["schema :S as { t: :Text max 8 name in handles untrimmed }"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 47}}
```

---

## Test: a network that trims what the client sends

`trim text from client` writes the line `trim client` after the routes; it belongs to the network hash, so both ends declare it.

### Case description

```yaml
gesBlock: case
id: trim
schemaApi: {"sources": ["wire schema :World as { chat: :Text max 128 }\nwire message Say(text: :Text max 128)\nnetwork :Game as {\n  trim text from client\n  client sends Say reliable\n  server publishes :World reliable\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Say reliable 0 c8a5d1fccf8e5fc2\nroute server publishes World reliable 0 092308871f98d911\ntrim client\n", "hash": "b50dbe66a96fc7da"}}
```

---

## Test: the line may stand anywhere among the routes

The place of the line changes nothing: canonical form and hash are those of the previous case.

### Case description

```yaml
gesBlock: case
id: trim-last
schemaApi: {"sources": ["wire schema :World as { chat: :Text max 128 }\nwire message Say(text: :Text max 128)\nnetwork :Game as {\n  client sends Say reliable\n  server publishes :World reliable\n  trim text from client\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Say reliable 0 c8a5d1fccf8e5fc2\nroute server publishes World reliable 0 092308871f98d911\ntrim client\n", "hash": "b50dbe66a96fc7da"}}
```

---

## Test: the same network without the line

Without the line the canonical form and hash are those before the line existed.

### Case description

```yaml
gesBlock: case
id: without-trim
schemaApi: {"sources": ["wire schema :World as { chat: :Text max 128 }\nwire message Say(text: :Text max 128)\nnetwork :Game as {\n  client sends Say reliable\n  server publishes :World reliable\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Say reliable 0 c8a5d1fccf8e5fc2\nroute server publishes World reliable 0 092308871f98d911\n", "hash": "08d89c1ced5979ed"}}
```

---

## Test: the line follows the party values

`trim client` stands after the `party` lines and before the `owns` lines.

### Case description

```yaml
gesBlock: case
id: trim-after-party
schemaApi: {"sources": ["wire schema :World as { chat: :Text max 128 }\nwire message Say(text: :Text max 128)\nschema :A as { a: :Text max 8 }\nhandle @U of :A with id :Text max 8\nnetwork :Game as {\n  trim text from client\n  party viewer: @U\n  client sends Say reliable\n  server owns @U\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Say reliable 0 c8a5d1fccf8e5fc2\nparty viewer @U\ntrim client\nowns server U 91d0efd01112555f aba3dd4551c630ac\nstore U server A bba29915881d00ad\n", "hash": "fb072831d9acee53"}}
```

---

## Test: a network whose messages are named Trim and From

`trim`, `text` and `from` are words only in the line; names that spell them keep working.

### Case description

```yaml
gesBlock: case
id: trim-names
schemaApi: {"sources": ["wire message Trim(trim: :Text max 8, text: :Text max 8, from: :Text max 8)\nwire message From(untrimmed: :Text max 8)\nnetwork :Game as {\n  trim text from client\n  client sends Trim reliable\n  server sends From reliable\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute client sends Trim reliable 0 c7aef38f61a76a0a\nroute server sends From reliable 0 30f4932a49e7bbf3\ntrim client\n", "hash": "2b1017d2f2c9089a"}}
```

---

## Test: the line twice

A network says it once; the error stands at the second line.

### Case description

```yaml
gesBlock: case
id: trim-twice
schemaApi: {"sources": ["wire schema :World as { chat: :Text max 128 }\nwire message Say(text: :Text max 128)\nnetwork :Game as {\n  trim text from client\n  client sends Say reliable\n  trim text from client\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateRoute", "line": 6, "column": 3}}
```

---

## Test: trimming what the server sends

Only the Texts a client sends are trimmed.

### Case description

```yaml
gesBlock: case
id: trim-server
schemaApi: {"sources": ["wire schema :World as { chat: :Text max 128 }\nwire message Say(text: :Text max 128)\nnetwork :Game as {\n  trim text from server\n  client sends Say reliable\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 4, "column": 18}}
```

---

## Test: an incomplete line

The line is spelled in full.

### Case description

```yaml
gesBlock: case
id: trim-incomplete
schemaApi: {"sources": ["wire schema :World as { chat: :Text max 128 }\nwire message Say(text: :Text max 128)\nnetwork :Game as {\n  trim text client\n  client sends Say reliable\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 4, "column": 13}}
```

---

## Test: the line is no route

A network with the line alone has no route.

### Case description

```yaml
gesBlock: case
id: trim-no-route
schemaApi: {"sources": ["network :Game as {\n  trim text from client\n}"], "network": "Game"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 1}}
```
