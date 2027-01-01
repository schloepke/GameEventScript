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

This suite verifies that one load reports everything that is wrong with the sources of a schema set: where reading goes on after a syntax error
([Reading on after a syntax error](../../../specs/Schemas.md#reading-on-after-a-syntax-error)), which parts of a declaration are judged on their own
([Parts of a declaration](../../../specs/Schemas.md#parts-of-a-declaration)), which errors stay unsaid because another one may explain them
([Hidden errors](../../../specs/Schemas.md#hidden-errors)), and the order and the places of all of them. *Since: Unreleased.*

---

## Test: every file

Each source is read to its end and every rule is checked, so the errors of all sources stand in one list, source by source. The unknown type of a sound field beside
a broken one is an error of its own.

### Case description

```yaml
gesBlock: case
id: all-errors-files
schemaApi: {"sources": ["schema :Drone as {\n  altitude: :Number integer betwen 0 and 500\n  owner: :Pilot\n}\nmessage Spawned(drone: :Drone)\n", "schema :Panel as {\n  title\n  count: :Number integer\n}\n", "schema :Sound as { x: :Boolean }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 29, "endLine": 2, "endColumn": 35}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 10, "endLine": 3, "endColumn": 16}, {"code": "schema.syntax", "source": "schema1.gess", "line": 2, "column": 8, "endLine": 2, "endColumn": 8}]}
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
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 15, "endLine": 1, "endColumn": 17}, {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 2, "column": 3, "endLine": 2, "endColumn": 4}, {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 3, "column": 3, "endLine": 3, "endColumn": 6}, {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 7}, {"code": "schema.invalidExtend", "source": "schema0.gess", "line": 5, "column": 3, "endLine": 5, "endColumn": 4}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 36, "endLine": 5, "endColumn": 39}]}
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
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 15, "endLine": 1, "endColumn": 17}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 20, "endLine": 1, "endColumn": 21}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 26, "endLine": 1, "endColumn": 30}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 32, "endLine": 1, "endColumn": 36}, {"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 43, "endLine": 1, "endColumn": 46}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 48, "endLine": 1, "endColumn": 52}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 7}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 7}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 5, "column": 3, "endLine": 5, "endColumn": 7}]}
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
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 18, "endLine": 2, "endColumn": 25}, {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 40, "endLine": 2, "endColumn": 47}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 18, "endLine": 3, "endColumn": 24}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 4, "column": 15, "endLine": 4, "endColumn": 17}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 18, "endLine": 5, "endColumn": 18}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 14, "endLine": 6, "endColumn": 15}, {"code": "schema.syntax", "source": "schema0.gess", "line": 9, "column": 10, "endLine": 9, "endColumn": 17}, {"code": "schema.syntax", "source": "schema0.gess", "line": 10, "column": 23, "endLine": 10, "endColumn": 24}, {"code": "schema.syntax", "source": "schema0.gess", "line": 10, "column": 27, "endLine": 10, "endColumn": 30}]}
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
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 17, "endLine": 2, "endColumn": 17}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 5, "column": 16, "endLine": 5, "endColumn": 17}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 6, "column": 15, "endLine": 6, "endColumn": 17}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 24, "endLine": 6, "endColumn": 24}]}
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
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 34, "endLine": 2, "endColumn": 35}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 33, "endLine": 3, "endColumn": 35}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 30, "endLine": 4, "endColumn": 31}, {"code": "schema.invalidExtension", "source": "schema0.gess", "line": 6, "column": 27, "endLine": 6, "endColumn": 30}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 7, "column": 23, "endLine": 7, "endColumn": 28}]}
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
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 6, "endLine": 2, "endColumn": 7}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 24, "endLine": 3, "endColumn": 25}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 26, "endLine": 4, "endColumn": 31}, {"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 22, "endLine": 5, "endColumn": 27}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 9, "endLine": 6, "endColumn": 11}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 21, "endLine": 6, "endColumn": 33}, {"code": "schema.syntax", "source": "schema1.gess", "line": 1, "column": 13, "endLine": 1, "endColumn": 14}, {"code": "schema.syntax", "source": "schema1.gess", "line": 2, "column": 35, "endLine": 2, "endColumn": 37}, {"code": "schema.invalidConstraint", "source": "schema1.gess", "line": 3, "column": 19, "endLine": 3, "endColumn": 26}]}
```

---

## Test: more routes than a network may have

One finding stands at the first route too many.

### Case description

```yaml
gesBlock: case
id: all-errors-too-many-routes
schemaApi: {"sources": ["network :N as {\n  server sends M0 reliable\n  server sends M1 reliable\n  server sends M2 reliable\n  server sends M3 reliable\n  server sends M4 reliable\n  server sends M5 reliable\n  server sends M6 reliable\n  server sends M7 reliable\n  server sends M8 reliable\n  server sends M9 reliable\n  server sends M10 reliable\n  server sends M11 reliable\n  server sends M12 reliable\n  server sends M13 reliable\n  server sends M14 reliable\n  server sends M15 reliable\n  server sends M16 reliable\n  server sends M17 reliable\n  server sends M18 reliable\n  server sends M19 reliable\n  server sends M20 reliable\n  server sends M21 reliable\n  server sends M22 reliable\n  server sends M23 reliable\n  server sends M24 reliable\n  server sends M25 reliable\n  server sends M26 reliable\n  server sends M27 reliable\n  server sends M28 reliable\n  server sends M29 reliable\n  server sends M30 reliable\n  server sends M31 reliable\n  server sends M32 reliable\n  server sends M33 reliable\n  server sends M34 reliable\n  server sends M35 reliable\n  server sends M36 reliable\n  server sends M37 reliable\n  server sends M38 reliable\n  server sends M39 reliable\n  server sends M40 reliable\n  server sends M41 reliable\n  server sends M42 reliable\n  server sends M43 reliable\n  server sends M44 reliable\n  server sends M45 reliable\n  server sends M46 reliable\n  server sends M47 reliable\n  server sends M48 reliable\n  server sends M49 reliable\n  server sends M50 reliable\n  server sends M51 reliable\n  server sends M52 reliable\n  server sends M53 reliable\n  server sends M54 reliable\n  server sends M55 reliable\n  server sends M56 reliable\n  server sends M57 reliable\n  server sends M58 reliable\n  server sends M59 reliable\n  server sends M60 reliable\n  server sends M61 reliable\n  server sends M62 reliable\n  server sends M63 reliable\n  server sends M64 reliable\n  server sends M65 reliable\n  server sends M66 reliable\n  server sends M67 reliable\n}\n", "wire message M0()\nwire message M1()\nwire message M2()\nwire message M3()\nwire message M4()\nwire message M5()\nwire message M6()\nwire message M7()\nwire message M8()\nwire message M9()\nwire message M10()\nwire message M11()\nwire message M12()\nwire message M13()\nwire message M14()\nwire message M15()\nwire message M16()\nwire message M17()\nwire message M18()\nwire message M19()\nwire message M20()\nwire message M21()\nwire message M22()\nwire message M23()\nwire message M24()\nwire message M25()\nwire message M26()\nwire message M27()\nwire message M28()\nwire message M29()\nwire message M30()\nwire message M31()\nwire message M32()\nwire message M33()\nwire message M34()\nwire message M35()\nwire message M36()\nwire message M37()\nwire message M38()\nwire message M39()\nwire message M40()\nwire message M41()\nwire message M42()\nwire message M43()\nwire message M44()\nwire message M45()\nwire message M46()\nwire message M47()\nwire message M48()\nwire message M49()\nwire message M50()\nwire message M51()\nwire message M52()\nwire message M53()\nwire message M54()\nwire message M55()\nwire message M56()\nwire message M57()\nwire message M58()\nwire message M59()\nwire message M60()\nwire message M61()\nwire message M62()\nwire message M63()\nwire message M64()\nwire message M65()\nwire message M66()\nwire message M67()\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.tooLarge", "source": "schema0.gess", "line": 66, "column": 3, "endLine": 66, "endColumn": 9}]}
```

---

## Test: rules beside a syntax error

A source that cannot be read whole hides nothing that has nothing to do with it. A declaration with a name used before is judged by its own rules too.

### Case description

```yaml
gesBlock: case
id: all-errors-rules-beside-syntax
schemaApi: {"sources": ["schema :A as { b: :Missing }\nschema :A as { c: :Number between 3 and 1 }\n", "schema :B as { a }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 19, "endLine": 1, "endColumn": 27}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 2, "column": 1, "endLine": 2, "endColumn": 10, "other": {"source": "schema0.gess", "line": 1, "column": 1}}, {"code": "schema.invalidRange", "source": "schema0.gess", "line": 2, "column": 35, "endLine": 2, "endColumn": 36}, {"code": "schema.syntax", "source": "schema1.gess", "line": 1, "column": 18, "endLine": 1, "endColumn": 19}]}
```

---

## Test: a broken rule with the earlier declaration

An error about two places names the other one, and the errors behind it stand in the list as well.

### Case description

```yaml
gesBlock: case
id: all-errors-rule-with-other
schemaApi: {"sources": ["shared constant $cap be 3\n", "constant $cap be 4\nschema :A as { b: :Missing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.duplicateName", "source": "schema1.gess", "line": 1, "column": 1, "endLine": 1, "endColumn": 14, "other": {"source": "schema0.gess", "line": 1, "column": 1}}, {"code": "schema.unknownName", "source": "schema1.gess", "line": 2, "column": 19, "endLine": 2, "endColumn": 27}]}
```

---

## Test: a broken declaration is no missing one for a field

The name of a broken declaration is known by its head, and whatever names it says nothing. That counts for a declaration behind it whose keyword is misspelled,
too.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-field
schemaApi: {"sources": ["schema :A = {\n  x: :Number\n}\nshema :B as { x: :Number }\nschema :C as {\n  a: :A\n  b: :List(:B) max 3\n  c: :Missing\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 11, "endLine": 1, "endColumn": 12}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 8, "column": 6, "endLine": 8, "endColumn": 14}]}
```

---

## Test: a broken schema taken with with

Nobody knows which fields a broken schema gives, so a field that the other one lacks is none.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-with
schemaApi: {"sources": ["schema :Base as of {\n  x: :Number\n}\nschema :A as {\n  with :Base\n  let most be 3\n  a: :Number default b\n  c: :Number computed by d + 1\n  e: :Number between 0 and missing\n}\nprojection :P of :A as { f }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 17, "endLine": 1, "endColumn": 19}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 9, "column": 28, "endLine": 9, "endColumn": 35}]}
```

---

## Test: a broken source of projections

A projection of a broken schema is broken, and so is one of that projection; what is wrong with their own text is reported.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-projection
schemaApi: {"sources": ["schema :Base {\n  x: :Number\n}\nprojection :P of :Base as { x }\nprojection :Q of :P as { y, z: x.y, y } where q = 1\nschema :C as {\n  p: :P\n  q: :Missing\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 14, "endLine": 1, "endColumn": 15}, {"code": "schema.invalidProjection", "source": "schema0.gess", "line": 5, "column": 26, "endLine": 5, "endColumn": 27}, {"code": "schema.invalidProjection", "source": "schema0.gess", "line": 5, "column": 37, "endLine": 5, "endColumn": 38}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 5, "column": 47, "endLine": 5, "endColumn": 48}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 8, "column": 6, "endLine": 8, "endColumn": 14}]}
```

---

## Test: a broken message and its sets

A broken argument breaks a message but not the set that lists it, and a broken message is no missing one.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-messages
schemaApi: {"sources": ["wire message Move(x: :Number betwen 0 and 3, y: :Missing)\nmessage Stop(\nmessages All as (Move, Stop, Halt, Move)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 30, "endLine": 1, "endColumn": 36}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 49, "endLine": 1, "endColumn": 57}, {"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 1, "endLine": 3, "endColumn": 9}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 30, "endLine": 3, "endColumn": 34}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 3, "column": 36, "endLine": 3, "endColumn": 40}]}
```

---

## Test: routes of broken roots

A route names a broken message or schema, so it has no error, and neither have the other routes.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-route
schemaApi: {"sources": ["wire message Move x: :Number)\nwire schema :World {\n  a: :Number\n}\nwire message Sound(x: :Number integer between 0 and 3)\nnetwork :Game as {\n  client sends Move reliable\n  server publishes :World latest every 50ms\n  client sends Sound latest\n  server sends Absent reliable\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 19, "endLine": 1, "endColumn": 20}, {"code": "schema.syntax", "source": "schema0.gess", "line": 8, "column": 34, "endLine": 8, "endColumn": 39}, {"code": "schema.invalidRoute", "source": "schema0.gess", "line": 9, "column": 22, "endLine": 9, "endColumn": 28}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 10, "column": 16, "endLine": 10, "endColumn": 22}]}
```

---

## Test: an owned type that is broken

The owner of a broken handle type is not known, so nothing about who owns what is said.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-owns
schemaApi: {"sources": ["handle @Unit for :Unit with id :Text max 8\nschema :Unit as { hits: :Number integer between 0 and 9 }\nwire message Hit(unit: @Unit)\nnetwork :Game as {\n  server owns @Unit\n  client subscribes @Unit\n  server sends Hit reliable\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 14, "endLine": 1, "endColumn": 17}]}
```

---

## Test: a handle type with a broken state

Only what needs the state or the root is silent; the id and the version are judged.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-handle
schemaApi: {"sources": ["handle @Unit of :Unit with id :Number integer between 0 and $most\nhandle @Part of :Part attached to @Unt\nschema :Unit as {\n  hits :Number\n}\nschema :Part {\n  a: :Number\n}\nschema :C as {\n  a: @Unit\n  b: @Part\n  c: @Uni\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 61, "endLine": 1, "endColumn": 66}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 2, "column": 35, "endLine": 2, "endColumn": 39}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 9, "endLine": 4, "endColumn": 15}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 14, "endLine": 6, "endColumn": 15}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 12, "column": 6, "endLine": 12, "endColumn": 10}]}
```

---

## Test: a default of a broken field

A default and an expression that read a broken field say nothing, and neither does what reads them.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-default
schemaApi: {"sources": ["schema :A as {\n  a: :Number integer betwen 0 and 3\n  b: :Number integer between 0 and 3 default a\n  c: :Number integer computed by a + 1\n  d: :Number integer computed by c * 2\n  e: :Number integer computed by b + missing\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 22, "endLine": 2, "endColumn": 28}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 6, "column": 38, "endLine": 6, "endColumn": 45}]}
```

---

## Test: a field with a broken rule

A field whose type has a wrong bound is broken as well, without a syntax error anywhere.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-rule-field
schemaApi: {"sources": ["schema :A as {\n  a: :Number integer between 3 and 1\n  b: :Number integer computed by a + 1\n  c: :Number default a\n  d: :Number integer between 0 and 9 default 12\n}\nprojection :P of :A as { a, d } where a = 1\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidRange", "source": "schema0.gess", "line": 2, "column": 30, "endLine": 2, "endColumn": 31}, {"code": "schema.invalidDefault", "source": "schema0.gess", "line": 5, "column": 38, "endLine": 5, "endColumn": 45}]}
```

---

## Test: a broken computed field

Only the first wrong expression is an error; those that read it, a rule and an aggregate are silent.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-computed
schemaApi: {"sources": ["schema :A as {\n  n: :Number\n  a: :Number computed by n + missing\n  b: :Number computed by a + 1\n  c: :Boolean computed by b = 1\n  d: :Number integer computed by n\n  e: :Number integer computed by d + 1\n}\nschema :B as {\n  items: :List(:A) max 8\n  total: :Number computed by items[:sum item => item.b]\n}\nprojection :P of :A as { n } where c\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 30, "endLine": 3, "endColumn": 37}, {"code": "schema.invalidExpression", "source": "schema0.gess", "line": 6, "column": 34, "endLine": 6, "endColumn": 35}]}
```

---

## Test: a record default of an incomplete schema

A field that the schema may have is no unknown one, and none is missing; the fields it surely has are judged.

### Case description

```yaml
gesBlock: case
id: all-errors-hidden-record-default
schemaApi: {"sources": ["schema :Spot as {\n  x: :Number\n  y :Number\n}\nschema :A as {\n  p: :Spot default [z: 1, y: 2]\n  q: :Spot default [x: #wrong]\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 6, "endLine": 3, "endColumn": 12}, {"code": "schema.invalidDefault", "source": "schema0.gess", "line": 6, "column": 21, "endLine": 6, "endColumn": 22}, {"code": "schema.invalidDefault", "source": "schema0.gess", "line": 7, "column": 21, "endLine": 7, "endColumn": 22}]}
```

---

## Test: a declaration without a legible name

Any name may be that of a declaration without one, so no name of that kind is missing. Names of another kind are judged.

### Case description

```yaml
gesBlock: case
id: all-errors-illegible-name
schemaApi: {"sources": ["schema 3 as {\n  x: :Number\n}\nschema :C as {\n  a: :Missing\n  b: @Missing\n  c: :Number between 0 and $missing\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 8, "endLine": 1, "endColumn": 9}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 6, "column": 6, "endLine": 6, "endColumn": 14}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 7, "column": 28, "endLine": 7, "endColumn": 36}]}
```

---

## Test: a broken module line beside rules

A source with a broken module line counts as one without a module, and its declarations are judged.

### Case description

```yaml
gesBlock: case
id: all-errors-illegible-module
schemaApi: {"sources": ["module Game.Rules\nschema :A as { a: :Missing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 8, "endLine": 1, "endColumn": 12}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 2, "column": 19, "endLine": 2, "endColumn": 27}]}
```

---

## Test: names known in one source only

A broken constant that is not shared hides its name in its own source only.

### Case description

```yaml
gesBlock: case
id: all-errors-illegible-local
schemaApi: {"sources": ["constant $most 3\nschema :A as { a: :Number between 0 and $most }\n", "schema :B as { b: :Number between 0 and $most }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 16, "endLine": 1, "endColumn": 17}]}
```

---

## Test: a broken shared constant

A broken shared constant hides its name in every source.

### Case description

```yaml
gesBlock: case
id: all-errors-illegible-shared
schemaApi: {"sources": ["shared constant $most 3\n", "schema :B as {\n  b: :Number between 0 and $most\n  c: :Number between 0 and $least\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 23, "endLine": 1, "endColumn": 24}, {"code": "schema.unknownName", "source": "schema1.gess", "line": 3, "column": 28, "endLine": 3, "endColumn": 34}]}
```

---

## Test: a duplicate behind a broken declaration

A broken declaration keeps the name that its head gives, so the later one is the duplicate. It is judged by its own rules, and nobody knows which fields the
name means.

### Case description

```yaml
gesBlock: case
id: all-errors-duplicate-broken-first
schemaApi: {"sources": ["schema :A {\n  a: :Number\n}\nschema :A as { b: :Missing }\nprojection :P of :A as { c }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 11, "endLine": 1, "endColumn": 12}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 4, "column": 1, "endLine": 4, "endColumn": 10, "other": {"source": "schema0.gess", "line": 1, "column": 1}}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 4, "column": 19, "endLine": 4, "endColumn": 27}]}
```

---

## Test: a broken duplicate

The first declaration is known, and the broken one is a duplicate as well. Its fields are not known, so a field that the first lacks is no error.

### Case description

```yaml
gesBlock: case
id: all-errors-duplicate-broken-second
schemaApi: {"sources": ["schema :A as { a: :Number }\nschema :A {\n  b: :Number\n}\nprojection :P of :A as { a, b }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.duplicateName", "source": "schema0.gess", "line": 2, "column": 1, "endLine": 2, "endColumn": 10, "other": {"source": "schema0.gess", "line": 1, "column": 1}}, {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 11, "endLine": 2, "endColumn": 12}]}
```

---

## Test: one name three times

Each later declaration is one error and names the first, over all sources.

### Case description

```yaml
gesBlock: case
id: all-errors-duplicate-several
schemaApi: {"sources": ["tags :A as (#a)\n", "schema :A as { a: :Number }\ntype :A as :Text max 8\nprojection :B of :C as { c }\nschema :C as { c: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.duplicateName", "source": "schema1.gess", "line": 1, "column": 1, "endLine": 1, "endColumn": 10, "other": {"source": "schema0.gess", "line": 1, "column": 1}}, {"code": "schema.duplicateName", "source": "schema1.gess", "line": 2, "column": 1, "endLine": 2, "endColumn": 8, "other": {"source": "schema0.gess", "line": 1, "column": 1}}]}
```

---

## Test: fields, arguments and members twice

A name used twice within one declaration is an error of the later one alone, which its own rules judge too.

### Case description

```yaml
gesBlock: case
id: all-errors-duplicate-fields
schemaApi: {"sources": ["schema :A as {\n  let most be 3\n  a: :Number\n  a: :Missing\n  most: :Number\n  b: :Number computed by a + 1\n  b: :Number computed by a + 2\n}\nmessage Move(x: :Number, x: :Text, y: :Number)\nmessages All as (Move, Move)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.duplicateName", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 4}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 4, "column": 6, "endLine": 4, "endColumn": 14}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 5, "column": 3, "endLine": 5, "endColumn": 7}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 7, "column": 3, "endLine": 7, "endColumn": 4}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 9, "column": 26, "endLine": 9, "endColumn": 27}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 10, "column": 24, "endLine": 10, "endColumn": 28}]}
```

---

## Test: names of several kinds

Messages, sets of them and sets of imports share their names, and so do all types; handle types and constants have their own.

### Case description

```yaml
gesBlock: case
id: all-errors-duplicate-kinds
schemaApi: {"sources": ["message Go()\nmessages Go as (Go)\nimports Go {\n}\nhandle @Go with id :Text max 8\nhandle @Go with id :Text max 9\nconstant $go be 1\nconstant $go be 2\nparameter go: :Number\nparameter go: :Number\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.duplicateName", "source": "schema0.gess", "line": 2, "column": 1, "endLine": 2, "endColumn": 12, "other": {"source": "schema0.gess", "line": 1, "column": 1}}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 3, "column": 1, "endLine": 3, "endColumn": 11, "other": {"source": "schema0.gess", "line": 1, "column": 1}}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 6, "column": 1, "endLine": 6, "endColumn": 11, "other": {"source": "schema0.gess", "line": 5, "column": 1}}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 8, "column": 1, "endLine": 8, "endColumn": 13, "other": {"source": "schema0.gess", "line": 7, "column": 1}}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 10, "column": 1, "endLine": 10, "endColumn": 13, "other": {"source": "schema0.gess", "line": 9, "column": 1}}]}
```

---

## Test: two groups of cycles

A cycle is one error for each group of schemas that reach each other, at the first of them. What holds a member says nothing.

### Case description

```yaml
gesBlock: case
id: all-errors-cycle-groups
schemaApi: {"sources": ["schema :A as { b: :B }\nschema :B as { a: :A, c: :C }\nschema :C as { d: :D }\nschema :D as { c: :C optional }\nschema :E as { a: :A, e: :Missing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.cycle", "source": "schema0.gess", "line": 1, "column": 1, "endLine": 1, "endColumn": 10}, {"code": "schema.cycle", "source": "schema0.gess", "line": 3, "column": 1, "endLine": 3, "endColumn": 10}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 5, "column": 26, "endLine": 5, "endColumn": 34}]}
```

---

## Test: schemas that take each other

Schemas whose `with` leads back are one group, and so are projections. Each may have any field.

### Case description

```yaml
gesBlock: case
id: all-errors-cycle-with
schemaApi: {"sources": ["schema :A as {\n  with :B\n  a: :Number default x\n}\nschema :B as {\n  with :A\n}\nschema :C as {\n  with :B\n  c: :Number default y\n  d: :Missing\n}\nprojection :P of :Q as { a }\nprojection :Q of :P as { a }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.cycle", "source": "schema0.gess", "line": 2, "column": 3, "endLine": 2, "endColumn": 7}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 11, "column": 6, "endLine": 11, "endColumn": 14}, {"code": "schema.invalidProjection", "source": "schema0.gess", "line": 13, "column": 18, "endLine": 13, "endColumn": 20}]}
```

---

## Test: named types that hold each other

A named type that holds itself is broken for whatever names it.

### Case description

```yaml
gesBlock: case
id: all-errors-cycle-types
schemaApi: {"sources": ["type :A as :Number | :B\ntype :B as :Text max 8 | :A\ntype :C as :C | :Boolean\nschema :D as {\n  a: :A\n  b: :B optional\n  c: :Missing\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.cycle", "source": "schema0.gess", "line": 1, "column": 22, "endLine": 1, "endColumn": 24}, {"code": "schema.cycle", "source": "schema0.gess", "line": 3, "column": 12, "endLine": 3, "endColumn": 14}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 7, "column": 6, "endLine": 7, "endColumn": 14}]}
```

---

## Test: defaults that lead back

Defaults of one record that lead back to each other are one error, whatever else follows them into the cycle.

### Case description

```yaml
gesBlock: case
id: all-errors-cycle-defaults
schemaApi: {"sources": ["schema :A as {\n  a: :Number default b\n  b: :Number default c\n  c: :Number default b\n  d: :Number default e\n  e: :Number default d\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.cycle", "source": "schema0.gess", "line": 3, "column": 14, "endLine": 3, "endColumn": 21}, {"code": "schema.cycle", "source": "schema0.gess", "line": 5, "column": 14, "endLine": 5, "endColumn": 21}]}
```

---

## Test: sets of imports that include each other

Each group of sets is one error, at its first set.

### Case description

```yaml
gesBlock: case
id: all-errors-cycle-imports
schemaApi: {"sources": ["imports A {\n  B\n}\nimports B {\n  A\n  C\n}\nimports C {\n  C\n}\nimports D {\n  A\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.cycle", "source": "schema0.gess", "line": 2, "column": 3, "endLine": 2, "endColumn": 4}, {"code": "schema.cycle", "source": "schema0.gess", "line": 9, "column": 3, "endLine": 9, "endColumn": 4}]}
```

---

## Test: an added field that leads back

A cycle that only an added field closes is an error of that field.

### Case description

```yaml
gesBlock: case
id: all-errors-cycle-added
schemaApi: {"sources": ["open schema :A as { b: :B }\nopen schema :B as { b: :Number }\n", "extend schema :B with {\n  a: :A optional\n  c: :Missing optional\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.cycle", "source": "schema1.gess", "line": 2, "column": 3, "endLine": 2, "endColumn": 4}, {"code": "schema.unknownName", "source": "schema1.gess", "line": 3, "column": 6, "endLine": 3, "endColumn": 14}]}
```

---

## Test: one error through many users

A wrong field that other schemas take, project, and encode is wrong in one place.

### Case description

```yaml
gesBlock: case
id: all-errors-once-with
schemaApi: {"sources": ["schema :Base as {\n  a: :Number integer between 3 and 1\n  t: :Text\n}\nwire schema :A as { with :Base }\nwire schema :B as { with :Base }\nwire message Move(base: :Base, a: :A)\nwire message Stop(base: :Base)\nprojection :P of :A as { a, t }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidRange", "source": "schema0.gess", "line": 2, "column": 30, "endLine": 2, "endColumn": 31}, {"code": "schema.notEncodable", "source": "schema0.gess", "line": 3, "column": 6, "endLine": 3, "endColumn": 11}]}
```

---

## Test: what cannot be encoded

Each field that has no encoding is one error, however many messages reach it, and the other fields of one message are judged too.

### Case description

```yaml
gesBlock: case
id: all-errors-once-encode
schemaApi: {"sources": ["schema :Base as {\n  t: :Text\n  u: :List(:Number)\n}\nwire message Move(base: :Base, n: :Dice)\nwire message Stop(base: :Base, m: :Text)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.notEncodable", "source": "schema0.gess", "line": 2, "column": 6, "endLine": 2, "endColumn": 11}, {"code": "schema.notEncodable", "source": "schema0.gess", "line": 3, "column": 6, "endLine": 3, "endColumn": 11}, {"code": "schema.notEncodable", "source": "schema0.gess", "line": 5, "column": 35, "endLine": 5, "endColumn": 40}, {"code": "schema.notEncodable", "source": "schema0.gess", "line": 6, "column": 35, "endLine": 6, "endColumn": 40}]}
```

---

## Test: two broken arguments

Each argument of one message is a part of its own, whether its text or a rule is wrong.

### Case description

```yaml
gesBlock: case
id: all-errors-arguments
schemaApi: {"sources": ["message Move(x: :Number betwen 0 and 3, y: :Missing, z: :Number between 3 and 1, w: :Text max 8 default 3)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 25, "endLine": 1, "endColumn": 31}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 44, "endLine": 1, "endColumn": 52}, {"code": "schema.invalidRange", "source": "schema0.gess", "line": 1, "column": 73, "endLine": 1, "endColumn": 74}, {"code": "schema.invalidDefault", "source": "schema0.gess", "line": 1, "column": 97, "endLine": 1, "endColumn": 104}]}
```

---

## Test: alternatives of one type

Each alternative of a field or a named type is judged, and the union as a whole only when all are sound.

### Case description

```yaml
gesBlock: case
id: all-errors-alternatives
schemaApi: {"sources": ["type :A as :Missing | :Number between 3 and 1 | :Number\nschema :B as {\n  a: :A\n  b: :Absent | :Text max 8 | :Gone\n  c: :Text max 8 | :Text max 9\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 12, "endLine": 1, "endColumn": 20}, {"code": "schema.invalidRange", "source": "schema0.gess", "line": 1, "column": 39, "endLine": 1, "endColumn": 40}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 4, "column": 6, "endLine": 4, "endColumn": 13}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 4, "column": 30, "endLine": 4, "endColumn": 35}, {"code": "schema.invalidUnion", "source": "schema0.gess", "line": 5, "column": 20, "endLine": 5, "endColumn": 25}]}
```

---

## Test: extensions and external types

Each function, argument, result, field and constructor is judged on its own.

### Case description

```yaml
gesBlock: case
id: all-errors-extensions
schemaApi: {"sources": ["extension :a.b {\n  function f(x: :Missing, x: :Number) → :Absent\n  function f(x: :Number) → :Number\n  predicate f()\n}\nextension :a.b.f {\n  function g() → :Number\n}\nexternal :Hex as {\n  q: :Gone\n  q: :Number\n  r: :Number\n  constructor (q, s, r, r)\n  constructor (r)\n  constructor (r)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 2, "column": 17, "endLine": 2, "endColumn": 25}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 2, "column": 27, "endLine": 2, "endColumn": 28}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 2, "column": 41, "endLine": 2, "endColumn": 48}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 12, "other": {"source": "schema0.gess", "line": 2, "column": 3}}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 6, "column": 1, "endLine": 6, "endColumn": 17, "other": {"source": "schema0.gess", "line": 2, "column": 3}}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 10, "column": 6, "endLine": 10, "endColumn": 11}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 11, "column": 3, "endLine": 11, "endColumn": 4}, {"code": "schema.invalidExternal", "source": "schema0.gess", "line": 13, "column": 19, "endLine": 13, "endColumn": 20}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 13, "column": 25, "endLine": 13, "endColumn": 26}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 15, "column": 3, "endLine": 15, "endColumn": 14}]}
```

---

## Test: an external type with a broken field

A constructor that takes the broken field says nothing.

### Case description

```yaml
gesBlock: case
id: all-errors-external-broken
schemaApi: {"sources": ["external :Hex as {\n  q :Number\n  r: :Number\n  constructor (q, r)\n  constructor (s)\n}\nschema :A as { h: :Hex }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 6, "endLine": 2, "endColumn": 12}, {"code": "schema.invalidExternal", "source": "schema0.gess", "line": 5, "column": 16, "endLine": 5, "endColumn": 17}, {"code": "schema.invalidExternal", "source": "schema0.gess", "line": 7, "column": 19, "endLine": 7, "endColumn": 23}]}
```

---

## Test: parts of a network

Each route, party value, line and rule is one part. Neither a wrong rule nor an unknown root hides the others.

### Case description

```yaml
gesBlock: case
id: all-errors-network-parts
schemaApi: {"sources": ["handle @Unit of :Unit with id :Text max 8\nschema :Unit as { hits: :Number integer between 0 and 9 }\nwire message Move(x: :Number integer between 0 and 9)\nmessage Stop()\nnetwork :Game as {\n  party side: :Text max 8\n  party hero: :Boolean\n  party hero: :Boolean\n  client sends Move latest\n  client sends Move reliable\n  client sends Move reliable\n  client sends Stop reliable\n  server sends Gone reliable\n  server owns @Unit accepting changes from client where gone = 1 visible where party.absent\n  client subscribes @Unt\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidRoute", "source": "schema0.gess", "line": 6, "column": 15, "endLine": 6, "endColumn": 20}, {"code": "schema.duplicateName", "source": "schema0.gess", "line": 8, "column": 9, "endLine": 8, "endColumn": 13}, {"code": "schema.invalidRoute", "source": "schema0.gess", "line": 9, "column": 21, "endLine": 9, "endColumn": 27}, {"code": "schema.duplicateRoute", "source": "schema0.gess", "line": 11, "column": 3, "endLine": 11, "endColumn": 9}, {"code": "schema.invalidRoute", "source": "schema0.gess", "line": 12, "column": 16, "endLine": 12, "endColumn": 20}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 13, "column": 16, "endLine": 13, "endColumn": 20}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 14, "column": 57, "endLine": 14, "endColumn": 61}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 14, "column": 80, "endLine": 14, "endColumn": 85}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 15, "column": 21, "endLine": 15, "endColumn": 25}]}
```

---

## Test: a broken party value

A rule that reads a broken party value says nothing, and one that reads an undeclared one does.

### Case description

```yaml
gesBlock: case
id: all-errors-network-party
schemaApi: {"sources": ["handle @Unit of :Unit with id :Text max 8\nschema :Unit as { open: :Boolean }\nhandle @Item of :Unit with id :Text max 8\nnetwork :Game as {\n  party hero :Boolean\n  party side: :Boolean\n  server owns @Unit visible where party.hero\n  server owns @Item visible where party.other\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 5, "column": 15, "endLine": 5, "endColumn": 22}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 8, "column": 35, "endLine": 8, "endColumn": 40}]}
```

---

## Test: owners of an incomplete network

A network with a broken route may own any type, so that no subscription lacks its owner.

### Case description

```yaml
gesBlock: case
id: all-errors-network-incomplete
schemaApi: {"sources": ["handle @Unit of :Unit with id :Text max 8\nschema :Unit as { open: :Boolean }\nnetwork :Game as {\n  server own @Unit\n  client subscribes @Unit\n  client subscribes @Item\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 10, "endLine": 4, "endColumn": 13}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 6, "column": 21, "endLine": 6, "endColumn": 26}]}
```

---

## Test: owners of a complete network

The same network without a broken route lacks the owner.

### Case description

```yaml
gesBlock: case
id: all-errors-network-owner
schemaApi: {"sources": ["handle @Unit of :Unit with id :Text max 8\nschema :Unit as { open: :Boolean }\nwire message Go()\nnetwork :Game as {\n  client sends Go reliable\n  client subscribes @Unit\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidRoute", "source": "schema0.gess", "line": 6, "column": 21, "endLine": 6, "endColumn": 26}]}
```

---

## Test: anchors of several fields

The clause of each field is judged on its own, and one that needs a broken field is silent.

### Case description

```yaml
gesBlock: case
id: all-errors-anchors
schemaApi: {"sources": ["schema :Rule as {\n  type: :Type between 1\n  other: :Number\n  a: :Text path in type\n  b: :Text path in other\n  c: :Text path in missing\n  d: :Text name in gone\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 15, "endLine": 2, "endColumn": 22}, {"code": "schema.invalidAnchor", "source": "schema0.gess", "line": 5, "column": 20, "endLine": 5, "endColumn": 25}]}
```

---

## Test: missing anchors

Without a broken field every missing anchor is an error.

### Case description

```yaml
gesBlock: case
id: all-errors-anchors-sound
schemaApi: {"sources": ["schema :Rule as {\n  a: :Text path in missing\n  d: :Text name in gone\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 2, "column": 20, "endLine": 2, "endColumn": 27}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 20, "endLine": 3, "endColumn": 24}]}
```

---

## Test: packed schemas

A packed schema that holds a broken one has no width, which is no error of its own.

### Case description

```yaml
gesBlock: case
id: all-errors-packed
schemaApi: {"sources": ["packed schema :A as {\n  a: :Number integer between 0 and 9\n  b: :Number\n}\npacked schema :B as { a: :A }\npacked(8) schema :C as { a: :Number integer betwen 0 and 9000, b: :Number integer between 0 and 9000 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.packedField", "source": "schema0.gess", "line": 3, "column": 6, "endLine": 3, "endColumn": 13}, {"code": "schema.syntax", "source": "schema0.gess", "line": 6, "column": 45, "endLine": 6, "endColumn": 51}]}
```

---

## Test: the order of rule and syntax errors

Errors stand by source and place, whichever pass finds them.

### Case description

```yaml
gesBlock: case
id: all-errors-order
schemaApi: {"sources": ["schema :B as { a: :Later }\nschema :C as { a :Number }\nschema :D as { a: :Number between 3 and 1 }\n", "constant $a 3\nschema :D as { a: :Gone }\nschema :E as { a }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 1, "column": 19, "endLine": 1, "endColumn": 25}, {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 19, "endLine": 2, "endColumn": 25}, {"code": "schema.invalidRange", "source": "schema0.gess", "line": 3, "column": 35, "endLine": 3, "endColumn": 36}, {"code": "schema.syntax", "source": "schema1.gess", "line": 1, "column": 13, "endLine": 1, "endColumn": 14}, {"code": "schema.duplicateName", "source": "schema1.gess", "line": 2, "column": 1, "endLine": 2, "endColumn": 10, "other": {"source": "schema0.gess", "line": 3, "column": 1}}, {"code": "schema.unknownName", "source": "schema1.gess", "line": 2, "column": 19, "endLine": 2, "endColumn": 24}, {"code": "schema.syntax", "source": "schema1.gess", "line": 3, "column": 18, "endLine": 3, "endColumn": 19}]}
```

---

## Test: an unclosed bracket within a record default

The fields that the open bracket swallows are possible fields, for a computed field, a rule, a `with` and a projection.

### Case description

```yaml
gesBlock: case
id: all-errors-unclosed-list
schemaApi: {"sources": ["schema :Spot as { x: :Number, y: :Number }\nschema :A as {\n  p: :Spot default [x: 1, y: 2\n  a: :Number\n  b: :Number\n}\nschema :B as {\n  with :A\n  c: :Number computed by a + 1\n  d: :Number computed by z + 1\n}\nprojection :P of :A as { a, b } where a = 1\nprojection :Q of :A as { z }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 4}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 10, "column": 26, "endLine": 10, "endColumn": 27}, {"code": "schema.invalidProjection", "source": "schema0.gess", "line": 13, "column": 26, "endLine": 13, "endColumn": 27}]}
```

---

## Test: an unclosed parenthesis within a type

The same for a parenthesis.

### Case description

```yaml
gesBlock: case
id: all-errors-unclosed-parenthesis-with-rules
schemaApi: {"sources": ["schema :A as {\n  p: :Tag(#a, #b\n  a: :Number\n  b: :Number\n}\nschema :B as {\n  with :A\n  c: :Number computed by a + 1\n}\nprojection :P of :A as { a, b } where a = 1\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 3, "endLine": 3, "endColumn": 4}]}
```

---

## Test: a surplus brace

What stands behind a brace too many may belong to the declaration in front of it.

### Case description

```yaml
gesBlock: case
id: all-errors-surplus-brace
schemaApi: {"sources": ["schema :A as {\n  a: :Number\n  }\n  b: :Number\n}\nschema :B as {\n  with :A\n  c: :Number computed by b + 1\n  d: :Number computed by z + 1\n}\nprojection :P of :A as { a, b, y } where b = 1\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 4}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 9, "column": 26, "endLine": 9, "endColumn": 27}, {"code": "schema.invalidProjection", "source": "schema0.gess", "line": 11, "column": 32, "endLine": 11, "endColumn": 33}]}
```

---

## Test: a surplus parenthesis

The same for the arguments of a message.

### Case description

```yaml
gesBlock: case
id: all-errors-surplus-parenthesis
schemaApi: {"sources": ["message Move(x: :Number), y: :Number)\nmessages All(z: :Number)) as (Move)\nschema :A as {\n  a: :Number)\n  b: :Number\n}\nprojection :P of :A as { a, b }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 1, "column": 25, "endLine": 1, "endColumn": 26}, {"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 25, "endLine": 2, "endColumn": 26}, {"code": "schema.syntax", "source": "schema0.gess", "line": 4, "column": 13, "endLine": 4, "endColumn": 14}]}
```

---

## Test: a with that cannot be read

A schema with a broken `with` may have any field.

### Case description

```yaml
gesBlock: case
id: all-errors-with-broken
schemaApi: {"sources": ["schema :Base as { x: :Number }\nschema :A as {\n  with :Base without x\n  a: :Number\n  b: :Number computed by y + 1\n}\nschema :B as {\n  with :A\n  c: :Number computed by z + 1\n}\nprojection :P of :B as { x } where x = 1\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 3, "column": 22, "endLine": 3, "endColumn": 23}]}
```

---

## Test: a with of no schema

The same when the `with` names nothing or no schema. The place of the name is the only error.

### Case description

```yaml
gesBlock: case
id: all-errors-with-unknown
schemaApi: {"sources": ["schema :A as {\n  with :Missing\n  b: :Number computed by y + 1\n}\ntags :Kinds as (#a)\nschema :B as {\n  with :Kinds\n  c: :Number computed by z + 1\n}\nprojection :P of :B as { x } where x = 1\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 2, "column": 3, "endLine": 2, "endColumn": 7}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 7, "column": 3, "endLine": 7, "endColumn": 7}]}
```

---

## Test: a with of an incomplete schema

A schema passes on what it may have, without the names it leaves out.

### Case description

```yaml
gesBlock: case
id: all-errors-with-incomplete
schemaApi: {"sources": ["schema :Base as {\n  x :Number\n  y: :Number\n}\nschema :A as {\n  with :Base without (x)\n}\nprojection :P of :A as { y, x }\nschema :B as {\n  with :Base\n}\nprojection :Q of :B as { y, x, z } where x = 1\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.syntax", "source": "schema0.gess", "line": 2, "column": 6, "endLine": 2, "endColumn": 12}, {"code": "schema.invalidProjection", "source": "schema0.gess", "line": 8, "column": 29, "endLine": 8, "endColumn": 30}, {"code": "schema.invalidProjection", "source": "schema0.gess", "line": 12, "column": 32, "endLine": 12, "endColumn": 33}]}
```

---

## Test: a with that leaves out no field

A name to leave out that the schema lacks is the error, and the fields are not known then.

### Case description

```yaml
gesBlock: case
id: all-errors-with-without
schemaApi: {"sources": ["schema :Base as { x: :Number }\nschema :A as {\n  with :Base without (y)\n  b: :Number computed by z + 1\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 23, "endLine": 3, "endColumn": 24}]}
```

---

## Test: a broken added field

Scripts see added fields, so a name that a broken block may add is a possible one; the block and its schema stay known.

### Case description

```yaml
gesBlock: case
id: all-errors-extend-entry
schemaApi: {"sources": ["open schema :A as { a: :Number }\nprojection :P of :A as { b }\nprojection :Q of :A as { c }\n", "extend schema :A with {\n  b :Number optional\n  d: :Missing optional\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidProjection", "source": "schema0.gess", "line": 3, "column": 26, "endLine": 3, "endColumn": 27}, {"code": "schema.syntax", "source": "schema1.gess", "line": 2, "column": 6, "endLine": 2, "endColumn": 12}, {"code": "schema.unknownName", "source": "schema1.gess", "line": 3, "column": 6, "endLine": 3, "endColumn": 14}]}
```

---

## Test: a broken head of an added block

A block without a legible schema may extend every open one, but no other.

### Case description

```yaml
gesBlock: case
id: all-errors-extend-head
schemaApi: {"sources": ["open schema :A as { a: :Number }\nschema :B as { b: :Number }\nprojection :P of :A as { x }\nprojection :Q of :B as { x }\n", "extend schema 3 with {\n  x: :Number optional\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidProjection", "source": "schema0.gess", "line": 4, "column": 26, "endLine": 4, "endColumn": 27}, {"code": "schema.syntax", "source": "schema1.gess", "line": 1, "column": 15, "endLine": 1, "endColumn": 16}]}
```

---

## Test: a block that its schema refuses

The fields of a refused block are judged, and the schema may have them.

### Case description

```yaml
gesBlock: case
id: all-errors-extend-refused
schemaApi: {"sources": ["schema :A as { a: :Number }\nprojection :P of :A as { b }\nprojection :Q of :A as { c }\n", "extend schema :A with {\n  b: :Number optional\n  d: :Missing optional\n}\nextend schema :Gone with { e: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidProjection", "source": "schema0.gess", "line": 3, "column": 26, "endLine": 3, "endColumn": 27}, {"code": "schema.invalidExtend", "source": "schema1.gess", "line": 1, "column": 15, "endLine": 1, "endColumn": 17, "other": {"source": "schema0.gess", "line": 1, "column": 1}}, {"code": "schema.unknownName", "source": "schema1.gess", "line": 3, "column": 6, "endLine": 3, "endColumn": 14}, {"code": "schema.unknownName", "source": "schema1.gess", "line": 5, "column": 15, "endLine": 5, "endColumn": 20}, {"code": "schema.invalidExtend", "source": "schema1.gess", "line": 5, "column": 28, "endLine": 5, "endColumn": 29}]}
```

---

## Test: one error for a chain that is too deep

Schemas that nest too deep are one error where the limit is passed.

### Case description

```yaml
gesBlock: case
id: all-errors-nesting-chain
schemaApi: {"sources": ["schema :S0 as { s: :S1 }\nschema :S1 as { s: :S2 }\nschema :S2 as { s: :S3 }\nschema :S3 as { s: :S4 }\nschema :S4 as { s: :S5 }\nschema :S5 as { s: :S6 }\nschema :S6 as { s: :S7 }\nschema :S7 as { s: :S8 }\nschema :S8 as { s: :S9 }\nschema :S9 as { s: :S10 }\nschema :S10 as { s: :S11 }\nschema :S11 as { s: :S12 }\nschema :S12 as { s: :S13 }\nschema :S13 as { s: :S14 }\nschema :S14 as { s: :S15 }\nschema :S15 as { s: :S16 }\nschema :S16 as { s: :S17 }\nschema :S17 as { s: :S18 }\nschema :S18 as { s: :S19 }\nschema :S19 as { s: :S20 }\nschema :S20 as { s: :S21 }\nschema :S21 as { s: :S22 }\nschema :S22 as { s: :S23 }\nschema :S23 as { s: :S24 }\nschema :S24 as { s: :S25 }\nschema :S25 as { s: :S26 }\nschema :S26 as { s: :S27 }\nschema :S27 as { s: :S28 }\nschema :S28 as { s: :S29 }\nschema :S29 as { s: :S30 }\nschema :S30 as { s: :S31 }\nschema :S31 as { s: :S32 }\nschema :S32 as { s: :S33 }\nschema :S33 as { s: :S34 }\nschema :S34 as { s: :S35 }\nschema :S35 as { a: :Number }\nschema :T as { s: :S0, t: :Missing }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.cycle", "source": "schema0.gess", "line": 33, "column": 1, "endLine": 33, "endColumn": 12}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 37, "column": 27, "endLine": 37, "endColumn": 35}]}
```

---

## Test: leases and owners

The times, the root and the owner of a lease type are parts.

### Case description

```yaml
gesBlock: case
id: all-errors-leases
schemaApi: {"sources": ["handle @Unit of :Unit with id :Text max 8\nhandle @Edit of :Edit leases @Unit idle 9s grace 5s\nhandle @Lock of :Gone leases @Unt idle 900s grace 5s\nschema :Unit as { a: :Number }\nschema :Edit as { b: :Number }\nwire message Go()\nnetwork :Game as {\n  client sends Go reliable\n  server owns @Unit\n  client owns @Edit\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"errors": [{"code": "schema.invalidHandle", "source": "schema0.gess", "line": 2, "column": 41, "endLine": 2, "endColumn": 43}, {"code": "schema.invalidHandle", "source": "schema0.gess", "line": 3, "column": 17, "endLine": 3, "endColumn": 22}, {"code": "schema.unknownName", "source": "schema0.gess", "line": 3, "column": 30, "endLine": 3, "endColumn": 34}, {"code": "schema.invalidRoute", "source": "schema0.gess", "line": 10, "column": 15, "endLine": 10, "endColumn": 20}]}
```
