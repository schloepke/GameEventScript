---
formatVersion: 1
suiteId: compile.import-warnings
title: "Warnings of imports"
kind: bytecode
level: atomic
categories: [conformance, compiler]
tags: [imports, schemas, diagnostics, warnings]
---

# Warnings of imports

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the two [warnings of imports](../../../specs/Language.md#import-warnings), `validate.unreachableHandler` and `validate.undeliverableSend`: what turns
each on, what each judges, what keeps it silent, and their places and order. Every program compiles. An extension call without a declaration is an error, which
[undeclared-extensions](undeclared-extensions.md) verifies. The case setup is described
under [import setup](../../../specs/Conformance/MarkdownFormat.md#import-setup). Most cases share the same schemas: `engine.damage` with messages, a handle type and extensions,
`engine.secret` and one source without a module.

---

## Test: a handler no message reaches

Each handler whose signature no import and no literal has warns at its declaration: one with a wrong label, one with the arguments in another order, one of an
unknown name, one of a declaration that is not imported and one that takes an unknown name with `as`. A left-out optional argument is a wrong signature too, because dispatch compares the
whole signature.

### Case description

```yaml
gesBlock: case
id: unreachable-handler
sources:
  - name: unreachable-handler.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit, Gone from engine.damage
on Hit(part, force) { }
on Hit(part) { }
on Hit(force, part) { }
on Hit(part, strength) { }
on Gone(_ part) { }
on Gone(part) { }
on Arrived() { }
on Score(points, note, bonus) { }
on Hit as message { }
on Arrived as message { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hit(part)"
    symbolKind: handler
    sourceName: unreachable-handler.ges
    line: 4
    column: 1
    endLine: 4
    endColumn: 17
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hit(force,part)"
    symbolKind: handler
    sourceName: unreachable-handler.ges
    line: 5
    column: 1
    endLine: 5
    endColumn: 24
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hit(part,strength)"
    symbolKind: handler
    sourceName: unreachable-handler.ges
    line: 6
    column: 1
    endLine: 6
    endColumn: 27
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Gone(part)"
    symbolKind: handler
    sourceName: unreachable-handler.ges
    line: 8
    column: 1
    endLine: 8
    endColumn: 18
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Arrived()"
    symbolKind: handler
    sourceName: unreachable-handler.ges
    line: 9
    column: 1
    endLine: 9
    endColumn: 17
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Score(points,note,bonus)"
    symbolKind: handler
    sourceName: unreachable-handler.ges
    line: 10
    column: 1
    endLine: 10
    endColumn: 34
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Arrived"
    symbolKind: handler
    sourceName: unreachable-handler.ges
    line: 12
    column: 1
    endLine: 12
    endColumn: 26
```

---

## Test: messages of the program reach its handlers

Every message and handler literal counts, wherever it stands and whether it is sent or not: sends at once, delayed, repeated and on change, a stored message, an argument, functions, an
exported function, `:Handler(...)`, `:HandlerSet(...)`, a handler literal given away and inline assembly. A literal of the name with other labels does not reach a signature, and a test such as `is Asked(a)` is no message.

### Case description

```yaml
gesBlock: case
id: own-messages-reach
sources:
  - name: own-messages-reach.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import @Unit from engine.damage
function made() be Made(a: 1)
export function call() { publish Called(a: 1) }
on initialization { emit Go() }
on Go() {
  emit Now(a: 1)
  emit after 1s Later(a: 1)
  emit every 1s named #tick Again(a: 1)
  emit Held(unit: 1)
  let stored be Stored(a: 1)
  publish Subscribe(answer: Answer(a), set: :HandlerSet(One(a), Two()), typed: :Handler(Typed(a, _)), nested: [Nested(a: 1)])
  let made be made()
  let other be Other(a: 1)
  let asked be stored is Asked(a)
  asm {
    .register loaded
    EmitMessage Assembled(a: 1)
    LoadMessage loaded, Loaded(a: 1)
  }
}
on Held(unit as @Unit) { emit on change of unit as entry named #watch Changed(unit: entry) }
on Now(a) { }
on Later(a) { }
on Again(a) { }
on Changed(unit) { }
on Stored(a) { }
on Stored as message { }
on Answer(a) { }
on One(a) { }
on Two() { }
on Typed(a, _ b) { }
on Nested(a) { }
on Made(a) { }
on Called(a) { }
on Assembled(a) { }
on Loaded(a) { }
on Other(b) { }
on Asked(a) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Other(b)"
    symbolKind: handler
    sourceName: own-messages-reach.ges
    line: 39
    column: 1
    endLine: 39
    endColumn: 16
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Asked(a)"
    symbolKind: handler
    sourceName: own-messages-reach.ges
    line: 40
    column: 1
    endLine: 40
    endColumn: 16
```

---

## Test: entry points of the host do not warn

`initialization`, `undeliverable`, with or without `as`, and change request handlers are never unreachable; a handler of a wrong name beside them is.

### Case description

```yaml
gesBlock: case
id: entry-points-exempt
sources:
  - name: entry-points-exempt.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import @Unit from engine.damage
on initialization { }
on undeliverable as message { }
on changeRequest(request) for @Unit { accept }
on ChangeRequested(request) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "ChangeRequested(request)"
    symbolKind: handler
    sourceName: entry-points-exempt.ges
    line: 7
    column: 1
    endLine: 7
    endColumn: 32
```

---

## Test: `partial` and `leading` decide what a handler may name

A message delivered `partial` reaches a handler that names any of its arguments in any order, none included, but no other label. Without `partial` the leading arguments belong to the
signature and stand first.

### Case description

```yaml
gesBlock: case
id: partial-and-leading
sources:
  - name: partial-and-leading.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit partial from engine.damage
import inbound Gone leading (drone, time) from engine.damage
import inbound Score partial leading (drone) from engine.damage
on Hit(force, part) { }
on Hit(part) { }
on Hit() { }
on Hit(part, drone) { }
on Gone(drone, time, _ part) { }
on Gone(_ part) { }
on Gone(time, drone, _ part) { }
on Score(bonus, drone) { }
on Score(points) { }
on Score(time) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hit(part,drone)"
    symbolKind: handler
    sourceName: partial-and-leading.ges
    line: 8
    column: 1
    endLine: 8
    endColumn: 24
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Gone(_)"
    symbolKind: handler
    sourceName: partial-and-leading.ges
    line: 10
    column: 1
    endLine: 10
    endColumn: 20
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Gone(time,drone,_)"
    symbolKind: handler
    sourceName: partial-and-leading.ges
    line: 11
    column: 1
    endLine: 11
    endColumn: 33
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Score(time)"
    symbolKind: handler
    sourceName: partial-and-leading.ges
    line: 14
    column: 1
    endLine: 14
    endColumn: 19
```

---

## Test: a send nothing takes

A message goes out by the label rule of the lenient read: arguments stand in the declared order, and only optional ones and those with a default may be left out. The warning stands at the
message, not at the statement.

### Case description

```yaml
gesBlock: case
id: undeliverable-send
sources:
  - name: undeliverable-send.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import outbound Score, Gone, Ping from engine.damage
on initialization {
  publish Score(points: 1, note: "a", bonus: 2)
  publish Score(points: 1)
  publish Score(points: 1, bonus: 2)
  emit Gone("a")
  publish Score(note: "a")
  publish Score(bonus: 2, points: 1)
  publish Score(points: 1, notes: "a")
  publish Gone(part: "a")
  publish Ping(bearing: 1)
  publish Hit(part: "a")
  publish Nowhere
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Score(note)"
    symbolKind: message
    sourceName: undeliverable-send.ges
    line: 8
    column: 11
    endLine: 8
    endColumn: 27
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Score(bonus,points)"
    symbolKind: message
    sourceName: undeliverable-send.ges
    line: 9
    column: 11
    endLine: 9
    endColumn: 37
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Score(points,notes)"
    symbolKind: message
    sourceName: undeliverable-send.ges
    line: 10
    column: 11
    endLine: 10
    endColumn: 39
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Gone(part)"
    symbolKind: message
    sourceName: undeliverable-send.ges
    line: 11
    column: 11
    endLine: 11
    endColumn: 26
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Ping(bearing)"
    symbolKind: message
    sourceName: undeliverable-send.ges
    line: 12
    column: 11
    endLine: 12
    endColumn: 27
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Hit(part)"
    symbolKind: message
    sourceName: undeliverable-send.ges
    line: 13
    column: 11
    endLine: 13
    endColumn: 25
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere()"
    symbolKind: message
    sourceName: undeliverable-send.ges
    line: 14
    column: 11
    endLine: 14
    endColumn: 18
```

---

## Test: every form of a send is judged at its message

Delayed, repeated, named and conditional sends, sends in functions the application calls and inline assembly are judged alike. Sends of anything but a literal are not, and tags play no part.

### Case description

```yaml
gesBlock: case
id: send-forms
sources:
  - name: send-forms.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import @Unit from engine.damage
import outbound Ping from engine.damage
export function call() { publish A() with #red }
on Go(unit as @Unit) {
  emit after 1s
    B(a: 1)
  publish every 1s named #tick C()
  let sent be publish after 1s named #once D()
  emit on change of unit named #watch E()
  emit (F(a: 1))
  if 1 > 2 { publish G() }
  let stored be Stored()
  emit stored
  asm {
    PublishMessage H()
    emit I()
  }
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "A()"
    symbolKind: message
    sourceName: send-forms.ges
    line: 4
    column: 34
    endLine: 4
    endColumn: 37
  - phase: validate
    code: validate.undeliverableSend
    symbol: "B(a)"
    symbolKind: message
    sourceName: send-forms.ges
    line: 7
    column: 5
    endLine: 7
    endColumn: 12
  - phase: validate
    code: validate.undeliverableSend
    symbol: "C()"
    symbolKind: message
    sourceName: send-forms.ges
    line: 8
    column: 32
    endLine: 8
    endColumn: 35
  - phase: validate
    code: validate.undeliverableSend
    symbol: "D()"
    symbolKind: message
    sourceName: send-forms.ges
    line: 9
    column: 44
    endLine: 9
    endColumn: 47
  - phase: validate
    code: validate.undeliverableSend
    symbol: "E()"
    symbolKind: message
    sourceName: send-forms.ges
    line: 10
    column: 39
    endLine: 10
    endColumn: 42
  - phase: validate
    code: validate.undeliverableSend
    symbol: "F(a)"
    symbolKind: message
    sourceName: send-forms.ges
    line: 11
    column: 9
    endLine: 11
    endColumn: 16
  - phase: validate
    code: validate.undeliverableSend
    symbol: "G()"
    symbolKind: message
    sourceName: send-forms.ges
    line: 12
    column: 22
    endLine: 12
    endColumn: 25
  - phase: validate
    code: validate.undeliverableSend
    symbol: "H()"
    symbolKind: message
    sourceName: send-forms.ges
    line: 16
    column: 20
    endLine: 16
    endColumn: 23
  - phase: validate
    code: validate.undeliverableSend
    symbol: "I()"
    symbolKind: message
    sourceName: send-forms.ges
    line: 17
    column: 10
    endLine: 17
    endColumn: 13
```

---

## Test: handlers of the program take its messages

A send arrives at an own handler with exactly its signature or at one that takes the name with `as`, in any source of the program. A handler with other labels does not take it, and neither does `undeliverable`.

### Case description

```yaml
gesBlock: case
id: receivers
sources:
  - name: receivers-1.ges
    program: main
  - name: receivers-2.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import outbound Ping from engine.damage
on Done(value) { }
on Any as message { }
on undeliverable as message { }
on initialization {
  emit Done(value: 1)
  publish Done(value: 1)
  emit Done(result: 1)
  emit Any(a: 1, b: 2)
  emit Other()
  emit Missing()
}
```

```ges
module main
on Other() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Done(result)"
    symbolKind: message
    sourceName: receivers-1.ges
    line: 9
    column: 8
    endLine: 9
    endColumn: 23
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Missing()"
    symbolKind: message
    sourceName: receivers-1.ges
    line: 12
    column: 8
    endLine: 12
    endColumn: 17
```

---

## Test: a message set with parameters is judged as its envelope

The envelope message has the arguments of the set by the label rule and then `message`. The message it carries is not judged. A set without parameters stands for its messages, and its own name is none.

### Case description

```yaml
gesBlock: case
id: envelope
sources:
  - name: envelope.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import outbound Commands, Events from engine.damage
on initialization {
  publish Commands(ids: [1], message: Score(points: 1))
  publish Commands(ids: [1], mode: 1, message: Unheard())
  publish Commands(ids: [1])
  publish Commands(message: Score(points: 1))
  publish Score(points: 1)
  publish Hit(part: "a")
  publish Events()
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Commands(ids)"
    symbolKind: message
    sourceName: envelope.ges
    line: 6
    column: 11
    endLine: 6
    endColumn: 29
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Commands(message)"
    symbolKind: message
    sourceName: envelope.ges
    line: 7
    column: 11
    endLine: 7
    endColumn: 46
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Score(points)"
    symbolKind: message
    sourceName: envelope.ges
    line: 8
    column: 11
    endLine: 8
    endColumn: 27
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Events()"
    symbolKind: message
    sourceName: envelope.ges
    line: 10
    column: 11
    endLine: 10
    endColumn: 19
```

---

## Test: nothing is judged without an import

The schemas alone turn no warning on.

### Case description

```yaml
gesBlock: case
id: nothing-imported
sources:
  - name: nothing-imported.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Arrived() { }
on initialization { publish Nowhere(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: an import of types judges nothing

Each warning needs an import of its kind; types and handle types are of none.

### Case description

```yaml
gesBlock: case
id: types-only
sources:
  - name: types-only.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import :UnitState, @Unit from engine.damage
on Arrived() { }
on initialization { publish Nowhere(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: an inbound import judges handlers alone

Sends stay unjudged.

### Case description

```yaml
gesBlock: case
id: inbound-only
sources:
  - name: inbound-only.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
on Arrived() { }
on initialization { publish Nowhere(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Arrived()"
    symbolKind: handler
    sourceName: inbound-only.ges
    line: 3
    column: 1
    endLine: 3
    endColumn: 17
```

---

## Test: an outbound import judges sends alone

Handlers stay unjudged.

### Case description

```yaml
gesBlock: case
id: outbound-only
sources:
  - name: outbound-only.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import outbound Hit from engine.damage
on Arrived() { }
on initialization { publish Nowhere(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere(a)"
    symbolKind: message
    sourceName: outbound-only.ges
    line: 4
    column: 29
    endLine: 4
    endColumn: 42
```

---

## Test: a module import judges nothing

A module brings its types and extensions and no message, so no handler and no send is judged.

### Case description

```yaml
gesBlock: case
id: module-import
sources:
  - name: module-import.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import engine.damage
on Arrived() { }
on initialization { publish Nowhere(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: imports of the host judge alike

The host imports in one direction each; the source has no import.

### Case description

```yaml
gesBlock: case
id: imported-by-host
sources:
  - name: imported-by-host.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
imports: ["inbound Hit", "outbound Hit"]
```

### Source code under test

```ges
module main
on Arrived() { }
on initialization { publish Nowhere(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Arrived()"
    symbolKind: handler
    sourceName: imported-by-host.ges
    line: 2
    column: 1
    endLine: 2
    endColumn: 17
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere(a)"
    symbolKind: message
    sourceName: imported-by-host.ges
    line: 3
    column: 29
    endLine: 3
    endColumn: 42
```

---

## Test: a closed declaration changes nothing

`engine.secret` is not open. The same sends and handlers warn as without its schemas; only the text of a warning, which conformance does not compare, could name what is open.

### Case description

```yaml
gesBlock: case
id: closed-declarations
sources:
  - name: closed-declarations.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
open: ["inbound Hit", "outbound Hit"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Hidden(a) { }
on initialization { publish Hiddem(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hidden(a)"
    symbolKind: handler
    sourceName: closed-declarations.ges
    line: 4
    column: 1
    endLine: 4
    endColumn: 17
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Hiddem(a)"
    symbolKind: message
    sourceName: closed-declarations.ges
    line: 5
    column: 29
    endLine: 5
    endColumn: 41
```

---

## Test: a program that parses text has no unreachable handler

`parse` may recognize any message, so no handler of the program is judged; its sends still are.

### Case description

```yaml
gesBlock: case
id: parse-hides
sources:
  - name: parse-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  let any be parse part
  publish Nowhere(a: any)
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere(a)"
    symbolKind: message
    sourceName: parse-hides.ges
    line: 8
    column: 11
    endLine: 8
    endColumn: 26
```

---

## Test: `parse strict` hides messages too

`parse strict` recognizes the same messages.

### Case description

```yaml
gesBlock: case
id: parse-strict-hides
sources:
  - name: parse-strict-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  let any be parse strict part
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: inline assembly that parses hides messages too

The instruction `ParseLiteral` is `parse`.

### Case description

```yaml
gesBlock: case
id: assembly-parse-hides
sources:
  - name: assembly-parse-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  asm {
    .register any
    ParseLiteral any, part
  }
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a sent parameter hides messages

What a parameter holds is not followed, so a message of any signature may arise.

### Case description

```yaml
gesBlock: case
id: sent-parameter-hides
sources:
  - name: sent-parameter-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  emit part
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a sent expression hides messages

Nothing but a literal or the one binding of a name to a literal is followed, although every message of this choice stands in the source.

### Case description

```yaml
gesBlock: case
id: sent-choice-hides
sources:
  - name: sent-choice-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  emit (One() when flag, otherwise Two())
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a sent copy with tags hides messages

`:Message(value, tags)` copies a message that may come from anywhere.

### Case description

```yaml
gesBlock: case
id: sent-copy-hides
sources:
  - name: sent-copy-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  emit :Message(part, #red)
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a message made from a handler value hides messages

Calling a Handler gives a message of its signature, which is not followed.

### Case description

```yaml
gesBlock: case
id: sent-handler-hides
sources:
  - name: sent-handler-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  let handler be Answer(a)
  let answer be handler(a: 1)
  emit answer
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: inline assembly that sends a register hides messages

A register of a send instruction is not followed.

### Case description

```yaml
gesBlock: case
id: assembly-value-hides
sources:
  - name: assembly-value-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  asm {
    EmitMessageValue part
  }
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a name with two bindings hides messages

The second `message` is bound to an unknown value; scopes are not told apart, so the program stays silent.

### Case description

```yaml
gesBlock: case
id: rebound-name-hides
sources:
  - name: rebound-name-hides.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
on Arrived(a) { }
on Arrived as message { }
on Hit(part, flag) {
  if flag {
    let message be One()
    emit message
  }
  if let message be part { emit message }
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a sent name of a literal or of a received message is followed

`stored` is bound once in its handler, to a literal, and `message` is what a handler received with `as`. Neither can be a message that stands nowhere, so handlers are still judged.

### Case description

```yaml
gesBlock: case
id: sent-names-followed
sources:
  - name: sent-names-followed.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
on Hit as message { emit message }
on undeliverable as message { publish message }
on Stored(a) {
  let again be Again(a: a)
  emit again
}
on Again(a) {
  let stored be Stored(a: a)
  publish after 1s stored
}
on Arrived(a) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Arrived(a)"
    symbolKind: handler
    sourceName: sent-names-followed.ges
    line: 13
    column: 1
    endLine: 13
    endColumn: 18
```

---

## Test: a message that may arise in one source silences the handlers of all

Joint sources are one program: the second source sends a parameter, so no handler of either warns.

### Case description

```yaml
gesBlock: case
id: hidden-in-other-source
sources:
  - name: hidden-in-other-source-1.ges
    program: main
  - name: hidden-in-other-source-2.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
on Arrived(a) { }
```

```ges
module main
on Hit(part, force) { emit part }
on Departed(a) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: warnings follow the existing ones, source by source and by position

The warnings that existed before come first. Then the first source gives its warnings in the order of their places, whatever their kind, and then the second. An import of the second source counts for the first.

### Case description

```yaml
gesBlock: case
id: order
sources:
  - name: order-1.ges
    program: main
  - name: order-2.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import @Unit from engine.damage
on Arrived(a) {
  publish Second(a: 1)
}
on changeRequest(request) for @Unit {
  accept
  let late be 2
}
on Departed() { }
```

```ges
module main
import outbound Hit from engine.damage
on Hit(part, force) { publish Third()
  publish Fourth() }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableStatement
    symbol: "accept"
    symbolKind: handler
    sourceName: order-1.ges
    line: 9
    column: 3
    endLine: 9
    endColumn: 16
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Arrived(a)"
    symbolKind: handler
    sourceName: order-1.ges
    line: 4
    column: 1
    endLine: 6
    endColumn: 2
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Second(a)"
    symbolKind: message
    sourceName: order-1.ges
    line: 5
    column: 11
    endLine: 5
    endColumn: 23
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Departed()"
    symbolKind: handler
    sourceName: order-1.ges
    line: 11
    column: 1
    endLine: 11
    endColumn: 18
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Third()"
    symbolKind: message
    sourceName: order-2.ges
    line: 3
    column: 31
    endLine: 3
    endColumn: 38
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Fourth()"
    symbolKind: message
    sourceName: order-2.ges
    line: 4
    column: 11
    endLine: 4
    endColumn: 19
```

---

## Test: one name may be a command and an own message

`Fire` goes out as a command with either argument left out, and an own `Fire(drone)` drives a timer. Both are known. A handler of `Hit` without the argument `force`, which the host always delivers, is the mistake the warning is for.

### Case description

```yaml
gesBlock: case
id: two-meanings-of-a-name
sources:
  - name: two-meanings-of-a-name.ges
    program: main
schemas: ["module engine.commands\nmessage Fire(charge: :Tag optional, count: :Number default 1)\nmessage Turn(bearing: :Number)\nmessage Hit(part: :Text max 8, damage: :Number, force: :Number optional)\n"]
```

### Source code under test

```ges
module main
import inbound Hit leading (drone) from engine.commands
import outbound Fire, Turn from engine.commands
on Hit(drone, part, damage, force) {
  publish Fire(charge: #max, count: 2)
  publish Fire(charge: #max)
  publish Fire(count: 2)
  publish Fire()
  emit after 1s named #fire Fire(drone: drone)
}
on Fire(drone) { publish Turn(bearing: 1) }
on Hit(drone, part, damage) { publish Turn(angle: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hit(drone,part,damage)"
    symbolKind: handler
    sourceName: two-meanings-of-a-name.ges
    line: 12
    column: 1
    endLine: 12
    endColumn: 55
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Turn(angle)"
    symbolKind: message
    sourceName: two-meanings-of-a-name.ges
    line: 12
    column: 39
    endLine: 12
    endColumn: 53
```

---

## Test: a declaration of a source without a module is judged alike

`Loose` is declared without a module and imported in both directions.

### Case description

```yaml
gesBlock: case
id: no-module
sources:
  - name: no-module.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import inbound Loose
import outbound Loose
on Loose(a) { publish Loose(a: 1) }
on Loose(c) { }
on initialization { publish Loose(b: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Loose(c)"
    symbolKind: handler
    sourceName: no-module.ges
    line: 5
    column: 1
    endLine: 5
    endColumn: 16
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Loose(b)"
    symbolKind: message
    sourceName: no-module.ges
    line: 6
    column: 29
    endLine: 6
    endColumn: 40
```

---

## Test: a followed name is judged at its literal

The mistake stands in the literal, so the warning does too, once however often and in whatever form the name is sent. Tags play no part. A literal that is not sent is no send, neither in a List nor as the value of a fold, and each declaration follows its own names.

### Case description

```yaml
gesBlock: case
id: followed-name-judged
sources:
  - name: followed-name-judged.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
export function call() {
  let sent be First(a: 1)
  emit sent
}
on Hit(part, force) {
  let sent be Hti(part: part)
  if force > 1 { emit sent }
  publish after 1s sent
  publish every 1s named #tick sent
  emit sent with #red
  let good be Hit(part: part)
  publish good
  let kept be Kept(a: 1)
  let all be [kept, Listed(a: 1)]
  let last be all[:fold item be kept, other => other]
  if let bound be Bound(a: 1); force > 2 { emit bound }
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "First(a)"
    symbolKind: message
    sourceName: followed-name-judged.ges
    line: 5
    column: 15
    endLine: 5
    endColumn: 26
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Hti(part)"
    symbolKind: message
    sourceName: followed-name-judged.ges
    line: 9
    column: 15
    endLine: 9
    endColumn: 30
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Bound(a)"
    symbolKind: message
    sourceName: followed-name-judged.ges
    line: 19
    column: 19
    endLine: 19
    endColumn: 30
```

---

## Test: a followed name is judged although the program hides messages

The parameter silences the handlers, not the send of `stored`. A name of a Handler or of the result of one is not followed.

### Case description

```yaml
gesBlock: case
id: followed-name-while-hidden
sources:
  - name: followed-name-while-hidden.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let stored be Stored(a: 1)
  emit message
  emit stored
  let handler be Answer(a)
  let answer be handler(a: 1)
  emit answer
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Stored(a)"
    symbolKind: message
    sourceName: followed-name-while-hidden.ges
    line: 5
    column: 17
    endLine: 5
    endColumn: 29
```

---

## Test: a guard tells what a sent name holds

The relay sends only what its test names, so the handlers stay judged. `Hit` and `Gone` go out, `Lost` and `Bare` do not. Each is judged at its test, once however often and in whatever form the body sends the name, also in a loop.

### Case description

```yaml
gesBlock: case
id: guarded-sends
sources:
  - name: guarded-sends.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  if message is Hit(part) or (message is Gone(_) or message is Lost(a)) {
    emit message
    publish message with #red
    emit after 1s message
    publish every 1s named #tick message
    for item in [1, 2] { emit message }
  }
  if (message is Bare) emit message
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Lost(a)"
    symbolKind: message
    sourceName: guarded-sends.ges
    line: 5
    column: 53
    endLine: 5
    endColumn: 60
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Bare()"
    symbolKind: message
    sourceName: guarded-sends.ges
    line: 12
    column: 7
    endLine: 12
    endColumn: 14
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Arrived()"
    symbolKind: handler
    sourceName: guarded-sends.ges
    line: 14
    column: 1
    endLine: 14
    endColumn: 17
```

---

## Test: every condition of a guard holds

With `and` and `;` one side is enough, and the left one counts where both prove something. Of nested tests the innermost one counts. A name bound to the message is a name of its own, tested or not.

### Case description

```yaml
gesBlock: case
id: guard-conditions
sources:
  - name: guard-conditions.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if flag and message is And1(a) and message is And2(a) { emit message }
  if flag; message is Semi1(a); message is Semi2(a) { emit message }
  if (message is Both1(a) or message is Both2(a)) and (flag or message is None1(a)) { emit message }
  if message is Outer(a) {
    emit message
    if flag { publish message }
    if message is Inner(a) { emit message }
    if let other be message; other is Other(a) { emit other }
  } else if message is Second(a) { emit message }
  if message is First(a) { } else { if message is Third(a) { emit message } }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "And1(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 6
    column: 15
    endLine: 6
    endColumn: 22
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Semi1(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 7
    column: 12
    endLine: 7
    endColumn: 19
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Both1(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 8
    column: 7
    endLine: 8
    endColumn: 14
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Both2(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 8
    column: 30
    endLine: 8
    endColumn: 37
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Outer(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 9
    column: 6
    endLine: 9
    endColumn: 13
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Inner(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 12
    column: 8
    endLine: 12
    endColumn: 15
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Other(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 13
    column: 30
    endLine: 13
    endColumn: 35
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Second(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 14
    column: 13
    endLine: 14
    endColumn: 20
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Third(a)"
    symbolKind: message
    sourceName: guard-conditions.ges
    line: 15
    column: 40
    endLine: 15
    endColumn: 47
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Arrived()"
    symbolKind: handler
    sourceName: guard-conditions.ges
    line: 17
    column: 1
    endLine: 17
    endColumn: 17
```

---

## Test: a guarded send reaches a handler, a test alone does not

The relay emits `Own(a)`, which its handler takes. What a program only tests for, it does not send: neither `Tested(a)` nor `Copied(a)`, whose test guards another name.

### Case description

```yaml
gesBlock: case
id: guard-is-evidence
sources:
  - name: guard-is-evidence.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  if message is Own(a) { emit message }
  if message is Tested(a) { publish Log(text: "seen") }
  let copied be Hit(part: "a")
  if message is Copied(a) { publish copied }
}
on Own(a) { }
on Tested(a) { }
on Copied(a) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Tested(a)"
    symbolKind: handler
    sourceName: guard-is-evidence.ges
    line: 11
    column: 1
    endLine: 11
    endColumn: 17
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Copied(a)"
    symbolKind: handler
    sourceName: guard-is-evidence.ges
    line: 12
    column: 1
    endLine: 12
    endColumn: 17
```

---

## Test: the other branch proves nothing

In `else` the value is anything but the tested message. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-else
sources:
  - name: guard-nothing-else.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if message is Hit(part) { } else { emit message }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a later branch proves nothing by an earlier test

The test of the first branch failed when the second one runs. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-else-if
sources:
  - name: guard-nothing-else-if.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if message is Hit(part) { } else if flag { emit message }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a negated test proves nothing

`is not` and `not` say what the value is not. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-not
sources:
  - name: guard-nothing-not.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if message is not Lost(a) and not (message is Far(a)) { emit message }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: `or` proves nothing when one side does not

The value may be anything when `flag` holds. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-one-side
sources:
  - name: guard-nothing-one-side.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if message is Lost(a) or flag { emit message }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: the type of a name proves nothing

A type is no signature of a message the compiler follows. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-type
sources:
  - name: guard-nothing-type.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if type of message in [Lost(a)] { emit message }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a variable with the result of a test proves nothing

`isLost` is a Boolean, whose origin is not followed. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-variable
sources:
  - name: guard-nothing-variable.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  let isLost be message is Lost(a)
  if isLost { emit message }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a test of one name proves nothing for another

Both names hold the same message, but only one is tested. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-other-name
sources:
  - name: guard-nothing-other-name.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if message is Lost(a) {
    let copy be message
    emit copy
  }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a condition that binds a name proves nothing

`let found be message is Lost(a)` tests nothing about `message` that the compiler follows. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-binding
sources:
  - name: guard-nothing-binding.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if let found be message is Lost(a) { emit message }
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: the condition of a choice proves nothing

A sent choice is not followed, whatever its conditions say. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-choice
sources:
  - name: guard-nothing-choice.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  emit (message when message is Lost(a), otherwise Hit(part: "a"))
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a guard ends with its body

Behind the `if` the value may be anything again. So the send hides messages, `Arrived` does not warn, and the test is not judged.

### Case description

```yaml
gesBlock: case
id: guard-nothing-after
sources:
  - name: guard-nothing-after.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay, Hit
import outbound Events, Log
on Relay(message) {
  let flag be true
  if message is Hit(part) { emit message }
  emit message
}
on Arrived() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: a message imported by name is taken with any arguments

Without `by name` the labels have to fit. It counts for every message of its import, whatever the program sends: a literal, a followed name or a guarded one.

### Case description

```yaml
gesBlock: case
id: by-name-sends
sources:
  - name: by-name-sends.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay
import outbound Log by name
import outbound Gone
on Relay(message) {
  publish Log()
  publish Log("a", 1, x: 2)
  let line be Log(line: 1)
  publish line
  if message is Log(_) or message is Gone(a) { publish message }
  publish Gone(b: 1)
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Gone(a)"
    symbolKind: message
    sourceName: by-name-sends.ges
    line: 10
    column: 27
    endLine: 10
    endColumn: 34
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Gone(b)"
    symbolKind: message
    sourceName: by-name-sends.ges
    line: 11
    column: 11
    endLine: 11
    endColumn: 21
```

---

## Test: `by name` through a set of messages and beside a plain import

`Events` gives it to `Hit` and `Gone`, and the plain import of `Hit` takes nothing away. An inbound import knows only its exact signature.

### Case description

```yaml
gesBlock: case
id: by-name-merged
sources:
  - name: by-name-merged.ges
    program: main
schemas: ["module game\nmessage Relay(message: :Text max 8)\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Log(text: :Text max 8)\nmessages Events as (Hit, Gone)\n"]
```

### Source code under test

```ges
module main
import inbound Relay
import outbound Hit
import outbound Events by name
import outbound Gone
import inbound Hit
on Hit(a) { }
on Relay(message) {
  publish Hit(b: 1)
  publish Gone(a: 1)
  publish Log(text: "a")
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hit(a)"
    symbolKind: handler
    sourceName: by-name-merged.ges
    line: 7
    column: 1
    endLine: 7
    endColumn: 14
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Log(text)"
    symbolKind: message
    sourceName: by-name-merged.ges
    line: 11
    column: 11
    endLine: 11
    endColumn: 25
```
