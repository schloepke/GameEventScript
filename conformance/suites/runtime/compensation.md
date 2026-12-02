---
formatVersion: 1
suiteId: runtime.compensation
title: Compensation of applied change requests
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, change-requests, compensation]
---

# Compensation of applied change requests

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify how an owner host [compensates](../../../specs/HostRuntime.md#compensation) a change request it
applied: within the compensation window it undoes each entry the request wrote as a new transaction, by the inverse of
exact Int64 `add` and `subtract` operations or else by the before-image when the entry is still as the request left it,
and answers once; a repeat receives the first answer. An entry that moved is a conflict while the others are still
compensated; a request outside the window or unknown is `#expired`, a rejected one `#notFound` and one a participant
applied `#notCompensable`. A reset answers queued compensations `#unreachable`.

---

## Test: a compensation restores before-images and inverts additions

The owner undoes an applied request as one new transaction: the `add` by its inverse, the `set` and the removal by the
entries' before-images. A repeat of the compensation receives the first answer and changes nothing.

### Case description

```yaml
gesBlock: case
id: compensation-restores-request
sources:
  - name: compensation-restores-request.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 5\n" }
    - { handle: "@Target:5", document: ":Schema(:Contact)\nlabel: 'Gamma'\nstrength: 9\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 11
        operations:
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }
          - { verb: set, type: Target, entry: "@Target:4", field: label, value: "'Delta'" }
          - { verb: remove, type: Target, entry: "@Target:5" }
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 11, type: Target }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 11, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target, peer as @Target) { emit Out(strength: target.strength, label: peer.label) }
on ReadAll(target as @Target, peer as @Target, gone as @Target) {
  emit Out(strength: target.strength, label: peer.label)
  emit Back(label: gone.label)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | ReadAll | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "45" } }, { name: label, value: { type: ":Text", value: "Delta" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 11, status: applied }
    compensations: []
  undo:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }, { name: gone, value: { type: ":Handle", value: "@Target:5" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }, { name: label, value: { type: ":Text", value: "Beta" } }] }
      - { name: Back, args: [{ name: label, value: { type: ":Text", value: "Gamma" } }] }
    changeAnswers: []
    compensations:
      - { event: answered, author: 2, transaction: 11 }
      - { event: answered, author: 2, transaction: 11 }
```

---

## Test: an inverse applies over later changes, a moved before-image conflicts

The inverse of an `add` subtracts the amount from the entry's current value, so a later change survives. A `set` whose
entry moved since the request is a conflict: the compensation answers `#conflict`, and the other entries are still
compensated.

### Case description

```yaml
gesBlock: case
id: compensation-conflict-keeps-rest
sources:
  - name: compensation-conflict-keeps-rest.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 5\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 11
        operations:
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }
          - { verb: set, type: Target, entry: "@Target:4", field: strength, value: "8" }
      expectResult: true
  undo:
    - reportChanges:
        - { handle: "@Target:3", kind: changed, record: ":Record('Contact', [label: 'Alpha', strength: 50])" }
        - { handle: "@Target:4", kind: changed, record: ":Record('Contact', [label: 'Beta', strength: 9])" }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 11, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target, peer as @Target) { emit Out(target: target.strength, peer: peer.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: target, value: { type: ":Number.int64", value: "45" } }, { name: peer, value: { type: ":Number.int64", value: "8" } }] }
    compensations: []
  undo:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: target, value: { type: ":Number.int64", value: "47" } }, { name: peer, value: { type: ":Number.int64", value: "9" } }] }
    compensations:
      - { event: answered, author: 2, transaction: 11, reason: conflict }
```

---

## Test: an inverse that breaks a field rule conflicts, the rest is restored

The inverse of an `add 3` on a strength of 1 would leave -2, outside `between 0 and 100`; that entry is a conflict and
keeps its value, while the other entry still gets its before-image back.

### Case description

```yaml
gesBlock: case
id: compensation-invalid-inverse-keeps-rest
sources:
  - name: compensation-invalid-inverse-keeps-rest.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 1\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 5\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 11
        operations:
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }
          - { verb: set, type: Target, entry: "@Target:4", field: strength, value: "8" }
      expectResult: true
  undo:
    - reportChanges:
        - { handle: "@Target:3", kind: changed, record: ":Record('Contact', [label: 'Alpha', strength: 1])" }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 11, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target, peer as @Target) { emit Out(target: target.strength, peer: peer.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: target, value: { type: ":Number.int64", value: "4" } }, { name: peer, value: { type: ":Number.int64", value: "8" } }] }
    compensations: []
  undo:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: target, value: { type: ":Number.int64", value: "1" } }, { name: peer, value: { type: ":Number.int64", value: "5" } }] }
    compensations:
      - { event: answered, author: 2, transaction: 11, reason: conflict }
```

---

## Test: unknown, rejected and expired requests are not compensated

A rejected request answers `#notFound`; an unknown request and an applied one whose window has passed answer
`#expired`, and the entry keeps the applied state.

### Case description

```yaml
gesBlock: case
id: compensation-not-found-and-expired
sources:
  - name: compensation-not-found-and-expired.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Unit, entry: "@Unit:1", field: hp, value: "10" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }]
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 1, type: Unit }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 99, type: Target }
      expectResult: true
  late:
    - advanceMicroseconds: "1000"
    - compensateChangeRequest: { author: 2, transaction: 2, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| late | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "7" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: notOwned }
      - { id: 2, author: 2, transaction: 2, status: applied }
    compensations:
      - { event: answered, author: 2, transaction: 1, reason: notFound }
      - { event: answered, author: 2, transaction: 99, reason: expired }
  late:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "7" } }] }
    compensations:
      - { event: answered, author: 2, transaction: 2, reason: expired }
```

---

## Test: without a window the owner keeps no before-images

With the default compensation window of zero the owner keeps nothing, so every compensation answers `#expired`.

### Case description

```yaml
gesBlock: case
id: compensation-without-window
sources:
  - name: compensation-without-window.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "1" }]
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 1, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "43" } }] }
    compensations:
      - { event: answered, author: 2, transaction: 1, reason: expired }
```

---

## Test: a request a participant applied is not compensable

The participant of a read-only type writes an accepted request itself, so the owner holds no before-image of it and
answers `#notCompensable`.

### Case description

```yaml
gesBlock: case
id: compensation-participant-not-compensable
sources:
  - name: compensation-participant-not-compensable.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: accept
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 4
        transaction: 9
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "8" }]
      expectResult: true
    - compensateChangeRequest: { author: 4, transaction: 9, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "50" } }] }
    changeAnswers:
      - { id: 1, author: 4, transaction: 9, status: applied }
    compensations:
      - { event: answered, author: 4, transaction: 9, reason: notCompensable }
```

---

## Test: a reset answers a queued compensation unreachable

A reset forgets the before-images and answers a compensation still queued with `#unreachable`.

### Case description

```yaml
gesBlock: case
id: compensation-reset-unreachable
sources:
  - name: compensation-reset-unreachable.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "1" }]
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 1, type: Target }
      expectResult: true
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "43" } }] }
    compensations: []
  undo:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "43" } }] }
    compensations:
      - { event: answered, author: 2, transaction: 1, reason: unreachable }
```

---

## Test: a request beyond the image bound keeps no before-images

A request that writes more entries than `maxCompensationImages` keeps none of their before-images, so its compensation
answers `#expired` and changes nothing.

### Case description

```yaml
gesBlock: case
id: compensation-oversized-expired
sources:
  - name: compensation-oversized-expired.ges
    program: main
runtimeLimits:
  maxCompensationImages: 1
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 5\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }
          - { verb: set, type: Target, entry: "@Target:4", field: strength, value: "8" }
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 1, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target, peer as @Target) { emit Out(strength: target.strength, other: peer.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "7" } }, { name: other, value: { type: ":Number.int64", value: "8" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
    compensations: []
  undo:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "7" } }, { name: other, value: { type: ":Number.int64", value: "8" } }] }
    changeAnswers: []
    compensations:
      - { event: answered, author: 2, transaction: 1, reason: expired }
```

---

## Test: a nonpositive image bound keeps every before-image

A `maxCompensationImages` of 0 disables the bound, so a request keeps the before-images of every entry it writes and its
compensation restores them.

### Case description

```yaml
gesBlock: case
id: compensation-unbounded-images
sources:
  - name: compensation-unbounded-images.ges
    program: main
runtimeLimits:
  maxCompensationImages: 0
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 5\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }
          - { verb: set, type: Target, entry: "@Target:4", field: strength, value: "8" }
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 1, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target, peer as @Target) { emit Out(strength: target.strength, other: peer.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "7" } }, { name: other, value: { type: ":Number.int64", value: "8" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
    compensations: []
  undo:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }, { name: other, value: { type: ":Number.int64", value: "5" } }] }
    changeAnswers: []
    compensations:
      - { event: answered, author: 2, transaction: 1 }
```

---

## Test: a keyed repeat shares the first request's compensation

A repeat of a keyed request names its own transaction id but is the first request: compensating either compensates the
first request once, and the other receives the same answer.

### Case description

```yaml
gesBlock: case
id: compensation-keyed-repeat
sources:
  - name: compensation-keyed-repeat.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 11
        key: "'order-1'"
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 12
        key: "'order-1'"
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }]
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 12, type: Target }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 11, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "45" } }] }
    compensations: []
  undo:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    compensations:
      - { event: answered, author: 2, transaction: 12 }
      - { event: answered, author: 2, transaction: 11 }
```

---

## Test: the window of a participant's request starts at its decision

A participant that decides later applies the request itself: a compensation while it is pending, and one after a
decision that came later than the window after the proposal, both answer `#notCompensable`, since the window starts at
the decision.

### Case description

```yaml
gesBlock: case
id: compensation-participant-decides-late
sources:
  - name: compensation-participant-decides-late.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: later
  compensationWindowMicroseconds: "1000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  propose:
    - submitChangeRequest:
        author: 4
        transaction: 9
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9" }]
      expectResult: true
    - compensateChangeRequest: { author: 4, transaction: 9, type: Target }
      expectResult: true
  answer:
    - advanceMicroseconds: "5000"
    - answerChangeRequest: { id: 1, decision: accept }
      expectResult: true
    - compensateChangeRequest: { author: 4, transaction: 9, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| propose | Read | completion | |
| answer | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  propose:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers: []
    compensations:
      - { event: answered, author: 4, transaction: 9, reason: notCompensable }
  answer:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "9" } }] }
    changeAnswers:
      - { id: 1, author: 4, transaction: 9, status: applied }
    compensations:
      - { event: answered, author: 4, transaction: 9, reason: notCompensable }
```

---

## Test: a repeated compensation keeps the answer given while a participant decided

A compensation while the participant still decides answers `#notCompensable`. When the participant then rejects the
request, a repeated compensation reports that first answer rather than the rejection's `#notFound`.

### Case description

```yaml
gesBlock: case
id: compensation-participant-repeat-keeps-first-answer
sources:
  - name: compensation-participant-repeat-keeps-first-answer.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: later
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  propose:
    - submitChangeRequest:
        author: 4
        transaction: 9
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9" }]
      expectResult: true
    - compensateChangeRequest: { author: 4, transaction: 9, type: Target }
      expectResult: true
  answer:
    - answerChangeRequest: { id: 1, decision: { reject: refused } }
      expectResult: true
    - compensateChangeRequest: { author: 4, transaction: 9, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| propose | Read | completion | |
| answer | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  propose:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers: []
    compensations:
      - { event: answered, author: 4, transaction: 9, reason: notCompensable }
  answer:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers:
      - { id: 1, author: 4, transaction: 9, status: rejected, reason: refused }
    compensations:
      - { event: answered, author: 4, transaction: 9, reason: notCompensable }
```

---

## Test: keyed repeats take images of the bound

Each keyed repeat that shares the first request's compensation takes one image of `maxCompensationImages`, and a repeat
of the same transaction id takes none again. A repeat beyond the bound shares nothing, so its compensation answers
`#expired` while the others still compensate the first request.

### Case description

```yaml
gesBlock: case
id: compensation-keyed-repeat-bound
sources:
  - name: compensation-keyed-repeat-bound.ges
    program: main
runtimeLimits:
  maxCompensationImages: 2
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 11
        key: "'order-1'"
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 12
        key: "'order-1'"
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 12
        key: "'order-1'"
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 13
        key: "'order-1'"
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }]
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 13, type: Target }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 12, type: Target }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 11, type: Target }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "45" } }] }
    compensations: []
  undo:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    compensations:
      - { event: answered, author: 2, transaction: 13, reason: expired }
      - { event: answered, author: 2, transaction: 12 }
      - { event: answered, author: 2, transaction: 11 }
```
