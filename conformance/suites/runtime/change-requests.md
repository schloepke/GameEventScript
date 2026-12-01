---
formatVersion: 1
suiteId: runtime.change-requests
title: Change requests to the owner host
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, change-requests]
---

# Change requests to the owner host

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify [change requests](../../../specs/HostRuntime.md#change-requests): the owner host routes a submitted
request, checks it in the specified order, commits it through a writable source or proposes it to the participant of a
read-only type, settles a pending request when the participant answers, when its timeout passes or when the host resets,
and answers each request once through its answer sink.

---

## Test: a writable source commits a request

The host processes the submitted request before the step message; the source holds the committed state, and the answer
carries the owner's transaction id.

### Case description

```yaml
gesBlock: case
id: writable-source-commits-request
sources:
  - name: writable-source-commits-request.ges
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
        transaction: 11
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }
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
      - { id: 1, author: 2, transaction: 11, status: applied }
    changeProposals: []
```

---

## Test: the route rejects types the host does not own or only reads

An internal store and an unknown type are `#notOwned`; a type a read-only resolver serves without a participant is
`#readOnly`. Each rejected request receives an owner transaction id.

### Case description

```yaml
gesBlock: case
id: route-rejects
sources:
  - name: route-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Unit, entry: "@Unit:1", field: hp, value: "10" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: removeAll, type: Other }]
      expectResult: true
    - submitChangeRequest:
        author: 3
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }]
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Read(target as @Target) { emit Out(strength: target.strength, own: @Unit[:bytes]) }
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
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
          - { name: own, value: { type: ":Number.int64", value: "0" } }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: notOwned }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: notOwned }
      - { id: 3, author: 3, transaction: 1, status: rejected, reason: readOnly }
```

---

## Test: validators decide before the operations replay

A rejecting validator's reason and detail reach the answer; a validator without a decision and one that fails both
leave the request `#undecided`. No rejected request changes the source.

### Case description

```yaml
gesBlock: case
id: validators-decide
sources:
  - name: validators-decide.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Peer of :Contact with id :Number integer between 0 and 65535\nhandle @Rival of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target, Peer, Rival]
  access: { Target: writable, Peer: writable, Rival: writable }
  validators:
    Target: { reject: refused, detail: tooFast }
    Peer: undecided
    Rival: fail
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations: [{ verb: set, type: Peer, entry: "@Peer:3", field: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations: [{ verb: set, type: Rival, entry: "@Rival:3", field: strength, value: "7" }]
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
      - { id: 1, author: 2, transaction: 5, status: rejected, reason: refused, detail: tooFast }
      - { id: 2, author: 2, transaction: 6, status: rejected, reason: undecided }
      - { id: 3, author: 2, transaction: 7, status: rejected, reason: undecided }
```

---

## Test: replayed operations follow the record rules

An accepting validator lets the operations replay: arithmetic on a non-number is `#typeMismatch`; operands are not cast,
so an unknown field, a value of the wrong kind and a value outside the field's rule are `#fieldRule`; an index beyond a
list is `#indexOutOfBounds`. The request that breaks no rule commits.

### Case description

```yaml
gesBlock: case
id: replay-follows-record-rules
sources:
  - name: replay-follows-record-rules.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  validators:
    Target: accept
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\ntags: ['a']\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: label, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "'strong'" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: power, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "300" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: tags, index: 3, value: "'c'" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: "8" }
          - { verb: append, type: Target, entry: "@Target:3", field: tags, value: "'b'" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength, tags: target.tags) }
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
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "8" } }
          - name: tags
            value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "b" }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: typeMismatch }
      - { id: 2, author: 2, transaction: 6, status: rejected, reason: fieldRule }
      - { id: 3, author: 2, transaction: 2, status: rejected, reason: fieldRule }
      - { id: 4, author: 2, transaction: 3, status: rejected, reason: fieldRule }
      - { id: 5, author: 2, transaction: 4, status: rejected, reason: indexOutOfBounds }
      - { id: 6, author: 2, transaction: 5, status: applied }
```

---

## Test: an accepting participant writes the proposal

A read-only type with a participant receives the proposal with each entry's current and proposed state and its changed
fields, none for an entry it creates whole. The participant writes and reports the accepted states, so the script reads them.

### Case description

```yaml
gesBlock: case
id: participant-accepts
sources:
  - name: participant-accepts.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: accept
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:4", missing: true }
stepActions:
  write:
    - submitChangeRequest:
        author: 4
        transaction: 9
        operations:
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "8" }
          - { verb: set, type: Target, entry: "@Target:4", value: ":Record('Contact', [label: 'Beta', strength: 5])" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target, fresh as @Target) { emit Out(strength: target.strength, fresh: fresh.label) }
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
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
        - { name: fresh, value: { type: ":Handle", value: "@Target:4" } }
    local:
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "50" } }
          - { name: fresh, value: { type: ":Text", value: "Beta" } }
    changeProposals:
      - id: 1
        author: 4
        transaction: 9
        entries:
          - entry: "@Target:3"
            current:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "Alpha" } }
                - { key: strength, value: { type: ":Number.int64", value: "42" } }
            proposed:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "Alpha" } }
                - { key: strength, value: { type: ":Number.int64", value: "50" } }
            fields: [strength]
          - entry: "@Target:4"
            current: { type: ":Nothing" }
            proposed:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "Beta" } }
                - { key: strength, value: { type: ":Number.int64", value: "5" } }
            fields: []
    changeAnswers:
      - { id: 1, author: 4, transaction: 9, status: applied }
```

---

## Test: a participant answers a pending request later

A participant without a decision leaves the request pending. A later accepting answer commits it once; an answer to an
unknown or already settled transaction id is refused.

### Case description

```yaml
gesBlock: case
id: participant-answers-later
sources:
  - name: participant-answers-later.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: later
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  propose:
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9" }]
      expectResult: true
  answer:
    - answerChangeRequest: { id: 7, decision: accept }
      expectResult: false
    - answerChangeRequest: { id: 1, decision: accept }
      expectResult: true
    - answerChangeRequest: { id: 1, decision: { reject: refused } }
      expectResult: false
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
  answer:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "9" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 3, status: applied }
    changeProposals: []
```

---

## Test: a participant that rejects or fails settles the request

A participant's rejection keeps its reason and detail; a participant that fails leaves the request `#undecided`.

### Case description

```yaml
gesBlock: case
id: participant-rejects-or-fails
sources:
  - name: participant-rejects-or-fails.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Peer of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target, Peer]
  access: { Target: readOnly, Peer: readOnly }
  participants:
    Target: { reject: noRight, detail: locked }
    Peer: fail
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Peer:3", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 1\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Peer, entry: "@Peer:3", field: strength, value: "9" }]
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
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: noRight, detail: locked }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: undecided }
```

---

## Test: a pending request times out unreachable

With a change request timeout, a request the participant leaves pending is settled `#unreachable` once the timeout
passes; an answer after that is refused.

### Case description

```yaml
gesBlock: case
id: pending-request-times-out
sources:
  - name: pending-request-times-out.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: later
  changeTimeoutMicroseconds: "1000"
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  propose:
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9" }]
      expectResult: true
  early:
    - advanceMicroseconds: "999"
  expire:
    - advanceMicroseconds: "1"
  answer:
    - answerChangeRequest: { id: 1, decision: accept }
      expectResult: false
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
| early | Read | completion | |
| expire | Read | completion | |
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
  early:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers: []
  expire:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 3, status: rejected, reason: unreachable }
  answer:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers: []
```

---

## Test: the pending limit rejects further proposals

With `maxPendingTransactions` at 1, a second request to a participant while the first is pending is rejected
`#pendingLimit`; after the first is answered, a further request is proposed again.

### Case description

```yaml
gesBlock: case
id: pending-limit-rejects
runtimeLimits:
  maxPendingTransactions: 1
sources:
  - name: pending-limit-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: later
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  propose:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9" }]
      expectResult: true
    - submitChangeRequest:
        author: 3
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "8" }]
      expectResult: true
  again:
    - answerChangeRequest: { id: 1, decision: { reject: refused } }
      expectResult: true
    - submitChangeRequest:
        author: 3
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "8" }]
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
| again | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  propose:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers:
      - { id: 2, author: 3, transaction: 1, status: rejected, reason: pendingLimit }
  again:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: refused }
```

---

## Test: a reset answers open requests unreachable

A request still pending at its participant when the host resets is settled `#unreachable`.

### Case description

```yaml
gesBlock: case
id: reset-answers-unreachable
sources:
  - name: reset-answers-unreachable.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: later
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  propose:
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9" }]
      expectResult: true
  reset:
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
| propose | Read | completion | |
| reset | Read | completion | |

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
  reset:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 3, status: rejected, reason: unreachable }
```

---

## Test: a full queue answers at once

A request counts toward the host's message queue. When the queue is full, a submitted request is rejected
`#ownerLimit` at once, without an owner transaction id, and changes nothing.

### Case description

```yaml
gesBlock: case
id: full-queue-answers-at-once
runtimeLimits:
  maxQueuedMessages: 1
sources:
  - name: full-queue-answers-at-once.ges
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "8" }]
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
| fill | Read | enqueue | |
| write | Unknown | completion | |
| again | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    changeAnswers: []
  write:
    accepted: false
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers:
      - { id: 0, author: 2, transaction: 1, status: rejected, reason: ownerLimit }
  again:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeAnswers: []
```

---

## Test: bases decide conflicts

On a writable source of a `conflicts keep` type, a [base](../../../specs/HostRuntime.md#change-bases) that matches the
owner's committed value applies, a hashed base included. A mismatched base is merged away when the replayed value equals
the committed one; otherwise, or when the replay fails, the request is rejected with `#conflict` and changes nothing. A
base `absent` mismatches an existing entry.

### Case description

```yaml
gesBlock: case
id: bases-decide-conflicts
sources:
  - name: bases-decide-conflicts.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\ntags: ['a', 'bc']\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'A long label'\nstrength: 1\ntags: []\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7", base: "bytes:2a" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9", base: "bytes:2a" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: "7", base: "bytes:2a" }
          - { verb: set, type: Target, entry: "@Target:3", field: tags, index: 2, value: "'x'", base: "bytes:223606" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: label, value: "'B'", base: absent }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: "8", base: "bytes:07" }
          - { verb: set, type: Target, entry: "@Target:3", field: tags, index: 4, value: "'q'", base: "bytes:00" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations: [{ verb: remove, type: Target, entry: "@Target:3", base: "hash:0000000000000000" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations: [{ verb: remove, type: Target, entry: "@Target:4", base: "hash:c78c9e1549f60040" }]
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength, tags: target.tags) }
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
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "7" } }
          - name: tags
            value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "x" }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: conflict }
      - { id: 3, author: 2, transaction: 3, status: applied }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: conflict }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: conflict }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: conflict }
      - { id: 7, author: 2, transaction: 7, status: applied }
```

---

## Test: a type without overwrite refuses requests without bases

On a type declared `without overwrite`, an overwrite request, a `RemoveAll` and a `set`, `remove first` or entry `remove`
without a base are rejected with `#overwriteForbidden`; `add` and `append` need no base. The type rejects conflicts, yet
the owner checks every base it receives.

### Case description

```yaml
gesBlock: case
id: without-overwrite-refuses-requests
sources:
  - name: without-overwrite-refuses-requests.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 without overwrite\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\ntags: ['a']\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        overwrite: true
        operations: [{ verb: add, type: Target, entry: "@Target:3", field: strength, value: "1" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: removeAll, type: Target }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "5" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: removeFirst, type: Target, entry: "@Target:3", field: tags }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations: [{ verb: remove, type: Target, entry: "@Target:3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "3" }
          - { verb: append, type: Target, entry: "@Target:3", field: tags, value: "'q'" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "6", base: "bytes:2a" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 8
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "5", base: "bytes:2d" }]
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength, tags: target.tags) }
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
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "5" } }
          - name: tags
            value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "q" }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: overwriteForbidden }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: overwriteForbidden }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: overwriteForbidden }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: overwriteForbidden }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: overwriteForbidden }
      - { id: 6, author: 2, transaction: 6, status: applied }
      - { id: 7, author: 2, transaction: 7, status: rejected, reason: conflict }
      - { id: 8, author: 2, transaction: 8, status: applied }
```
