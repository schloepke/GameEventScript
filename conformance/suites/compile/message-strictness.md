---
formatVersion: 1
suiteId: compile.message-strictness
title: "How strictly messages are judged"
kind: bytecode
level: atomic
categories: [conformance, compiler]
tags: [imports, diagnostics, warnings]
---

# How strictly messages are judged

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the levels `off`, `warn` and `error` of the [message checks](../../../specs/Language.md#message-checks), which `messages` of the
[compile options](../../../specs/Conformance/MarkdownFormat.md#case-metadata) sets, and `validate.unfollowedSend`, which only `error` has. What reaches a handler
and takes a send is the matter of [import-warnings](import-warnings.md).

---

## Test: The level `off` reports nothing

A handler nothing reaches and two sends nothing takes give no finding.

### Case description

```yaml
gesBlock: case
id: level-off
compile: {messages: off}
sources:
  - name: level-off.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Hit(part) { publish Nowhere(a: 1) }
on initialization { publish Hit(part: "a", force: 1) }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: Without a level messages give warnings

No schema and no import is needed for that. The compilation succeeds.

### Case description

```yaml
gesBlock: case
id: level-default
sources:
  - name: level-default.ges
    program: main
imports: []
```

### Source code under test

```ges
module main
on Hit(part) { publish Nowhere(a: 1) }
on initialization { publish Hit(part: "a", force: 1) }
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
    sourceName: level-default.ges
    line: 2
    column: 1
    endLine: 2
    endColumn: 39
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere(a)"
    symbolKind: message
    sourceName: level-default.ges
    line: 2
    column: 24
    endLine: 2
    endColumn: 37
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Hit(part,force)"
    symbolKind: message
    sourceName: level-default.ges
    line: 3
    column: 29
    endLine: 3
    endColumn: 53
```

---

## Test: The level `warn` is the default

The same findings as without a level.

### Case description

```yaml
gesBlock: case
id: level-warn
compile: {messages: warn}
sources:
  - name: level-warn.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Hit(part) { publish Nowhere(a: 1) }
on initialization { publish Hit(part: "a", force: 1) }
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
    sourceName: level-warn.ges
    line: 2
    column: 1
    endLine: 2
    endColumn: 39
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere(a)"
    symbolKind: message
    sourceName: level-warn.ges
    line: 2
    column: 24
    endLine: 2
    endColumn: 37
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Hit(part,force)"
    symbolKind: message
    sourceName: level-warn.ges
    line: 3
    column: 29
    endLine: 3
    endColumn: 53
```

---

## Test: At `error` the same findings are errors

Places, symbols and order are those of the warnings.

### Case description

```yaml
gesBlock: case
id: level-error
kind: compileError
compile: {messages: error}
sources:
  - name: level-error.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Hit(part) { publish Nowhere(a: 1) }
on initialization { publish Hit(part: "a", force: 1) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Hit(part)"
    symbolKind: handler
    sourceName: level-error.ges
    line: 2
    column: 1
    endLine: 2
    endColumn: 39
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere(a)"
    symbolKind: message
    sourceName: level-error.ges
    line: 2
    column: 24
    endLine: 2
    endColumn: 37
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Hit(part,force)"
    symbolKind: message
    sourceName: level-error.ges
    line: 3
    column: 29
    endLine: 3
    endColumn: 53
warnings: []
```

---

## Test: `Main` is a message like any other

A compiler without a tool around it knows nobody that sends it.

### Case description

```yaml
gesBlock: case
id: main-is-no-exception
sources:
  - name: main-is-no-exception.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Main(args) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Main(args)"
    symbolKind: handler
    sourceName: main-is-no-exception.ges
    line: 2
    column: 1
    endLine: 2
    endColumn: 18
```

---

## Test: Entry points of the host stay silent at `error`

`initialization` and `undeliverable` come from the host itself.

### Case description

```yaml
gesBlock: case
id: entry-points
compile: {messages: error}
sources:
  - name: entry-points.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on initialization { }
on undeliverable as message { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: A program that parses has no judged handler at `warn`

The text might be `Ping()` at run time, so nothing says that its handler is wrong.

### Case description

```yaml
gesBlock: case
id: parse-at-warn
compile: {messages: warn}
sources:
  - name: parse-at-warn.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on initialization { emit Loaded(value: parse "Ping()") }
on Loaded(value) { }
on Ping() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: A program that parses is judged at `error`

The level asks for a declaration of every message, also of those that arise from texts.

### Case description

```yaml
gesBlock: case
id: parse-at-error
kind: compileError
compile: {messages: error}
sources:
  - name: parse-at-error.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on initialization { emit Loaded(value: parse "Ping()") }
on Loaded(value) { }
on Ping() { }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Ping()"
    symbolKind: handler
    sourceName: parse-at-error.ges
    line: 4
    column: 1
    endLine: 4
    endColumn: 14
warnings: []
```

---

## Test: An unfollowed send is silent at `warn`

It only keeps the handlers of the program from being judged.

### Case description

```yaml
gesBlock: case
id: unfollowed-at-warn
compile: {messages: warn}
sources:
  - name: unfollowed-at-warn.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on initialization { emit Relay(message: 1) }
on Relay(message) { emit message }
on Ping() { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings: []
```

---

## Test: Unfollowed sends warn at `error`

A parameter, a name bound twice, a value of a field, of a choice and of a call each keep the compiler from knowing the message. Each send warns once, at its message, and two sends of one name warn twice. The findings are warnings, so the program compiles.

### Case description

```yaml
gesBlock: case
id: unfollowed-forms
compile: {messages: error}
sources:
  - name: unfollowed-forms.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
function made() be Known(a: 1)
on initialization { emit Relay(message: 1, table: [first: 2]) }
on Relay(message, table) {
  emit message
  publish after 1s message
  emit table.first
  emit made()
  emit (Known(a: 1) when table.first = 2 otherwise Known(a: 2))
  if table.first = 2 {
    let twice be Known(a: 3)
  } else {
    let twice be Known(a: 4)
    emit twice
  }
}
on Known(a) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unfollowedSend
    symbol: "message"
    symbolKind: variable
    sourceName: unfollowed-forms.ges
    line: 5
    column: 8
    endLine: 5
    endColumn: 15
  - phase: validate
    code: validate.unfollowedSend
    symbol: "message"
    symbolKind: variable
    sourceName: unfollowed-forms.ges
    line: 6
    column: 20
    endLine: 6
    endColumn: 27
  - phase: validate
    code: validate.unfollowedSend
    symbolKind: message
    sourceName: unfollowed-forms.ges
    line: 7
    column: 8
    endLine: 7
    endColumn: 13
  - phase: validate
    code: validate.unfollowedSend
    symbolKind: message
    sourceName: unfollowed-forms.ges
    line: 8
    column: 8
    endLine: 8
    endColumn: 14
  - phase: validate
    code: validate.unfollowedSend
    symbolKind: message
    sourceName: unfollowed-forms.ges
    line: 9
    column: 9
    endLine: 9
    endColumn: 63
  - phase: validate
    code: validate.unfollowedSend
    symbol: "twice"
    symbolKind: variable
    sourceName: unfollowed-forms.ges
    line: 14
    column: 10
    endLine: 14
    endColumn: 15
```

---

## Test: Inline assembly warns at the instruction

`emit` in an `asm` block has its message as an operand; an instruction that sends a register warns as a whole.

### Case description

```yaml
gesBlock: case
id: unfollowed-assembly
compile: {messages: error}
sources:
  - name: unfollowed-assembly.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on initialization { emit Relay(message: 1) }
on Relay(message) {
  asm {
    emit message
    EmitMessageValue message
    EmitMessage Known(a: 1)
  }
}
on Known(a) { }
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnVoid"]
warnings:
  - phase: validate
    code: validate.unfollowedSend
    symbol: "message"
    symbolKind: variable
    sourceName: unfollowed-assembly.ges
    line: 5
    column: 10
    endLine: 5
    endColumn: 17
  - phase: validate
    code: validate.unfollowedSend
    symbolKind: message
    sourceName: unfollowed-assembly.ges
    line: 6
    column: 5
    endLine: 6
    endColumn: 29
```

---

## Test: Followed names are no unfollowed sends

A name bound once to a message literal, the message of a handler with `as` and a name that an enclosing `if` tests.

### Case description

```yaml
gesBlock: case
id: followed-names
compile: {messages: error}
sources:
  - name: followed-names.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on initialization {
  let known be Known(a: 1)
  emit known
}
on Known(a) { emit Ping() }
on Ping as message { publish message }
on undeliverable as lost {
  if lost is Known(a) { emit lost }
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

## Test: Errors and unfollowed sends stand in one list

The order is that of the places in the source.

### Case description

```yaml
gesBlock: case
id: one-list
kind: compileError
compile: {messages: error}
sources:
  - name: one-list.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Relay(message) {
  emit message
  emit Nowhere()
}
on Ping() { }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Relay(message)"
    symbolKind: handler
    sourceName: one-list.ges
    line: 2
    column: 1
    endLine: 5
    endColumn: 2
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere()"
    symbolKind: message
    sourceName: one-list.ges
    line: 4
    column: 8
    endLine: 4
    endColumn: 17
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Ping()"
    symbolKind: handler
    sourceName: one-list.ges
    line: 6
    column: 1
    endLine: 6
    endColumn: 14
warnings:
  - phase: validate
    code: validate.unfollowedSend
    symbol: "message"
    symbolKind: variable
    sourceName: one-list.ges
    line: 3
    column: 8
    endLine: 3
    endColumn: 15
```

---

## Test: The level is judged beside other errors

A name without a binding is an error of its own and no unfollowed send.

### Case description

```yaml
gesBlock: case
id: beside-other-errors
kind: compileError
compile: {messages: error}
sources:
  - name: beside-other-errors.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Ping() {
  emit missing
  emit Nowhere()
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.unreachableHandler
    symbol: "Ping()"
    symbolKind: handler
    sourceName: beside-other-errors.ges
    line: 2
    column: 1
    endLine: 5
    endColumn: 2
  - phase: validate
    code: validate.unresolvedVariable
    symbol: "missing"
    symbolKind: variable
    sourceName: beside-other-errors.ges
    line: 3
    column: 8
    endLine: 3
    endColumn: 15
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere()"
    symbolKind: message
    sourceName: beside-other-errors.ges
    line: 4
    column: 8
    endLine: 4
    endColumn: 17
warnings: []
```

---

## Test: A syntax error hides what it may explain at `error` too

No handler is judged, because the broken handler might send its message (H2). In the broken handler no send is unfollowed, because the binding of its name may be lost (H3); in the other it is.

### Case description

```yaml
gesBlock: case
id: beside-syntax-errors
kind: compileError
compile: {messages: error}
sources:
  - name: beside-syntax-errors.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on Ping(message) { emit message }
on Pong(message) {
  let be Known()
  emit message
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: parse
    code: parse.syntax
    sourceName: beside-syntax-errors.ges
    line: 4
    column: 7
    endLine: 4
    endColumn: 9
warnings:
  - phase: validate
    code: validate.unfollowedSend
    symbol: "message"
    symbolKind: variable
    sourceName: beside-syntax-errors.ges
    line: 2
    column: 25
    endLine: 2
    endColumn: 32
```

---

## Test: A send hides what a broken head or argument list may be

The first handler lost its parenthesis, so it may take any message, `Later()` included (H2); this hides every undeliverable send.

### Case description

```yaml
gesBlock: case
id: beside-broken-heads
kind: compileError
compile: {messages: error}
sources:
  - name: beside-broken-heads.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on initialization { emit Later(first: 1) }
on Laterfirst as @Transaction) { }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: parse
    code: parse.syntax
    sourceName: beside-broken-heads.ges
    line: 3
    column: 18
    endLine: 3
    endColumn: 30
warnings: []
```

---

## Test: A send in front of a broken statement

The arguments of `Done` may stand in the statement behind it, which does not parse, so it is not judged (H2). `Nowhere()` is.

### Case description

```yaml
gesBlock: case
id: beside-broken-arguments
kind: compileError
compile: {messages: error}
sources:
  - name: beside-broken-arguments.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
```

### Source code under test

```ges
module main
on initialization {
  emit Nowhere()
  emit Done
    a: 1)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Nowhere()"
    symbolKind: message
    sourceName: beside-broken-arguments.ges
    line: 3
    column: 8
    endLine: 3
    endColumn: 17
  - phase: parse
    code: parse.syntax
    sourceName: beside-broken-arguments.ges
    line: 5
    column: 6
    endLine: 5
    endColumn: 7
warnings: []
```

---

## Test: At `error` a closed declaration stays unnamed

The host opens nothing, so `Hidden(a)` is a message without a declaration.

### Case description

```yaml
gesBlock: case
id: not-open
kind: compileError
compile: {messages: error}
sources:
  - name: not-open.ges
    program: main
schemas: ["module engine.damage\nmessage Hit(part: :Text max 8, force: :Number optional)\nmessage Gone(_ part: :Text max 8)\nmessages Events as (Hit, Gone)\n", "module engine.secret\nmessage Hidden(a: :Number)\n"]
open: []
```

### Source code under test

```ges
module main
on initialization { publish Hidden(a: 1) }
```

### Expectation

```yaml
gesBlock: expect
errors:
  - phase: validate
    code: validate.undeliverableSend
    symbol: "Hidden(a)"
    symbolKind: message
    sourceName: not-open.ges
    line: 2
    column: 29
    endLine: 2
    endColumn: 41
warnings: []
```
