---
formatVersion: 1
suiteId: api.schema-extensions
title: Extension declarations of schemas
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# Extension declarations of schemas

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the `extension` blocks of schema sources: their grammar, types, names, description, formatting and that no hash
contains them. *Since: Unreleased.*

---

## Test: the functions of a game

Overloads by label, positional arguments, unions, Lists of schemas and two blocks of one namespace; the extensions are listed in source order.

### Case description

```yaml
gesBlock: case
id: extension-game-set
schemaApi: {"sources": ["// Declared types of a survey game, with every form its functions use.\ntags :Wind as (#calm, #breeze, #storm)\ntype :Course as :Quantity(°) | :Tag max 32\nextension :chart {\n  function normalize(_ course: :Course | :Number) -> :Quantity(°) optional\n  function course(direction: :Tag | :Vector(m)) -> :Quantity(°) optional\n  function course(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function nearestWind(to: :Quantity(°) | :Number) -> :Wind optional\n  function meet(from: :Point(m), target: :Point(m), velocity: :Vector(m/s), speed: :Quantity(m/s)) -> :Point(m) optional\n}\nextension :survey {\n  function scatter(count: :Number integer, margin: :Quantity(m) | :Number) -> :List(:Point(m)) optional\n  function scatter(reaches: :List(:Quantity(m) | :Number), margin: :Quantity(m) | :Number,\n    avoiding: :List(:Point(m))) -> :List(:Point(m)) optional\n  function camps(count: :Number integer, tagged: :Tag optional) -> :List(:Survey_Camp) optional\n  function size() -> :Vector(m) optional\n}\n// Another part of the same namespace.\nextension :survey { function boats() -> :List(:Survey_Boat) optional }\nextension :clock { function time() -> :Quantity(s) optional }\nschema :Survey_Camp as { position: :Point(m), heading: :Quantity(°) optional, tags: :List(:Tag) }\nschema :Survey_Boat as { id: :Text, afloat: :Boolean, seed: :Number integer optional }\n"], "extensions": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "chart.normalize(_)"}, {"signature": "chart.course(direction)"}, {"signature": "chart.course(from,to)"}, {"signature": "chart.nearestWind(to)"}, {"signature": "chart.meet(from,target,velocity,speed)"}, {"signature": "survey.scatter(count,margin)"}, {"signature": "survey.scatter(reaches,margin,avoiding)"}, {"signature": "survey.camps(count,tagged)"}, {"signature": "survey.size()"}, {"signature": "survey.boats()"}, {"signature": "clock.time()"}]}
```

---

## Test: the described model

A declaration describes its namespace, name, arguments, result and reference. A predicate has a Boolean result that may be nothing.

### Case description

```yaml
gesBlock: case
id: extension-model
schemaApi: {"sources": ["tags :Wind as (#calm, #storm)\nschema :Boat as { id: :Text }\nhandle @Dock with id :Text max 8\nextension :chart.sea {\n  predicate reachable(_ boat: :Boat, from: :Point(m), via: @Dock optional)\n  function wind(at: :Number integer) → :Wind optional\n  function mark(value: :Text | :Nothing) -> :Nothing\n  function pick(from: near: :Point(m) | far: :Vector(m)) -> :Text | :Nothing\n}\n"], "extensions": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"namespace": "chart.sea", "name": "reachable", "signature": "chart.sea.reachable(_,from,via)", "predicate": true, "optional": true, "result": [{"kind": "Boolean"}], "arguments": [{"name": "boat", "unlabeled": true, "alternatives": [{"kind": "Reference", "schema": "Boat"}]}, {"name": "from", "alternatives": [{"kind": "Point", "unit": "meter"}]}, {"name": "via", "optional": true, "alternatives": [{"kind": "Handle"}]}]}, {"namespace": "chart.sea", "name": "wind", "signature": "chart.sea.wind(at)", "optional": true, "result": [{"kind": "Tag", "tags": ["calm", "storm"]}], "arguments": [{"name": "at", "alternatives": [{"kind": "Number", "integer": true}]}]}, {"namespace": "chart.sea", "name": "mark", "signature": "chart.sea.mark(value)", "result": [{"kind": "Nothing"}], "arguments": [{"name": "value", "alternatives": [{"kind": "Text"}, {"kind": "Nothing"}]}]}, {"namespace": "chart.sea", "name": "pick", "signature": "chart.sea.pick(from)", "result": [{"kind": "Text"}, {"kind": "Nothing"}], "arguments": [{"name": "from", "alternatives": [{"kind": "Point", "unit": "meter"}, {"kind": "Vector", "unit": "meter"}]}]}]}
```

---

## Test: every type of a message argument

An argument and a result take every type of a message argument without its limits; a named type keeps the limits of its declaration.

### Case description

```yaml
gesBlock: case
id: extension-types
schemaApi: {"sources": ["schema :Boat as { id: :Text }\nhandle @Dock of :Boat with id :Text max 8 versioned by hash(#sha1)\ntype :Course as :Number integer between 0 and 359 | :Tag max 8\nextension :area {\n  function f0(value: :Boolean) -> :Boolean\n  function f1(value: :Number) -> :Number\n  function f2(value: :Number integer) -> :Number integer\n  function f3(value: :Percentage) -> :Percentage\n  function f4(value: :Quantity(m)) -> :Quantity(m)\n  function f5(value: :Quantity(m) integer) -> :Quantity(m) integer\n  function f6(value: :Point) -> :Point\n  function f7(value: :Vector(m)) -> :Vector(m)\n  function f8(value: :Box(m)) -> :Box(m)\n  function f9(value: :Disc) -> :Disc\n  function f10(value: :Poly) -> :Poly\n  function f11(value: :Tag) -> :Tag\n  function f12(value: :Tag(#a, #b)) -> :Tag(#a, #b)\n  function f13(value: :Flags(#a, #b)) -> :Flags(#a, #b)\n  function f14(value: :Text) -> :Text\n  function f15(value: :Bytes) -> :Bytes\n  function f16(value: :List) -> :List\n  function f17(value: :List(:List(:Number))) -> :List(:List(:Number))\n  function f18(value: :Map) -> :Map\n  function f19(value: :Range) -> :Range\n  function f20(value: :Series) -> :Series\n  function f21(value: :Dice) -> :Dice\n  function f22(value: :Message) -> :Message\n  function f23(value: :Handler) -> :Handler\n  function f24(value: :HandlerSet) -> :HandlerSet\n  function f25(value: :Type) -> :Type\n  function f26(value: :Type handle) -> :Type handle\n  function f27(value: :Duration) -> :Duration\n  function f28(value: :Duration exact) -> :Duration exact\n  function f29(value: :Duration calendar) -> :Duration calendar\n  function f30(value: :DateTime) -> :DateTime\n  function f31(value: :Date) -> :Date\n  function f32(value: :Time) -> :Time\n  function f33(value: :Boat) -> :Boat\n  function f34(value: @Dock) -> @Dock\n  function f35(value: @Dock~) -> @Dock~\n  function f36(value: :Course) -> :Course\n  function f37(value: :Nothing) -> :Nothing\n}\n"], "extensions": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "area.f0(value)"}, {"signature": "area.f1(value)"}, {"signature": "area.f2(value)"}, {"signature": "area.f3(value)"}, {"signature": "area.f4(value)"}, {"signature": "area.f5(value)"}, {"signature": "area.f6(value)"}, {"signature": "area.f7(value)"}, {"signature": "area.f8(value)"}, {"signature": "area.f9(value)"}, {"signature": "area.f10(value)"}, {"signature": "area.f11(value)"}, {"signature": "area.f12(value)"}, {"signature": "area.f13(value)"}, {"signature": "area.f14(value)"}, {"signature": "area.f15(value)"}, {"signature": "area.f16(value)"}, {"signature": "area.f17(value)"}, {"signature": "area.f18(value)"}, {"signature": "area.f19(value)"}, {"signature": "area.f20(value)"}, {"signature": "area.f21(value)"}, {"signature": "area.f22(value)"}, {"signature": "area.f23(value)"}, {"signature": "area.f24(value)"}, {"signature": "area.f25(value)"}, {"signature": "area.f26(value)"}, {"signature": "area.f27(value)"}, {"signature": "area.f28(value)"}, {"signature": "area.f29(value)"}, {"signature": "area.f30(value)"}, {"signature": "area.f31(value)"}, {"signature": "area.f32(value)"}, {"signature": "area.f33(value)"}, {"signature": "area.f34(value)"}, {"signature": "area.f35(value)"}, {"signature": "area.f36(value)"}, {"signature": "area.f37(value)"}]}
```

---

## Test: contents without an extension

`extension`, `function` and `predicate` are ordinary names of fields and arguments.

### Case description

```yaml
gesBlock: case
id: extension-no-hash-a
schemaApi: {"sources": ["schema :Boat as {\n  id: :Number integer between 0 and 255 key\n  extension: :Boolean\n  function: :Tag max 8 optional\n  predicate: :Text max 4\n}\nmessage Launch(extension: :Boat, function: :Boolean)\nhandle @Dock of :Boat with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Sea as {\n  server publishes :Tick latest\n  server owns @Dock\n}\n"], "root": "Boat", "network": "Sea", "handle": "Dock"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Boat\nfield id Number integer between 0e0 255e0 key\nfield extension Boolean\nfield function Tag max 8 optional\nfield predicate Text max 4\n", "hash": "7b8d87850f43926f", "bindingHash": "5b78550bf82d6940", "network": {"canonical": "gesn1\nnetwork Sea\nroute server publishes Tick latest 0 d0a197bf58f5d666\nowns server Dock 78f57132e04ed5b1 7b8d87850f43926f\nstore Dock server Boat 5b78550bf82d6940\n", "hash": "1eb66c4b80a0fdfa"}, "handle": {"canonical": "gess1\nhandle Dock\nid Number integer between 0e0 255e0\nversion none\n", "hash": "78f57132e04ed5b1"}}
```

---

## Test: contents with an extension

An extension block changes neither canonical form nor hash of a schema, a binding, a handle type or a network.

### Case description

```yaml
gesBlock: case
id: extension-no-hash-b
schemaApi: {"sources": ["schema :Boat as {\n  id: :Number integer between 0 and 255 key\n  extension: :Boolean\n  function: :Tag max 8 optional\n  predicate: :Text max 4\n}\nmessage Launch(extension: :Boat, function: :Boolean)\nhandle @Dock of :Boat with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Sea as {\n  server publishes :Tick latest\n  server owns @Dock\n}\nextension :area {\n  function boats(near: @Dock) -> :List(:Boat) optional\n}\n"], "root": "Boat", "network": "Sea", "handle": "Dock"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Boat\nfield id Number integer between 0e0 255e0 key\nfield extension Boolean\nfield function Tag max 8 optional\nfield predicate Text max 4\n", "hash": "7b8d87850f43926f", "bindingHash": "5b78550bf82d6940", "network": {"canonical": "gesn1\nnetwork Sea\nroute server publishes Tick latest 0 d0a197bf58f5d666\nowns server Dock 78f57132e04ed5b1 7b8d87850f43926f\nstore Dock server Boat 5b78550bf82d6940\n", "hash": "1eb66c4b80a0fdfa"}, "handle": {"canonical": "gess1\nhandle Dock\nid Number integer between 0e0 255e0\nversion none\n", "hash": "78f57132e04ed5b1"}}
```

---

## Test: an extension in a source of its own

Another source with the block changes them as little.

### Case description

```yaml
gesBlock: case
id: extension-no-hash-c
schemaApi: {"sources": ["extension :area {\n  function boats(near: @Dock) -> :List(:Boat) optional\n}\n", "schema :Boat as {\n  id: :Number integer between 0 and 255 key\n  extension: :Boolean\n  function: :Tag max 8 optional\n  predicate: :Text max 4\n}\nmessage Launch(extension: :Boat, function: :Boolean)\nhandle @Dock of :Boat with id :Number integer between 0 and 255\nwire schema :Tick as { tick: :Number integer between 0 and 255 }\nnetwork :Sea as {\n  server publishes :Tick latest\n  server owns @Dock\n}\n"], "root": "Boat", "network": "Sea", "handle": "Dock"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Boat\nfield id Number integer between 0e0 255e0 key\nfield extension Boolean\nfield function Tag max 8 optional\nfield predicate Text max 4\n", "hash": "7b8d87850f43926f", "bindingHash": "5b78550bf82d6940", "network": {"canonical": "gesn1\nnetwork Sea\nroute server publishes Tick latest 0 d0a197bf58f5d666\nowns server Dock 78f57132e04ed5b1 7b8d87850f43926f\nstore Dock server Boat 5b78550bf82d6940\n", "hash": "1eb66c4b80a0fdfa"}, "handle": {"canonical": "gess1\nhandle Dock\nid Number integer between 0e0 255e0\nversion none\n", "hash": "78f57132e04ed5b1"}}
```

---

## Test: contextual words as names

Functions, arguments, labels and namespaces may be named by the words of the block and by those of schemas.

### Case description

```yaml
gesBlock: case
id: extension-names
schemaApi: {"sources": ["extension :extension {\n  function function(extension: :Text, function: a: :Text | b: :Number) -> :Number\n  predicate predicate(max: :Number, optional: :Tag optional)\n  function optional() -> :Text\n}\nextension :schema.function { function key(\n    max: :Number,\n    default: :Text) -> :Number }\n"], "extensions": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "extension.function(extension,function)"}, {"signature": "extension.predicate(max,optional)"}, {"signature": "extension.optional()"}, {"signature": "schema.function.key(max,default)"}]}
```

---

## Test: one namespace in several sources

Blocks add to a namespace; labels tell overloads apart, and a name in another namespace is another function.

### Case description

```yaml
gesBlock: case
id: extension-overloads
schemaApi: {"sources": ["extension :area { function find(_ x: :Number) -> :Number, function find() -> :Text }\n", "extension :area { function find(x: :Number) -> :Number }\nextension :area.deep { function find(x: :Number) -> :Number, function area() -> :Text }\nmessage Find(x: :Number)\nschema :Area as { find: :Number }\n"], "extensions": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "area.find(_)"}, {"signature": "area.find()"}, {"signature": "area.find(x)"}, {"signature": "area.deep.find(x)"}, {"signature": "area.deep.area()"}]}
```

---

## Test: sources without an extension

A set without a block has an empty list.

### Case description

```yaml
gesBlock: case
id: extension-none
schemaApi: {"sources": ["message Ping()\n"], "extensions": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": []}
```

---

## Test: formatting a block

A member stands on one line indented by two spaces, with the arrow `→`; one past 100 columns gives each argument a line.

### Case description

```yaml
gesBlock: case
id: extension-format
schemaApi: {"sources": ["tags :Wind as (#calm,#storm)\nextension   :area.deep{function find( _ x: :Number integer,wind: :Wind|:Nothing)->:List( :Point(m) )   optional,predicate near(at: a: :Point(m)|b: :Text,\n by: :Duration   exact optional)\n\n\n function clear ()->:Nothing, function scatter(reaches: :List(:Quantity(m) | :Number), margin: :Quantity(m) | :Number, avoiding: :List(:Point(m))) → :List(:Point(m)) optional}\nmessage Ping()\n"], "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"formatted": ["tags :Wind as (#calm, #storm)\n\nextension :area.deep {\n  function find(_ x: :Number integer, wind: :Wind | :Nothing) → :List(:Point(m)) optional\n  predicate near(at: a: :Point(m) | b: :Text, by: :Duration exact optional)\n  function clear() → :Nothing\n  function scatter(\n    reaches: :List(:Quantity(m) | :Number),\n    margin: :Quantity(m) | :Number,\n    avoiding: :List(:Point(m))\n  ) → :List(:Point(m)) optional\n}\n\nmessage Ping()\n"]}
```

---

## Test: formatting again changes nothing

The printed form reads back and prints alike.

### Case description

```yaml
gesBlock: case
id: extension-format-again
schemaApi: {"sources": ["tags :Wind as (#calm, #storm)\n\nextension :area.deep {\n  function find(_ x: :Number integer, wind: :Wind | :Nothing) → :List(:Point(m)) optional\n  predicate near(at: a: :Point(m) | b: :Text, by: :Duration exact optional)\n  function clear() → :Nothing\n  function scatter(\n    reaches: :List(:Quantity(m) | :Number),\n    margin: :Quantity(m) | :Number,\n    avoiding: :List(:Point(m))\n  ) → :List(:Point(m)) optional\n}\n\nmessage Ping()\n"], "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"formatted": ["tags :Wind as (#calm, #storm)\n\nextension :area.deep {\n  function find(_ x: :Number integer, wind: :Wind | :Nothing) → :List(:Point(m)) optional\n  predicate near(at: a: :Point(m) | b: :Text, by: :Duration exact optional)\n  function clear() → :Nothing\n  function scatter(\n    reaches: :List(:Quantity(m) | :Number),\n    margin: :Quantity(m) | :Number,\n    avoiding: :List(:Point(m))\n  ) → :List(:Point(m)) optional\n}\n\nmessage Ping()\n"]}
```

---

## Test: an empty block

A block declares at least one member.

### Case description

```yaml
gesBlock: case
id: extension-syntax-empty
schemaApi: {"sources": ["extension :area { }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 19, "source": "schema0.gess"}}
```

---

## Test: a missing namespace

A namespace follows the word.

### Case description

```yaml
gesBlock: case
id: extension-syntax-no-namespace
schemaApi: {"sources": ["extension { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 11, "source": "schema0.gess"}}
```

---

## Test: an uppercase namespace

A namespace is lowercase, as in a call.

### Case description

```yaml
gesBlock: case
id: extension-syntax-uppercase-namespace
schemaApi: {"sources": ["extension :Area { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 12, "source": "schema0.gess"}}
```

---

## Test: a subscript in a namespace

A namespace takes no subscript.

### Case description

```yaml
gesBlock: case
id: extension-syntax-subscript-namespace
schemaApi: {"sources": ["extension :area_1 { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 16, "source": "schema0.gess"}}
```

---

## Test: a space in a namespace

The segments stand without spaces.

### Case description

```yaml
gesBlock: case
id: extension-syntax-spaced-namespace
schemaApi: {"sources": ["extension :area . deep { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 17, "source": "schema0.gess"}}
```

---

## Test: a namespace that ends with a dot

Every dot has a segment behind it.

### Case description

```yaml
gesBlock: case
id: extension-syntax-empty-segment
schemaApi: {"sources": ["extension :area. { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 17, "source": "schema0.gess"}}
```

---

## Test: the word as

No `as` stands before the block, since the members are no fields.

### Case description

```yaml
gesBlock: case
id: extension-syntax-as
schemaApi: {"sources": ["extension :area as { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 17, "source": "schema0.gess"}}
```

---

## Test: a member without its word

A member begins with `function` or `predicate`.

### Case description

```yaml
gesBlock: case
id: extension-syntax-member
schemaApi: {"sources": ["extension :area { find() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 19, "source": "schema0.gess"}}
```

---

## Test: an uppercase function name

Function names are lowercase.

### Case description

```yaml
gesBlock: case
id: extension-syntax-uppercase-name
schemaApi: {"sources": ["extension :area { function Find() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 28, "source": "schema0.gess"}}
```

---

## Test: a subscript in a function name

Function names take no subscript.

### Case description

```yaml
gesBlock: case
id: extension-syntax-subscript-name
schemaApi: {"sources": ["extension :area { function find_1() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 32, "source": "schema0.gess"}}
```

---

## Test: a function without parentheses

Parentheses stand also without arguments.

### Case description

```yaml
gesBlock: case
id: extension-syntax-no-parentheses
schemaApi: {"sources": ["extension :area { function find -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 33, "source": "schema0.gess"}}
```

---

## Test: a function without a result

A function names its result, `:Nothing` where it gives none.

### Case description

```yaml
gesBlock: case
id: extension-syntax-no-result
schemaApi: {"sources": ["extension :area { function find()\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 34, "source": "schema0.gess"}}
```

---

## Test: a predicate with a result

A predicate always gives a Boolean or nothing.

### Case description

```yaml
gesBlock: case
id: extension-syntax-predicate-result
schemaApi: {"sources": ["extension :area { predicate near() -> :Boolean }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 36, "source": "schema0.gess"}}
```

---

## Test: a predicate with an arrow character

The character is an arrow too.

### Case description

```yaml
gesBlock: case
id: extension-syntax-predicate-arrow
schemaApi: {"sources": ["extension :area { predicate near() → :Boolean }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 36, "source": "schema0.gess"}}
```

---

## Test: a comma after the last argument

An argument follows a comma.

### Case description

```yaml
gesBlock: case
id: extension-syntax-trailing-comma
schemaApi: {"sources": ["extension :area { function find(x: :Number, ) -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 45, "source": "schema0.gess"}}
```

---

## Test: an argument without a type

Every argument has a type.

### Case description

```yaml
gesBlock: case
id: extension-syntax-untyped
schemaApi: {"sources": ["extension :area { function find(x) -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 34, "source": "schema0.gess"}}
```

---

## Test: an unclosed block

A block ends with a brace.

### Case description

```yaml
gesBlock: case
id: extension-syntax-unclosed
schemaApi: {"sources": ["extension :area { function find() -> :Number\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: two members on one line

A comma or line break separates members.

### Case description

```yaml
gesBlock: case
id: extension-syntax-same-line
schemaApi: {"sources": ["extension :area { function a() -> :Number function b() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 43, "source": "schema0.gess"}}
```

---

## Test: a body

A declaration has no body.

### Case description

```yaml
gesBlock: case
id: extension-syntax-computed-form
schemaApi: {"sources": ["extension :area { function a() -> :Number be 3 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 43, "source": "schema0.gess"}}
```

---

## Test: braces after a Number

Only spatial types have axes.

### Case description

```yaml
gesBlock: case
id: extension-syntax-number-block
schemaApi: {"sources": ["extension :area { function a() -> :Number { x between 0 and 1 } }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 43, "source": "schema0.gess"}}
```

---

## Test: an abstract extension

Only schemas are abstract.

### Case description

```yaml
gesBlock: case
id: extension-syntax-abstract
schemaApi: {"sources": ["abstract extension :area { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 10, "source": "schema0.gess"}}
```

---

## Test: a word in place of a declaration

`function` is no declaration of its own.

### Case description

```yaml
gesBlock: case
id: extension-syntax-role-word-field
schemaApi: {"sources": ["function find() -> :Number\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a role `wire` before a block

An extension is no root.

### Case description

```yaml
gesBlock: case
id: extension-role-wire
schemaApi: {"sources": ["message Ping()\nwire extension :area { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRole", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a role `model` before a block

An extension is no root.

### Case description

```yaml
gesBlock: case
id: extension-role-model
schemaApi: {"sources": ["message Ping()\nmodel extension :area { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRole", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a role `wire(game)` before a block

An extension is no root.

### Case description

```yaml
gesBlock: case
id: extension-role-wire-game
schemaApi: {"sources": ["message Ping()\nwire(game) extension :area { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRole", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a word before a block

Since a block takes no role, a word before it is no wrong role.

### Case description

```yaml
gesBlock: case
id: extension-unknown-word
schemaApi: {"sources": ["native extension :area { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: `:Number between 0 and 9` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-between
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number between 0 and 9\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 30, "source": "schema0.gess"}}
```

---

## Test: `:Number between 0 and 9` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-between
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number between 0 and 9) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Number integer between 0 and 9` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-integer-between
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number integer between 0 and 9\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 38, "source": "schema0.gess"}}
```

---

## Test: `:Number integer between 0 and 9` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-integer-between
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number integer between 0 and 9) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 36, "source": "schema0.gess"}}
```

---

## Test: `:Quantity(°) wrapping between 0° and 360°` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-wrapping
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Quantity(°) wrapping between 0° and 360°\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 35, "source": "schema0.gess"}}
```

---

## Test: `:Quantity(°) wrapping between 0° and 360°` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-wrapping
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Quantity(°) wrapping between 0° and 360°) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 33, "source": "schema0.gess"}}
```

---

## Test: `:Number step 0.1` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-step
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number step 0.1\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 30, "source": "schema0.gess"}}
```

---

## Test: `:Number step 0.1` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-step
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number step 0.1) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Number delta within 3` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-delta
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number delta within 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 30, "source": "schema0.gess"}}
```

---

## Test: `:Number delta within 3` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-delta
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number delta within 3) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Text max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-text-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Text max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Text max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-text-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Text max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `:Tag max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-tag-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Tag max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 27, "source": "schema0.gess"}}
```

---

## Test: `:Tag max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-tag-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Tag max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 25, "source": "schema0.gess"}}
```

---

## Test: `:Bytes max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-bytes-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Bytes max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 29, "source": "schema0.gess"}}
```

---

## Test: `:Bytes max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-bytes-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Bytes max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 27, "source": "schema0.gess"}}
```

---

## Test: `:List(:Number) max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-list-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :List(:Number) max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 37, "source": "schema0.gess"}}
```

---

## Test: `:List(:Number) max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-list-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :List(:Number) max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 35, "source": "schema0.gess"}}
```

---

## Test: `:List(:Text max 8)` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-inner-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :List(:Text max 8)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 34, "source": "schema0.gess"}}
```

---

## Test: `:List(:Text max 8)` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-inner-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :List(:Text max 8)) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 32, "source": "schema0.gess"}}
```

---

## Test: `:Map max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-map-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Map max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 27, "source": "schema0.gess"}}
```

---

## Test: `:Map max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-map-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Map max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 25, "source": "schema0.gess"}}
```

---

## Test: `:Dice max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-dice-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Dice max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Dice max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-dice-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Dice max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `:Poly max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-poly-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Poly max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Poly max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-poly-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Poly max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `:List(:Number) exactly 3` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-exactly
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :List(:Number) exactly 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 37, "source": "schema0.gess"}}
```

---

## Test: `:List(:Number) exactly 3` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-exactly
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :List(:Number) exactly 3) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 35, "source": "schema0.gess"}}
```

---

## Test: `:List(:Row) depth 3` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-depth
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :List(:Row) depth 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 34, "source": "schema0.gess"}}
```

---

## Test: `:List(:Row) depth 3` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-depth
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :List(:Row) depth 3) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 32, "source": "schema0.gess"}}
```

---

## Test: `:Point(m) { x between 0m and 1m }` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-axes
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Point(m) { x between 0m and 1m }\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 32, "source": "schema0.gess"}}
```

---

## Test: `:Point(m) { x between 0m and 1m }` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-axes
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Point(m) { x between 0m and 1m }) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 30, "source": "schema0.gess"}}
```

---

## Test: `:Disc { radius between 0 and 1 }` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-disc-axes
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Disc { radius between 0 and 1 }\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Disc { radius between 0 and 1 }` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-disc-axes
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Disc { radius between 0 and 1 }) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `:Text untrimmed` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-untrimmed
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Text untrimmed\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Text untrimmed` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-untrimmed
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Text untrimmed) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `:Text path in x` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-path-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Text path in x\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Text path in x` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-path-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Text path in x) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `:Tag name in x` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-name-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Tag name in x\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 27, "source": "schema0.gess"}}
```

---

## Test: `:Tag name in x` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-name-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Tag name in x) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 25, "source": "schema0.gess"}}
```

---

## Test: `:Text name in x` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-text-name-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Text name in x\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Text name in x` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-text-name-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Text name in x) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `:Text argument of x` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-argument-of
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Text argument of x\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Text argument of x` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-argument-of
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Text argument of x) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `type at x` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-type-at
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> type at x\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 22, "source": "schema0.gess"}}
```

---

## Test: `type at x` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-type-at
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: type at x) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 20, "source": "schema0.gess"}}
```

---

## Test: `value of x` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-value-of
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> value of x\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 22, "source": "schema0.gess"}}
```

---

## Test: `value of x` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-value-of
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: value of x) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 20, "source": "schema0.gess"}}
```

---

## Test: `:List(:Row) covering x` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-covering
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :List(:Row) covering x\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 34, "source": "schema0.gess"}}
```

---

## Test: `:List(:Row) covering x` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-covering
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :List(:Row) covering x) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 32, "source": "schema0.gess"}}
```

---

## Test: `:Handler in x` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-handler-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Handler in x\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 31, "source": "schema0.gess"}}
```

---

## Test: `:Handler in x` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-handler-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Handler in x) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 29, "source": "schema0.gess"}}
```

---

## Test: `@Dock in :Card` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-handle-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> @Dock in :Card\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `@Dock in :Card` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-handle-in
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: @Dock in :Card) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 26, "source": "schema0.gess"}}
```

---

## Test: `:Number integer key` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-key
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number integer key\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 38, "source": "schema0.gess"}}
```

---

## Test: `:Number integer key` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-key
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number integer key) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 36, "source": "schema0.gess"}}
```

---

## Test: `:Tag block word` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-block
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Tag block word\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 27, "source": "schema0.gess"}}
```

---

## Test: `:Tag block word` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-block
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Tag block word) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 25, "source": "schema0.gess"}}
```

---

## Test: `:Number default 3` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-default
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number default 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 30, "source": "schema0.gess"}}
```

---

## Test: `:Number default 3` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-default
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number default 3) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Number computed by 3` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-computed
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number computed by 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 30, "source": "schema0.gess"}}
```

---

## Test: `:Number computed by 3` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-computed
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number computed by 3) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 28, "source": "schema0.gess"}}
```

---

## Test: `:Duration exact between 'PT0S' and 'PT1S'` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-duration-between
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Duration exact between 'PT0S' and 'PT1S'\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 38, "source": "schema0.gess"}}
```

---

## Test: `:Duration exact between 'PT0S' and 'PT1S'` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-duration-between
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Duration exact between 'PT0S' and 'PT1S') -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 36, "source": "schema0.gess"}}
```

---

## Test: `:Duration step 3` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-duration-step
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Duration step 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 32, "source": "schema0.gess"}}
```

---

## Test: `:Duration step 3` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-duration-step
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Duration step 3) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 30, "source": "schema0.gess"}}
```

---

## Test: `:Number optional default 3` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-after-optional
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number optional default 3\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 39, "source": "schema0.gess"}}
```

---

## Test: `:Number optional default 3` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-after-optional
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number optional default 3) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 37, "source": "schema0.gess"}}
```

---

## Test: `:Text max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-next-line
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Text\n    max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 4, "column": 5, "source": "schema0.gess"}}
```

---

## Test: `:Text max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-next-line
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Text\n    max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 4, "column": 5, "source": "schema0.gess"}}
```

---

## Test: `:Number | :Text max 8` as a result

A limit, anchor or marker belongs to a field or a named type; the error stands at its first word.

### Case description

```yaml
gesBlock: case
id: extension-refused-result-union-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find() -> :Number | :Text max 8\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 38, "source": "schema0.gess"}}
```

---

## Test: `:Number | :Text max 8` as an argument

The same clause of an argument.

### Case description

```yaml
gesBlock: case
id: extension-refused-argument-union-max
schemaApi: {"sources": ["schema :Row as { id: :Text max 8 key }\nextension :area {\n  function find(x: :Number | :Text max 8) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 3, "column": 36, "source": "schema0.gess"}}
```

---

## Test: the namespace `:integer`

After this word a script reads no call, so no such function could be called.

### Case description

```yaml
gesBlock: case
id: extension-namespace-integer
schemaApi: {"sources": ["extension :integer.deep { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 1, "column": 11, "source": "schema0.gess"}}
```

---

## Test: the namespace `:degree`

After this word a script reads no call, so no such function could be called.

### Case description

```yaml
gesBlock: case
id: extension-namespace-degree
schemaApi: {"sources": ["extension :degree.deep { function f() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExtension", "line": 1, "column": 11, "source": "schema0.gess"}}
```

---

## Test: `integer` as a later segment

Only the first segment is limited.

### Case description

```yaml
gesBlock: case
id: extension-namespace-later-segment
schemaApi: {"sources": ["extension :area.integer { function degree() -> :Number }\n"], "extensions": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "area.integer.degree()"}]}
```

---

## Test: an unknown schema

A type name is declared in the set.

### Case description

```yaml
gesBlock: case
id: extension-type-unknown-schema
schemaApi: {"sources": ["extension :area {\n  function find() -> :Boat\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 2, "column": 22, "source": "schema0.gess"}}
```

---

## Test: an unknown handle type

So is a handle type.

### Case description

```yaml
gesBlock: case
id: extension-type-unknown-handle
schemaApi: {"sources": ["extension :area {\n  function find(x: @Boat) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 2, "column": 20, "source": "schema0.gess"}}
```

---

## Test: an unknown element

Also inside a List.

### Case description

```yaml
gesBlock: case
id: extension-type-unknown-element
schemaApi: {"sources": ["extension :area {\n  function find() -> :List(:Boat)\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 2, "column": 28, "source": "schema0.gess"}}
```

---

## Test: an abstract schema

An abstract schema has no values.

### Case description

```yaml
gesBlock: case
id: extension-type-abstract-type
schemaApi: {"sources": ["abstract schema :Boat as { id: :Text }\nextension :area {\n  function find() -> :Boat\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidAbstract", "line": 3, "column": 22, "source": "schema0.gess"}}
```

---

## Test: a union with a type twice

Alternatives differ in type or label.

### Case description

```yaml
gesBlock: case
id: extension-type-repeated-type
schemaApi: {"sources": ["extension :area {\n  function find() -> :Number | :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 2, "column": 32, "source": "schema0.gess"}}
```

---

## Test: an optional union with Nothing as a result

One of both says that the value may be nothing.

### Case description

```yaml
gesBlock: case
id: extension-type-optional-nothing-result
schemaApi: {"sources": ["extension :area {\n  function find() -> :Number | :Nothing optional\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 2, "column": 22, "source": "schema0.gess"}}
```

---

## Test: an optional union with Nothing as an argument

The same for an argument.

### Case description

```yaml
gesBlock: case
id: extension-type-optional-nothing-argument
schemaApi: {"sources": ["extension :area {\n  function find(x: :Number | :Nothing optional) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidUnion", "line": 2, "column": 17, "source": "schema0.gess"}}
```

---

## Test: an argument name twice

Names of one signature differ.

### Case description

```yaml
gesBlock: case
id: extension-type-repeated-name
schemaApi: {"sources": ["extension :area {\n  function find(x: :Number, x: :Text) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 29, "source": "schema0.gess"}}
```

---

## Test: a positional name twice

Also without a label.

### Case description

```yaml
gesBlock: case
id: extension-type-repeated-unlabeled
schemaApi: {"sources": ["extension :area {\n  function find(_ x: :Number, _ y: :Text, _ x: :Text) -> :Number\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 43, "source": "schema0.gess"}}
```

---

## Test: a signature twice

A signature stands once; the types do not tell two apart.

### Case description

```yaml
gesBlock: case
id: extension-twice
schemaApi: {"sources": ["extension :area {\n  function find(x: :Number) -> :Number\n  function find(x: :Text) -> :Text\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 3, "column": 3, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 2, "column": 3}}}
```

---

## Test: a signature in two blocks

The blocks of a namespace count as one.

### Case description

```yaml
gesBlock: case
id: extension-twice-blocks
schemaApi: {"sources": ["extension :area { function find() -> :Number }\nextension :area { function find() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 19, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 1, "column": 19}}}
```

---

## Test: a signature in two sources

So do those of several sources.

### Case description

```yaml
gesBlock: case
id: extension-twice-sources
schemaApi: {"sources": ["extension :area { function find() -> :Number }\n", "message Ping()\nextension :area { function find() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "other": {"source": "schema0.gess", "line": 1, "column": 19}, "line": 2, "column": 19, "source": "schema1.gess"}}
```

---

## Test: positional arguments with other names

A positional argument has no label, so its name does not tell two apart.

### Case description

```yaml
gesBlock: case
id: extension-twice-unlabeled
schemaApi: {"sources": ["extension :area { function find(_ x: :Number) -> :Number, function find(_ y: :Number) -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 59, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 1, "column": 19}}}
```

---

## Test: a predicate with the signature of a function

A signature is not both.

### Case description

```yaml
gesBlock: case
id: extension-twice-kinds
schemaApi: {"sources": ["extension :area { function find(x: :Number) -> :Number, predicate find(x: :Number) }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 57, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 1, "column": 19}}}
```

---

## Test: a function with the name of a predicate

Neither is a name, also with other labels.

### Case description

```yaml
gesBlock: case
id: extension-kinds
schemaApi: {"sources": ["extension :area { predicate find(), function find(x: :Number) -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 37, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 1, "column": 19}}}
```

---

## Test: a function named like a nested namespace

`:area.deep.find()` names a function of `:area.deep`, never a member of `:area.deep()`.

### Case description

```yaml
gesBlock: case
id: extension-function-namespace
schemaApi: {"sources": ["extension :area.deep { function find() -> :Number }\nextension :area { function deep() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 19, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 1, "column": 1}}}
```

---

## Test: a namespace named like a function

The later declaration is refused, here the block.

### Case description

```yaml
gesBlock: case
id: extension-namespace-function
schemaApi: {"sources": ["extension :area { function deep() -> :Number }\nextension :area.deep { function find() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 1, "column": 19}}}
```

---

## Test: a namespace below the name of a function

A deeper namespace has the ones above it.

### Case description

```yaml
gesBlock: case
id: extension-namespace-prefix
schemaApi: {"sources": ["extension :area { predicate deep() }\n", "extension :area.deep.far { function find() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "other": {"source": "schema0.gess", "line": 1, "column": 19}, "line": 1, "column": 1, "source": "schema1.gess"}}
```

---

## Test: a function named like a namespace above a block

The same the other way round.

### Case description

```yaml
gesBlock: case
id: extension-function-prefix
schemaApi: {"sources": ["extension :area.deep.far { function find() -> :Number }\n", "extension :area { function deep(x: :Number) -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "other": {"source": "schema0.gess", "line": 1, "column": 1}, "line": 1, "column": 19, "source": "schema1.gess"}}
```

---

## Test: the namespace of GES

`:host` belongs to GES.

### Case description

```yaml
gesBlock: case
id: extension-reserved
schemaApi: {"sources": ["message Ping()\nextension :host { function storage() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.reservedName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a namespace below `:host`

So does every namespace below it.

### Case description

```yaml
gesBlock: case
id: extension-reserved-below
schemaApi: {"sources": ["extension :host.area { function find() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.reservedName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: the namespace of the geometry library

`:geometry` and what is below it belong to the module `ges.geometry`.

### Case description

```yaml
gesBlock: case
id: extension-reserved-geometry
schemaApi: {"sources": ["extension :hosts { function find() -> :Number }\nextension :geometry.shapes { function find() -> :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.reservedName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a namespace that only begins like `:host`

Whole segments count.

### Case description

```yaml
gesBlock: case
id: extension-reserved-near
schemaApi: {"sources": ["extension :hosts { function find() -> :Number }\nextension :area.host { function find() -> :Number }\nextension :area.geometry { function find() -> :Number }\n"], "extensions": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"extensions": [{"signature": "hosts.find()"}, {"signature": "area.host.find()"}, {"signature": "area.geometry.find()"}]}
```

---

## Test: an extension as a root

An extension is no schema, message or message set, so no root names it.

### Case description

```yaml
gesBlock: case
id: extension-root
schemaApi: {"sources": ["extension :area { function find() -> :Number }\n"], "root": "area"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName"}}
```
