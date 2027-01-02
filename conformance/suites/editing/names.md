---
formatVersion: 1
suiteId: editing.names
title: Names in scripts
categories: [conformance]
tags: [editing]
---

# Names in scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

What a name of a script means: its hover, the place of its declaration and its uses
([help while writing](../../../specs/LanguageServer.md#help-while-writing)).

---


## Test: a message in the source form of its schema

A hover shows the declaration, and the comment directly above it.

### Case description

```yaml
gesBlock: case
id: hover-message
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"hover": "on Hi|t("}
    - {"hover": "emit Go|ne("}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound DamageEvents
on Hit(part, _ damage, by) { emit Gone(unit: by) }
on Gone(unit) { }
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"text": "message Hit(part: :Text max 8, _ damage: :Number, by: @Unit)", "comment": "A shot that landed."}
  - {"text": "message Gone(unit: @Unit)"}
```

## Test: a parameter has the type of its argument

The type of a parameter without a hint comes from the message.

### Case description

```yaml
gesBlock: case
id: hover-parameter
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"hover": "unit: b|y"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound DamageEvents
on Hit(part, _ damage, by) { emit Gone(unit: by) }
on Gone(unit) { }
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"text": "by", "type": "@Unit"}
```

## Test: a field belongs to its type

The hover of a field names the type that has it.

### Case description

```yaml
gesBlock: case
id: hover-field
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"hover": "by.ene|rgy"}
    - {"hover": "#las|er"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import inbound Hit
on Hit(part, _ damage, by) {
  if by.energy > 3 and by.kind = #laser { }
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"text": "energy: :Number", "owner": ":Unit", "comment": "What is left of it."}
  - {"text": "#laser", "owner": ":ShotKind"}
```

## Test: declarations of the script itself

Functions, constants and bindings show their own source.

### Case description

```yaml
gesBlock: case
id: hover-own-declarations
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"hover": "be twi|ce(1)"}
    - {"hover": "+ $lim|it"}
    - {"hover": "let b be |a"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
constant $limit be 3
// Doubles.
function twice(_ x) be x * 2
on Go(value) {
  let a be twice(1) + $limit
  let b be a
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"text": "function twice(_ x) be x * 2", "comment": "Doubles."}
  - {"text": "constant $limit be 3"}
  - {"text": "let a be twice(1) + $limit"}
```

## Test: a wrong answer is worse than none

A field of a value without a known type, an unknown name and a keyword have no meaning.

### Case description

```yaml
gesBlock: case
id: hover-nothing
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"hover": "value.wid|th"}
    - {"hover": "be unkn|own"}
    - {"hover": "l|et a"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import engine.world
on Go(value) {
  let a be value.width
  let b be unknown
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"none": true}
  - {"none": true}
  - {"none": true}
```

## Test: a definition stands in a schema

Messages, types, handles, fields and tags lead to their declaration.

### Case description

```yaml
gesBlock: case
id: definition-in-schema
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"definition": "on Hi|t("}
    - {"definition": "as :Si|ze"}
    - {"definition": "by.ene|rgy"}
    - {"definition": "#rock|et"}
    - {"definition": ":area.si|ze("}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import engine.world
import inbound Hit
import :area
function f(_ x as :Size) be :area.size(x)
on Hit(part, _ damage, by) {
  if by.energy > 3 and by.kind = #rocket { }
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["schemas-2.gess:3:9"]}
  - {"places": ["schemas-1.gess:4:8"]}
  - {"places": ["schemas-1.gess:8:3"]}
  - {"places": ["schemas-1.gess:3:28"]}
  - {"places": ["schemas-2.gess:9:12"]}
```

## Test: a definition in another script of the program

Scripts that are compiled together share their functions.

### Case description

```yaml
gesBlock: case
id: definition-in-other-script
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"definition": "twi|ce(1)"}
sources:
  - name: main.ges
    program: main
  - name: library.ges
    program: main
```

### Source code under test

```ges
on Go(value) {
  let a be twice(1)
}
```

```ges
module library

function twice(_ x) be x * 2
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["library.ges:3:10"]}
```

## Test: the modules of GES have a text

`:geometry` is declared in a module that every compiler ships.

### Case description

```yaml
gesBlock: case
id: definition-of-ges
kind: editing
level: atomic
requires:
  optional: [editing]
editing:
  questions:
    - {"hover": ":geometry.dis|tance("}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import ges.geometry
function f(_ a, _ b) be :geometry.distance(a, b)
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"text": "function distance(_ shape: :Poly(unit) | :Disc(unit), _ point: :Point(unit)) → :Quantity(unit) optional", "owner": ":geometry"}
```

## Test: overloads are told apart by their labels

The labels of a call choose the declaration.

### Case description

```yaml
gesBlock: case
id: overloads
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"definition": "let a be |f(1)"}
    - {"definition": "let b be |f(by: 1)"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
function f(_ x) be x
function f(by) be by
on Go(value) {
  let a be f(1)
  let b be f(by: 1)
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["script.ges:1:10"]}
  - {"places": ["script.ges:2:10"]}
```

## Test: equal names of two scopes are two names

Each use belongs to the binding of its own scope.

### Case description

```yaml
gesBlock: case
id: sibling-scopes
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"uses": "be x|1 + 1"}
    - {"uses": "be x|1 + 2"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
on Go(value) {
  if value {
    let x1 be 1
    let y be x1 + 1
  } else {
    let x1 be 2
    let y be x1 + 2
  }
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["script.ges:3:9 declaration", "script.ges:4:14"]}
  - {"places": ["script.ges:6:9 declaration", "script.ges:7:14"]}
```

## Test: uses in scripts and schemas

Every place that names the message counts, its declaration too.

### Case description

```yaml
gesBlock: case
id: uses-of-a-message
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"uses": "on Go|ne("}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
// Gone
import inbound DamageEvents
on Hit(part, _ damage, by) { emit Gone(unit: by) }
on Gone(unit) { }
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["script.ges:3:35", "script.ges:4:4 declaration", "schemas-2.gess:4:9 declaration", "schemas-2.gess:5:32"]}
```

## Test: uses of a field

A field of another type with the same name is none.

### Case description

```yaml
gesBlock: case
id: uses-of-a-field
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"uses": "a.wid|th"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
import :Size
record :Own as { width: :Number }
function f(_ a as :Size, _ b as :Own) {
  let x be a.width + b.width
  let y be :Own(width: 1)
  return x
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["script.ges:4:14", "schemas-1.gess:4:19 declaration"]}
```

## Test: uses beside an error

An error in one statement does not hide the uses in the others.

### Case description

```yaml
gesBlock: case
id: uses-with-errors
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module engine.world\n// How a shot is made.\ntags :ShotKind as (#laser, #rocket)\nschema :Size as { width: :Number, height: :Number }\n// What moves in the arena.\nschema :Unit as {\n  // What is left of it.\n  energy: :Number\n  kind: :ShotKind\n  size: :Size\n}\nhandle @Unit of :Unit with id :Number integer between 1 and 9\n"
  - "module engine.damage\n// A shot that landed.\nmessage Hit(part: :Text max 8, _ damage: :Number, by: @Unit)\nmessage Gone(unit: @Unit)\nmessages DamageEvents as (Hit, Gone)\nmessage Fire(at: :Size, power: :Number optional)\nextension :area {\n  // The area of a size.\n  function size(_ of: :Size) -> :Number\n  predicate isWide(_ of: :Size, limit: :Number)\n}\nimports Standard { engine.world, inbound DamageEvents }\n"
editing:
  questions:
    - {"uses": "let y be val|ue"}
sources:
  - name: script.ges
    program: main
```

### Source code under test

```ges
on Go(value) {
  let x be )
  let y be value
}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["script.ges:1:7 declaration", "script.ges:3:12"]}
```
