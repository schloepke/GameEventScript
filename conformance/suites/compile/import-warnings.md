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

These cases verify the three [warnings of imports](../../../specs/Language.md#import-warnings), `validate.unreachableHandler`, `validate.undeliverableSend` and
`validate.undeclaredExtension`: what turns each on, what each judges, what keeps it silent, and their places and order. Every program compiles. The case setup is described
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
compile: {"debugInfo": []}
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

## Test: an extension call no declaration has

A call needs a declaration with its namespace, name and argument labels. Predicates tested with `is` and calls in inline assembly count, and it makes no difference whether a name is declared as a
function or a predicate.

### Case description

```yaml
gesBlock: case
id: undeclared-extension
sources:
  - name: undeclared-extension.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
```

### Source code under test

```ges
module main
import :navigation.core from engine.damage
on Go(a, b) {
  let one be :navigation.core.distance(a, to: b)
  let two be a is :navigation.core.near
  let three be :navigation.core.near(a)
  let four be :navigation.core.distance(a, b)
  let five be :navigation.core.distance of a
  let six be a is :navigation.core.far
  let seven be :navigation.radio.volume()
  let eight be :other.distance(a, to: b)
  let nine be :secret.peek
  asm {
    let result
    CallExternal result, :navigation.core.nope(a)
  }
  emit Out(a: [one, two, three, four, five, six, seven, eight, nine, result])
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.core.distance(_,_)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 7
    column: 15
    endLine: 7
    endColumn: 46
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.core.distance(_)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 8
    column: 15
    endLine: 8
    endColumn: 45
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.core.far(_)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 9
    column: 14
    endLine: 9
    endColumn: 39
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.radio.volume()"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 10
    column: 16
    endLine: 10
    endColumn: 42
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "other.distance(_,to)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 11
    column: 16
    endLine: 11
    endColumn: 41
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "secret.peek()"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 12
    column: 15
    endLine: 12
    endColumn: 27
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "navigation.core.nope(_)"
    symbolKind: function
    sourceName: undeclared-extension.ges
    line: 15
    column: 26
    endLine: 15
    endColumn: 50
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
on initialization { publish Nowhere(a: :other.nope(1)) }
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
on initialization { publish Nowhere(a: :other.nope(1)) }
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

Sends and extension calls stay unjudged.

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
on initialization { publish Nowhere(a: :other.nope(1)) }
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

Handlers and extension calls stay unjudged.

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
on initialization { publish Nowhere(a: :other.nope(1)) }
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
    endColumn: 55
```

---

## Test: a module import with extensions judges calls alone

A module brings its types and extensions and no message.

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
on initialization { publish Nowhere(a: :other.nope(1)) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "other.nope(_)"
    symbolKind: function
    sourceName: module-import.ges
    line: 4
    column: 40
    endLine: 4
    endColumn: 54
```

---

## Test: imports of the host judge alike

The host imports in one direction each and an extension namespace; the source has no import.

### Case description

```yaml
gesBlock: case
id: imported-by-host
sources:
  - name: imported-by-host.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
imports: ["inbound Hit", "outbound Hit", ":navigation.core"]
```

### Source code under test

```ges
module main
on Arrived() { }
on initialization { publish Nowhere(a: :other.nope(1)) }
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
    endColumn: 55
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "other.nope(_)"
    symbolKind: function
    sourceName: imported-by-host.ges
    line: 3
    column: 40
    endLine: 3
    endColumn: 54
```

---

## Test: a closed declaration changes nothing

`engine.secret` is not open. The same sends, handlers and calls warn as without its schemas; only the text of a warning, which conformance does not compare, could name what is open.

### Case description

```yaml
gesBlock: case
id: closed-declarations
sources:
  - name: closed-declarations.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessage Score(points: :Number, note: :Text max 9 optional, bonus: :Number default 0)\nmessage Ping(bearing: :Number, width: :Number)\nmessages Events as (Hit, Gone)\nmessages Commands(ids: :List(:Number) max 4, mode: :Number optional) as (Score)\nschema :UnitState as { hp: :Number }\nhandle @Unit of :UnitState with id :Number integer between 1 and 9\nextension :navigation.core { function distance(_ from: :Point(m), to: :Point(m)) -> :Quantity(m)\n  predicate near(_ from: :Point(m)) }\nextension :navigation.radio { function volume() -> :Number }\n", "module engine.secret\nmessage Hidden(a: :Number)\nmessage Hiddem(a: :Number)\nextension :secret { function peek() -> :Number }\n", "message Loose(a: :Number)\n"]
open: ["inbound Hit", "outbound Hit", ":navigation.core"]
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import outbound Hit from engine.damage
import :navigation.core from engine.damage
on Hidden(a) { }
on initialization { publish Hiddem(a: :secret.peek()) }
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
    line: 5
    column: 1
    endLine: 5
    endColumn: 17
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Hiddem(a)"
    symbolKind: message
    sourceName: closed-declarations.ges
    line: 6
    column: 29
    endLine: 6
    endColumn: 54
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "secret.peek()"
    symbolKind: function
    sourceName: closed-declarations.ges
    line: 6
    column: 39
    endLine: 6
    endColumn: 53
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
compile: {"debugInfo": []}
```

### Source code under test

```ges
module main
import inbound Hit from engine.damage
import @Unit from engine.damage
on Arrived(a) {
  publish Second(a: :other.nope(1))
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
import :navigation.core from engine.damage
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
    endColumn: 36
  - phase: validate
    code: validate.undeclaredExtension
    symbol: "other.nope(_)"
    symbolKind: function
    sourceName: order-1.ges
    line: 5
    column: 21
    endLine: 5
    endColumn: 35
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
    line: 4
    column: 31
    endLine: 4
    endColumn: 38
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Fourth()"
    symbolKind: message
    sourceName: order-2.ges
    line: 5
    column: 11
    endLine: 5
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
