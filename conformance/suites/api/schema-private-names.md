---
formatVersion: 1
suiteId: api.schema-private-names
title: GES schema fields named like internal members of generated code
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES schema fields named like internal members of generated code

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite gives ordinary and computed fields the names that generated code uses for its internal members and helpers, such as
`same`, `busy` and `paths`. No such name is reserved, so their bytes and values follow from the schema alone, in the Runtime and in
the code that `scripts/test-generated-schemas.py` generates for them. A last case compares whole numbers of a List in selectors.

---

## Test: ordinary fields

Text and List fields take the names of internal members, and `tLength` and `itemsPool` those of the storage beside
`t` and `items`.

### Case description

```yaml
gesBlock: case
id: ordinary
schemaApi: {"sources": ["schema :Names as {\n  same: :Text max 3\n  busy: :Text max 3 optional\n  holds: :List(:Item) max 3\n  mark: :Text max 3\n  paths: :Number integer between 0 and 15\n  readFields: :Text max 3\n  writeFields: :List(:Text max 3) max 3\n  t: :Text max 3\n  tLength: :Text max 3\n  items: :List(:Item) max 3\n  itemsPool: :Text max 3\n}\nschema :Item as { key: :Text max 3 }\n"], "root": "Names", "encode": {"type": ":Names", "entries": [{"key": "busy", "value": {"type": ":Text", "value": "b"}}, {"key": "holds", "value": {"type": ":List", "items": [{"type": ":Item", "entries": [{"key": "key", "value": {"type": ":Text", "value": "c"}}]}]}}, {"key": "items", "value": {"type": ":List", "items": [{"type": ":Item", "entries": [{"key": "key", "value": {"type": ":Text", "value": "i"}}]}]}}, {"key": "itemsPool", "value": {"type": ":Text", "value": "j"}}, {"key": "mark", "value": {"type": ":Text", "value": "d"}}, {"key": "paths", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "readFields", "value": {"type": ":Text", "value": "e"}}, {"key": "same", "value": {"type": ":Text", "value": "a"}}, {"key": "t", "value": {"type": ":Text", "value": "h"}}, {"key": "tLength", "value": {"type": ":Text", "value": "l"}}, {"key": "writeFields", "value": {"type": ":List", "items": [{"type": ":Text", "value": "f"}, {"type": ":Text", "value": "g"}]}}]}, "decode": "854dacc622abcaccacb3d062abb4d400"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "854dacc622abcaccacb3d062abb4d400"}, "decoded": {"value": {"type": ":Names", "entries": [{"key": "busy", "value": {"type": ":Text", "value": "b"}}, {"key": "holds", "value": {"type": ":List", "items": [{"type": ":Item", "entries": [{"key": "key", "value": {"type": ":Text", "value": "c"}}]}]}}, {"key": "items", "value": {"type": ":List", "items": [{"type": ":Item", "entries": [{"key": "key", "value": {"type": ":Text", "value": "i"}}]}]}}, {"key": "itemsPool", "value": {"type": ":Text", "value": "j"}}, {"key": "mark", "value": {"type": ":Text", "value": "d"}}, {"key": "paths", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "readFields", "value": {"type": ":Text", "value": "e"}}, {"key": "same", "value": {"type": ":Text", "value": "a"}}, {"key": "t", "value": {"type": ":Text", "value": "h"}}, {"key": "tLength", "value": {"type": ":Text", "value": "l"}}, {"key": "writeFields", "value": {"type": ":List", "items": [{"type": ":Text", "value": "f"}, {"type": ":Text", "value": "g"}]}}]}, "byteCount": 16}}
```

---

## Test: computed fields

Each expression reads an integer beyond 2^53, so generated code keeps its exact value in an internal method of the field.

### Case description

```yaml
gesBlock: case
id: computed
schemaApi: {"sources": ["schema :Names as {\n  n: :Number integer\n  numbers: :List(:Number integer) max 3\n  same: :Number computed by n * 2 + 1\n  busy: :Number computed by n + 1\n  sharingLists: :Number computed by numbers[:sum number => number * 2]\n  holds: :Number computed by n - 2\n  mark: :Boolean computed by n * 3 > 5\n  paths: :Number computed by same + busy\n  key: :Number computed by n - 1\n  readFields: :Number computed by n * n\n  writeFields: :Number computed by -n\n  value: :Number computed by n + 0.5\n}\n"], "root": "Names", "encode": {"type": ":Names", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "9007199254740993"}}, {"key": "numbers", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "-5"}]}}]}, "decode": "01000000000020000e00000000000000ecffffffffffffff03"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "01000000000020000e00000000000000ecffffffffffffff03"}, "decoded": {"value": {"type": ":Names", "entries": [{"key": "busy", "value": {"type": ":Number.int64", "value": "9007199254740994"}}, {"key": "holds", "value": {"type": ":Number.int64", "value": "9007199254740991"}}, {"key": "key", "value": {"type": ":Number.int64", "value": "9007199254740992"}}, {"key": "mark", "value": {"type": ":Boolean", "value": true}}, {"key": "n", "value": {"type": ":Number.int64", "value": "9007199254740993"}}, {"key": "numbers", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "-5"}]}}, {"key": "paths", "value": {"type": ":Number.int64", "value": "27021597764222981"}}, {"key": "readFields", "value": {"type": ":Number.binary64", "value": "8.112963841460668e31"}}, {"key": "same", "value": {"type": ":Number.int64", "value": "18014398509481987"}}, {"key": "sharingLists", "value": {"type": ":Number.int64", "value": "-4"}}, {"key": "value", "value": {"type": ":Number.int64", "value": "9007199254740992"}}, {"key": "writeFields", "value": {"type": ":Number.int64", "value": "-9007199254740993"}}]}, "byteCount": 25}}
```

---

## Test: conditions on integer elements

A selector compares the elements themselves, whole numbers of which some exceed 2^53 by one.

### Case description

```yaml
gesBlock: case
id: elements
schemaApi: {"sources": ["schema :Readings as {\n  small: :List(:Number integer between 0 and 9) max 4\n  large: :List(:Number integer) max 4\n  high: :Number integer computed by small[:count value where value > 3]\n  exact: :Number integer computed by large[:count value where value > 9007199254740992]\n  any: :Boolean computed by large[:any value where value + 1 > 9007199254740993]\n}\n"], "root": "Readings", "encode": {"type": ":Readings", "entries": [{"key": "large", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740992"}, {"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "small", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "9"}]}}]}, "decode": "1b4a0100000000008000040000000000800000"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "1b4a0100000000008000040000000000800000"}, "decoded": {"value": {"type": ":Readings", "entries": [{"key": "any", "value": {"type": ":Boolean", "value": true}}, {"key": "exact", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "high", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "large", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740992"}, {"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "small", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "9"}]}}]}, "byteCount": 19}}
```
