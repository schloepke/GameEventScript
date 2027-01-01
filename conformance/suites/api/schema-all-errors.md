---
formatVersion: 1
suiteId: api.schema-all-errors
title: All errors of schema sources
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# All errors of schema sources

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies that reading goes on after a syntax error: which part a finding stands for, where reading goes on, and the order and the
places of all findings ([Reading on after a syntax error](../../../specs/Schemas.md#reading-on-after-a-syntax-error)). *Since: Unreleased.*

---

## Test: every file

Each source is read to its end before anything is linked, so the errors of all sources stand in one list, source by source, and no name is reported as missing.

### Case description

```yaml
gesBlock: case
id: all-errors-files
schemaApi: {"sources": ["schema :Drone as {\n  altitude: :Number integer betwen 0 and 500\n  owner: :Pilot\n}\nmessage Spawned(drone: :Drone)\n", "schema :Panel as {\n  title\n  count: :Number integer\n}\n", "schema :Sound as { x: :Boolean }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 29, "endLine": 2, "endColumn": 35}, {"code": "schema.syntax", "source": "schema1.gess", "line": 2, "column": 8, "endLine": 2, "endColumn": 8}]}
```

---

## Test: the entries of a schema

A field, a `let` and a `with` are entries: each broken one is one finding, and the next is read, whether a line break or a comma stands in front of it.

### Case description

```yaml
gesBlock: case
id: all-errors-schema-entries
schemaApi: {"sources": ["schema :A as {\n  a :Number, b: 3\n  let max 3\n  let most be x\n  with :Base all\n  with :Base without (a b)\n  c: :Text max 8 key optional, D: :Text\n  message: :Text, d: :Boolean computed 1\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 6, "endLine": 2, "endColumn": 12}, {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 17, "endLine": 2, "endColumn": 18}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 15, "endLine": 4, "endColumn": 16}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 17, "endLine": 5, "endColumn": 17}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 25, "endLine": 6, "endColumn": 26}, {"code": "schema.syntax", "source": "schema0.gess", "line": 7, "column": 22, "endLine": 7, "endColumn": 30}, {"code": "schema.syntax", "source": "schema0.gess", "line": 8, "column": 40, "endLine": 8, "endColumn": 41}]}
```

---

## Test: the entries of an extend block

An entry that is read whole and then refused is one finding at its start; what stands behind it is read.

### Case description

```yaml
gesBlock: case
id: all-errors-extend-entries
schemaApi: {"sources": ["extend schema :A with {\n  a: :A | other: :B\n  let b be 3\n  with :Base\n  c: :Number, d: :Boolean optional key\n  e: :Text optional\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 3, "endLine": 2, "endColumn": 4}, {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 3, "column": 3, "endLine": 3, "endColumn": 6}, {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 7}, {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 5, "column": 3, "endLine": 5, "endColumn": 4}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 36, "endLine": 5, "endColumn": 39}]}
```

---

## Test: the arguments of a message

An argument is the smallest part of a message. Where only a comma is missing, both arguments are read.

### Case description

```yaml
gesBlock: case
id: all-errors-message-arguments
schemaApi: {"sources": ["message Hit(a: :Number b: :Text, 3, _ c :Boolean, d: :A tags, e: )\nmessage Go(\n  a: :Text,\n  b: :Text\n  c: :Txt max\n) tags (#a b)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 24, "endLine": 1, "endColumn": 25}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 34, "endLine": 1, "endColumn": 35}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 42, "endLine": 1, "endColumn": 49}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 57, "endLine": 1, "endColumn": 61}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 66, "endLine": 1, "endColumn": 67}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 3, "endLine": 5, "endColumn": 4}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 11, "endLine": 5, "endColumn": 14}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 12, "endLine": 6, "endColumn": 13}]}
```

---

## Test: the parameters and members of a message set

Each broken parameter and each broken member is one finding.

### Case description

```yaml
gesBlock: case
id: all-errors-message-set
schemaApi: {"sources": ["messages S(a: :T, b) as (Move, fire, Stop now, Turn)\nmessages T as (\n  Move\n  Fire,\n  Stop\n)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 20, "endLine": 1, "endColumn": 21}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 32, "endLine": 1, "endColumn": 36}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 43, "endLine": 1, "endColumn": 46}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 7}]}
```

---

## Test: the fields of a projection

Each field taken is an entry; the rule is read behind the closing brace.

### Case description

```yaml
gesBlock: case
id: all-errors-projection-fields
schemaApi: {"sources": ["projection :P of :A as {\n  a, b c\n  D, d: x.\n  e: 3\n} where a +\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 8, "endLine": 2, "endColumn": 9}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 11, "endLine": 3, "endColumn": 11}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 6, "endLine": 4, "endColumn": 7}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 1, "endLine": 6, "endColumn": 1}]}
```

---

## Test: the entries of a network

A route, a party value and `trim` are entries. In the braces of an `owns` route each line is one.

### Case description

```yaml
gesBlock: case
id: all-errors-network-entries
schemaApi: {"sources": ["network :N as {\n  client sends A quickly, party admin :Boolean\n  trim text from server\n  server owns @H {\n    as @H sending\n    attached H\n    as :P, as @H\n  }\n  server publish :A latest\n  client owns @K { as K } and\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 18, "endLine": 2, "endColumn": 25}, {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 40, "endLine": 2, "endColumn": 47}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 18, "endLine": 3, "endColumn": 24}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 18, "endLine": 5, "endColumn": 18}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 14, "endLine": 6, "endColumn": 15}, {"code": "schema.syntax", "source": "schema0.gess", "line": 9, "column": 10, "endLine": 9, "endColumn": 17}, {"code": "schema.syntax", "source": "schema0.gess", "line": 10, "column": 23, "endLine": 10, "endColumn": 24}, {"code": "schema.syntax", "source": "schema0.gess", "line": 10, "column": 27, "endLine": 10, "endColumn": 30}]}
```

---

## Test: a network whose routes are broken

Whether a network has a route and an owned type a view is not asked where an entry of the block is broken.

### Case description

```yaml
gesBlock: case
id: all-errors-network-views
schemaApi: {"sources": ["network :N as {\n  server sends A\n}\nnetwork :M as {\n  server sends A reliable\n  server owns @H { as @ }\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 17, "endLine": 2, "endColumn": 17}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 24, "endLine": 6, "endColumn": 24}]}
```

---

## Test: the members of an extension block

A whole function or predicate with its arguments and its result is one part.

### Case description

```yaml
gesBlock: case
id: all-errors-extension-members
schemaApi: {"sources": ["extension :navigation.core {\n  function course(to: @Unit, from) -> :Course\n  predicate near(_ unit: @Unit) -> :Boolean\n  function length(a: :Number 3: :Text)\n  fnction width()\n  function depth(a: :Text max 3) -> :Number\n  predicate far(unit: @Unit)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 34, "endLine": 2, "endColumn": 35}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 33, "endLine": 3, "endColumn": 35}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 30, "endLine": 4, "endColumn": 31}, {"code": "schema.invalidExtension", "source": "schema0.gess", "line": 6, "column": 27, "endLine": 6, "endColumn": 30}]}
```

---

## Test: the entries of an external type

A field and a whole constructor with its arguments are parts.

### Case description

```yaml
gesBlock: case
id: all-errors-external-entries
schemaApi: {"sources": ["external :Route as {\n  length :Quantity(m)\n  constructor (stops length)\n  next: :Route key\n  constructor: :Text, constructor ()\n  constructor (a: , b: :Text)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 11, "endLine": 2, "endColumn": 19}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 22, "endLine": 3, "endColumn": 28}, {"code": "schema.invalidExtension", "source": "schema0.gess", "line": 4, "column": 16, "endLine": 4, "endColumn": 19}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 19, "endLine": 6, "endColumn": 20}]}
```

---

## Test: the entries of a set of imports

Each entry is read as an import of the host is; a broken one is one finding.

### Case description

```yaml
gesBlock: case
id: all-errors-import-entries
schemaApi: {"sources": ["imports Screen {\n  engine.ui, open inbound clicked from engine\n  :Size frm world\n  @Unit from engine, outbound\n  Move, Fire from\n  engine.sound\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 27, "endLine": 2, "endColumn": 34}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 9, "endLine": 3, "endColumn": 12}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 18, "endLine": 5, "endColumn": 18}]}
```

---

## Test: declarations without entries

A constant, a parameter, a set of tags, a named type and a handle type are one part each.

### Case description

```yaml
gesBlock: case
id: all-errors-whole-declarations
schemaApi: {"sources": ["constant max be 3\nparameter width: :Text\ntags :Wind as (#calm storm, #x)\ntype :Course as Quantity(°)\nhandle @Unit of :Unit with :Text max 3\nconstant $a be\nconstant $b be 3\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 10, "endLine": 1, "endColumn": 13}, {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 18, "endLine": 2, "endColumn": 23}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 22, "endLine": 3, "endColumn": 27}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 17, "endLine": 4, "endColumn": 25}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 28, "endLine": 5, "endColumn": 33}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 15, "endLine": 6, "endColumn": 15}]}
```

---

## Test: broken heads

The block behind a broken head is not read, so nothing in it is reported.

### Case description

```yaml
gesBlock: case
id: all-errors-broken-heads
schemaApi: {"sources": ["schema A as {\n  a b c\n}\nschema :B {\n  a b c\n}\nmessage hit(a b)\nnetwork :N {\n  a b c\n}\nschema :C as { a: :Text }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 8, "endLine": 1, "endColumn": 9}]}
```

---

## Test: errors about a whole declaration

An error that stands at the start of a declaration reaches through its name, where it was read.

### Case description

```yaml
gesBlock: case
id: all-errors-roles
schemaApi: {"sources": ["wire constant $a be 1\nwire handle @Unit with id :Text max 8\nopen message Go()\nnetwork :Empty as {\n  party a: :Boolean\n}\nextension :integer.a { predicate x() }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidRole", "source": "schema0.gess", "line": 1, "column": 1, "endLine": 1, "endColumn": 5}, {"code": "schema.invalidHandle", "source": "schema0.gess", "line": 2, "column": 1, "endLine": 2, "endColumn": 5}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 6, "endLine": 3, "endColumn": 13}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 1, "endLine": 4, "endColumn": 15}, {"code": "schema.invalidExtension", "source": "schema0.gess", "line": 7, "column": 11, "endLine": 7, "endColumn": 19}]}
```

---

## Test: a brace that is not closed

A line that begins like a declaration ends every open list. The missing brace is reported there, and the declaration is read.

### Case description

```yaml
gesBlock: case
id: all-errors-unclosed-brace
schemaApi: {"sources": ["schema :A as {\n  a: :Text\nschema :B as {\n  b b\n}\nwire message Hit(\n  a: :Text\nhandle @A with id :Number\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 1, "endLine": 3, "endColumn": 7}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 5, "endLine": 4, "endColumn": 6}, {"code": "schema.syntax", "source": "schema0.gess", "line": 8, "column": 1, "endLine": 8, "endColumn": 7}, {"code": "schema.invalidHandle", "source": "schema0.gess", "line": 8, "column": 19, "endLine": 8, "endColumn": 26}]}
```

---

## Test: a parenthesis that is not closed

A parenthesis that is open ends at the brace of its block, and what it took in gives no finding.

### Case description

```yaml
gesBlock: case
id: all-errors-unclosed-parenthesis
schemaApi: {"sources": ["schema :A as {\n  a: :Tag(#x\n  b: :Text b\n}\nschema :C as {\n  list: :List(:Text max 8 max 3\n  c c\n  let d 3\nshared constant $a be\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 3, "endLine": 3, "endColumn": 4}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 27, "endLine": 6, "endColumn": 30}, {"code": "schema.syntax", "source": "schema0.gess", "line": 9, "column": 22, "endLine": 9, "endColumn": 22}]}
```

---

## Test: fields named like declarations

Only a line with what must follow the keyword ends a list, so a field may have the name of a keyword.

### Case description

```yaml
gesBlock: case
id: all-errors-words-of-declarations
schemaApi: {"sources": ["schema :A as {\n  a b\n  message: :Text, type: 3\n  schema :B\n  handle: :Text x\n  parameter: :Text\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 5, "endLine": 2, "endColumn": 6}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 25, "endLine": 3, "endColumn": 26}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 11, "endLine": 4, "endColumn": 12}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 17, "endLine": 5, "endColumn": 18}]}
```

---

## Test: quoted texts and comments

Brackets and entries in a quoted text and a comment are none. An open quote ends with its line.

### Case description

```yaml
gesBlock: case
id: all-errors-quotes-and-comments
schemaApi: {"sources": ["schema :A as {\n  a x: :Text default \"}, b c\" // , c d }\n  // e f\n  b: :Text default \"}\n  c: :Text default '}'' { ' d\n}\nschema :B as { a }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 5, "endLine": 2, "endColumn": 6}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 20, "endLine": 4, "endColumn": 22}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 29, "endLine": 5, "endColumn": 30}, {"code": "schema.syntax", "source": "schema0.gess", "line": 7, "column": 18, "endLine": 7, "endColumn": 19}]}
```

---

## Test: braces within an entry

A brace closes what was opened behind it, so the end of an axis block is not the end of the schema.

### Case description

```yaml
gesBlock: case
id: all-errors-nested-blocks
schemaApi: {"sources": ["schema :A as {\n  at: :Point(m) { x betwen (0m and 1m, y: between 0m and 1m }\n  b b\n}\nschema :B as { c }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 21, "endLine": 2, "endColumn": 27}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 18, "endLine": 5, "endColumn": 19}]}
```

---

## Test: text that is no declaration

Text before, between and behind declarations is one finding up to the next line that begins like a declaration.

### Case description

```yaml
gesBlock: case
id: all-errors-unknown-words
schemaApi: {"sources": ["a b\nc d\n\nschema :A as { a: :Text } }\n}\nschem :B as {\n  a: :Text\n}\n  tags :C as (#a)\nend\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 1, "endLine": 1, "endColumn": 2}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 27, "endLine": 4, "endColumn": 28}, {"code": "schema.syntax", "source": "schema0.gess", "line": 10, "column": 1, "endLine": 10, "endColumn": 4}]}
```

---

## Test: a broken module declaration

It is one finding, and the declarations are read. A late one is a finding of its own.

### Case description

```yaml
gesBlock: case
id: all-errors-module
schemaApi: {"sources": ["module Engine.ui\nschema :A as { a }\nmodule engine.ui\nschema :B as { b }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 8, "endLine": 1, "endColumn": 14}, {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 18, "endLine": 2, "endColumn": 19}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 1, "endLine": 3, "endColumn": 7}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 18, "endLine": 4, "endColumn": 19}]}
```

---

## Test: order and places

Findings stand in the order of the text, in lines and columns of Unicode scalars. Each ends with the token it starts at, and at the end of a line or of the text it has no length.

### Case description

```yaml
gesBlock: case
id: all-errors-order-and-places
schemaApi: {"sources": ["﻿schema :A as {\r\n  a: 😀, b\r\n  c: :Text default \"😀\" 😀x\r\n  d: :Number between 0.5 1_000\r\n  e: :Number between \"a b\" and 2\r\n  f: :A <= 3, g: :A @Unit_Weapon", "schema :Unit__Weapon as { }\nschema :B as { a: :Text default #a_b }\nschema :C as { a: :Number delta within -3.5m }"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 6, "endLine": 2, "endColumn": 7}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 24, "endLine": 3, "endColumn": 25}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 26, "endLine": 4, "endColumn": 31}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 22, "endLine": 5, "endColumn": 27}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 9, "endLine": 6, "endColumn": 11}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 21, "endLine": 6, "endColumn": 33}, {"code": "schema.syntax", "source": "schema1.gess", "line": 1, "column": 13, "endLine": 1, "endColumn": 14}, {"code": "schema.syntax", "source": "schema1.gess", "line": 2, "column": 35, "endLine": 2, "endColumn": 37}]}
```

---

## Test: more routes than a network may have

One finding stands at the first route too many.

### Case description

```yaml
gesBlock: case
id: all-errors-too-many-routes
schemaApi: {"sources": ["network :N as {\n  server sends M0 reliable\n  server sends M1 reliable\n  server sends M2 reliable\n  server sends M3 reliable\n  server sends M4 reliable\n  server sends M5 reliable\n  server sends M6 reliable\n  server sends M7 reliable\n  server sends M8 reliable\n  server sends M9 reliable\n  server sends M10 reliable\n  server sends M11 reliable\n  server sends M12 reliable\n  server sends M13 reliable\n  server sends M14 reliable\n  server sends M15 reliable\n  server sends M16 reliable\n  server sends M17 reliable\n  server sends M18 reliable\n  server sends M19 reliable\n  server sends M20 reliable\n  server sends M21 reliable\n  server sends M22 reliable\n  server sends M23 reliable\n  server sends M24 reliable\n  server sends M25 reliable\n  server sends M26 reliable\n  server sends M27 reliable\n  server sends M28 reliable\n  server sends M29 reliable\n  server sends M30 reliable\n  server sends M31 reliable\n  server sends M32 reliable\n  server sends M33 reliable\n  server sends M34 reliable\n  server sends M35 reliable\n  server sends M36 reliable\n  server sends M37 reliable\n  server sends M38 reliable\n  server sends M39 reliable\n  server sends M40 reliable\n  server sends M41 reliable\n  server sends M42 reliable\n  server sends M43 reliable\n  server sends M44 reliable\n  server sends M45 reliable\n  server sends M46 reliable\n  server sends M47 reliable\n  server sends M48 reliable\n  server sends M49 reliable\n  server sends M50 reliable\n  server sends M51 reliable\n  server sends M52 reliable\n  server sends M53 reliable\n  server sends M54 reliable\n  server sends M55 reliable\n  server sends M56 reliable\n  server sends M57 reliable\n  server sends M58 reliable\n  server sends M59 reliable\n  server sends M60 reliable\n  server sends M61 reliable\n  server sends M62 reliable\n  server sends M63 reliable\n  server sends M64 reliable\n  server sends M65 reliable\n  server sends M66 reliable\n  server sends M67 reliable\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.tooLarge", "source": "schema0.gess", "line": 66, "column": 3, "endLine": 66, "endColumn": 9}]}
```

---

## Test: only syntax errors beside a syntax error

While a source cannot be read, no rule across declarations is checked.

### Case description

```yaml
gesBlock: case
id: all-errors-syntax-before-rules
schemaApi: {"sources": ["schema :A as { b: :Missing }\nschema :A as { c: :Number between 3 and 1 }\n", "schema :B as { a }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema1.gess", "line": 1, "column": 18, "endLine": 1, "endColumn": 19}]}
```

---

## Test: a broken rule with the earlier declaration

Where all sources can be read, the list holds the first broken rule, with the place it conflicts with.

### Case description

```yaml
gesBlock: case
id: all-errors-rule-with-other
schemaApi: {"sources": ["shared constant $cap be 3\n", "constant $cap be 4\nschema :A as { b: :Missing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.duplicateName", "source": "schema1.gess", "line": 1, "column": 1, "endLine": 1, "endColumn": 14, "other": {"source": "schema0.gess", "line": 1, "column": 1}}]}
```
