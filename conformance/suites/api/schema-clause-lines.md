---
formatVersion: 1
suiteId: api.schema-clause-lines
title: GES schema clauses on their own lines
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES schema clauses on their own lines

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies line breaks and comments before the clauses of a field and its type: the canonical form and hash are those of the field on one line, words before `:` stay fields, and a clause itself stays on one line. *Since: Unreleased.*

---

## Test: number constraints and a marker on their own lines

Each clause of a number may follow a line break, and the canonical form and hash are those of the same field on one line.

### Case description

```yaml
gesBlock: case
id: number-lines
schemaApi: {"sources": ["schema :S as {\n  id: :Number\n    integer\n    between 0 and 9\n    key\n  x: :Quantity(m)\n    between -5m and 5m\n    step 1cm\n    delta within 1m\n    optional\n  a: :Quantity(°)\n    wrapping between 0° and 360°\n    step 1°\n  d: :Dice\n    max 3\n    between 1 and 6\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield id Number integer between 0e0 9e0 key\nfield x Quantity(meter) between -5e0 5e0 step 1e-2 delta 1e0 optional\nfield a Quantity(degree) wrapping between 0e0 36e1 step 1e0\nfield d Dice max 3 between 1e0 6e0\n", "hash": "c6c110e888dae603"}
```

---

## Test: the same numbers on one line

The hash of the previous case.

### Case description

```yaml
gesBlock: case
id: number-line
schemaApi: {"sources": ["schema :S as {\n  id: :Number integer between 0 and 9 key\n  x: :Quantity(m) between -5m and 5m step 1cm delta within 1m optional\n  a: :Quantity(°) wrapping between 0° and 360° step 1°\n  d: :Dice max 3 between 1 and 6\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield id Number integer between 0e0 9e0 key\nfield x Quantity(meter) between -5e0 5e0 step 1e-2 delta 1e0 optional\nfield a Quantity(degree) wrapping between 0e0 36e1 step 1e0\nfield d Dice max 3 between 1e0 6e0\n", "hash": "c6c110e888dae603"}
```

---

## Test: comments and blank lines between clauses

Comments and blank lines may stand wherever a line break may, also with spaces before the line ends and without any indentation.

### Case description

```yaml
gesBlock: case
id: comments
schemaApi: {"sources": ["schema :S as {\n  n: :Number // a level\n\n    // whole levels only\n    integer  \n\nbetween 0 and 9 // ten of them\n    optional // often left out\n  // the next field\n\n  b: :Boolean\r\n    default true\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield n Number integer between 0e0 9e0 optional\nfield b Boolean default true\n", "hash": "f755f8ca3902a0a5"}
```

---

## Test: sizes, depth, marker and block on their own lines

A recursive List takes `max` and `depth` on a line each, and `block` may follow the marker's line.

### Case description

```yaml
gesBlock: case
id: list
schemaApi: {"sources": ["schema :N as {\n  kind: :Tag(#row, #text)\n    block word\n  five: :List(:Number)\n    exactly 5\n  raw: :Bytes\n    max 16\n  children: :List(:N)\n    max 4\n    depth 3\n    optional\n    block body\n}\n"], "root": "N", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema N\nfield kind Tag(#row #text)\nfield five List(Number) exactly 5\nfield raw Bytes max 16\nfield children List(N) max 4 depth 3 optional\n", "hash": "345ca082e25503ae"}
```

---

## Test: anchors on their own lines

`path in`, `with roots`, `relative`, `name in`, `argument of` and `covering` may each follow a line break; the two words of an anchor stay together.

### Case description

```yaml
gesBlock: case
id: anchors
schemaApi: {"sources": ["schema :Root as { name: :Text max 8 key, type: :Type }\nschema :Arg as { name: :Text \n  max 8\n  argument of send, value: :Number }\nschema :V as {\n  source: :Type schema\n  state: :List(:Root) max 4\n  parameters: :List(:Root) max 4\n  set: :HandlerSet\n  send: :Handler in set\n  path: :Text\n    max 16\n    path in source\n    with roots state, parameters\n    relative to other\n    optional\n  other: :Text path in source\n    relative optional\n  items: :List(:Item)\n    max 4\n  pick: :Tag\n    max 8\n    name in items\n  args: :List(:Arg)\n    max 4\n    covering send\n}\nschema :Item as { id: :Text max 8 key }\n"], "root": "V", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema V\nfield source Type schema\nfield state List(Root) max 4\nfield parameters List(Root) max 4\nfield set HandlerSet\nfield send Handler in set\nfield path Text max 16 path in source with roots state parameters relative to other optional\nfield other Text path in source relative optional\nfield items List(Item) max 4\nfield pick Tag max 8 name in items\nfield args List(Arg) max 4 covering send\nschema Root\nfield name Text max 8 key\nfield type Type\nschema Item\nfield id Text max 8 key\nschema Arg\nfield name Text max 8 argument of send\nfield value Number\n", "hash": "941528bd71f0ea68"}
```

---

## Test: computed by and default on their own lines

The expression starts after `computed by` as before and ends with its line; a record default may go on inside its brackets.

### Case description

```yaml
gesBlock: case
id: computed
schemaApi: {"sources": ["schema :C as { a: :Number default 1, b: :Number default 2 }\nschema :S as {\n  a: :Number\n  twice: :Number\n    // both\n    computed by\n      a * 2\n  c: :C\n    default [\n      a: 3\n    ]\n  t: :Text\n    max 8\n    default \"a b\"\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield a Number\nfield c C default [a: 3e0]\nfield t Text max 8 default \"a b\"\ncomputed twice Number (multiply (field a) (number 2e0))\nschema C\nfield a Number default 1e0\nfield b Number default 2e0\n", "hash": "f119b0b5ed24b393"}
```

---

## Test: clauses of the alternatives of a union

A clause of a type belongs to the alternative before it and a following line with `|` continues the union; the marker belongs to the field.

### Case description

```yaml
gesBlock: case
id: union
schemaApi: {"sources": ["schema :S as {\n  name: :Tag(#a)\n    | id: :Text\n      max 8\n    | :Number\n      integer\n      between 0 and 9 |\n      :Boolean\n    optional\n  items: :List(:Text\n    max 4\n    | :Number\n    integer) max 2\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield name Tag(#a) | Text max 8 | Number integer between 0e0 9e0 | Boolean optional\nfield items List(Text max 4 | Number integer) max 2\n", "hash": "995e8fa08bb1296e"}
```

---

## Test: a polygon size and axis constraints on their own lines

A `max` may stand before the axis block, and the constraints of an axis follow the same rule; the next axis starts with its name.

### Case description

```yaml
gesBlock: case
id: spatial
schemaApi: {"sources": ["schema :S as {\n  area: :Poly(m)\n    max 8 {\n      x\n        between 0m and 9m\n        step 1m\n      y between 0m and 9m\n        step 1m\n    }\n    optional\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield area Poly(meter) max 8 { x between 0e0 9e0 step 1e0 ; y between 0e0 9e0 step 1e0 } optional\n", "hash": "90ec80d9ba8551a9"}
```

---

## Test: the size of a Map on its own line

The clause follows the same rule.

### Case description

```yaml
gesBlock: case
id: map
schemaApi: {"sources": ["handle @U with id :Number\n  integer\n  between 0 and 9\nschema :S as {\n  votes: :Map(@U → :Number\n    integer)\n    max 4\n    optional\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield votes Map(@U -> Number integer) max 4 optional\nhandle U\nstateless\nid Number integer between 0e0 9e0\nversion none\n", "hash": "5021b4986054e5bb"}
```

---

## Test: clauses of named types, ids, parts and party values

These share the reader of types, and no declaration, route or `handle` clause starts with a clause word of a field.

### Case description

```yaml
gesBlock: case
id: named-type
schemaApi: {"sources": ["type :Name as :Text\n  max 8\ntype :Level as :Number\n  integer // whole\n  between 0 and 9\nhandle @U with id :Text\n  max 8\n  versioned by hash(#sha1)\nhandle @P keyed by @U\n  with part :Number\n    integer\n    between 0 and 9\n  versioned by revision\nnetwork :G as {\n  party level: :Number\n    integer\n    between 0 and 9\n  server sends :S reliable\n}\nwire schema :S as { name: :Name, level: :Level, user: @U~, part: @P }\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield name Text max 8\nfield level Number integer between 0e0 9e0\nfield user @U~\nfield part @P\nhandle U\nstateless\nid Text max 8\nversion hash(#sha1)\nhandle P keyed U\nstateless\npart Number integer between 0e0 9e0\nversion revision Number integer\n", "hash": "6ebf4a4263bb121f"}
```

---

## Test: clauses of message arguments and set parameters

Between the parentheses a comma still separates the arguments.

### Case description

```yaml
gesBlock: case
id: messages
schemaApi: {"sources": ["message Hit(\n  target: :Number\n    integer\n    between 0 and 9,\n  _ damage: :Number\n    integer\n    optional\n)\nmessages Combat(\n  round: :Number\n    integer\n    default 1\n) as (Hit)\n"], "root": "Combat", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nmessages Combat\nargument round Number integer default 1e0\nmember Hit\nmessage Hit\nargument target Number integer between 0e0 9e0\nargument _ damage Number integer optional\n", "hash": "0bba73ce5a372ed8"}
```

---

## Test: fields named like the clauses, without clauses before them

A word before `:` is a field, also where the clause of that name could follow; these schemas were valid before and keep their hash.

### Case description

```yaml
gesBlock: case
id: field-names
schemaApi: {"sources": ["schema :S as {\n  max: :Number\n  exactly: :Number\n  depth: :Number\n  covering: :Number\n  path: :Number\n  name: :Number\n  argument: :Number\n  with: :Number\n  relative: :Number\n  or: :Number\n  integer: :Number\n  between: :Number\n  wrapping: :Number\n  step: :Number\n  delta: :Number\n  optional: :Number\n  key: :Number\n  block: :Number\n  default: :Number\n  computed: :Number\n  when: :Number\n  unless: :Number\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield max Number\nfield exactly Number\nfield depth Number\nfield covering Number\nfield path Number\nfield name Number\nfield argument Number\nfield with Number\nfield relative Number\nfield or Number\nfield integer Number\nfield between Number\nfield wrapping Number\nfield step Number\nfield delta Number\nfield optional Number\nfield key Number\nfield block Number\nfield default Number\nfield computed Number\nfield when Number\nfield unless Number\n", "hash": "d59cc0afd4a368f0"}
```

---

## Test: fields named like the clauses, after a field that could go on

Comments, blank lines and spaces before the colon change nothing.

### Case description

```yaml
gesBlock: case
id: field-names-after-clauses
schemaApi: {"sources": ["schema :S as {\n  a0: :Text\n    // not a clause\n\n  max : :Boolean\n  a1: :List(:Number)\n    // not a clause\n\n  exactly : :Boolean\n  a2: :List(:Number) max 2\n    // not a clause\n\n  depth : :Boolean\n  a3: :List(:Number) max 2\n    // not a clause\n\n  covering : :Boolean\n  a4: :Text max 4\n    // not a clause\n\n  path : :Boolean\n  a5: :Tag max 4\n    // not a clause\n\n  name : :Boolean\n  a6: :Text\n    // not a clause\n\n  argument : :Boolean\n  a7: :Text\n    // not a clause\n\n  with : :Boolean\n  a8: :Text\n    // not a clause\n\n  relative : :Boolean\n  a9: :Text\n    // not a clause\n\n  or : :Boolean\n  a10: :Number\n    // not a clause\n\n  integer : :Boolean\n  a11: :Number\n    // not a clause\n\n  between : :Boolean\n  a12: :Number\n    // not a clause\n\n  wrapping : :Boolean\n  a13: :Number between 0 and 9\n    // not a clause\n\n  step : :Boolean\n  a14: :Number between 0 and 9 step 1\n    // not a clause\n\n  delta : :Boolean\n  a15: :Number\n    // not a clause\n\n  optional : :Boolean\n  a16: :Number\n    // not a clause\n\n  key : :Boolean\n  a17: :Number optional\n    // not a clause\n\n  block : :Boolean\n  a18: :Number optional\n    // not a clause\n\n  default : :Boolean\n  a19: :Number optional\n    // not a clause\n\n  computed : :Boolean\n  a20: :Number\n    // not a clause\n\n  when : :Boolean\n  a21: :Number\n    // not a clause\n\n  unless : :Boolean\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield a0 Text\nfield max Boolean\nfield a1 List(Number)\nfield exactly Boolean\nfield a2 List(Number) max 2\nfield depth Boolean\nfield a3 List(Number) max 2\nfield covering Boolean\nfield a4 Text max 4\nfield path Boolean\nfield a5 Tag max 4\nfield name Boolean\nfield a6 Text\nfield argument Boolean\nfield a7 Text\nfield with Boolean\nfield a8 Text\nfield relative Boolean\nfield a9 Text\nfield or Boolean\nfield a10 Number\nfield integer Boolean\nfield a11 Number\nfield between Boolean\nfield a12 Number\nfield wrapping Boolean\nfield a13 Number between 0e0 9e0\nfield step Boolean\nfield a14 Number between 0e0 9e0 step 1e0\nfield delta Boolean\nfield a15 Number\nfield optional Boolean\nfield a16 Number\nfield key Boolean\nfield a17 Number optional\nfield block Boolean\nfield a18 Number optional\nfield default Boolean\nfield a19 Number optional\nfield computed Boolean\nfield a20 Number\nfield when Boolean\nfield a21 Number\nfield unless Boolean\n", "hash": "4a82aaefcecd1123"}
```

---

## Test: fields named like the conditions of a name

After `name in f` a line starting with `or` or `when` before `:` is the next field, and so is `first`.

### Case description

```yaml
gesBlock: case
id: field-names-after-name-in
schemaApi: {"sources": ["schema :S as {\n  names: :List(:Name) max 4\n  one: :Text max 8 name in names\n    // not a clause\n\n  or: :Number\n  two: :Text max 8 name in names\n  when : :Number\n  first: :Tag(#a)\n  three: :Text max 8 name in names\n    or first\n  four: :Text max 8 name in names\n    or first\n    when first (#a)\n  optional: :Boolean\n}\nschema :Name as { name: :Text max 8 key }\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield names List(Name) max 4\nfield one Text max 8 name in names\nfield or Number\nfield two Text max 8 name in names\nfield when Number\nfield first Tag(#a)\nfield three Text max 8 name in names or first\nfield four Text max 8 name in names or first when first (#a)\nfield optional Boolean\nschema Name\nfield name Text max 8 key\n", "hash": "4fdbdfb18d775dde"}
```

---

## Test: a field named like a clause after clauses on their own lines

The clause follows the same rule.

### Case description

```yaml
gesBlock: case
id: field-names-after-own-lines
schemaApi: {"sources": ["schema :S as {\n  key: :Number\n    integer\n    key\n  n: :Number\n    integer\n    optional\n  optional: :Text\n    max 4\n    optional\n  max: :Number\n  default: :Number\n    default 4\n  block: :Number\n    optional\n  step: :Boolean\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield key Number integer key\nfield n Number integer optional\nfield optional Text max 4 optional\nfield max Number\nfield default Number default 4e0\nfield block Number optional\nfield step Boolean\n", "hash": "3c4c3befe92d4cd8"}
```

---

## Test: taken fields after a path

A line `with :Name` takes fields, while `with roots` continues the path before it.

### Case description

```yaml
gesBlock: case
id: with-fields
schemaApi: {"sources": ["schema :Root as { name: :Text max 8 key, type: :Type }\nabstract schema :A as { on: :Boolean }\nschema :S as {\n  source: :Type schema\n  state: :List(:Root) max 4\n  p: :Text path in source\n    with roots state\n  q: :Text path in source\n  with :A\n}\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield source Type schema\nfield state List(Root) max 4\nfield p Text path in source with roots state\nfield q Text path in source\nfield on Boolean\nschema Root\nfield name Text max 8 key\nfield type Type\n", "hash": "f914dfb27f4f8dde"}
```

---

## Test: a line break inside a clause

A clause stays on one line, so the value of `max` follows on the line of its word.

### Case description

```yaml
gesBlock: case
id: error-word-inside
schemaApi: {"sources": ["schema :S as {\n  a: :Text\n    max\n    8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 3, "column": 8}}
```

---

## Test: a line break between the words of an anchor

`path` alone on a line is no clause but a field without its colon.

### Case description

```yaml
gesBlock: case
id: error-anchor-words
schemaApi: {"sources": ["schema :S as {\n  source: :Type schema\n  p: :Text\n    path\n      in source\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 4, "column": 9}}
```

---

## Test: a word of the type itself on its own line

`in f` belongs to `:Handler`, as `of @Name` belongs to `:Type`, and stays on its line.

### Case description

```yaml
gesBlock: case
id: error-type-words
schemaApi: {"sources": ["schema :S as {\n  set: :HandlerSet\n  h: :Handler\n    in set\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 4, "column": 8}}
```

---

## Test: a clause out of order

The order of the clauses does not change with their lines; a clause in the wrong place is read as a field without its colon.

### Case description

```yaml
gesBlock: case
id: error-order
schemaApi: {"sources": ["schema :S as {\n  a: :Number\n    between 0 and 9\n    integer\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 4, "column": 12}}
```

---

## Test: a marker twice

A field takes one marker.

### Case description

```yaml
gesBlock: case
id: error-twice
schemaApi: {"sources": ["schema :S as {\n  a: :Number\n    optional\n    optional\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 4, "column": 13}}
```

---

## Test: a clause after a comma

A comma ends the field.

### Case description

```yaml
gesBlock: case
id: error-after-comma
schemaApi: {"sources": ["schema :S as {\n  a: :Number,\n    optional\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 3, "column": 13}}
```

---

## Test: a field named like a clause without a space after its colon

`key :Text` has its colon before the type name, so it is a field whose type lacks one.

### Case description

```yaml
gesBlock: case
id: error-forgotten-colon
schemaApi: {"sources": ["schema :S as {\n  a: :Number\n  key :Text\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 3, "column": 8}}
```

---

## Test: a clause after a let

A let has no clauses.

### Case description

```yaml
gesBlock: case
id: error-after-let
schemaApi: {"sources": ["schema :S as {\n  let top be 9\n    max 4\n  a: :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 3, "column": 9}}
```

---

## Test: a default after the expression of a computed field

The expression ends with its line, and a computed field takes no default.

### Case description

```yaml
gesBlock: case
id: error-after-computed
schemaApi: {"sources": ["schema :S as {\n  a: :Number\n  b: :Number computed by a\n    default 1\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 4, "column": 13}}
```

---

## Test: an error inside a clause on its own line

The position is that of the token in its clause.

### Case description

```yaml
gesBlock: case
id: error-position
schemaApi: {"sources": ["schema :S as {\n  a: :Number\n    integer\n    between 0 or 9\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 4, "column": 15}}
```

---

## Test: a block marker on a message argument

A message argument takes no block marker, on its line or another.

### Case description

```yaml
gesBlock: case
id: error-block-argument
schemaApi: {"sources": ["message M(\n  a: :Number\n    block word\n)\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 3, "column": 5}}
```

---

## Test: the rule of a projection on its own line

`where` may start a line, after the taken fields or without them.

### Case description

```yaml
gesBlock: case
id: projection-where-on-its-own-line
schemaApi: {"sources": ["schema :V as { n: :Number integer between 0 and 9 }\nhandle @V of :V with id :Number integer between 0 and 9\nprojection :P of :V as { n }\n  // entries at zero\n  where n = 0\nprojection :Q of :V\n\n  where n = 1\nschema :S as { v: @V(:P), w: @V(:Q) }\n"], "root": "S", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema S\nfield v @V(P)\nfield w @V(Q)\nhandle V\nid Number integer between 0e0 9e0\nversion none\n", "hash": "3259f6bbeb4dde29"}
```
