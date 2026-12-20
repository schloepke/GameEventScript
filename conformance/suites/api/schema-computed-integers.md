---
formatVersion: 1
suiteId: api.schema-computed-integers
title: GES computed fields written integer
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES computed fields written integer

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies computed fields written `integer`: binding proves the expression whole and within Int64 from the declared
ranges of what it reads, the values stay exact beyond 2^53, and every other expression is refused at the part that may not be
whole or may leave Int64.

---

## Test: the values of integer fields

Every field is a whole number of the virtual machine, exact beyond 2^53 and up to the bounds of Int64.

### Case description

```yaml
gesBlock: case
id: values
schemaApi: {"sources": ["schema :Totals as {\n  checks: :List(:Check) max 4\n  bonus: :Number integer between 0 and 9 optional\n  seed: :Number integer between -1000 and 1000\n  free: :Number integer\n  lane: :Quantity(m) integer between 0m and 100m\n  passed: :Number integer computed by checks[:count check where check.passed]\n  points: :Number integer computed by checks[:sum check => check.double + check.notes[:sum]]\n  notes: :Number integer computed by checks[:sum check => check.notes[:count]]\n  offset: :Number integer computed by -seed * 2 + abs seed\n  extra: :Number integer optional computed by bonus * 3 - seed\n  kept: :Number integer computed by bonus default 5\n  low: :Number integer computed by min of free and 5\n  high: :Number integer computed by max of free and seed and 5\n  clamped: :Number integer computed by clamp free between seed and 100\n  width: :Quantity(m) integer computed by (lane * 2) when seed > 0, otherwise 0m\n  whole: :Number integer computed by 4294967296 * 2147483647 + (seed - abs seed)\n  top: :Number integer computed by 9223372036854775803 + checks[:count]\n  bottom: :Number integer computed by -9223372036854775807 - 1 when seed < 0, otherwise 9007199254740993\n  ratio: :Number computed by passed / checks[:count]\n}\nschema :Check as {\n  double: :Number integer computed by score * 2\n  score: :Number integer between -9 and 9\n  passed: :Boolean\n  notes: :List(:Number integer between 0 and 9) max 3\n}\n"], "root": "Totals", "encode": {"type": ":Totals", "entries": [{"key": "bonus", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "checks", "value": {"type": ":List", "items": [{"type": ":Check", "entries": [{"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "passed", "value": {"type": ":Boolean", "value": true}}, {"key": "score", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":Check", "entries": [{"key": "notes", "value": {"type": ":List", "items": []}}, {"key": "passed", "value": {"type": ":Boolean", "value": false}}, {"key": "score", "value": {"type": ":Number.int64", "value": "-2"}}]}, {"type": ":Check", "entries": [{"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}, {"type": ":Number.int64", "value": "9"}, {"type": ":Number.int64", "value": "9"}]}}, {"key": "passed", "value": {"type": ":Boolean", "value": true}}, {"key": "score", "value": {"type": ":Number.int64", "value": "9"}}]}]}}, {"key": "free", "value": {"type": ":Number.int64", "value": "9007199254740993"}}, {"key": "lane", "value": {"type": ":Quantity.int64", "value": "60", "unit": ":meter"}}, {"key": "seed", "value": {"type": ":Number.int64", "value": "7"}}]}, "decode": "630d3a90cfccf4be00000000000010001e"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "630d3a90cfccf4be00000000000010001e"}, "decoded": {"value": {"type": ":Totals", "entries": [{"key": "bonus", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "bottom", "value": {"type": ":Number.int64", "value": "9007199254740993"}}, {"key": "checks", "value": {"type": ":List", "items": [{"type": ":Check", "entries": [{"key": "double", "value": {"type": ":Number.int64", "value": "6"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "passed", "value": {"type": ":Boolean", "value": true}}, {"key": "score", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":Check", "entries": [{"key": "double", "value": {"type": ":Number.int64", "value": "-4"}}, {"key": "notes", "value": {"type": ":List", "items": []}}, {"key": "passed", "value": {"type": ":Boolean", "value": false}}, {"key": "score", "value": {"type": ":Number.int64", "value": "-2"}}]}, {"type": ":Check", "entries": [{"key": "double", "value": {"type": ":Number.int64", "value": "18"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}, {"type": ":Number.int64", "value": "9"}, {"type": ":Number.int64", "value": "9"}]}}, {"key": "passed", "value": {"type": ":Boolean", "value": true}}, {"key": "score", "value": {"type": ":Number.int64", "value": "9"}}]}]}}, {"key": "clamped", "value": {"type": ":Number.int64", "value": "100"}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "free", "value": {"type": ":Number.int64", "value": "9007199254740993"}}, {"key": "high", "value": {"type": ":Number.int64", "value": "9007199254740993"}}, {"key": "kept", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "lane", "value": {"type": ":Quantity.int64", "value": "60", "unit": ":meter"}}, {"key": "low", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "notes", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "offset", "value": {"type": ":Number.int64", "value": "-7"}}, {"key": "passed", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "52"}}, {"key": "ratio", "value": {"type": ":Number.binary64", "value": "0.6666666666666666"}}, {"key": "seed", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "top", "value": {"type": ":Number.int64", "value": "9223372036854775806"}}, {"key": "whole", "value": {"type": ":Number.int64", "value": "9223372032559808512"}}, {"key": "width", "value": {"type": ":Quantity.int64", "value": "120", "unit": ":meter"}}]}, "byteCount": 17}}
```

---

## Test: integer fields over absent and empty values

`extra` reads an absent field and is absent itself; the counts and sums of empty Lists are 0.

### Case description

```yaml
gesBlock: case
id: absent
schemaApi: {"sources": ["schema :Totals as {\n  checks: :List(:Check) max 4\n  bonus: :Number integer between 0 and 9 optional\n  seed: :Number integer between -1000 and 1000\n  free: :Number integer\n  lane: :Quantity(m) integer between 0m and 100m\n  passed: :Number integer computed by checks[:count check where check.passed]\n  points: :Number integer computed by checks[:sum check => check.double + check.notes[:sum]]\n  notes: :Number integer computed by checks[:sum check => check.notes[:count]]\n  offset: :Number integer computed by -seed * 2 + abs seed\n  extra: :Number integer optional computed by bonus * 3 - seed\n  kept: :Number integer computed by bonus default 5\n  low: :Number integer computed by min of free and 5\n  high: :Number integer computed by max of free and seed and 5\n  clamped: :Number integer computed by clamp free between seed and 100\n  width: :Quantity(m) integer computed by (lane * 2) when seed > 0, otherwise 0m\n  whole: :Number integer computed by 4294967296 * 2147483647 + (seed - abs seed)\n  top: :Number integer computed by 9223372036854775803 + checks[:count]\n  bottom: :Number integer computed by -9223372036854775807 - 1 when seed < 0, otherwise 9007199254740993\n  ratio: :Number computed by passed / checks[:count]\n}\nschema :Check as {\n  double: :Number integer computed by score * 2\n  score: :Number integer between -9 and 9\n  passed: :Boolean\n  notes: :List(:Number integer between 0 and 9) max 3\n}\n"], "root": "Totals", "encode": {"type": ":Totals", "entries": [{"key": "checks", "value": {"type": ":List", "items": []}}, {"key": "free", "value": {"type": ":Number.int64", "value": "-9223372036854775808"}}, {"key": "lane", "value": {"type": ":Quantity.int64", "value": "100", "unit": ":meter"}}, {"key": "seed", "value": {"type": ":Number.int64", "value": "-1000"}}]}, "decode": "0000000000000000004032"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "0000000000000000004032"}, "decoded": {"value": {"type": ":Totals", "entries": [{"key": "bonus", "value": {"type": ":Nothing"}}, {"key": "bottom", "value": {"type": ":Number.int64", "value": "-9223372036854775808"}}, {"key": "checks", "value": {"type": ":List", "items": []}}, {"key": "clamped", "value": {"type": ":Number.int64", "value": "-1000"}}, {"key": "extra", "value": {"type": ":Nothing"}}, {"key": "free", "value": {"type": ":Number.int64", "value": "-9223372036854775808"}}, {"key": "high", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "kept", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "lane", "value": {"type": ":Quantity.int64", "value": "100", "unit": ":meter"}}, {"key": "low", "value": {"type": ":Number.int64", "value": "-9223372036854775808"}}, {"key": "notes", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "offset", "value": {"type": ":Number.int64", "value": "3000"}}, {"key": "passed", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "ratio", "value": {"type": ":Nothing"}}, {"key": "seed", "value": {"type": ":Number.int64", "value": "-1000"}}, {"key": "top", "value": {"type": ":Number.int64", "value": "9223372036854775803"}}, {"key": "whole", "value": {"type": ":Number.int64", "value": "9223372032559806512"}}, {"key": "width", "value": {"type": ":Quantity.int64", "value": "0", "unit": ":meter"}}]}, "byteCount": 11}}
```

---

## Test: the corners of a polygon

The points of a Poly are counted.

### Case description

```yaml
gesBlock: case
id: corners
schemaApi: {"sources": ["schema :Zone as {\n  shape: :Poly max 5\n  corners: :Number integer computed by shape.points[:count]\n  edges: :Number integer computed by max of corners - 1 and 0\n}\n"], "root": "Zone", "encode": {"type": ":Zone", "entries": [{"key": "shape", "value": {"type": ":Poly", "points": [{"type": ":Point", "x": "0", "y": "0", "z": "0"}, {"type": ":Point", "x": "1", "y": "0", "z": "0"}, {"type": ":Point", "x": "2", "y": "0", "z": "0"}]}}]}, "decode": "0300000000000000000000000000000000000000000080ff01000000000000000000000000000000020000000000000000"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "0300000000000000000000000000000000000000000080ff01000000000000000000000000000000020000000000000000"}, "decoded": {"value": {"type": ":Zone", "entries": [{"key": "corners", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "edges", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "shape", "value": {"type": ":Poly", "points": [{"type": ":Point", "x": "0", "y": "0", "z": "0"}, {"type": ":Point", "x": "1", "y": "0", "z": "0"}, {"type": ":Point", "x": "2", "y": "0", "z": "0"}]}}]}, "byteCount": 49}}
```

---

## Test: double negation, an unread variable and a part that may be absent

Generated code compiles each of them without a warning.

### Case description

```yaml
gesBlock: case
id: plain
schemaApi: {"sources": ["model(more) schema :More as {\n  active: :Boolean\n  items: :List(:Number integer between 0 and 9) max 4\n  spare: :Part optional\n  twice: :Boolean computed by not not active\n  flat: :Number computed by items[:sum n => 2]\n  share: :Number computed by spare.width / 2 default 0\n}\nschema :Part as { width: :Number integer between 0 and 9 }\n"], "root": "More", "encode": {"type": ":More", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "items", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}, {"key": "spare", "value": {"type": ":Part", "entries": [{"key": "width", "value": {"type": ":Number.int64", "value": "5"}}]}}]}, "decode": "17320b"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "17320b"}, "decoded": {"value": {"type": ":More", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "flat", "value": {"type": ":Number.int64", "value": "6"}}, {"key": "items", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}, {"key": "share", "value": {"type": ":Number.binary64", "value": "2.5"}}, {"key": "spare", "value": {"type": ":Part", "entries": [{"key": "width", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "twice", "value": {"type": ":Boolean", "value": true}}]}, "byteCount": 3}}
```

---

## Test: the canonical form

`integer` stands after the type and its unit; `with` takes it along.

### Case description

```yaml
gesBlock: case
id: canonical
schemaApi: {"sources": ["schema :Sum as {\n  with :Base without (skipped)\n  with :Other all optional\n  total: :Number integer computed by items[:sum item => item.twice]\n}\nschema :Base as {\n  skipped: :Number integer computed by 1\n  items: :List(:Item) max 4\n  count: :Number integer computed by items[:count]\n  far: :Quantity(m) integer optional computed by reach * 2\n  reach: :Quantity(m) integer between 0m and 9m optional\n  plain: :Number computed by 2\n}\nschema :Other as {\n  size: :Number integer between 0 and 9\n  bigger: :Number integer computed by size + 1\n}\nschema :Item as {\n  n: :Number integer between 0 and 9\n  twice: :Number integer computed by n * 2\n}\n"], "root": "Sum", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Sum\nfield items List(Item) max 4\nfield reach Quantity(meter) integer between 0e0 9e0 optional\nfield size Number integer between 0e0 9e0 optional\ncomputed count Number integer (count (field items))\ncomputed far Quantity(meter) integer optional (multiply (field reach) (number 2e0))\ncomputed plain Number (number 2e0)\ncomputed bigger Number integer optional (add (field size) (number 1e0))\ncomputed total Number integer (sum (field items) (item twice))\nschema Item\nfield n Number integer between 0e0 9e0\ncomputed twice Number integer (multiply (field n) (number 2e0))\n"}
```

---

## Test: a whole value at an integer field

The path selects a whole number.

### Case description

```yaml
gesBlock: case
id: document
schemaApi: {"sources": ["schema :View as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\nschema :Flow as { steps: :List(:Number) max 4, whole: :Number integer computed by steps[:count], plain: :Number computed by steps[:count] }\n"], "document": ":Schema(:View)\nsource: :Flow\npath: 'whole'\nvalue: 2\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a fraction at an integer field

A value at an integer field is whole, as at a stored one.

### Case description

```yaml
gesBlock: case
id: document-fraction
schemaApi: {"sources": ["schema :View as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\nschema :Flow as { steps: :List(:Number) max 4, whole: :Number integer computed by steps[:count], plain: :Number computed by steps[:count] }\n"], "document": ":Schema(:View)\nsource: :Flow\npath: 'whole'\nvalue: 2.5\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 4, "column": 8}}}
```

---

## Test: a fraction at a computed field without integer

Without `integer` the field may hold a fraction, although this expression gives none.

### Case description

```yaml
gesBlock: case
id: document-plain
schemaApi: {"sources": ["schema :View as { source: :Type schema, path: :Text max 32 path in source, value: type at path }\nschema :Flow as { steps: :List(:Number) max 4, whole: :Number integer computed by steps[:count], plain: :Number computed by steps[:count] }\n"], "document": ":Schema(:View)\nsource: :Flow\npath: 'plain'\nvalue: 2.5\n"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a division

A quotient may have a fraction, even where its operands never give one.

### Case description

```yaml
gesBlock: case
id: division
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by 4 / 2 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 333}}
```

---

## Test: a power

Only sums, differences and products of whole numbers are whole.

### Case description

```yaml
gesBlock: case
id: power
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by sqrt 4 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 333}}
```

---

## Test: a rounding

A function gives no integer, not even a rounding one.

### Case description

```yaml
gesBlock: case
id: rounding
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by 1 + floor f }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 337}}
```

---

## Test: the length of a Vector

The length of a Vector is a root.

### Case description

```yaml
gesBlock: case
id: length
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Quantity(m) integer computed by abs v }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 338}}
```

---

## Test: a fraction literal

A literal with a fraction is not whole.

### Case description

```yaml
gesBlock: case
id: literal
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by d * 0.5 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 337}}
```

---

## Test: a stored field without integer

The field may hold a fraction.

### Case description

```yaml
gesBlock: case
id: stored
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by d + f }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 337}}
```

---

## Test: a computed field without integer

The field is declared without `integer`, whatever its expression gives.

### Case description

```yaml
gesBlock: case
id: computed
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by d + c }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 337}}
```

---

## Test: one branch of a choice

Every branch is whole.

### Case description

```yaml
gesBlock: case
id: choice
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by d when n > 2, f when n > 1, otherwise 0 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 347}}
```

---

## Test: a fallback

The fallback is whole too.

### Case description

```yaml
gesBlock: case
id: fallback
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by o default f }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 343}}
```

---

## Test: a percentage beside a number

A percentage of a number is not whole.

### Case description

```yaml
gesBlock: case
id: percentage-operand
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by d + 50% }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 333}}
```

---

## Test: elements without integer

The elements of the List may have fractions.

### Case description

```yaml
gesBlock: case
id: elements
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by fs[:sum] }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 335}}
```

---

## Test: a projection without integer

The projected value may have a fraction.

### Case description

```yaml
gesBlock: case
id: projection
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by fs[:sum item => item * 2] }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 349}}
```

---

## Test: a sum of fields without a range

Two fields without a range may add to more than Int64.

### Case description

```yaml
gesBlock: case
id: sum-range
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by n + n }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 333}}
```

---

## Test: a product without a range

The product may leave Int64.

### Case description

```yaml
gesBlock: case
id: product-range
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by 1 + n * 2 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 337}}
```

---

## Test: the negation of the lowest integer

-2^63 has no negation within Int64.

### Case description

```yaml
gesBlock: case
id: negation-range
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by -n }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 333}}
```

---

## Test: the absolute value of the lowest integer

-2^63 has no absolute value within Int64.

### Case description

```yaml
gesBlock: case
id: abs-range
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by abs n }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 333}}
```

---

## Test: the sum of elements without a range

Four elements may add to more than Int64.

### Case description

```yaml
gesBlock: case
id: elements-range
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by ns[:sum] }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 335}}
```

---

## Test: one beyond Int64

The highest value of `d` is one too many.

### Case description

```yaml
gesBlock: case
id: beyond
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by 9223372036854775799 + d }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 333}}
```

---

## Test: a List without a max

A List without a max is taken to hold up to 2147483647 elements.

### Case description

```yaml
gesBlock: case
id: free-range
schemaApi: {"sources": ["schema :A as { n: :Number integer, d: :Number integer between -9 and 9, f: :Number between 0 and 9 step 0.5, o: :Number integer between 0 and 9 optional, c: :Number computed by 2, ns: :List(:Number integer) max 4, fs: :List(:Number) max 4, free: :List(:Number integer between 0 and 9), v: :Vector(m), x: :Number integer computed by free[:sum item => item * 1000000000] }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 337}}
```

---

## Test: a parameter as a bound

A parameter may have any value, so the field has no range for the proof.

### Case description

```yaml
gesBlock: case
id: parameter
schemaApi: {"sources": ["parameter high: :Number\nschema :A as { n: :Number integer between 0 and high, x: :Number integer computed by n + 1 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 2, "column": 86}}
```

---

## Test: an integer Percentage

Only a Number or Quantity is an integer.

### Case description

```yaml
gesBlock: case
id: percentage
schemaApi: {"sources": ["schema :A as { x: :Percentage integer computed by 5% }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 16}}
```

---

## Test: an integer Boolean

A Boolean is no integer.

### Case description

```yaml
gesBlock: case
id: boolean
schemaApi: {"sources": ["schema :A as { x: :Boolean integer computed by true }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 28}}
```

---

## Test: a range of a computed field

`integer` is the only constraint of a computed field.

### Case description

```yaml
gesBlock: case
id: range
schemaApi: {"sources": ["schema :A as { x: :Number integer between 0 and 9 computed by 5 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 16}}
```

---

## Test: the rest of the proof is in order of the reads

`total` reads an integer field that another schema declares later and cannot prove, which is reported there.

### Case description

```yaml
gesBlock: case
id: later
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 4, total: :Number integer computed by bs[:sum b => b.x] }\nschema :B as { f: :Number, x: :Number integer computed by f }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 2, "column": 59}}
```
