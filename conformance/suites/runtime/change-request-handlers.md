---
formatVersion: 1
suiteId: runtime.change-request-handlers
title: Change request handlers
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, change-requests]
---

# Change request handlers

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify [change request handlers](../../../specs/Language.md#change-requests): the owner runs the handlers
of a type after the field rules, hands them the request with the current and proposed state of each entry, applies the
request only when every handler accepts and reports the first rejection as `#refused` with its detail tag.

---

## Test: a handler accepts or rejects a request

The handler reads the author, the key, the current and proposed state and the written fields; `reject` without a tag
leaves the detail empty, `reject #tag` reports the tag, and only the accepted request changes the entry.

### Case description

```yaml
gesBlock: case
id: handler-decides
sources:
  - name: handler-decides.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 3
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "90" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }
      expectResult: true
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  if request.author = 3 { reject }
  if request.key has value { reject #keyed }
  if request.changes[:count] <> 1 { reject #wrongCount }
  for change in request.changes {
    if change.current.strength <> 42 { reject #wrongCurrent }
    if change.fields[:count] <> 1 { reject #wrongFields }
    if change.proposed.strength > 50 { reject #tooStrong }
  }
  accept
}
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "10" } }] }
    changeAnswers:
      - { id: 1, author: 3, transaction: 1, status: rejected, reason: refused }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: refused, detail: tooStrong }
      - { id: 3, author: 2, transaction: 3, status: applied }
    changeProposals: []
```

---

## Test: the first rejection across Programs decides

The handlers of two Programs run in load order. The first Program's rejection decides, and the second Program's handler
does not change it; a request that both accept is applied.

### Case description

```yaml
gesBlock: case
id: handlers-in-load-order
sources:
  - name: first.ges
    program: first
  - name: second.ges
    program: second
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "90" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "60" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "20" }]
      expectResult: true
```

### Source code under test

```ges
module first
on changeRequest(request) for @Target {
  for change in request.changes {
    if change.proposed.strength > 80 { reject #first }
  }
  accept
}
```

```ges
module second
on changeRequest(request) for @Target {
  for change in request.changes {
    if change.proposed.strength > 50 { reject #second }
  }
  accept
}
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "20" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: refused, detail: first }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: refused, detail: second }
      - { id: 3, author: 2, transaction: 3, status: applied }
    changeProposals: []
```

---

## Test: the field rules run before the handlers

A request that breaks the type's field rules is `#fieldRule` without reaching the handler, which would reject every
request.

### Case description

```yaml
gesBlock: case
id: field-rules-before-handlers
sources:
  - name: field-rules-before-handlers.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "500" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "5" }]
      expectResult: true
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target { reject #never }
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: refused, detail: never }
    changeProposals: []
```

---

## Test: a handler that stops without deciding leaves the request undecided

A handler that exhausts its loop budget neither accepts nor rejects, so the request is rejected `#undecided`.

### Case description

```yaml
gesBlock: case
id: handler-undecided
runtimeLimits:
  maxLoopIterations: 2
sources:
  - name: handler-undecided.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "5" }]
      expectResult: true
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  for step from 1 to 10 {
    if step = 10 { reject #late }
  }
  accept
}
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: undecided }
    changeProposals: []
```

---

## Test: a handler needs a source that takes change requests

Loading a Program with a handler for a type that a read-only resolver serves without a participant is
`link.invalidChangeRequestHandler`.

### Case description

```yaml
gesBlock: case
id: handler-without-source
deferredPrograms:
  - "late"
sources:
  - name: main.ges
    program: main
  - name: late.ges
    program: late
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  rejected:
    - loadProgram: "late"
      expectError:
        phase: "link"
        code: "link.invalidChangeRequestHandler"
        programName: "late"
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

```ges
module late
on changeRequest(request) for @Target { accept }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| rejected | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  rejected:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
```

---

## Test: a handler reads the request's key

`request.key` is the request's idempotency key as Text or Number. A repeat with a key the handlers already rejected is
answered with the kept rejection and its detail without running the handlers again.

### Case description

```yaml
gesBlock: case
id: handler-reads-key
sources:
  - name: handler-reads-key.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        key: "'deny'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "1" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        key: "7"
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "2" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        key: "'ok'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        key: "'deny'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "4" }]
      expectResult: true
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  if request.key = 'deny' { reject #denied }
  if request.key = 7 { reject #seven }
  accept
}
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "3" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: refused, detail: denied }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: refused, detail: seven }
      - { id: 3, author: 2, transaction: 3, status: applied }
      - { id: 1, author: 2, transaction: 4, status: rejected, reason: refused, detail: denied }
    changeProposals: []
```
