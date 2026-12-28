---
formatVersion: 1
suiteId: api.schema-failures
title: Failures in schemas
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas, failures]
---

# Failures in schemas

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the `:Failure` alternative of a union: its grammar and rules, canonical form and hash, encoding, deltas and dump, documents,
content hashes and change bases. *Since: Unreleased.*

---

## Test: the alternative in the canonical form

A failure alternative writes its tags in declared order and the schema of its details; the details schema belongs to the hash.

### Case description

```yaml
gesBlock: case
id: canonical
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "describe": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Unit\nfield id Number integer between 0e0 15e0 key\nfield goal Number integer between 0e0 7e0 | Failure(#noPath #blocked) with Why\nfield aim Boolean | Nothing | Failure(#lost)\nschema Why\nfield cell Number integer between 0e0 255e0\nfield note Text max 8 optional\n", "hash": "5af6e75743f88833", "description": {"name": "Unit", "kind": "Schema", "fields": [{"name": "id", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "15e0"}], "key": true}, {"name": "goal", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "7e0"}, {"kind": "Failure", "tags": ["noPath", "blocked"], "schema": "Why"}]}, {"name": "aim", "alternatives": [{"kind": "Boolean"}, {"kind": "Nothing"}, {"kind": "Failure", "tags": ["lost"]}]}]}, "bindingHash": "eeca16c7eedb2a00", "maxByteCount": 12}
```

---

## Test: the open form

Without tags the alternative takes every failure; it is described and never encoded.

### Case description

```yaml
gesBlock: case
id: canonical-open
schemaApi: {"sources": ["schema :Why as { cell: :Number }\nschema :S as { a: :Number | :Failure, b: :Text | :Failure with :Why }\n"], "root": "S", "describe": true, "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield a Number | Failure\nfield b Text | Failure with Why\nschema Why\nfield cell Number\n", "hash": "0a79e0b0a1c2f04d", "description": {"name": "S", "kind": "Schema", "fields": [{"name": "a", "alternatives": [{"kind": "Number"}, {"kind": "Failure"}]}, {"name": "b", "alternatives": [{"kind": "Text"}, {"kind": "Failure", "schema": "Why"}]}]}}
```

---

## Test: the open form has no encoding

A schema that is encoded names the tags of its failures.

### Case description

```yaml
gesBlock: case
id: open-not-encodable
schemaApi: {"sources": ["schema :S as { a: :Number integer between 0 and 7 | :Failure }\n"], "root": "S"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "line": 1, "column": 53, "source": "schema0.gess"}}
```

---

## Test: the recommended layout

A formatted source keeps the tags and the details.

### Case description

```yaml
gesBlock: case
id: format
schemaApi: {"sources": ["schema :Why as {cell::Number}\nschema :S as { a: :Number|:Failure( #x,#y )with :Why , b: :Failure  |  :Boolean, c: :List(:Boolean | :Failure(#x)) max 2 }\n"], "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"formatted": ["schema :Why as {\n  cell: :Number\n}\n\nschema :S as {\n  a: :Number | :Failure(#x, #y) with :Why\n  b: :Failure | :Boolean\n  c: :List(:Boolean | :Failure(#x)) max 2\n}\n"]}
```

---

## Test: a failure alone

A failure is an alternative of a union only.

### Case description

```yaml
gesBlock: case
id: reject-alone
schemaApi: {"sources": ["schema :S as { a: :Failure(#x) }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 19, "source": "schema0.gess"}}
```

---

## Test: a List of failures alone

An element type is no union either when it names a failure alone.

### Case description

```yaml
gesBlock: case
id: reject-list-alone
schemaApi: {"sources": ["schema :S as { a: :List(:Failure(#x)) max 2 }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 25, "source": "schema0.gess"}}
```

---

## Test: two failure alternatives

A union takes one failure alternative.

### Case description

```yaml
gesBlock: case
id: reject-twice
schemaApi: {"sources": ["schema :S as { a: :Number | :Failure(#x) | :Failure(#y) }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 44, "source": "schema0.gess"}}
```

---

## Test: a failure without tags in its parentheses

Parentheses name at least one tag.

### Case description

```yaml
gesBlock: case
id: reject-empty-tags
schemaApi: {"sources": ["schema :S as { a: :Number | :Failure() }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 38, "source": "schema0.gess"}}
```

---

## Test: a repeated tag

Each tag stands once.

### Case description

```yaml
gesBlock: case
id: reject-repeated-tag
schemaApi: {"sources": ["schema :S as { a: :Number | :Failure(#x, #x) }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 29, "source": "schema0.gess"}}
```

---

## Test: a label on a failure

A failure takes no label, like `:Nothing`.

### Case description

```yaml
gesBlock: case
id: reject-label
schemaApi: {"sources": ["schema :S as { a: :Number | bad: :Failure(#x) }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 1, "column": 29, "source": "schema0.gess"}}
```

---

## Test: details of an unknown type

The details name a declared schema.

### Case description

```yaml
gesBlock: case
id: reject-details-unknown
schemaApi: {"sources": ["schema :S as { a: :Number | :Failure(#x) with :Gone }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 1, "column": 47, "source": "schema0.gess"}}
```

---

## Test: details of a tag set

The details name a schema, no other type.

### Case description

```yaml
gesBlock: case
id: reject-details-tagset
schemaApi: {"sources": ["tags :Why as (#a, #b)\nschema :S as { a: :Number | :Failure(#x) with :Why }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 2, "column": 47, "source": "schema0.gess"}}
```

---

## Test: details of a Map

The details name a schema, no built-in type.

### Case description

```yaml
gesBlock: case
id: reject-details-map
schemaApi: {"sources": ["schema :S as { a: :Number | :Failure(#x) with :Map }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 1, "column": 47, "source": "schema0.gess"}}
```

---

## Test: details of an abstract schema

The details name a schema that has values.

### Case description

```yaml
gesBlock: case
id: reject-details-abstract
schemaApi: {"sources": ["abstract schema :Why as { cell: :Number }\nschema :S as { a: :Number | :Failure(#x) with :Why }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAbstract", "line": 2, "column": 47, "source": "schema0.gess"}}
```

---

## Test: details that reach their own schema

The details nest like a field.

### Case description

```yaml
gesBlock: case
id: reject-details-cycle
schemaApi: {"sources": ["schema :S as { a: :Number | :Failure(#x) with :S }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.cycle", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a failure in a key

A key holds one scalar.

### Case description

```yaml
gesBlock: case
id: reject-key-field
schemaApi: {"sources": ["schema :S as { a: :Number integer between 0 and 7 | :Failure(#x) key }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidKey", "line": 1, "column": 16, "source": "schema0.gess"}}
```

---

## Test: a schema named Failure

`:Failure` has one meaning.

### Case description

```yaml
gesBlock: case
id: reject-named-schema
schemaApi: {"sources": ["schema :Failure as { a: :Number }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a message named Failure

`:Failure` has one meaning.

### Case description

```yaml
gesBlock: case
id: reject-named-message
schemaApi: {"sources": ["message Failure(a: :Number)\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a named type called Failure

`:Failure` has one meaning.

### Case description

```yaml
gesBlock: case
id: reject-named-type
schemaApi: {"sources": ["type :Failure as :Number\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a named type with a failure

A named type may stand for a union with a failure.

### Case description

```yaml
gesBlock: case
id: named-union
schemaApi: {"sources": ["type :Low as :Number integer between 0 and 7 | :Failure(#none)\nschema :S as { a: :Low, b: :Low | :Boolean }\n"], "root": "S", "describe": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield a Number integer between 0e0 7e0 | Failure(#none)\nfield b Number integer between 0e0 7e0 | Failure(#none) | Boolean\n", "hash": "3f4287e09e9d95db", "description": {"name": "S", "kind": "Schema", "fields": [{"name": "a", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "7e0"}, {"kind": "Failure", "tags": ["none"]}]}, {"name": "b", "alternatives": [{"kind": "Number", "integer": true, "lower": "0e0", "upper": "7e0"}, {"kind": "Failure", "tags": ["none"]}, {"kind": "Boolean"}]}]}, "bindingHash": "a2fa82c6b2da5279", "maxByteCount": 2}
```

---

## Test: the other alternatives

A value takes its alternative as before.

### Case description

```yaml
gesBlock: case
id: encode-value
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "aim", "value": {"type": ":Boolean", "value": "true"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "a304"}}
```

---

## Test: a failure

A failure is the index of its alternative, the index of its tag and a bit for the details.

### Case description

```yaml
gesBlock: case
id: encode-tag
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "blocked"}}, {"key": "aim", "value": {"type": ":Nothing"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "b300"}}
```

---

## Test: a failure with details

The details follow like a nested record; they may be a Map of the fields or a Record of the schema.

### Case description

```yaml
gesBlock: case
id: encode-details
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "noPath", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "note", "value": {"type": ":Text", "value": "ab"}}]}}}, {"key": "aim", "value": {"type": ":Failure", "tag": "lost"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "d383122626"}}
```

---

## Test: details as a Record

The Record of the schema encodes like the Map of its fields.

### Case description

```yaml
gesBlock: case
id: encode-details-record
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "noPath", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "note", "value": {"type": ":Text", "value": "ab"}}]}}}, {"key": "aim", "value": {"type": ":Failure", "tag": "lost"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "d383122626"}}
```

---

## Test: a plain nothing beside a failure

It takes `:Nothing`, never the failure.

### Case description

```yaml
gesBlock: case
id: encode-nothing-beside
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "aim", "value": {"type": ":Nothing"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "0301"}}
```

---

## Test: a plain nothing without its alternative

A failure alternative takes no plain `nothing`.

### Case description

```yaml
gesBlock: case
id: encode-nothing-refused
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Nothing"}}, {"key": "aim", "value": {"type": ":Boolean", "value": "true"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.nothingValue", "path": "goal"}}}
```

---

## Test: a tag outside the set

It is refused at the field and never replaced, also beside `:Nothing`.

### Case description

```yaml
gesBlock: case
id: encode-unknown-tag
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "aim", "value": {"type": ":Failure", "tag": "other"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.unknownTag", "path": "aim:Failure"}}}
```

---

## Test: details the type does not name

Dropping them would lose data, so they are refused.

### Case description

```yaml
gesBlock: case
id: encode-details-refused
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "aim", "value": {"type": ":Failure", "tag": "lost", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "1"}}]}}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.typeMismatch", "path": "aim:Failure"}}}
```

---

## Test: details that break their schema

The error names the place inside the details.

### Case description

```yaml
gesBlock: case
id: encode-details-content
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "noPath", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "300"}}]}}}, {"key": "aim", "value": {"type": ":Nothing"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.outOfRange", "path": "goal:Failure.details.cell"}}}
```

---

## Test: details with an unknown field

A field that the schema does not know is left out, as in a nested record.

### Case description

```yaml
gesBlock: case
id: encode-details-field
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "noPath", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "gone", "value": {"type": ":Number.int64", "value": "1"}}]}}}, {"key": "aim", "value": {"type": ":Nothing"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "d30101"}}
```

---

## Test: a failure without the alternative

Where no alternative takes failures one is a plain `nothing`: absent in an optional field, `:Nothing` in a union.

### Case description

```yaml
gesBlock: case
id: encode-without
schemaApi: {"sources": ["schema :S as { a: :Number integer between 0 and 7 optional, b: :Boolean | :Nothing, c: :Boolean }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "x"}}, {"key": "b", "value": {"type": ":Failure", "tag": "x", "details": {"type": ":Map", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "1"}}]}}}, {"key": "c", "value": {"type": ":Boolean", "value": "true"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "06"}}
```

---

## Test: a failure in a required field

Without the alternative it is a missing value.

### Case description

```yaml
gesBlock: case
id: encode-without-refused
schemaApi: {"sources": ["schema :S as { a: :Number integer between 0 and 7 }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "x"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.nothingValue", "path": "a"}}}
```

---

## Test: a failure in a required Text

A required Text field without a failure alternative takes a failure as little as a Number does; it is never encoded as the text `nothing`, `false` or an empty List.

### Case description

```yaml
gesBlock: case
id: encode-required-text-rejects-failure
kind: schemaApi
level: atomic
schemaApi: {"sources": ["schema :S as { a: :Text max 4 }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "x"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.nothingValue", "path": "a"}}}
```

---

## Test: a failure in a required Boolean

A required Boolean field without a failure alternative takes a failure as little as a Number does; it is never encoded as the text `nothing`, `false` or an empty List.

### Case description

```yaml
gesBlock: case
id: encode-required-boolean-rejects-failure
kind: schemaApi
level: atomic
schemaApi: {"sources": ["schema :S as { a: :Boolean }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "x"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.nothingValue", "path": "a"}}}
```

---

## Test: a failure in a required List

A required List field without a failure alternative takes a failure as little as a Number does; it is never encoded as the text `nothing`, `false` or an empty List.

### Case description

```yaml
gesBlock: case
id: encode-required-list-rejects-failure
kind: schemaApi
level: atomic
schemaApi: {"sources": ["schema :S as { a: :List(:Boolean) max 2 }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "x"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.nothingValue", "path": "a"}}}
```

---

## Test: a union of Nothing and a failure

A field may hold only a reason or nothing.

### Case description

```yaml
gesBlock: case
id: nothing-or-failure
schemaApi: {"sources": ["schema :S as { a: :Nothing | :Failure(#x, #y) }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "y"}}]}, "decode": "03"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "03"}, "decoded": {"value": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "y"}}]}, "byteCount": 1}}
```

---

## Test: a plain nothing in a union of Nothing and a failure

A field may hold only a reason or nothing.

### Case description

```yaml
gesBlock: case
id: nothing-beside-failure
schemaApi: {"sources": ["schema :S as { a: :Nothing | :Failure(#x, #y) }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Nothing"}}]}, "decode": "00"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "00"}, "decoded": {"value": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Nothing"}}]}, "byteCount": 1}}
```

---

## Test: an optional field with a failure

`optional` stands beside the alternative: a plain `nothing` leaves the field out, a failure is present.

### Case description

```yaml
gesBlock: case
id: optional-failure
schemaApi: {"sources": ["schema :S as { a: :Number integer between 0 and 7 | :Failure(#x, #y) optional }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "y"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "07"}}
```

---

## Test: an optional field without a value

A plain `nothing` leaves the field out.

### Case description

```yaml
gesBlock: case
id: optional-absent
schemaApi: {"sources": ["schema :S as { a: :Number integer between 0 and 7 | :Failure(#x, #y) optional }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Nothing"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "00"}}
```

---

## Test: reading another alternative

The bytes give the value back.

### Case description

```yaml
gesBlock: case
id: decode-value
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "decode": "a304"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"value": {"type": ":Unit", "entries": [{"key": "aim", "value": {"type": ":Boolean", "value": "true"}}, {"key": "goal", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "id", "value": {"type": ":Number.int64", "value": "3"}}]}, "byteCount": 2}}
```

---

## Test: reading a failure

The bytes give the value back.

### Case description

```yaml
gesBlock: case
id: decode-tag
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "decode": "b300"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"value": {"type": ":Unit", "entries": [{"key": "aim", "value": {"type": ":Nothing"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "blocked"}}, {"key": "id", "value": {"type": ":Number.int64", "value": "3"}}]}, "byteCount": 2}}
```

---

## Test: reading a failure with details

The bytes give the value back.

### Case description

```yaml
gesBlock: case
id: decode-details
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "decode": "d383122626"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"value": {"type": ":Unit", "entries": [{"key": "aim", "value": {"type": ":Failure", "tag": "lost"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "noPath", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "note", "value": {"type": ":Text", "value": "ab"}}]}}}, {"key": "id", "value": {"type": ":Number.int64", "value": "3"}}]}, "byteCount": 5}}
```

---

## Test: a cut failure

The error names the place inside the failure.

### Case description

```yaml
gesBlock: case
id: decode-short
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "decode": "d38312"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"error": {"code": "wire.truncated", "path": "goal:Failure.details.note"}}}
```

---

## Test: a tag index outside the set

Three tags leave one free index, which no writer uses.

### Case description

```yaml
gesBlock: case
id: decode-tag-index
schemaApi: {"sources": ["schema :S as { a: :Boolean | :Failure(#x, #y, #z) }\n"], "root": "S", "decode": "07"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"error": {"code": "wire.invalidIndex", "path": "a:Failure"}}}
```

---

## Test: an equal failure

Nothing changed.

### Case description

```yaml
gesBlock: case
id: delta-same
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "deltaEncode": {"record": "b300", "baseline": "b300"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"deltaEncoded": {"bytes": "03"}}
```

---

## Test: a value in place of a failure

The alternative changes.

### Case description

```yaml
gesBlock: case
id: delta-tag-to-value
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "deltaEncode": {"record": "a304", "baseline": "b300"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"deltaEncoded": {"bytes": "b312"}}
```

---

## Test: changed details

A change inside the details keeps alternative and tag.

### Case description

```yaml
gesBlock: case
id: delta-details
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "deltaEncode": {"record": "d383122606", "baseline": "d383122626"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"deltaEncoded": {"bytes": "2300"}}
```

---

## Test: another reason

The tag and the presence of the details change.

### Case description

```yaml
gesBlock: case
id: delta-reason
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "deltaEncode": {"record": "b300", "baseline": "d383122626"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"deltaEncoded": {"bytes": "f30b"}}
```

---

## Test: a dump of failures

A failure has no line of its own, only its index in the union, its tag and its details.

### Case description

```yaml
gesBlock: case
id: dump
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "dump": "d383122626"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"dump": {"text": "id bit=0 width=4 value=3\ngoal bit=4 width=1 value=Failure index=1\ngoal:Failure.tag bit=5 width=1 value=#noPath index=0\ngoal:Failure.details.cell bit=7 width=8 value=7\ngoal:Failure.details.note bit=15 width=21 value='ab'\naim bit=36 width=2 value=Failure index=2\naim:Failure bit=38 width=0 value=#lost index=0\nbytes 5\n", "valid": true}}
```

---

## Test: a dump of a failure without details

The missing details are absent.

### Case description

```yaml
gesBlock: case
id: dump-tag
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "root": "Unit", "dump": "b300"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"dump": {"text": "id bit=0 width=4 value=3\ngoal bit=4 width=1 value=Failure index=1\ngoal:Failure.tag bit=5 width=1 value=#blocked index=1\ngoal:Failure.details bit=6 width=1 value=absent\naim bit=7 width=2 value=Nothing index=1\nbytes 2\n", "valid": true}}
```

---

## Test: a failure in a recursive List

Each level has its own alternative.

### Case description

```yaml
gesBlock: case
id: recursive
schemaApi: {"sources": ["schema :Tree as {\n  value: :Number integer between 0 and 3 | :Failure(#cut) with :Why\n  parts: :List(:Tree) max 2 depth 2\n}\nschema :Why as { at: :Number integer between 0 and 7 }\nschema :Root as { tree: :Tree }\n"], "root": "Root", "encode": {"type": ":Root", "entries": [{"key": "tree", "value": {"type": ":Tree", "entries": [{"key": "value", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "parts", "value": {"type": ":List", "items": [{"type": ":Tree", "entries": [{"key": "value", "value": {"type": ":Failure", "tag": "cut", "details": {"type": ":Map", "entries": [{"key": "at", "value": {"type": ":Number.int64", "value": "5"}}]}}}, {"key": "parts", "value": {"type": ":List", "items": []}}]}]}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "ea02"}}
```

---

## Test: failures as elements

An element type may have the alternative.

### Case description

```yaml
gesBlock: case
id: list-elements
schemaApi: {"sources": ["schema :S as { a: :List(:Boolean | :Failure(#x, #y)) max 3 }\n"], "root": "S", "encode": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": "true"}, {"type": ":Failure", "tag": "y"}, {"type": ":Failure", "tag": "x"}]}}]}, "decode": "7b"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "7b"}, "decoded": {"value": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": "true"}, {"type": ":Failure", "tag": "y"}, {"type": ":Failure", "tag": "x"}]}}]}, "byteCount": 1}}
```

---

## Test: a failure in a declared field of an open schema

It is encoded as in any schema.

### Case description

```yaml
gesBlock: case
id: open
schemaApi: {"sources": ["open schema :Unit as { ok: :Boolean | :Failure(#a, #b) }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "ok", "value": {"type": ":Failure", "tag": "b"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "03"}}
```

---

## Test: a failure in an added field

Added fields never leave as bytes, also not a failure.

### Case description

```yaml
gesBlock: case
id: open-added
schemaApi: {"sources": ["open schema :Unit as { ok: :Boolean | :Failure(#a, #b) }\n", "extend schema :Unit with { extra: :Boolean | :Failure(#c) optional }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "ok", "value": {"type": ":Boolean", "value": "true"}}, {"key": "extra", "value": {"type": ":Failure", "tag": "c"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "line": 1, "column": 1, "source": "schema1.gess", "other": {"source": "schema0.gess", "line": 1, "column": 1}}}
```

---

## Test: a failure an added field does not take

A failure without its alternative counts as a plain `nothing`, which is no added value.

### Case description

```yaml
gesBlock: case
id: open-added-plain
schemaApi: {"sources": ["open schema :Unit as { ok: :Boolean | :Failure(#a, #b) }\n", "extend schema :Unit with { extra: :Boolean optional }\n"], "root": "Unit", "encode": {"type": ":Unit", "entries": [{"key": "ok", "value": {"type": ":Boolean", "value": "true"}}, {"key": "extra", "value": {"type": ":Failure", "tag": "c"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.notEncodable", "line": 1, "column": 1, "source": "schema1.gess", "other": {"source": "schema0.gess", "line": 1, "column": 1}}}
```

---

## Test: a projection takes the alternative

A copied and a projected field keep it.

### Case description

```yaml
gesBlock: case
id: with-projection
schemaApi: {"sources": ["schema :S as { a: :Boolean | :Failure(#x), b: :Boolean }\nprojection :V of :S as { a }\n"], "root": "V"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema V\nfield a Boolean | Failure(#x)\n", "hash": "50865f517732a5be", "bindingHash": "6457ca96806983df", "maxByteCount": 1}
```

---

## Test: a computed field that reads a failure

A computed field reads no union, so none with a failure.

### Case description

```yaml
gesBlock: case
id: computed-reads
schemaApi: {"sources": ["schema :S as {\n  a: :Number integer between 0 and 7 | :Failure(#x)\n  b: :Number integer computed by a\n}\n"], "root": "S"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 3, "column": 34, "source": "schema0.gess"}}
```

---

## Test: a computed field that would name the alternative

A computed field gives a plain `nothing` where it has no value and never a failure.

### Case description

```yaml
gesBlock: case
id: computed-type
schemaApi: {"sources": ["schema :S as { a: :Number, b: :Number | :Failure(#x) computed by a }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 28, "source": "schema0.gess"}}
```

---

## Test: a failure as a default

A default is a value of the field, never a failure.

### Case description

```yaml
gesBlock: case
id: default-failure
schemaApi: {"sources": ["schema :S as { a: :Boolean | :Failure(#x) default :Failure(#x) }\n"], "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 51, "source": "schema0.gess"}}
```

---

## Test: a literal default beside the alternative

A union takes a default only from a sibling.

### Case description

```yaml
gesBlock: case
id: default-beside
schemaApi: {"sources": ["schema :S as { a: :Boolean | :Failure(#x) default true, b: :Boolean }\n"], "root": "S"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidDefault", "line": 1, "column": 43, "source": "schema0.gess"}}
```

---

## Test: a document with failures

The tag and the details fit their alternative.

### Case description

```yaml
gesBlock: case
id: document-valid
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "document": ":Schema(:Unit)\nid: 3\ngoal: :Failure(#noPath, [cell: 7, note: 'ab'])\naim: :Failure(#lost)\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: details as a Record form

`:Record` of the details' schema reads like the Map.

### Case description

```yaml
gesBlock: case
id: document-record-details
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "document": ":Schema(:Unit)\nid: 3\ngoal: :Failure(#noPath, :Record('Why', [cell: 7]))\naim: true\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a tag outside the set

The error stands at the tag.

### Case description

```yaml
gesBlock: case
id: document-tag
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "document": ":Schema(:Unit)\nid: 3\ngoal: 1\naim: :Failure(#other)\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 4, "column": 15}}}
```

---

## Test: details the type does not name

The error stands at the details.

### Case description

```yaml
gesBlock: case
id: document-details-refused
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "document": ":Schema(:Unit)\nid: 3\ngoal: 1\naim: :Failure(#lost, [cell: 1])\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 4, "column": 22}}}
```

---

## Test: details that break their schema

The error names the field of the details.

### Case description

```yaml
gesBlock: case
id: document-details-content
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "document": ":Schema(:Unit)\nid: 3\ngoal: :Failure(#noPath, [cell: 300])\naim: true\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.outOfRange", "line": 3, "column": 32}}}
```

---

## Test: details without a required field

The error names the field of the details.

### Case description

```yaml
gesBlock: case
id: document-details-missing
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "document": ":Schema(:Unit)\nid: 3\ngoal: :Failure(#noPath, [note: 'x'])\naim: true\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.missingField", "line": 3, "column": 25}}}
```

---

## Test: details with an unknown field

The error names the field of the details.

### Case description

```yaml
gesBlock: case
id: document-details-unknown
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "document": ":Schema(:Unit)\nid: 3\ngoal: :Failure(#noPath, [cell: 1, gone: 2])\naim: true\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.unknownField", "line": 3, "column": 35}}}
```

---

## Test: a failure without the alternative

It is a plain `nothing`, which a required field refuses.

### Case description

```yaml
gesBlock: case
id: document-without
schemaApi: {"sources": ["schema :S as { a: :Boolean }\n"], "document": ":Schema(:S)\na: :Failure(#x)\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 4}}}
```

---

## Test: a failure in an optional field without the alternative

It is a plain `nothing`.

### Case description

```yaml
gesBlock: case
id: document-without-optional
schemaApi: {"sources": ["schema :S as { a: :Boolean optional }\n"], "document": ":Schema(:S)\na: :Failure(#x)\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a plain nothing beside a failure alternative

It needs its own `:Nothing`.

### Case description

```yaml
gesBlock: case
id: document-nothing
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\n"], "document": ":Schema(:Unit)\nid: 3\ngoal: nothing\naim: nothing\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 3, "column": 7}}}
```

---

## Test: a failure in an optional field with the alternative

`optional` does not turn a failure into a missing value: its tag is checked.

### Case description

```yaml
gesBlock: case
id: document-optional
schemaApi: {"sources": ["schema :S as { a: :Number integer between 0 and 7 | :Failure(#x, #y) optional }\n"], "document": ":Schema(:S)\na: :Failure(#z)\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 13}}}
```

---

## Test: the open form

It takes every tag, and details only where it names them.

### Case description

```yaml
gesBlock: case
id: document-open-form
schemaApi: {"sources": ["schema :Why as { cell: :Number }\nschema :S as { a: :Number | :Failure, b: :Text | :Failure with :Why }\n"], "document": ":Schema(:S)\na: :Failure(#anything)\nb: :Failure(#any, [cell: 1])\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: details the open form does not name

They are refused.

### Case description

```yaml
gesBlock: case
id: document-open-details
schemaApi: {"sources": ["schema :Why as { cell: :Number }\nschema :S as { a: :Number | :Failure, b: :Text | :Failure with :Why }\n"], "document": ":Schema(:S)\na: :Failure(#x, [n: 1])\nb: ''\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 17}}}
```

---

## Test: a printed document

A failure prints in its form where the type has the alternative, and as `nothing` elsewhere.

### Case description

```yaml
gesBlock: case
id: print
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255 }\nschema :S as { a: :Number | :Failure(#x) with :Why, b: :List(:Boolean | :Failure(#x)) max 4, c: :Text optional, d: :Map optional }\n"], "readDocument": {"expected": ["S"], "print": {}, "text": ":Schema(:S)\na: :Failure(#x, [cell: 3])\nb: [true, :Failure(#x)]\nc: :Failure(#gone)\nd: [n: :Failure(#gone), m: 1]\n"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"readDocument": {"schema": "S", "value": {"type": ":S", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "x", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "3"}}]}}}, {"key": "b", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": "true"}, {"type": ":Failure", "tag": "x"}]}}, {"key": "c", "value": {"type": ":Nothing"}}, {"key": "d", "value": {"type": ":Map", "entries": [{"key": "m", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "n", "value": {"type": ":Nothing"}}]}}]}, "printed": ":Schema(:S)\na: :Failure(#x, [cell: 3])\nb: [true, :Failure(#x)]\nc: nothing\nd: [m: 1, n: nothing]\n"}}
```

---

## Test: the content hash of a failure

It writes the tag and the details in the form of the value JSON.

### Case description

```yaml
gesBlock: case
id: hash-tag
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "handle": "Bot", "contentHash": {"type": ":State", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "noGroup"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"contentHash": "201a238596eaa586fa3008864f1680015eab796ce8046bed3b239659d0a0a5b5"}
```

---

## Test: the content hash of another reason

Another tag gives another hash.

### Case description

```yaml
gesBlock: case
id: hash-tag-other
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "handle": "Bot", "contentHash": {"type": ":State", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"contentHash": "3262580018ffcf9c622811bc3f1d76202e9b7c2ba2dc080289184975e387131e"}
```

---

## Test: the content hash of a failure with details

The details belong to the hash.

### Case description

```yaml
gesBlock: case
id: hash-details
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "handle": "Bot", "contentHash": {"type": ":State", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}]}}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"contentHash": "2c9327981a8f55eb6ac0ff2f96b674ed23720ba6509cd0cfa4027bb16c9bc394"}
```

---

## Test: the content hash of other details

Other details give another hash.

### Case description

```yaml
gesBlock: case
id: hash-details-other
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "handle": "Bot", "contentHash": {"type": ":State", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "8"}}]}}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"contentHash": "3ea025bd1bb5bd4d87a6e91b8479f30ae64d0226d0b265d9af7d1f1779a64802"}
```

---

## Test: the content hash without the failure

An absent field gives another hash than a failure.

### Case description

```yaml
gesBlock: case
id: hash-nothing
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "handle": "Bot", "contentHash": {"type": ":State", "entries": []}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"contentHash": "8403ab2c348c2255a15cc991a46d86fc7fc3d4f431590d27bf37ea17c08da066"}
```

---

## Test: a failure in free data

A free Map takes no failure, so it hashes as a plain `nothing` in its place.

### Case description

```yaml
gesBlock: case
id: hash-free
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "handle": "Bot", "contentHash": {"type": ":State", "entries": [{"key": "free", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Failure", "tag": "x"}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"contentHash": "85565fd1be38c41ce41e5db886c351f7e0e96bdddddaed1d5f4ea42b721d18eb"}
```

---

## Test: a plain nothing in free data

It hashes like the failure of the case before.

### Case description

```yaml
gesBlock: case
id: hash-free-nothing
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "handle": "Bot", "contentHash": {"type": ":State", "entries": [{"key": "free", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Nothing"}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"contentHash": "85565fd1be38c41ce41e5db886c351f7e0e96bdddddaed1d5f4ea42b721d18eb"}
```

---

## Test: the change base of a failure

It is the encoding of the field, with the tag.

### Case description

```yaml
gesBlock: case
id: base-tag
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\nhandle @Unit of :Unit with id :Number integer between 0 and 15\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Unit\n}\n"], "root": "Unit", "network": "Game", "handle": "Unit", "changeBase": {"state": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "noPath"}}, {"key": "aim", "value": {"type": ":Nothing"}}]}, "path": "goal"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:01"}
```

---

## Test: the change base of another reason

It differs, so a request that saw another reason conflicts.

### Case description

```yaml
gesBlock: case
id: base-tag-other
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\nhandle @Unit of :Unit with id :Number integer between 0 and 15\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Unit\n}\n"], "root": "Unit", "network": "Game", "handle": "Unit", "changeBase": {"state": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "blocked"}}, {"key": "aim", "value": {"type": ":Nothing"}}]}, "path": "goal"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:03"}
```

---

## Test: the change base of details

The details belong to it.

### Case description

```yaml
gesBlock: case
id: base-details
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\nhandle @Unit of :Unit with id :Number integer between 0 and 15\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Unit\n}\n"], "root": "Unit", "network": "Game", "handle": "Unit", "changeBase": {"state": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Failure", "tag": "noPath", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}]}}}, {"key": "aim", "value": {"type": ":Nothing"}}]}, "path": "goal"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:3d00"}
```

---

## Test: the change base of a plain nothing

It differs from that of each failure.

### Case description

```yaml
gesBlock: case
id: base-nothing
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\nhandle @Unit of :Unit with id :Number integer between 0 and 15\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Unit\n}\n"], "root": "Unit", "network": "Game", "handle": "Unit", "changeBase": {"state": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "aim", "value": {"type": ":Nothing"}}]}, "path": "aim"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:01"}
```

---

## Test: the change base of a failure beside Nothing

It names its own alternative.

### Case description

```yaml
gesBlock: case
id: base-lost
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional }\nschema :Unit as {\n  id: :Number integer between 0 and 15 key\n  goal: :Number integer between 0 and 7 | :Failure(#noPath, #blocked) with :Why\n  aim: :Boolean | :Nothing | :Failure(#lost)\n}\nschema :Team as { units: :List(:Unit) max 4 }\nhandle @Unit of :Unit with id :Number integer between 0 and 15\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Game as {\n  server publishes :Tick latest\n  server owns @Unit\n}\n"], "root": "Unit", "network": "Game", "handle": "Unit", "changeBase": {"state": {"type": ":Unit", "entries": [{"key": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "goal", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "aim", "value": {"type": ":Failure", "tag": "lost"}}]}, "path": "aim"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"changeBase": "bytes:02"}
```

---

## Test: a store with failures

A store reads and prints them; a reference in the details is resolved, and each pinned hash follows the reason.

### Case description

```yaml
gesBlock: case
id: store-print
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "store": {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Bot)\na: [goal: :Failure(#noGroup, [cell: 3, peer: @Bot:b~])]\nb: [goal: :Failure(#expired)]\nc: [goal: 4, free: [x: :Failure(#gone)]]\n"}], "stores": [{"type": "Bot", "roots": [{"name": "content", "path": "all.gesd"}]}], "print": true}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "a", "handle": "@Bot:a~23586af9e82d47742f387166b3ec65ca591bc198e57a18499b6f9a11852b884f", "origin": {"root": "content", "path": "all.gesd", "line": 2, "column": 1}, "value": {"type": ":State", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "peer", "value": {"type": ":Handle", "value": "@Bot:b~3262580018ffcf9c622811bc3f1d76202e9b7c2ba2dc080289184975e387131e"}}]}}}]}}, {"id": "b", "handle": "@Bot:b~3262580018ffcf9c622811bc3f1d76202e9b7c2ba2dc080289184975e387131e", "origin": {"root": "content", "path": "all.gesd", "line": 3, "column": 1}, "value": {"type": ":State", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired"}}]}}, {"id": "c", "handle": "@Bot:c~b9cb2516f64e2ebb972f419752d7247efbdc9b647157a7e97af9efd87021ff65", "origin": {"root": "content", "path": "all.gesd", "line": 4, "column": 1}, "value": {"type": ":State", "entries": [{"key": "free", "value": {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Nothing"}}]}}, {"key": "goal", "value": {"type": ":Number.int64", "value": "4"}}]}}], "sources": [], "indexes": {}, "printed": ":Store(@Bot)\na: [:]\nb: [:]\nc: [free: [x: nothing], goal: 4]\n"}}
```

---

## Test: a tag outside the set in a store

The error stands at the tag.

### Case description

```yaml
gesBlock: case
id: store-tag
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "store": {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Bot)\na: [goal: :Failure(#gone)]\n"}], "stores": [{"type": "Bot", "roots": [{"name": "content", "path": "all.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.fieldType", "location": {"root": "content", "path": "all.gesd", "line": 2, "column": 20}, "fieldPath": "goal"}]}}
```

---

## Test: an unknown reference in details

The details take references like every record.

### Case description

```yaml
gesBlock: case
id: store-details-reference
schemaApi: {"sources": ["schema :Why as { cell: :Number integer between 0 and 255, peer: @Bot~ optional }\nschema :State as { goal: :Number integer between 0 and 7 | :Failure(#noGroup, #expired) with :Why optional, free: :Map optional }\nhandle @Bot of :State with id :Text max 8 versioned by hash(#ges)\n"], "store": {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Bot)\na: [goal: :Failure(#noGroup, [cell: 3, peer: @Bot:z~])]\n"}], "stores": [{"type": "Bot", "roots": [{"name": "content", "path": "all.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "store.unknownReference", "location": {"root": "content", "path": "all.gesd", "line": 2, "column": 46}, "suggestion": "a"}]}}
```
