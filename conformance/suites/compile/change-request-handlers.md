---
formatVersion: 1
suiteId: compile.change-request-handlers
title: Change request handlers
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [handles, transactions, ownership, change-requests, diagnostics]
---

# Change request handlers

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: 0.7.0**

These cases verify the compile-time rules of [change request handlers](../../../specs/Language.md#change-requests): a
handler only reads, so a send, a transaction block or a random draw in it or in a function it calls is
`validate.forbiddenInChangeRequest`; a Program has one handler per external type it may receive change requests for; and a
statement after `accept` or `reject` in the same block is a warning.

---

## Test: a handler compiles to a decision

`accept` returns true, `reject` false and `reject #detail` the Tag; the handler is the change request binding of the type.

### Case description

```yaml
gesBlock: case
id: handler-compiles
kind: bytecode
sources:
  - name: handler-compiles.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  if request.author = 3 { reject #blocked }
  if request.author = 4 { reject }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnValue"]
warnings: []
```

---

## Test: a handler cannot send

An `emit` in a handler is `validate.forbiddenInChangeRequest`.

### Case description

```yaml
gesBlock: case
id: send-in-handler
sources:
  - name: send-in-handler.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  emit Seen(author: request.author)
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInChangeRequest
  line: 3
  column: 3
```

---

## Test: a handler cannot write stores

A transaction block in a handler is `validate.forbiddenInChangeRequest`.

### Case description

```yaml
gesBlock: case
id: transaction-in-handler
sources:
  - name: transaction-in-handler.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
handle @Counter of :Count with id :Number integer between 0 and 9
record :Count as { value: :Number default 0 }
on changeRequest(request) for @Target {
  transaction { set @Counter(1).value to 1 }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInChangeRequest
  line: 5
  column: 3
  endLine: 5
  endColumn: 45
```

---

## Test: a verb in a handler is forbidden only once

A verb outside a `transaction` block of a handler is `validate.forbiddenInChangeRequest` at the verb, and nothing else is reported about it.

### Case description

```yaml
gesBlock: case
id: verb-in-handler
sources:
  - name: verb-in-handler.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
handle @Counter of :Count with id :Number integer between 0 and 9
record :Count as { value: :Number default 0 }
on changeRequest(request) for @Target {
  set @Counter(1).value to 1
  accept
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.forbiddenInChangeRequest, sourceName: verb-in-handler.ges, line: 5, column: 3, endLine: 5, endColumn: 29 }
```

---

## Test: a handler cannot draw random values

A random selector in a handler is `validate.forbiddenInChangeRequest`.

### Case description

```yaml
gesBlock: case
id: random-in-handler
sources:
  - name: random-in-handler.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  let first be request.changes[:shuffle]
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInChangeRequest
```

---

## Test: a function the handler calls cannot draw random values

A random selector in a function the handler calls is `validate.forbiddenInChangeRequest`, located at the function.

### Case description

```yaml
gesBlock: case
id: random-in-called-function
sources:
  - name: random-in-called-function.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
function mix(items) be items[:shuffle]
on changeRequest(request) for @Target {
  let mixed be mix(items: request.changes)
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInChangeRequest
```

---

## Test: inline assembly in a called function cannot draw random values

A random scope written as inline assembly in a function the handler calls is `validate.forbiddenInChangeRequest`.

### Case description

```yaml
gesBlock: case
id: random-assembly-in-called-function
sources:
  - name: random-assembly-in-called-function.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
function stir() be asm { RandomPushConstant 123; LoadInteger stir, 1; RandomPop }
on changeRequest(request) for @Target {
  let value be stir()
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInChangeRequest
```

---

## Test: a Program has one handler per type

A second handler for `@Target` is `validate.duplicateChangeRequestHandler`.

### Case description

```yaml
gesBlock: case
id: duplicate-handler
sources:
  - name: duplicate-handler.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target { accept }
on changeRequest(other) for @Target { reject }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.duplicateChangeRequestHandler
```

---

## Test: an internal type receives no change requests

A handler for an internal store is `validate.invalidChangeRequestHandler`.

### Case description

```yaml
gesBlock: case
id: internal-type-handler
sources:
  - name: internal-type-handler.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { value: :Number default 0 }
handle @Counter of :Count with id :Number integer between 0 and 9
on changeRequest(request) for @Counter { accept }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidChangeRequestHandler
```

---

## Test: a writer receives no change requests

A handler for a type the compilation marks `acceptsChanges`, which this host writes change requests for, is `validate.invalidChangeRequestHandler`.

### Case description

```yaml
gesBlock: case
id: writer-handler
sources:
  - name: writer-handler.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: acceptsChanges }
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target { accept }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidChangeRequestHandler
```

---

## Test: a statement after a decision is unreachable

A statement after `accept` in the same block compiles with the warning `validate.unreachableStatement`.

### Case description

```yaml
gesBlock: case
id: unreachable-after-decision
kind: bytecode
sources:
  - name: unreachable-after-decision.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  accept
  reject
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnValue"]
warnings:
  - phase: validate
    code: validate.unreachableStatement
    sourceName: unreachable-after-decision.ges
```

---

## Test: a refusing handler collects its issues in a list

`refuse` adds one List per issue to a list builder made at the first refusal; `accept` and `reject` return the issues with the
detail when there are any.

### Case description

```yaml
gesBlock: case
id: refusal-compiles
kind: bytecode
sources:
  - name: refusal-compiles.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0, stepCount: :Number computed by steps[:count] }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\nhandle @Token with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Profile {
  for change in request.changes {
    if change.proposed.level > 50 { refuse change at level with #tooHigh }
    for at from 1 to change.proposed.steps[:count] {
      if change.proposed.steps[at].name = '' { refuse change at steps[at].name }
    }
    if change.proposed.card is nothing { refuse change }
  }
  if request.author = 3 { reject #blocked }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ListBuilderCreate", "ListBuilderAdd", "ListBuilderFinish", "CreateList", "ReturnValue"]
warnings: []
```

---

## Test: a refusal names a field of the state

A place whose name the state's record lacks is `validate.invalidRefusal`.

### Case description

```yaml
gesBlock: case
id: refusal-unknown-field
sources:
  - name: refusal-unknown-field.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0, stepCount: :Number computed by steps[:count] }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\nhandle @Token with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Profile {
  for change in request.changes { refuse change at card.nickname }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidRefusal
```

---

## Test: a refusal cannot name a computed field

A computed field is no place a change request writes, so naming it is `validate.invalidRefusal`.

### Case description

```yaml
gesBlock: case
id: refusal-computed-field
sources:
  - name: refusal-computed-field.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0, stepCount: :Number computed by steps[:count] }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\nhandle @Token with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Profile {
  for change in request.changes { refuse change at stepCount }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidRefusal
```

---

## Test: a refusal goes through one List element

A place that goes on below a List without naming one of its elements is `validate.invalidRefusal`.

### Case description

```yaml
gesBlock: case
id: refusal-through-list
sources:
  - name: refusal-through-list.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0, stepCount: :Number computed by steps[:count] }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\nhandle @Token with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Profile {
  for change in request.changes { refuse change at steps.name }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidRefusal
```

---

## Test: a refusal needs a type with a state

A place in a type without a state is `validate.invalidRefusal`; the whole entry needs no state.

### Case description

```yaml
gesBlock: case
id: refusal-without-state
sources:
  - name: refusal-without-state.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0, stepCount: :Number computed by steps[:count] }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\nhandle @Token with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Token {
  for change in request.changes { refuse change at level }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidRefusal
```

---

## Test: refuse is a name where it starts no refusal

Outside a change request handler, and inside one where no operand follows it on its line, `refuse` is an ordinary name.

### Case description

```yaml
gesBlock: case
id: refuse-as-name
compile: {messages: off}
kind: bytecode
sources:
  - name: refuse-as-name.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0, stepCount: :Number computed by steps[:count] }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\nhandle @Token with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Check(refuse) { emit Out(value: refuse) }
on changeRequest(request) for @Profile {
  let refuse be request.author = 3
  if refuse { reject }
  accept
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["ReturnValue"]
warnings: []
```

---

## Test: refuse alone is an unknown name

Inside a change request handler, `refuse` with nothing after it on its line is a name, so without a binding it is
`validate.unresolvedVariable`.

### Case description

```yaml
gesBlock: case
id: refuse-alone
sources:
  - name: refuse-alone.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0, stepCount: :Number computed by steps[:count] }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\nhandle @Token with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Profile {
  refuse
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.unresolvedVariable
```

---

## Test: an extension namespace spelled like a random selector draws nothing

`request.changes[:shuffle]` draws random values, but `:shuffle.nested.echo(1)` is an extension call, whatever its namespace is called.

### Case description

```yaml
gesBlock: case
id: random-word-namespace-in-handler
kind: bytecode
sources:
  - name: random-word-namespace-in-handler.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nextension :shuffle.nested { function echo(_ value: :Number) -> :Number }\n"]
  resolvers: []
```

### Source code under test

```ges
module main
import :shuffle.nested
on changeRequest(request) for @Target {
  let first be request.changes[:shuffle.nested.echo(1)]
  accept
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["CallExternal"]
  excludes: ["Shuffle"]
```
