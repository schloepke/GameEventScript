---
formatVersion: 1
suiteId: api.schema-id-values
title: GES handle ids of several values
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES handle ids of several values

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies handle types whose id is a List of scalars or a record
([Ids of several values](../../../specs/Schemas.md#ids-of-several-values)): the declarations and their refusals, canonical
form and hash, the canonical text each value gives, the texts that are ids, and the ids on the wire, in documents and in store files.

---

## Test: the canonical form of a List id

The List writes as `set`, its max and the element type of the named type.

### Case description

```yaml
gesBlock: case
id: id-set-canonical
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nhandle @WorkflowList of :State with id :List(:TagName) max 8 versioned by revision\n"], "handle": "WorkflowList"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowList\nid set 8 Text max 24\nversion revision Number integer\n", "hash": "cb38db6a24db08a5"}}
```

---

## Test: the canonical form of a record id

The fields write as in their schema, in one line and without its name.

### Case description

```yaml
gesBlock: case
id: id-record-canonical
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nschema :WorkflowQuery as {\n  tags: :List(:TagName) max 8\n  text: :Text max 64 optional\n  state: :Tag(#active, #archived) optional\n  within: :Quantity(m) integer between 0m and 500km optional\n  price: :Number between 0 and 100000 step 0.01 optional\n  page: :Number integer between 1 and 10000 default 1\n}\nhandle @WorkflowPage of :State with id :WorkflowQuery versioned by revision\n"], "handle": "WorkflowPage"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowPage\nid record { tags List(Text max 24) max 8 ; text Text max 64 optional ; state Tag(#active #archived) optional ; within Quantity(meter) integer between 0e0 5e5 optional ; price Number between 0e0 1e5 step 1e-2 optional ; page Number integer between 1e0 1e4 default 1e0 }\nversion revision Number integer\n", "hash": "78ff47ad11dcdfc8"}}
```

---

## Test: another name of the id schema and another state

Neither the name of the id's schema nor the state is part of the hash.

### Case description

```yaml
gesBlock: case
id: id-record-renamed
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nschema :Query as {\n  tags: :List(:TagName) max 8\n  text: :Text max 64 optional\n  state: :Tag(#active, #archived) optional\n  within: :Quantity(m) integer between 0m and 500km optional\n  price: :Number between 0 and 100000 step 0.01 optional\n  page: :Number integer between 1 and 10000 default 1\n}\nschema :Other as { m: :Boolean }\nhandle @WorkflowPage of :Other with id :Query versioned by revision\n"], "handle": "WorkflowPage"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowPage\nid record { tags List(Text max 24) max 8 ; text Text max 64 optional ; state Tag(#active #archived) optional ; within Quantity(meter) integer between 0e0 5e5 optional ; price Number between 0e0 1e5 step 1e-2 optional ; page Number integer between 1e0 1e4 default 1e0 }\nversion revision Number integer\n", "hash": "78ff47ad11dcdfc8"}}
```

---

## Test: a record id with taken fields

Fields that `with` copies stand where they are taken; `untrimmed` does not write, since no id is trimmed.

### Case description

```yaml
gesBlock: case
id: id-record-taken
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Paged as { page: :Number integer between 1 and 10 }\nschema :Q as { with :Paged\n label: :Text max 4 untrimmed\n kinds: :List(:Tag(#b, #a)) max 2 }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle X\nid record { page Number integer between 1e0 1e1 ; label Text max 4 ; kinds List(Tag(#b #a)) max 2 }\nversion none\n", "hash": "627f8d95c84c6b98"}}
```

---

## Test: a List id through named types

A named type of one List is that List.

### Case description

```yaml
gesBlock: case
id: id-set-named
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\ntype :Tags as :TagSet\ntype :TagSet as :List(:Tag(#a, #b)) max 2\nhandle @X of :State with id :Tags\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle X\nid set 2 Tag(#a #b)\nversion none\n", "hash": "93d6e3b2fd7d4853"}}
```

---

## Test: a type with a root whose id holds several values

The root's declaration holds the form.

### Case description

```yaml
gesBlock: case
id: id-values-attached
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nhandle @WorkflowList of :State with id :List(:TagName) max 8 versioned by revision\nhandle @Note of :State attached to @WorkflowList with part :Number integer between 0 and 9\n"], "handle": "Note"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle Note attached WorkflowList\npart Number integer between 0e0 9e0\nhandle WorkflowList\nid set 8 Text max 24\nversion revision Number integer\n", "hash": "902970da4d478029"}}
```

---

## Test: the longest text a List id may have

One Text of 682 bytes takes 6 bytes each when it is all control characters: 4096 bytes with its quotes and brackets.

### Case description

```yaml
gesBlock: case
id: id-longest
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 682) max 1\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle X\nid set 1 Text max 682\nversion none\n", "hash": "b5925aca48e2821d"}}
```

---

## Test: a List id that is too long

Its longest text has 4102 bytes.

### Case description

```yaml
gesBlock: case
id: id-refused-too-long
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 683) max 1\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a record id that is too long

Its longest text has 4098 bytes: `{"n":` and the Text.

### Case description

```yaml
gesBlock: case
id: id-refused-record-too-long
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { n: :Text max 682 }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a List id without max

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-list-max
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Boolean)\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a fixed List as id

A set has no fixed count.

### Case description

```yaml
gesBlock: case
id: id-refused-list-exactly
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 4) exactly 2\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a List id of Texts without max

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-element-max
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text) max 4\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a List id of Booleans

A List holds Texts, Tags or numbers.

### Case description

```yaml
gesBlock: case
id: id-refused-element-boolean
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Boolean) max 2\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a List id of a union

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-element-union
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 4 | :Number integer between 0 and 9) max 2\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a List id of records

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-element-schema
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { n: :Boolean }\nhandle @X of :State with id :List(:Q) max 2\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a List id of numbers without a range

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-element-range
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Number integer) max 2\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a List id of numbers without a step

A number without `integer` needs a `step`, so that each value has one spelling.

### Case description

```yaml
gesBlock: case
id: id-refused-element-step
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Number between 0 and 1) max 2\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: an id with a wrapping field

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-wrapping
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { bearing: :Quantity(°) wrapping between 0° and 360° step 1° }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: an id with an open Tag

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-open-tag
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { kind: :Tag max 8 }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: an id with a nested record

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-nested
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Inner as { n: :Boolean }\nschema :Q as { inner: :Inner }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: an id with a union field

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-union-field
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { a: :Boolean | :Text max 4 }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: an id with a handle field

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-handle-field
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @Y of :State with id :Text max 4\nschema :Q as { y: @Y }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: an id with a computed field

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-computed
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { n: :Number integer between 0 and 9\n m: :Number computed by n + 1 }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: an id with a key field

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-key-field
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { n: :Number integer between 0 and 9 key }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: an id of a schema without fields

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-empty
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { }\nhandle @X of :State with id :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a part of several values

Only an id holds several values.

### Case description

```yaml
gesBlock: case
id: id-refused-part
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @Y of :State with id :Text max 4\nhandle @X of :State attached to @Y with part :List(:Text max 4) max 2\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: a part of a schema

The declaration is refused.

### Case description

```yaml
gesBlock: case
id: id-refused-part-schema
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as { n: :Boolean }\nhandle @Y of :State with id :Text max 4\nhandle @X of :State attached to @Y with part :Q\n"], "handle": "X"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle"}}
```

---

## Test: ids of a set of Texts

The order and repeats of the List do not count; the text lists each once by scalar value, with the escapes of JSON. Reading a text gives the sorted List. A List with more than `max` different elements, a Text beyond its max, another element and another value are refused.

### Case description

```yaml
gesBlock: case
id: id-set-text
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3\n"], "handle": "X", "ids": {"values": [{"type": ":List", "items": [{"type": ":Text", "value": "b"}, {"type": ":Text", "value": "a"}]}, {"type": ":List", "items": [{"type": ":Text", "value": "a"}, {"type": ":Text", "value": "b"}, {"type": ":Text", "value": "a"}, {"type": ":Text", "value": "b"}, {"type": ":Text", "value": "a"}]}, {"type": ":List", "items": []}, {"type": ":List", "items": [{"type": ":Text", "value": "\"\\/"}, {"type": ":Text", "value": "\n\t\u001f"}, {"type": ":Text", "value": "\u007f \u00e9"}]}, {"type": ":List", "items": [{"type": ":Text", "value": "\ud83d\ude00"}, {"type": ":Text", "value": "\uffee"}, {"type": ":Text", "value": "z"}]}, {"type": ":List", "items": [{"type": ":Text", "value": ""}]}, {"type": ":List", "items": [{"type": ":Text", "value": "a"}, {"type": ":Text", "value": "b"}, {"type": ":Text", "value": "c"}, {"type": ":Text", "value": "d"}]}, {"type": ":List", "items": [{"type": ":Text", "value": "123456789"}]}, {"type": ":List", "items": [{"type": ":Text", "value": "\u00e9\u00e9\u00e9\u00e9"}, {"type": ":Text", "value": "\u00e9\u00e9\u00e9\u00e9\u00e9"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}, {"type": ":List", "items": [{"type": ":Tag", "value": "a"}]}, {"type": ":Text", "value": "a"}, {"type": ":Text", "value": "[\"a\"]"}, {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Text", "value": "a"}}]}, {"type": ":Nothing"}], "texts": ["[\"a\",\"b\"]", "[]", "[\"\\u000a\\u0009\\u001f\",\"\\\"\\\\/\",\"\u007f \u00e9\"]", "[\"z\",\"\uffee\",\"\ud83d\ude00\"]", "[\"b\",\"a\"]", "[\"a\",\"a\"]", "[\"a\", \"b\"]", "[\"a\",\"b\"] ", "[\"a\",\"b\"", "[\"a\",]", "[\"\\n\"]", "[\"\\u000A\"]", "[\"\\u0041\"]", "[\"\\/\"]", "[\"\n\"]", "[\"123456789\"]", "[\"a\",\"b\",\"c\",\"d\"]", "[\"\ud83d\ude00\",\"\uffee\"]", "", "a", "[1]", "[null]", "{}"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": ["[\"a\",\"b\"]", "[\"a\",\"b\"]", "[]", "[\"\\u000a\\u0009\\u001f\",\"\\\"\\\\/\",\"\u007f \u00e9\"]", "[\"z\",\"\uffee\",\"\ud83d\ude00\"]", "[\"\"]", null, null, null, null, null, null, null, null, null], "texts": [{"type": ":List", "items": [{"type": ":Text", "value": "a"}, {"type": ":Text", "value": "b"}]}, {"type": ":List", "items": []}, {"type": ":List", "items": [{"type": ":Text", "value": "\n\t\u001f"}, {"type": ":Text", "value": "\"\\/"}, {"type": ":Text", "value": "\u007f \u00e9"}]}, {"type": ":List", "items": [{"type": ":Text", "value": "z"}, {"type": ":Text", "value": "\uffee"}, {"type": ":Text", "value": "\ud83d\ude00"}]}, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null]}}
```

---

## Test: ids of a set of Tags

Tags order by their names, not as declared, and write as JSON strings.

### Case description

```yaml
gesBlock: case
id: id-set-tags
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Tag(#west, #east, #north)) max 3\n"], "handle": "X", "ids": {"values": [{"type": ":List", "items": [{"type": ":Tag", "value": "west"}, {"type": ":Tag", "value": "north"}, {"type": ":Tag", "value": "east"}, {"type": ":Tag", "value": "west"}]}, {"type": ":List", "items": [{"type": ":Tag", "value": "south"}]}, {"type": ":List", "items": [{"type": ":Text", "value": "west"}]}], "texts": ["[\"east\",\"west\"]", "[\"west\",\"east\"]", "[\"south\"]", "[\"#east\"]"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": ["[\"east\",\"north\",\"west\"]", null, null], "texts": [{"type": ":List", "items": [{"type": ":Tag", "value": "east"}, {"type": ":Tag", "value": "west"}]}, null, null, null]}}
```

---

## Test: ids of a set of numbers

Numbers order by value. A stepped number is rounded as a field is, so two that round alike are one; a whole binary64 is an integer.

### Case description

```yaml
gesBlock: case
id: id-set-numbers
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Number between -1 and 1 step 0.1) max 3\nhandle @Y of :State with id :List(:Number integer between -20 and 20) max 4\n"], "handle": "X", "ids": {"values": [{"type": ":List", "items": [{"type": ":Number.binary64", "value": "0.5"}, {"type": ":Number.binary64", "value": "-0.5"}, {"type": ":Number.binary64", "value": "0.1"}]}, {"type": ":List", "items": [{"type": ":Number.binary64", "value": "0.30000000000000004"}, {"type": ":Number.binary64", "value": "0.3"}, {"type": ":Number.binary64", "value": "0.34"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "0"}, {"type": ":Number.int64", "value": "-1"}]}, {"type": ":List", "items": [{"type": ":Number.binary64", "value": "0"}, {"type": ":Number.binary64", "value": "0.04"}]}, {"type": ":List", "items": [{"type": ":Number.binary64", "value": "1.04"}]}, {"type": ":List", "items": [{"type": ":Number.binary64", "value": "NaN"}]}, {"type": ":List", "items": [{"type": ":Quantity.int64", "value": "1", "unit": ":meter"}]}], "texts": ["[-0.5,0.1,0.5]", "[0.30000000000000004]", "[0.5,0.1]", "[-0]", "[0.10]", "[.1]", "[1e-1]", "[1.1]", "[1.0]", "[0.15]"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": ["[-0.5,0.1,0.5]", "[0.3]", "[-1,0,1]", "[0]", null, null, null], "texts": [{"type": ":List", "items": [{"type": ":Number.binary64", "value": "-0.5"}, {"type": ":Number.binary64", "value": "0.1"}, {"type": ":Number.binary64", "value": "0.5"}]}, null, null, null, null, null, null, null, null, null]}}
```

---

## Test: ids of a set of integers

They order by value, not by their text.

### Case description

```yaml
gesBlock: case
id: id-set-integers
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Number integer between -20 and 20) max 4\n"], "handle": "X", "ids": {"values": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "9"}, {"type": ":Number.int64", "value": "-3"}, {"type": ":Number.binary64", "value": "2"}]}, {"type": ":List", "items": [{"type": ":Number.binary64", "value": "2.5"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "21"}]}], "texts": ["[-3,2,9,10]", "[10,9]", "[+1]", "[01]", "[1,1]", "[2.0]", "[-21]"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": ["[-3,2,9,10]", null, null], "texts": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "-3"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "9"}, {"type": ":Number.int64", "value": "10"}]}, null, null, null, null, null, null]}}
```

---

## Test: ids of a record

Fields write in declared order whatever order they are given in. An absent optional field is left out, a default is always written, also for a field given as nothing. A Map of the fields makes the same id as the Record; an unknown field, a Record of another type and a missing field are refused.

### Case description

```yaml
gesBlock: case
id: id-record
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nschema :WorkflowQuery as {\n  tags: :List(:TagName) max 8\n  text: :Text max 64 optional\n  state: :Tag(#active, #archived) optional\n  within: :Quantity(m) integer between 0m and 500km optional\n  price: :Number between 0 and 100000 step 0.01 optional\n  page: :Number integer between 1 and 10000 default 1\n}\nhandle @WorkflowPage of :State with id :WorkflowQuery versioned by revision\n"], "handle": "WorkflowPage", "ids": {"values": [{"type": ":WorkflowQuery", "entries": [{"key": "page", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "Partner"}, {"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}}]}, {"type": ":Map", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}]}, {"type": ":Map", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "page", "value": {"type": ":Nothing"}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "text", "value": {"type": ":Nothing"}}, {"key": "page", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "text", "value": {"type": ":Text", "value": "a\"b"}}, {"key": "state", "value": {"type": ":Tag", "value": "archived"}}, {"key": "within", "value": {"type": ":Quantity.int64", "value": "1500", "unit": ":meter"}}, {"key": "price", "value": {"type": ":Number.binary64", "value": "19.994999"}}, {"key": "page", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "price", "value": {"type": ":Number.binary64", "value": "0.30000000000000004"}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "page", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "other", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":Other", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "page", "value": {"type": ":Number.int64", "value": "0"}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "within", "value": {"type": ":Number.int64", "value": "5"}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "state", "value": {"type": ":Tag", "value": "gone"}}]}, {"type": ":List", "items": []}], "texts": ["{\"tags\":[\"Draft\",\"Partner\"],\"page\":2}", "{\"tags\":[],\"text\":\"a\\\"b\",\"state\":\"archived\",\"within\":1500,\"price\":19.99,\"page\":3}", "{\"tags\":[]}", "{\"page\":1,\"tags\":[]}", "{\"tags\":[],\"page\":1,\"page\":1}", "{\"tags\":[],\"text\":null,\"page\":1}", "{\"tags\":[],\"other\":1,\"page\":1}", "{ \"tags\":[],\"page\":1}", "{\"tags\":[],\"page\":1,}", "{\"tags\":[],\"page\":1}}", "{\"tags\":[],\"page\":10001}", "{\"tags\":[],\"price\":19.991,\"page\":1}", "{\"tags\":[\"b\",\"a\"],\"page\":1}"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": ["{\"tags\":[\"Draft\",\"Partner\"],\"page\":2}", "{\"tags\":[],\"page\":1}", "{\"tags\":[],\"page\":1}", "{\"tags\":[],\"page\":1}", "{\"tags\":[],\"text\":\"a\\\"b\",\"state\":\"archived\",\"within\":1500,\"price\":19.99,\"page\":3}", "{\"tags\":[],\"price\":0.3,\"page\":1}", null, null, null, null, null, null, null], "texts": [{"type": ":WorkflowQuery", "entries": [{"key": "page", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "price", "value": {"type": ":Nothing"}}, {"key": "state", "value": {"type": ":Nothing"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "Draft"}, {"type": ":Text", "value": "Partner"}]}}, {"key": "text", "value": {"type": ":Nothing"}}, {"key": "within", "value": {"type": ":Nothing"}}]}, {"type": ":WorkflowQuery", "entries": [{"key": "page", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "price", "value": {"type": ":Number.binary64", "value": "19.99"}}, {"key": "state", "value": {"type": ":Tag", "value": "archived"}}, {"key": "tags", "value": {"type": ":List", "items": []}}, {"key": "text", "value": {"type": ":Text", "value": "a\"b"}}, {"key": "within", "value": {"type": ":Quantity.int64", "value": "1500", "unit": ":meter"}}]}, null, null, null, null, null, null, null, null, null, null, null]}}
```

---

## Test: numbers of a record id

Numbers are bare, in the base unit of their type: `5km` is 5000 and 5% is 0.05. A value halfway between two steps rounds as on the wire, to the even one; the range is checked before the rounding.

### Case description

```yaml
gesBlock: case
id: id-record-numbers
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Q as {\n  far: :Quantity(m) between 0km and 100km step 0.5km\n  share: :Percentage between 0% and 100% step 1%\n  at: :Number between -2 and 2 step 0.25\n  wide: :Number integer between -9223372036854775808 and 9223372036854775807\n  on: :Boolean default true\n}\nhandle @X of :State with id :Q\n"], "handle": "X", "ids": {"values": [{"type": ":Map", "entries": [{"key": "far", "value": {"type": ":Quantity.int64", "value": "5000", "unit": ":meter"}}, {"key": "share", "value": {"type": ":Percentage", "value": "0.05"}}, {"key": "at", "value": {"type": ":Number.binary64", "value": "0.375"}}, {"key": "wide", "value": {"type": ":Number.int64", "value": "-9223372036854775808"}}]}, {"type": ":Map", "entries": [{"key": "far", "value": {"type": ":Quantity.int64", "value": "749", "unit": ":meter"}}, {"key": "share", "value": {"type": ":Percentage", "value": "0.125"}}, {"key": "at", "value": {"type": ":Number.binary64", "value": "-0.375"}}, {"key": "wide", "value": {"type": ":Number.int64", "value": "9223372036854775807"}}, {"key": "on", "value": {"type": ":Boolean", "value": false}}]}, {"type": ":Map", "entries": [{"key": "far", "value": {"type": ":Quantity.int64", "value": "100001", "unit": ":meter"}}, {"key": "share", "value": {"type": ":Percentage", "value": "0"}}, {"key": "at", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "wide", "value": {"type": ":Number.int64", "value": "0"}}]}, {"type": ":Map", "entries": [{"key": "far", "value": {"type": ":Quantity.int64", "value": "0", "unit": ":meter"}}, {"key": "share", "value": {"type": ":Number.binary64", "value": "0.05"}}, {"key": "at", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "wide", "value": {"type": ":Number.int64", "value": "0"}}]}, {"type": ":Map", "entries": [{"key": "far", "value": {"type": ":Quantity.int64", "value": "0", "unit": ":meter"}}, {"key": "share", "value": {"type": ":Percentage", "value": "0"}}, {"key": "at", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "wide", "value": {"type": ":Number.binary64", "value": "9.223372036854776e18"}}]}, {"type": ":Map", "entries": [{"key": "far", "value": {"type": ":Quantity.int64", "value": "0", "unit": ":meter"}}, {"key": "share", "value": {"type": ":Percentage", "value": "0"}}, {"key": "at", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "wide", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "on", "value": {"type": ":Number.int64", "value": "1"}}]}], "texts": ["{\"far\":5000,\"share\":0.05,\"at\":0.5,\"wide\":-9223372036854775808,\"on\":true}", "{\"far\":5000,\"share\":0.05,\"at\":0.5,\"wide\":9223372036854775808,\"on\":true}", "{\"far\":5001,\"share\":0.05,\"at\":0.5,\"wide\":0,\"on\":true}", "{\"far\":5000,\"share\":5e-2,\"at\":0.5,\"wide\":0,\"on\":true}", "{\"far\":5000,\"share\":0.05,\"at\":0.5,\"wide\":0,\"on\":True}"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": ["{\"far\":5000,\"share\":0.05,\"at\":0.5,\"wide\":-9223372036854775808,\"on\":true}", "{\"far\":500,\"share\":0.12,\"at\":-0.5,\"wide\":9223372036854775807,\"on\":false}", null, null, null, null], "texts": [{"type": ":Q", "entries": [{"key": "at", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"key": "far", "value": {"type": ":Quantity.int64", "value": "5000", "unit": ":meter"}}, {"key": "on", "value": {"type": ":Boolean", "value": "true"}}, {"key": "share", "value": {"type": ":Percentage", "value": "0.05"}}, {"key": "wide", "value": {"type": ":Number.int64", "value": "-9223372036854775808"}}]}, null, null, null, null]}}
```

---

## Test: ids of a Number type

A type with a Number id takes the number itself.

### Case description

```yaml
gesBlock: case
id: id-plain-number
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :Number integer between 0 and 99\n"], "handle": "X", "ids": {"values": [{"type": ":Number.int64", "value": "7"}, {"type": ":Number.binary64", "value": "7"}, {"type": ":Number.int64", "value": "100"}, {"type": ":Number.binary64", "value": "7.5"}, {"type": ":Quantity.int64", "value": "7", "unit": ":meter"}, {"type": ":Text", "value": "7"}], "texts": ["7"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": [7, 7, null, null, null, null], "texts": [null]}}
```

---

## Test: ids of a Text type

A type with a Text id takes the Text as it is.

### Case description

```yaml
gesBlock: case
id: id-plain-text
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :Text max 8\n"], "handle": "X", "ids": {"values": [{"type": ":Text", "value": "[\"b\",\"a\"]"}, {"type": ":Text", "value": "[\"b\"]"}, {"type": ":List", "items": [{"type": ":Text", "value": "b"}]}], "texts": ["[\"b\"]", " a ", "123456789"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": [null, "[\"b\"]", null], "texts": [{"type": ":Text", "value": "[\"b\"]"}, {"type": ":Text", "value": " a "}, null]}}
```

---

## Test: ids of a type with a root

A part-less attached or keyed type takes the value of its root's id.

### Case description

```yaml
gesBlock: case
id: id-of-root
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3\nhandle @Note of :State attached to @X\n"], "handle": "Note", "ids": {"values": [{"type": ":List", "items": [{"type": ":Text", "value": "b"}, {"type": ":Text", "value": "a"}]}], "texts": ["[\"a\",\"b\"]", "[\"b\",\"a\"]"]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"ids": {"values": ["[\"a\",\"b\"]"], "texts": [{"type": ":List", "items": [{"type": ":Text", "value": "a"}, {"type": ":Text", "value": "b"}]}, null]}}
```

---

## Test: an id of several values on the wire

The id travels as a Text of at most its longest canonical text: here 154 bytes, so its length takes 8 bits.

### Case description

```yaml
gesBlock: case
id: wire-encode
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3 versioned by revision\nschema :Seen as { x: @X optional\n m: :Map(@X → :Number integer between 0 and 9) max 2 }\n"], "root": "Seen", "encode": {"type": ":Seen", "entries": [{"key": "m", "value": {"type": ":Map", "entries": [{"handle": "@X:'[]'", "value": {"type": ":Number.int64", "value": "1"}}, {"handle": "@X:'[\"a\",\"b\"]'", "value": {"type": ":Number.int64", "value": "2"}}]}}, {"key": "x", "value": {"type": ":Handle", "value": "@X:'[\"a\",\"b\"]'~3"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "13b644c2445844c444ba4cd812091361111113e91281adae00"}}
```

---

## Test: decoding an id of several values

Decoding gives the handles with their Text ids.

### Case description

```yaml
gesBlock: case
id: wire-decode
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3 versioned by revision\nschema :Seen as { x: @X optional\n m: :Map(@X → :Number integer between 0 and 9) max 2 }\n"], "root": "Seen", "decode": "13b644c2445844c444ba4cd812091361111113e91281adae00"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"value": {"type": ":Seen", "entries": [{"key": "m", "value": {"type": ":Map", "entries": [{"handle": "@X:'[\"a\",\"b\"]'", "value": {"type": ":Number.int64", "value": "2"}}, {"handle": "@X:'[]'", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"key": "x", "value": {"type": ":Handle", "value": "@X:'[\"a\",\"b\"]'"}}]}, "byteCount": 25}}
```

---

## Test: encoding an id that is not canonical

The other order of the List is no id: `wire.invalidText` at the field.

### Case description

```yaml
gesBlock: case
id: wire-encode-order
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3 versioned by revision\nschema :Seen as { x: @X optional\n m: :Map(@X → :Number integer between 0 and 9) max 2 }\n"], "root": "Seen", "encode": {"type": ":Seen", "entries": [{"key": "m", "value": {"type": ":Map", "entries": []}}, {"key": "x", "value": {"type": ":Handle", "value": "@X:'[\"b\",\"a\"]'"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"error": {"code": "wire.invalidText", "path": "x.id"}}}
```

---

## Test: decoding an id that is not canonical

A sender that writes the List in another order is refused, because two Texts would name one entry.

### Case description

```yaml
gesBlock: case
id: wire-decode-order
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3 versioned by revision\nschema :Seen as { x: @X optional\n m: :Map(@X → :Number integer between 0 and 9) max 2 }\n"], "root": "Seen", "decode": "13b644c4445844c244ba00"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"error": {"code": "wire.invalidText", "path": "x.id"}}}
```

---

## Test: decoding a Map key that is not canonical

A key of a handle Map is checked like a field.

### Case description

```yaml
gesBlock: case
id: wire-decode-key
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3 versioned by revision\nschema :Seen as { x: @X optional\n m: :Map(@X → :Number integer between 0 and 9) max 2 }\n"], "root": "Seen", "decode": "4ad812111361110913e90a"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"decoded": {"error": {"code": "wire.invalidText"}}}
```

---

## Test: a delta of an id of several values

The whole id is sent again.

### Case description

```yaml
gesBlock: case
id: wire-delta
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3 versioned by revision\nschema :Seen as { x: @X optional\n m: :Map(@X → :Number integer between 0 and 9) max 2 }\n"], "root": "Seen", "deltaEncode": {"record": "13b644c2445844c444ba4cd812091361111113e91281adae00", "baseline": "00"}, "deltaDecode": {"delta": "4fd812091361111113e932614b244c8445444ca44b04b6ba02", "baseline": "00"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"deltaEncoded": {"bytes": "4fd812091361111113e932614b244c8445444ca44b04b6ba02"}, "deltaDecoded": {"record": "13b644c2445844c444ba4cd812091361111113e91281adae00", "deltaByteCount": 25}}
```

---

## Test: a delta with an id that is not canonical

The declaration or value is refused.

### Case description

```yaml
gesBlock: case
id: wire-delta-order
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3 versioned by revision\nschema :Seen as { x: @X optional\n m: :Map(@X → :Number integer between 0 and 9) max 2 }\n"], "root": "Seen", "deltaDecode": {"delta": "4dd812111361110913e902", "baseline": "00"}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"deltaDecoded": {"error": {"code": "wire.invalidText", "path": "x.id"}}}
```

---

## Test: the network that owns a store with an id of several values

The store names the hash of its handle type, so two sides agree on the form.

### Case description

```yaml
gesBlock: case
id: network-canonical
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\ntype :TagName as :Text max 24\nhandle @WorkflowList of :State with id :List(:TagName) max 8 versioned by revision\nwire schema :Note as { on: :Boolean }\nnetwork :Game as {\n  server sends :Note reliable\n  server owns @WorkflowList\n}\n"], "network": "Game", "handle": "WorkflowList"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Game\nroute server sends Note reliable 0 696f7b352705c814\nowns server WorkflowList cb38db6a24db08a5 3719e2a7f41a22f8\nstore WorkflowList server State 7f0d799b8d1866ba\n", "hash": "9bc8f39ce911a69d"}, "handle": {"canonical": "gess1\nhandle WorkflowList\nid set 8 Text max 24\nversion revision Number integer\n", "hash": "cb38db6a24db08a5"}}
```

---

## Test: a document with ids of several values

The canonical text stands in quotes.

### Case description

```yaml
gesBlock: case
id: document
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3\nschema :Seen as { x: @X optional, m: :Map(@X → :Number integer between 0 and 9) max 2 optional, list: :List(@X) max 2 optional }\n"], "root": "Seen", "document": ":Schema(:Seen)\nx: @X:'[\"a\",\"b\"]'\nm: [@X:'[]': 1]\nlist: [@X:'[\"a\"]']\n", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"ok": true}}
```

---

## Test: a document with an id that is not canonical

Another spelling is refused at the handle; the message names the right one.

### Case description

```yaml
gesBlock: case
id: document-order
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3\nschema :Seen as { x: @X optional, m: :Map(@X → :Number integer between 0 and 9) max 2 optional, list: :List(@X) max 2 optional }\n"], "root": "Seen", "document": ":Schema(:Seen)\nx: @X:'[\"b\",\"a\"]'\n", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 4}}}
```

---

## Test: a document Map key that is not canonical

The declaration or value is refused.

### Case description

```yaml
gesBlock: case
id: document-key
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3\nschema :Seen as { x: @X optional, m: :Map(@X → :Number integer between 0 and 9) max 2 optional, list: :List(@X) max 2 optional }\n"], "root": "Seen", "document": ":Schema(:Seen)\nm: [@X:'[ ]': 1]\n", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 5}}}
```

---

## Test: a document List element that is not canonical

The declaration or value is refused.

### Case description

```yaml
gesBlock: case
id: document-element
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @X of :State with id :List(:Text max 8) max 3\nschema :Seen as { x: @X optional, m: :Map(@X → :Number integer between 0 and 9) max 2 optional, list: :List(@X) max 2 optional }\n"], "root": "Seen", "document": ":Schema(:Seen)\nlist: [@X:'[\"a\"]', @X:'a']\n", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"document": {"error": {"code": "document.fieldType", "line": 2, "column": 20}}}
```

---

## Test: a store file with ids of several values

Each key is the canonical text in quotes; a type with a root writes its root's.

### Case description

```yaml
gesBlock: case
id: store
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 default 0, next: @Page optional }\nschema :Query as { tags: :List(:Text max 8) max 3, page: :Number integer between 1 and 99 default 1 }\nhandle @Page of :State with id :Query versioned by hash(#ges)\nhandle @Note of :State attached to @Page with part :Number integer between 0 and 9\n"], "store": {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Page, @Note)\n@Page {\n  '{\"tags\":[\"b\",\"c\"],\"page\":2}': [n: 1]\n  '{\"tags\":[],\"page\":1}': [n: 2, next: @Page:'{\"tags\":[\"b\",\"c\"],\"page\":2}']\n}\n@Note {\n  '{\"tags\":[],\"page\":1}'/3: [n: 3]\n}\n"}], "stores": [{"types": ["Page", "Note"], "roots": [{"name": "content", "path": "all.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "'{\"tags\":[\"b\",\"c\"],\"page\":2}'", "handle": "@Page:'{\"tags\":[\"b\",\"c\"],\"page\":2}'~816b96b142ae454bccf9656aae8691edf71525de477f98ea0fd894fcd0a07943", "origin": {"root": "content", "path": "all.gesd", "line": 3, "column": 3}, "value": {"type": ":State", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"id": "'{\"tags\":[],\"page\":1}'", "handle": "@Page:'{\"tags\":[],\"page\":1}'~ab3008d9e31a22eff9be00e573c35c7c57277d9763e24ad6eedc3e3b438cd9c0", "origin": {"root": "content", "path": "all.gesd", "line": 4, "column": 3}, "value": {"type": ":State", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "next", "value": {"type": ":Handle", "value": "@Page:'{\"tags\":[\"b\",\"c\"],\"page\":2}'"}}]}}, {"id": "'{\"tags\":[],\"page\":1}'/3", "handle": "@Note:'{\"tags\":[],\"page\":1}'/3", "origin": {"root": "content", "path": "all.gesd", "line": 7, "column": 3}, "value": {"type": ":State", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "3"}}]}}]}}
```

---

## Test: printed stores keep ids of several values

The printed document reads back to the same entries.

### Case description

```yaml
gesBlock: case
id: store-print
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 default 0, next: @Page optional }\nschema :Query as { tags: :List(:Text max 8) max 3, page: :Number integer between 1 and 99 default 1 }\nhandle @Page of :State with id :Query versioned by hash(#ges)\nhandle @Note of :State attached to @Page with part :Number integer between 0 and 9\n"], "store": {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Page, @Note)\n@Page {\n  '{\"tags\":[\"b\",\"c\"],\"page\":2}': [n: 1]\n  '{\"tags\":[],\"page\":1}': [n: 2, next: @Page:'{\"tags\":[\"b\",\"c\"],\"page\":2}']\n}\n@Note {\n  '{\"tags\":[],\"page\":1}'/3: [n: 3]\n}\n"}], "stores": [{"types": ["Page", "Note"], "roots": [{"name": "content", "path": "all.gesd"}]}], "print": true}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"printed": ":Store(@Page, @Note)\n@Page {\n  '{\"tags\":[\"b\",\"c\"],\"page\":2}': [n: 1]\n  '{\"tags\":[],\"page\":1}': [n: 2, next: @Page:'{\"tags\":[\"b\",\"c\"],\"page\":2}']\n}\n@Note {\n  '{\"tags\":[],\"page\":1}'/3: [n: 3]\n}\n"}}
```

---

## Test: store keys that are not canonical

A key in another spelling is `store.invalidId`, with the right spelling in the message where it has one, as is a key that is no id at all; so is the root's part of a key.

### Case description

```yaml
gesBlock: case
id: store-errors
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 default 0, next: @Page optional }\nschema :Query as { tags: :List(:Text max 8) max 3, page: :Number integer between 1 and 99 default 1 }\nhandle @Page of :State with id :Query versioned by hash(#ges)\nhandle @Note of :State attached to @Page with part :Number integer between 0 and 9\n"], "store": {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Page, @Note)\n@Page {\n  '{\"page\":2,\"tags\":[\"b\",\"c\"]}': [n: 1]\n  '{\"tags\":[]}': [n: 1]\n  query: [n: 1]\n  '{\"tags\":[],\"page\":100}': [n: 1]\n}\n@Note {\n  '{\"tags\":[ ],\"page\":1}'/3: [n: 3]\n}\n@Page {\n  module query { page: [n: 1] }\n}\n"}], "stores": [{"types": ["Page", "Note"], "roots": [{"name": "content", "path": "all.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "store.invalidId", "location": {"root": "content", "path": "all.gesd", "line": 3, "column": 3}}, {"code": "store.invalidId", "location": {"root": "content", "path": "all.gesd", "line": 4, "column": 3}}, {"code": "store.invalidId", "location": {"root": "content", "path": "all.gesd", "line": 5, "column": 3}}, {"code": "store.invalidId", "location": {"root": "content", "path": "all.gesd", "line": 6, "column": 3}}, {"code": "store.invalidId", "location": {"root": "content", "path": "all.gesd", "line": 9, "column": 3}}, {"code": "store.unexpectedModule", "location": {"root": "content", "path": "all.gesd", "line": 12, "column": 10}}]}}
```

---

## Test: a store reference that is not canonical

A reference is checked like a handle in any document.

### Case description

```yaml
gesBlock: case
id: store-reference
schemaApi: {"sources": ["schema :State as { n: :Number integer between 0 and 9 default 0, next: @Page optional }\nschema :Query as { tags: :List(:Text max 8) max 3, page: :Number integer between 1 and 99 default 1 }\nhandle @Page of :State with id :Query versioned by hash(#ges)\nhandle @Note of :State attached to @Page with part :Number integer between 0 and 9\n"], "store": {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Page)\n'{\"tags\":[],\"page\":1}': [n: 1, next: @Page:'{\"page\":1,\"tags\":[]}']\n"}], "stores": [{"types": ["Page"], "roots": [{"name": "content", "path": "all.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.fieldType", "location": {"root": "content", "path": "all.gesd", "line": 2, "column": 38}}]}}
```
