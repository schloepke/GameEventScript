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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "90" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: "7" }
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: "3" }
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "90" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "60" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "20" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "500" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "5" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "5" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "1" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        key: "7"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "2" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        key: "'ok'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        key: "'deny'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "4" }]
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

---

## Test: a handler refuses at places

`refuse` collects one issue and the handler goes on, so it names every wrong place; `accept` with collected issues rejects
with `#refused`, no detail and the issues, and `reject #detail` with them keeps its detail. An issue concerns each operation
on its entry whose path equals its place, lies inside it or contains it, a whole-entry `set` containing every place; a
place no operation touches goes to the operation sharing the most leading parts with it, else to the first operation on
the entry. An operation keeps the first issue that concerns it, and the answer lists them in operation order. An index of a
place is any expression.

### Case description

```yaml
gesBlock: case
id: handler-refuses-at-places
requires:
  optional: [change-refusals]
sources:
  - name: handler-refuses-at-places.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, favorites: :List(:Text max 8) max 4 default [], steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Profile]
  access: { Profile: writable }
  answers:
    - { handle: "@Profile:1", document: ":Schema(:Profile)\ncard: :Record('Card', [bio: 'hi', displayName: 'Ada'])\nfavorites: ['a']\nsteps: [:Record('Step', [name: 'one']), :Record('Step', [name: 'two'])]\nlevel: 1\n" }
    - { handle: "@Profile:2", document: ":Schema(:Profile)\nfavorites: []\nsteps: []\nlevel: 0\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Profile, entry: "@Profile:1", path: favorites, value: "['a', 'b', 'c']" }
          - { verb: set, type: Profile, entry: "@Profile:1", path: card.displayName, value: "''" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Profile, entry: "@Profile:1", path: card, value: ":Record('Card', [displayName: ''])" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Profile, entry: "@Profile:1", path: card.bio, value: "'bad'" }
          - { verb: set, type: Profile, entry: "@Profile:1", path: card.displayName, value: "'Bo'" }
          - { verb: set, type: Profile, entry: "@Profile:1", path: level, value: "5" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: set, type: Profile, entry: "@Profile:1", value: ":Record('Profile', [favorites: ['a', 'b', 'c'], level: 2, steps: []])" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Profile, entry: "@Profile:2", path: level, value: "3" }
          - { verb: set, type: Profile, entry: "@Profile:2", path: card.bio, value: "'ok'" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Profile, entry: "@Profile:2", path: level, value: "4" }
          - { verb: set, type: Profile, entry: "@Profile:2", path: favorites, value: "['x']" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations: [{ verb: set, type: Profile, entry: "@Profile:1", path: card, value: ":Record('Card', [bio: 'bad', displayName: ''])" }]
      expectResult: true
    - submitChangeRequest:
        author: 5
        transaction: 8
        operations: [{ verb: set, type: Profile, entry: "@Profile:1", path: favorites, value: "['a', 'b', 'c']" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 9
        operations:
          - { verb: set, type: Profile, entry: "@Profile:1", path: "steps[2].name", value: "''" }
          - { verb: set, type: Profile, entry: "@Profile:1", path: "steps[1].name", value: "'uno'" }
          - { verb: set, type: Profile, entry: "@Profile:1", path: level, value: "7" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 10
        operations: [{ verb: set, type: Profile, entry: "@Profile:1", path: level, value: "9" }]
      expectResult: true
```

### Source code under test

```ges
module main
on changeRequest(request) for @Profile {
  for change in request.changes {
    if change.proposed.card.displayName = '' { refuse change at card.displayName with #displayNameEmpty }
    if change.proposed.card.displayName is nothing { refuse change at card.displayName with #displayNameMissing }
    if change.proposed.card.bio = 'bad' { refuse change at card with #cardBad }
    if change.proposed.favorites[:count] > 2 { refuse change at favorites with #favoritesFull }
    for at from 1 to change.proposed.steps[:count] {
      if change.proposed.steps[at].name = '' { refuse change at steps[at].name with #stepNameEmpty }
    }
  }
  if request.author = 5 { reject #authorFive }
  accept
}
on Read(target as @Profile) { emit Out(level: target.level) }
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
      args: [{ name: target, value: { type: ":Handle", value: "@Profile:1" } }]
    local:
      - { name: Out, args: [{ name: level, value: { type: ":Number.int64", value: "9" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: refused, issues: [{ operation: 0, detail: favoritesFull }, { operation: 1, detail: displayNameEmpty }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: refused, issues: [{ operation: 0, detail: displayNameEmpty }] }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: refused, issues: [{ operation: 0, detail: cardBad }, { operation: 1, detail: cardBad }] }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: refused, issues: [{ operation: 0, detail: displayNameMissing }] }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: refused, issues: [{ operation: 1, detail: displayNameMissing }] }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: refused, issues: [{ operation: 0, detail: displayNameMissing }] }
      - { id: 7, author: 2, transaction: 7, status: rejected, reason: refused, issues: [{ operation: 0, detail: displayNameEmpty }] }
      - { id: 8, author: 5, transaction: 8, status: rejected, reason: refused, detail: authorFive, issues: [{ operation: 0, detail: favoritesFull }] }
      - { id: 9, author: 2, transaction: 9, status: rejected, reason: refused, issues: [{ operation: 0, detail: stepNameEmpty }] }
      - { id: 10, author: 2, transaction: 10, status: applied }
    changeProposals: []
```

---

## Test: a refusal that names no changed entry decides nothing

An entry operand that is no element of `request.changes` and no handle of the handler's type that the request changes, and
an index that is no whole number from 1, make the handler fault, so the request is `#undecided`; a handle the request
changes names its entry as its change does. The remembered handle's block takes the owner's transaction id 1.

### Case description

```yaml
gesBlock: case
id: refusal-undecided
requires:
  optional: [change-refusals]
sources:
  - name: refusal-undecided.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Step as { name: :Text max 8 }\nschema :Profile as { card: :Card optional, favorites: :List(:Text max 8) max 4 default [], steps: :List(:Step) max 4 default [], level: :Number integer between 0 and 100 default 0 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Profile]
  access: { Profile: writable }
  answers:
    - { handle: "@Profile:1", document: ":Schema(:Profile)\nfavorites: []\nsteps: [:Record('Step', [name: 'one'])]\nlevel: 1\n" }
    - { handle: "@Profile:2", document: ":Schema(:Profile)\nfavorites: []\nsteps: []\nlevel: 0\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Profile, entry: "@Profile:1", path: level, value: "2" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Profile, entry: "@Profile:1", path: level, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Profile, entry: "@Profile:1", path: level, value: "4" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Profile, entry: "@Profile:1", path: favorites, value: "['a']" }
          - { verb: set, type: Profile, entry: "@Profile:1", path: level, value: "5" }
      expectResult: true
```

### Source code under test

```ges
module main
record :Memo as { target: @Profile }
handle @Memo of :Memo with id :Number integer between 1 and 9
on changeRequest(request) for @Profile {
  if request.transaction = 1 { refuse @Memo(1).target at level with #other }
  if request.transaction = 2 {
    for change in request.changes { refuse change at steps[0].name }
  }
  if request.transaction = 3 { refuse 'text' }
  if request.transaction = 4 {
    for change in request.changes { refuse change.entry at level with #byHandle }
  }
  accept
}
on Remember(target as @Profile) {
  transaction { set @Memo(1) to :Memo(target: target) }
}
on Read(target as @Profile) { emit Out(level: target.level) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| remember | Remember | completion | |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  remember:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Profile:2" } }]
    local: []
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Profile:1" } }]
    local:
      - { name: Out, args: [{ name: level, value: { type: ":Number.int64", value: "1" } }] }
    changeAnswers:
      - { id: 2, author: 2, transaction: 1, status: rejected, reason: undecided }
      - { id: 3, author: 2, transaction: 2, status: rejected, reason: undecided }
      - { id: 4, author: 2, transaction: 3, status: rejected, reason: undecided }
      - { id: 5, author: 2, transaction: 4, status: rejected, reason: refused, issues: [{ operation: 1, detail: byHandle }] }
    changeProposals: []
```

---

## Test: a handler reads computed fields of the states

`change.current` and `change.proposed` read as a script reads a committed state, with the computed fields of their schema,
so a rule can name a count.

### Case description

```yaml
gesBlock: case
id: handler-reads-computed-fields
requires:
  optional: [change-refusals]
sources:
  - name: handler-reads-computed-fields.ges
    program: main
handles:
  schemas: ["schema :Bag as { favorites: :List(:Text max 8) max 4 default [], favoriteCount: :Number computed by favorites[:count] }\nhandle @Bag of :Bag with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Bag]
  access: { Bag: writable }
  answers:
    - { handle: "@Bag:1", document: ":Schema(:Bag)\nfavorites: ['a']\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: append, type: Bag, entry: "@Bag:1", path: favorites, value: "'b'" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Bag, entry: "@Bag:1", path: favorites, value: "['a', 'b', 'c']" }]
      expectResult: true
```

### Source code under test

```ges
module main
on changeRequest(request) for @Bag {
  for change in request.changes {
    if change.current.favoriteCount is nothing { reject #noCurrentCount }
    if change.proposed.favoriteCount > 2 { refuse change at favorites with #favoritesFull }
  }
  accept
}
on Read(target as @Bag) { emit Out(count: target.favoriteCount) }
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
      args: [{ name: target, value: { type: ":Handle", value: "@Bag:1" } }]
    local:
      - { name: Out, args: [{ name: count, value: { type: ":Number.int64", value: "2" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: refused, issues: [{ operation: 0, detail: favoritesFull }] }
    changeProposals: []
```
