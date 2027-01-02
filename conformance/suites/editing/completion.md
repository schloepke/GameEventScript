---
formatVersion: 1
suiteId: editing.completion
title: Completion in scripts
categories: [conformance]
tags: [editing]
---

# Completion in scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

What an editor offers at a place of a script ([help while writing](../../../specs/LanguageServer.md#help-while-writing)). The place is the `|` of an extract that
stands once in the text. An answer compares only the fields it names; `items` is the whole list in its order.

---


## Test: a message brings its required labels

A name behind `emit` is a message that the script may send. Its snippet has a place for every required argument, the optional ones are left out. What the script handles itself comes first, then what the host takes. A name of another type is nothing to send.

### Case description

```yaml
gesBlock: case
id: message-labels
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "emit Fi|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import outbound Fire
import inbound Hit
on Hit(part, _ damage, by) {
  emit Fi
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"replaces": "Fi", "first": ["Hit", "Fire"], "inserts": {"Fire": "Fire"}, "snippets": {"Fire": "Fire(at: ${1:at})", "Hit": "Hit(part: ${1:part}, ${2:damage}, by: ${3:by})"}, "details": {"Fire": "engine.damage"}, "lacks": ["by", "Gone"]}
```

## Test: the labels that are still missing

Inside the parentheses of a message only labels are offered that no argument has yet and that the order of the message allows.

### Case description

```yaml
gesBlock: case
id: labels-of-a-call
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "emit Fire(|)"}
    - {"completion": "emit Hit(part: \"a\", 3, |)"}
    - {"completion": "emit Gone(unit: by, |)"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import outbound Fire
import inbound DamageEvents
on Hit(part, _ damage, by) {
  emit Fire()
  emit Hit(part: "a", 3, )
  emit Gone(unit: by, )
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"first": ["at:", "power:"]}
  - {"first": ["by:"], "lacks": ["part:"]}
  - {"lacks": ["unit:"]}
```

## Test: a handler with the labels of its message

Behind `on` stand the messages that reach the script, with their labels as the parameters. What is only sent is no handler.

### Case description

```yaml
gesBlock: case
id: handler-labels
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "\non |"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound DamageEvents
import outbound Fire
on 
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": ["Hit", "Gone", "initialization"], "lacks": ["Fire"], "inserts": {"Gone": "Gone(unit)", "Hit": "Hit(part, _ damage, by)"}}
```

## Test: fields behind a dot

The type comes from the import of the message: `by` is a `@Unit`, so its state has the fields of `:Unit`, and a field that is a record has its own.

### Case description

```yaml
gesBlock: case
id: fields-of-a-handle
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "let a be by.|"}
    - {"completion": "let b be by.size.w|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound Hit
on Hit(part, _ damage, by) {
  let a be by.
  let b be by.size.w
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"first": ["energy", "kind", "size"], "has": ["@id"], "details": {"energy": ":Number"}}
  - {"replaces": "w", "items": ["height", "width"]}
```

## Test: a parameter hint names the type

A hint, a conversion with `as` and a constructor give the type of a value.

### Case description

```yaml
gesBlock: case
id: fields-by-hint
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "let a be place.|"}
    - {"completion": "let b be (value as :Size).|"}
    - {"completion": "let c be made.|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import :Size
record :Own as { left: :Number }
function f(_ place as :Size, _ value) {
  let a be place.
  let b be (value as :Size).
  let made be :Own(left: 1)
  let c be made.
  return 1
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["height", "width"]}
  - {"items": ["height", "width"]}
  - {"items": ["left"]}
```

## Test: a guard names the type

Inside the body of `if x is :Size` the type is known, outside it is not.

### Case description

```yaml
gesBlock: case
id: fields-by-guard
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "let a be value.|"}
    - {"completion": "let b be value.|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import engine.world
on Go(value) {
  if value is :Size {
    let a be value.
  }
  let b be value.
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["height", "width"]}
  - {"has": ["energy", "width"], "details": {"energy": ":Unit"}}
```

## Test: the fields of every imported type

Where the type of a value is not known, every field of an imported type is offered with the type it belongs to.

### Case description

```yaml
gesBlock: case
id: fields-of-an-unknown-type
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "let a be value.|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import engine.world
on Go(value) {
  let a be value.
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["energy", "height", "kind", "size", "width"], "details": {"energy": ":Unit", "width": ":Size"}}
```

## Test: only names that are visible

A name of another branch and one that is bound further down are not offered.

### Case description

```yaml
gesBlock: case
id: names-in-scope
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "let here be |"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
constant $limit be 3
function twice(_ x) be x * 2
on Go(value) {
  let before be 1
  if value { let inner be 2 }
  let here be 
  let after be 3
}
on Stop(other) { }
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": ["value", "before", "$limit", "twice"], "lacks": ["other", "after", "here", "inner"]}
```

## Test: the tags that a field may hold

Beside `=` and as an argument the expected type is known, so a closed set of tags comes alone.

### Case description

```yaml
gesBlock: case
id: tags-of-a-field
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "if by.kind = #|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound Hit
on Hit(part, _ damage, by) {
  if by.kind = # { }
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"replaces": "#", "items": ["#laser", "#rocket"]}
```

## Test: types and extensions behind a colon

A hint takes a type. In an expression an extension may stand there too, but no schema type, which has no constructor.

### Case description

```yaml
gesBlock: case
id: types-behind-a-colon
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "on Go(value as :|)"}
    - {"completion": "let a be :ar|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import engine.world
import :area
on Go(value as :) {
  let a be :ar
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": [":Size", ":Number", ":Text"], "lacks": [":area.size(_)"]}
  - {"replaces": ":ar", "has": [":area"], "lacks": [":Size"]}
```

## Test: the functions of a namespace

Behind the dot of an imported namespace stand its functions and predicates.

### Case description

```yaml
gesBlock: case
id: extension-functions
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "let a be :area.|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import :area
on Go(value) {
  let a be :area.
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["isWide", "size"], "details": {"size": "(_ of)"}, "snippets": {"isWide": "isWide(${1:of}, limit: ${2:limit})"}}
```

## Test: what an import may name

Modules, sets, messages and types of the set. The modules of GES are there without a schema.

### Case description

```yaml
gesBlock: case
id: import-names
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "import |\nimport inb"}
    - {"completion": "inbound |"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import 
import inbound 
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": ["engine.world", "engine.damage", ":Size", "@Unit", ":area", "ges.geometry", "inbound", "outbound"]}
  - {"has": ["Hit", "Gone", "DamageEvents"], "lacks": [":Size", "@Unit"]}
```

## Test: what the host puts in front belongs to the handler

A message with `leading` labels arrives with them in front. A partial one is taken by the labels that a handler names, and a label that is a word of the language has no parameter.

### Case description

```yaml
gesBlock: case
id: handler-of-leading-arguments
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
  - "message Went(to: :Number)\n"
editing:
  questions:
    - {"completion": "\non |"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound Hit leading (drone)
import inbound Gone partial leading (drone)
import inbound Went
on 
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": ["Hit"], "lacks": ["Went"], "inserts": {"Gone": "Gone(unit)", "Hit": "Hit(drone, part, _ damage, by)"}}
```

## Test: what the host imports already

The host imports the messages with an argument in front, so that a script cannot import them plainly.

### Case description

```yaml
gesBlock: case
id: import-in-another-form
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
imports: ["inbound DamageEvents leading (drone)"]
editing:
  questions:
    - {"completion": "inbound |"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound 
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["Fire"]}
```

## Test: what a value can become

A conversion gives no handle, a test and a hint may name one.

### Case description

```yaml
gesBlock: case
id: conversion-types
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "value as |\n"}
    - {"completion": "value is |\n"}
    - {"completion": "other as |)"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import engine.world
on Go(value, other as ) {
  let a be value as 
  let b be value is 
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": [":Size", ":Number"], "lacks": ["@Unit", ":Failure", ":Record"]}
  - {"has": ["@Unit", ":Size", "failure"], "lacks": [":Failure", ":Record"]}
  - {"has": ["@Unit", ":Size"], "lacks": [":Failure", ":Record"], "inserts": {":Quantity": ":Quantity("}}
```

## Test: roots of an own store

A store is keyed by a handle type without a part.

### Case description

```yaml
gesBlock: case
id: store-roots
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "@Next of :Row keyed by |"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import engine.world
record :Row as { n: :Number }
handle @Own of :Row with id :Number integer between 1 and 9
handle @Slot of :Row keyed by @Unit with part :Number integer between 0 and 7
handle @Next of :Row keyed by 
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["@Own", "@Unit"]}
```

## Test: what is not open does not exist

The host opens one module. No list shows that there is another one, and its names have no meaning.

### Case description

```yaml
gesBlock: case
id: closed-names
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
open: ["engine.world"]
editing:
  questions:
    - {"completion": "import |\nimport inbound \n"}
    - {"completion": "inbound |\n"}
    - {"hover": "import inbound Hi|t"}
    - {"definition": "import inbound H|it"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import 
import inbound 
import inbound Hit
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": ["engine.world"], "lacks": ["engine.damage", ":area", "Standard", "ges.geometry"]}
  - {"items": []}
  - {"none": true}
  - {"places": []}
```

## Test: a name without an import is not offered

The help to import a name is no part of a list yet, so that an accepted name never makes an error.

### Case description

```yaml
gesBlock: case
id: not-imported-names
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "let a be :|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
on Go(value) {
  let a be :
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"lacks": [":Size", ":area.size(_)"], "has": [":Number"]}
```

## Test: the start of a statement

A statement starts with a keyword, a verb inside a transaction or a name of an own declaration.

### Case description

```yaml
gesBlock: case
id: statements
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "  |\n  let x be 1"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
on Go(value) {
  
  let x be 1
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": ["let", "if", "for", "emit", "publish"], "lacks": ["on", "import", "set"]}
```

## Test: the start of a declaration

Outside of every block stand declarations.

### Case description

```yaml
gesBlock: case
id: top-level
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "\n|\n"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
module main

on Go(value) { }
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": ["on", "function", "predicate", "constant"], "lacks": ["let", "emit"]}
```

## Test: help in a statement that has an error

The statement before is broken and the line itself is not finished; the names before both keep their meaning.

### Case description

```yaml
gesBlock: case
id: broken-line
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "emit Gone(unit: by.|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound DamageEvents
on Hit(part, _ damage, by) {
  let x be (1 +
  emit Gone(unit: by.
}
on Gone(unit) { }
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"first": ["energy", "kind", "size"], "lacks": ["width"]}
```

## Test: nothing in a comment or a text

There is no name to write.

### Case description

```yaml
gesBlock: case
id: no-help-in-text
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "// a b|"}
    - {"completion": "be \"a |b\""}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
// a b
on Go(value) {
  let x be "a b"
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": []}
  - {"items": []}
```

## Test: the fields of a constructor

A record constructor takes each field of its type once.

### Case description

```yaml
gesBlock: case
id: constructor-fields
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "be :Own(width: 1, |)"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
record :Own as { width: :Number, height: :Number }
on Go(value) {
  let x be :Own(width: 1, )
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"first": ["height:"], "lacks": ["width:"]}
```

## Test: places count UTF-16 units

A sign outside the basic plane before the place counts as two units, as the protocol does.

### Case description

```yaml
gesBlock: case
id: surrogates
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"completion": "let a be \"😀\" + by.|"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound Hit
on Hit(part, _ damage, by) {
  let a be "😀" + by.
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"first": ["energy", "kind", "size"], "lacks": ["width"]}
```
