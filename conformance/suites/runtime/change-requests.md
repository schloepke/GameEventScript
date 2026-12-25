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

> **Since: 0.7.0**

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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: "7" }
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: "3" }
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
        operations: [{ verb: set, type: Unit, entry: "@Unit:1", path: hp, value: "10" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: removeAll, type: Other }]
      expectResult: true
    - submitChangeRequest:
        author: 3
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "7" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations: [{ verb: set, type: Peer, entry: "@Peer:3", path: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations: [{ verb: set, type: Rival, entry: "@Rival:3", path: strength, value: "7" }]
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
        operations: [{ verb: add, type: Target, entry: "@Target:3", path: label, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "'strong'" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: power, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "300" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: "tags[3]", value: "'c'" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: "8" }
          - { verb: append, type: Target, entry: "@Target:3", path: tags, value: "'b'" }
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
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: typeMismatch, issues: [{ operation: 0, detail: typeMismatch }] }
      - { id: 2, author: 2, transaction: 6, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 3, author: 2, transaction: 2, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 4, author: 2, transaction: 3, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 5, author: 2, transaction: 4, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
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
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: "8" }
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Peer, entry: "@Peer:3", path: strength, value: "9" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
      expectResult: true
    - submitChangeRequest:
        author: 3
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "8" }]
      expectResult: true
  again:
    - answerChangeRequest: { id: 1, decision: { reject: refused } }
      expectResult: true
    - submitChangeRequest:
        author: 3
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "8" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "8" }]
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

## Test: a waiting repeat keeps its place in the queue

A repeat that waits for its pending first request keeps the place in the queue its submission took, so with
`MaxQueuedMessages` reached the next submission is rejected `#ownerLimit` at once.

### Case description

```yaml
gesBlock: case
id: waiting-repeat-fills-queue
runtimeLimits:
  maxQueuedMessages: 1
sources:
  - name: waiting-repeat-fills-queue.ges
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
        key: "'k'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
      expectResult: true
  repeat:
    - submitChangeRequest:
        author: 2
        transaction: 4
        key: "'k'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
      expectResult: true
  full:
    - submitChangeRequest:
        author: 2
        transaction: 5
        key: "'o'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "1" }]
      expectResult: true
  answer:
    - answerChangeRequest: { id: 1, decision: accept }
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
| propose | Unknown | completion | |
| repeat | Unknown | completion | |
| full | Unknown | completion | |
| answer | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  propose:
    accepted: false
    local: []
    changeAnswers: []
  repeat:
    accepted: false
    local: []
    changeAnswers: []
  full:
    accepted: false
    local: []
    changeAnswers:
      - { id: 0, author: 2, transaction: 5, status: rejected, reason: ownerLimit }
  answer:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "9" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 3, status: applied }
      - { id: 1, author: 2, transaction: 4, status: applied }
```

---

## Test: bases decide conflicts

On a writable source, a [base](../../../specs/HostRuntime.md#change-bases) that matches the owner's committed value
applies, a hashed base included. A mismatched base is merged away when the replayed value equals the committed one;
otherwise, or when the replay fails, the type's default `conflicts reject` rejects the request with `#conflict` and
changes nothing. A base `absent` mismatches an existing entry.

### Case description

```yaml
gesBlock: case
id: bases-decide-conflicts
sources:
  - name: bases-decide-conflicts.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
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
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "7", base: "bytes:2a" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9", base: "bytes:2a" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: "7", base: "bytes:2a" }
          - { verb: set, type: Target, entry: "@Target:3", path: "tags[2]", value: "'x'", base: "bytes:223606" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: label, value: "'B'", base: absent }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: "8", base: "bytes:07" }
          - { verb: set, type: Target, entry: "@Target:3", path: "tags[4]", value: "'q'", base: "bytes:00" }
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
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 3, author: 2, transaction: 3, status: applied }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: conflict, issues: [{ operation: 1, detail: conflict }] }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 7, author: 2, transaction: 7, status: applied }
```

---

## Test: a conflicts keep type parks conflicting requests

On a `conflicts keep` type the owner [parks](../../../specs/HostRuntime.md#parked-conflicts) a request whose conflicts
all fall on such types: nothing of it applies, its answer is `#conflict` with the number of conflicts, and each
conflicting path becomes one `@Conflict` entry keyed by the owner's transaction id and `Type:id/path`, with the printed
base, current and proposed values; a base that does not decode reads as `nothing`. A request whose replay fails parks
nothing. Scripts read the entries and only remove them.

### Case description

```yaml
gesBlock: case
id: keep-parks-conflicts
sources:
  - name: keep-parks-conflicts.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\ntags: ['a', 'bc']\n" }
stepActions:
  park:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9", base: "bytes:07" }]
      expectResult: true
    - submitChangeRequest:
        author: 5
        transaction: 2
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: label, value: "'B'", base: absent }
          - { verb: set, type: Target, entry: "@Target:3", path: "tags[2]", value: "'x'", base: "bytes:2378" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: "tags[4]", value: "'q'", base: "bytes:00" }]
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength, count: @Conflict[:count], keys: @Conflict[:keys]) }
on Show(c as @Conflict) {
  emit Conflict(author: c.author, transaction: c.transaction, entry: c.entry, path: c.path, base: c.base, current: c.current, proposed: c.proposed)
}
on Clear(c as @Conflict) {
  let t be transaction { remove c }
  emit Out(status: t.status, count: @Conflict[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| park | Read | completion | |
| show | Show | completion | |
| clear | Clear | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  park:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
          - { name: count, value: { type: ":Number.int64", value: "3" } }
          - name: keys
            value:
              type: ":List"
              items:
                - { type: ":Handle", value: "@Conflict:1/'Target:3/strength'" }
                - { type: ":Handle", value: "@Conflict:2/'Target:3/label'" }
                - { type: ":Handle", value: "@Conflict:2/'Target:3/tags[2]'" }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: conflict, conflicts: 1, issues: [{ operation: 0, detail: conflict }] }
      - { id: 2, author: 5, transaction: 2, status: rejected, reason: conflict, conflicts: 2, issues: [{ operation: 0, detail: conflict }, { operation: 1, detail: conflict }] }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
  show:
    input:
      args: [{ name: c, value: { type: ":Handle", value: "@Conflict:1/'Target:3/strength'" } }]
    local:
      - name: Conflict
        args:
          - { name: author, value: { type: ":Number.int64", value: "2" } }
          - { name: transaction, value: { type: ":Number.int64", value: "1" } }
          - { name: entry, value: { type: ":Text", value: "@Target:3" } }
          - { name: path, value: { type: ":Text", value: "strength" } }
          - { name: base, value: { type: ":Text", value: "7" } }
          - { name: current, value: { type: ":Text", value: "42" } }
          - { name: proposed, value: { type: ":Text", value: "9" } }
  clear:
    input:
      args: [{ name: c, value: { type: ":Handle", value: "@Conflict:2/'Target:3/tags[2]'" } }]
    local:
      - name: Out
        args:
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: count, value: { type: ":Number.int64", value: "2" } }
```

---

## Test: parking stops at the conflict limit and at a rejecting type

A type keeps at most its `max` of parked conflicts, those of earlier requests included; a request that would exceed it
is rejected with `#ownerLimit` and parks nothing. A request with conflicts on a `conflicts keep` and on a
`conflicts reject` type is rejected whole with `#conflict`. Removing every entry frees the limit again.

### Case description

```yaml
gesBlock: case
id: parking-limits
sources:
  - name: parking-limits.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep max 1\nhandle @Other of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target, Other]
  access: { Target: writable, Other: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Other:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  park:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9", base: "bytes:07" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "8", base: "bytes:07" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: label, value: "'B'", base: absent }
          - { verb: set, type: Other, entry: "@Other:3", path: strength, value: "8", base: "bytes:07" }
      expectResult: true
  again:
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "8", base: "bytes:07" }]
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength, count: @Conflict[:count]) }
on Clear(target as @Target) {
  transaction { remove @Conflict }
  emit Out(strength: target.strength, count: @Conflict[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| park | Read | completion | |
| clear | Clear | completion | |
| again | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  park:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
          - { name: count, value: { type: ":Number.int64", value: "1" } }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: conflict, conflicts: 1, issues: [{ operation: 0, detail: conflict }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: ownerLimit }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }, { operation: 1, detail: conflict }] }
  clear:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
          - { name: count, value: { type: ":Number.int64", value: "0" } }
  again:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
          - { name: count, value: { type: ":Number.int64", value: "1" } }
    changeAnswers:
      - { id: 5, author: 2, transaction: 4, status: rejected, reason: conflict, conflicts: 1, issues: [{ operation: 0, detail: conflict }] }
```

---

## Test: parked conflicts print and load back

The host owns `@Conflict` for its prints: after a reset empties the stores, loading the printed text restores every
parked entry with its fields. A loaded entry whose field has the wrong type is refused.

### Case description

```yaml
gesBlock: case
id: parked-conflicts-print-load
sources:
  - name: parked-conflicts-print-load.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  park:
    - submitChangeRequest:
        author: 4
        transaction: 6
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: label, value: "'It''s'", base: "bytes:00" }]
      expectResult: true
  reload:
    - printStores: { types: [Conflict] }
      expectResult: true
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
    - loadStores: { document: ":Store(@Conflict)\n1/'Target:3/x': [author: 'four']\n" }
      expectError: { phase: store, code: document.fieldType }
```

### Source code under test

```ges
module main
on Show(c as @Conflict) {
  emit Conflict(count: @Conflict[:count], author: c.author, transaction: c.transaction, path: c.path, current: c.current, proposed: c.proposed)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| park | Show | completion | |
| reload | Show | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  park:
    input:
      args: [{ name: c, value: { type: ":Handle", value: "@Conflict:1/'Target:3/label'" } }]
    local:
      - name: Conflict
        args:
          - { name: count, value: { type: ":Number.int64", value: "1" } }
          - { name: author, value: { type: ":Number.int64", value: "4" } }
          - { name: transaction, value: { type: ":Number.int64", value: "6" } }
          - { name: path, value: { type: ":Text", value: "label" } }
          - { name: current, value: { type: ":Text", value: "\"Alpha\"" } }
          - { name: proposed, value: { type: ":Text", value: "\"It's\"" } }
  reload:
    input:
      args: [{ name: c, value: { type: ":Handle", value: "@Conflict:1/'Target:3/label'" } }]
    local:
      - name: Conflict
        args:
          - { name: count, value: { type: ":Number.int64", value: "1" } }
          - { name: author, value: { type: ":Number.int64", value: "4" } }
          - { name: transaction, value: { type: ":Number.int64", value: "6" } }
          - { name: path, value: { type: ":Text", value: "label" } }
          - { name: current, value: { type: ":Text", value: "\"Alpha\"" } }
          - { name: proposed, value: { type: ":Text", value: "\"It's\"" } }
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
        operations: [{ verb: add, type: Target, entry: "@Target:3", path: strength, value: "1" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: removeAll, type: Target }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "5" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: removeFirst, type: Target, entry: "@Target:3", path: tags }]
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
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: "3" }
          - { verb: append, type: Target, entry: "@Target:3", path: tags, value: "'q'" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "6", base: "bytes:2a" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 8
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "5", base: "bytes:2d" }]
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
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }] }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }] }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }] }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }] }
      - { id: 6, author: 2, transaction: 6, status: applied }
      - { id: 7, author: 2, transaction: 7, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 8, author: 2, transaction: 8, status: applied }
```

---

## Test: a keyed request is applied once per party and key

A request with an idempotency key the same party already used is answered at once with the kept result and does not run
again; another party, the same key spelled as a Number, or no key starts a fresh request.

### Case description

```yaml
gesBlock: case
id: keyed-request-applied-once
sources:
  - name: keyed-request-applied-once.ges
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
        key: "'order-1'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 12
        key: "'order-1'"
        operations: [{ verb: add, type: Target, entry: "@Target:3", path: strength, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 3
        transaction: 1
        key: "'order-1'"
        operations: [{ verb: add, type: Target, entry: "@Target:3", path: strength, value: "1" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 13
        key: "1"
        operations: [{ verb: add, type: Target, entry: "@Target:3", path: strength, value: "10" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 14
        key: "1.0"
        operations: [{ verb: add, type: Target, entry: "@Target:3", path: strength, value: "10" }]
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
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "18" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 11, status: applied }
      - { id: 1, author: 2, transaction: 12, status: applied }
      - { id: 2, author: 3, transaction: 1, status: applied }
      - { id: 3, author: 2, transaction: 13, status: applied }
      - { id: 3, author: 2, transaction: 14, status: applied }
    changeProposals: []
```

---

## Test: a repeat of a pending keyed request is answered when it settles

While a participant holds a keyed request, a repeat with the same key is not proposed again; both are answered when the
first settles. A transient result such as `#unreachable` leaves the key free, so a later repeat is proposed anew.

### Case description

```yaml
gesBlock: case
id: keyed-request-pending-repeat
sources:
  - name: keyed-request-pending-repeat.ges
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
        key: "'k'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        key: "'k'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "9" }]
      expectResult: true
  answer:
    - answerChangeRequest: { id: 1, decision: accept }
      expectResult: true
  again:
    - submitChangeRequest:
        author: 2
        transaction: 5
        key: "'t'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "1" }]
      expectResult: true
  expire:
    - advanceMicroseconds: "1000"
  retry:
    - submitChangeRequest:
        author: 2
        transaction: 6
        key: "'t'"
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: strength, value: "1" }]
      expectResult: true
  settle:
    - answerChangeRequest: { id: 3, decision: accept }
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
| again | Read | completion | |
| expire | Read | completion | |
| retry | Read | completion | |
| settle | Read | completion | |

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
      - { id: 1, author: 2, transaction: 4, status: applied }
  again:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "9" } }] }
    changeAnswers: []
  expire:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "9" } }] }
    changeAnswers:
      - { id: 2, author: 2, transaction: 5, status: rejected, reason: unreachable }
  retry:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "9" } }] }
    changeAnswers: []
  settle:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "1" } }] }
    changeAnswers:
      - { id: 3, author: 2, transaction: 6, status: applied }
```

---

## Test: the host names the operations a rejection concerns

A rejection by the owner's checks carries [issues](../../../specs/HostRuntime.md#answer-issues), each the position of an
operation in the request and the reason's tag: `#overwriteForbidden` names every operation without a base, `#conflict`
every conflicting operation but none that merged away, a replay that fails the failing operation, and a state that
breaks its type's rules the first operation on that entry. A conflict found before a failing replay replaces its issue.
The owner's `@Transaction` entry lists them with the entry and path of each operation.

### Case description

```yaml
gesBlock: case
id: host-made-issues
sources:
  - name: host-made-issues.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 without overwrite\nhandle @Peer of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target, Peer]
  access: { Target: writable, Peer: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\ntags: ['a']\n" }
    - { handle: "@Peer:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\ntags: ['a']\n" }
    - { handle: "@Peer:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 5\ntags: []\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: "5" }
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: "1" }
          - { verb: set, type: Target, entry: "@Target:3", path: label, value: "'B'", base: absent }
          - { verb: remove, type: Target, entry: "@Target:3" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Peer, entry: "@Peer:3", path: strength, value: "7", base: "bytes:00" }
          - { verb: set, type: Peer, entry: "@Peer:3", path: label, value: "'Q'", base: absent }
          - { verb: add, type: Peer, entry: "@Peer:3", path: strength, value: "1" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Peer, entry: "@Peer:3", path: strength, value: "42", base: "bytes:00" }
          - { verb: set, type: Peer, entry: "@Peer:3", path: label, value: "'Z'", base: "bytes:00" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Peer, entry: "@Peer:3", path: strength, value: "9" }
          - { verb: add, type: Peer, entry: "@Peer:4", path: strength, value: "1" }
          - { verb: set, type: Peer, entry: "@Peer:4", path: strength, value: "300" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Peer, entry: "@Peer:3", path: strength, value: "9" }
          - { verb: add, type: Peer, entry: "@Peer:3", path: label, value: "3" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Peer, entry: "@Peer:3", path: strength, value: "9", base: "bytes:00" }
          - { verb: add, type: Peer, entry: "@Peer:3", path: label, value: "3" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Peer) { emit Out(strength: target.strength, label: target.label) }
on Check(t) { emit Issues(reason: t.reason, issues: t.issues) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |
| overwrite | Check | completion | |
| rule | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Peer:3" } }]
    local:
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
          - { name: label, value: { type: ":Text", value: "Alpha" } }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }, { operation: 3, detail: overwriteForbidden }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }, { operation: 1, detail: conflict }] }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: conflict, issues: [{ operation: 1, detail: conflict }] }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: fieldRule, issues: [{ operation: 1, detail: fieldRule }] }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: typeMismatch, issues: [{ operation: 1, detail: typeMismatch }] }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
  overwrite:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Issues
        args:
          - { name: reason, value: { type: ":Tag", value: "overwriteForbidden" } }
          - name: issues
            value:
              type: ":List"
              items:
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Tag", value: "overwriteForbidden" } }, { key: entry, value: { type: ":Handle", value: "@Target:3" } }, { key: path, value: { type: ":Text", value: "strength" } }] }
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Tag", value: "overwriteForbidden" } }, { key: entry, value: { type: ":Handle", value: "@Target:3" } }, { key: path, value: { type: ":Text", value: "" } }] }
  rule:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:4" } }]
    local:
      - name: Issues
        args:
          - { name: reason, value: { type: ":Tag", value: "fieldRule" } }
          - name: issues
            value:
              type: ":List"
              items:
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Tag", value: "fieldRule" } }, { key: entry, value: { type: ":Handle", value: "@Peer:4" } }, { key: path, value: { type: ":Text", value: "strength" } }] }
```

---

## Test: native deciders reject with issues

A validator, a participant that decides at once and a later answer reject with issues of their own, with or without a
detail tag; the answer carries them in operation order and the owner's `@Transaction` entry lists them. A validator
whose issue names an operation the request does not have decides nothing: the request is `#undecided` without issues.

### Case description

```yaml
gesBlock: case
id: native-decider-issues
sources:
  - name: native-decider-issues.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Peer of :Contact with id :Number integer between 0 and 65535\nhandle @Rival of :Contact with id :Number integer between 0 and 65535\nhandle @Mate of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Rival, Mate]
  sources: [Target, Peer]
  access: { Target: writable, Peer: writable, Rival: readOnly, Mate: readOnly }
  validators:
    Target: { reject: refused, detail: invalid, issues: [{ operation: 0, detail: nameEmpty }, { operation: 2 }] }
    Peer: { reject: refused, issues: [{ operation: 1, detail: late }] }
  participants:
    Rival: later
    Mate: { reject: noRight, detail: locked, issues: [{ operation: 1, detail: frozen }] }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Peer:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Rival:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Mate:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: label, value: "''" }
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: "1" }
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: "60" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Peer, entry: "@Peer:3", path: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Mate, entry: "@Mate:3", path: strength, value: "7" }
          - { verb: set, type: Mate, entry: "@Mate:3", path: label, value: "'Q'" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Rival, entry: "@Rival:3", path: strength, value: "99" }
          - { verb: set, type: Rival, entry: "@Rival:3", path: label, value: "'Q'" }
      expectResult: true
  answer:
    - answerChangeRequest: { id: 4, decision: { reject: refused, issues: [{ operation: 0, detail: tooStrong }, { operation: 1 }] } }
      expectResult: true
```

### Source code under test

```ges
module main
on Check(t) { emit Issues(reason: t.reason, detail: t.detail, issues: t.issues) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Check | completion | |
| answer | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Issues
        args:
          - { name: reason, value: { type: ":Tag", value: "refused" } }
          - { name: detail, value: { type: ":Tag", value: "invalid" } }
          - name: issues
            value:
              type: ":List"
              items:
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Tag", value: "nameEmpty" } }, { key: entry, value: { type: ":Handle", value: "@Target:3" } }, { key: path, value: { type: ":Text", value: "label" } }] }
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Nothing" } }, { key: entry, value: { type: ":Handle", value: "@Target:3" } }, { key: path, value: { type: ":Text", value: "strength" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: refused, detail: invalid, issues: [{ operation: 0, detail: nameEmpty }, { operation: 2 }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: undecided }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: noRight, detail: locked, issues: [{ operation: 1, detail: frozen }] }
    changeProposals:
      - id: 3
        author: 2
        transaction: 3
        entries:
          - entry: "@Mate:3"
            current: { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "Alpha" } }, { key: strength, value: { type: ":Number.int64", value: "42" } }] }
            proposed: { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "Q" } }, { key: strength, value: { type: ":Number.int64", value: "7" } }] }
            fields: [strength, label]
      - id: 4
        author: 2
        transaction: 4
        entries:
          - entry: "@Rival:3"
            current: { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "Alpha" } }, { key: strength, value: { type: ":Number.int64", value: "42" } }] }
            proposed: { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "Q" } }, { key: strength, value: { type: ":Number.int64", value: "99" } }] }
            fields: [strength, label]
  answer:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:4" } }]
    local:
      - name: Issues
        args:
          - { name: reason, value: { type: ":Tag", value: "refused" } }
          - { name: detail, value: { type: ":Nothing" } }
          - name: issues
            value:
              type: ":List"
              items:
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Tag", value: "tooStrong" } }, { key: entry, value: { type: ":Handle", value: "@Rival:3" } }, { key: path, value: { type: ":Text", value: "strength" } }] }
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Nothing" } }, { key: entry, value: { type: ":Handle", value: "@Rival:3" } }, { key: path, value: { type: ":Text", value: "label" } }] }
    changeAnswers:
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: refused, issues: [{ operation: 0, detail: tooStrong }, { operation: 1 }] }
```

---

## Test: native deciders name issues at places

A validator and a participant name their issues by entry and place and map them through the request's `IssuesAt`, by the
rule the host applies to a handler's `refuse`: an issue concerns the operations whose paths contain its place or lie inside
it. A place on an entry no operation is on makes the validator throw, so the request is `#undecided`.

### Case description

```yaml
gesBlock: case
id: native-place-issues
sources:
  - name: native-place-issues.ges
    program: main
handles:
  schemas: ["schema :Card as { displayName: :Text max 16 optional, bio: :Text max 16 optional }\nschema :Profile as { card: :Card optional, favorites: :List(:Text max 8) max 4 default [], level: :Number integer between 0 and 100 default 0 }\nhandle @Profile of :Profile with id :Number integer between 0 and 999\nhandle @Mate of :Profile with id :Number integer between 0 and 999\n"]
  resolvers: [Mate]
  sources: [Profile]
  access: { Profile: writable, Mate: readOnly }
  validators:
    Profile: { reject: refused, issues: [{ entry: "@Profile:1", path: card.displayName, detail: displayNameEmpty }, { entry: "@Profile:1", path: favorites, detail: favoritesFull }] }
  participants:
    Mate: { reject: refused, detail: invalid, issues: [{ entry: "@Mate:1", path: card, detail: cardBad }] }
  answers:
    - { handle: "@Profile:1", document: ":Schema(:Profile)\nfavorites: []\nlevel: 1\n" }
    - { handle: "@Profile:2", document: ":Schema(:Profile)\nfavorites: []\nlevel: 1\n" }
    - { handle: "@Mate:1", document: ":Schema(:Profile)\nfavorites: []\nlevel: 1\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Profile, entry: "@Profile:1", path: favorites, value: "['a']" }
          - { verb: set, type: Profile, entry: "@Profile:1", path: card, value: ":Record('Card', [displayName: ''])" }
          - { verb: set, type: Profile, entry: "@Profile:1", path: level, value: "3" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Profile, entry: "@Profile:2", path: level, value: "3" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Mate, entry: "@Mate:1", path: card.bio, value: "'x'" }
          - { verb: set, type: Mate, entry: "@Mate:1", path: level, value: "4" }
          - { verb: set, type: Mate, entry: "@Mate:1", path: card.displayName, value: "'y'" }
      expectResult: true
```

### Source code under test

```ges
module main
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
      - { name: Out, args: [{ name: level, value: { type: ":Number.int64", value: "1" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: refused, issues: [{ operation: 0, detail: favoritesFull }, { operation: 1, detail: displayNameEmpty }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: undecided }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: refused, detail: invalid, issues: [{ operation: 0, detail: cardBad }, { operation: 2, detail: cardBad }] }
    changeProposals:
      - id: 3
        author: 2
        transaction: 3
        entries:
          - entry: "@Mate:1"
            current: { type: ":Profile", entries: [{ key: favorites, value: { type: ":List", items: [] } }, { key: level, value: { type: ":Number.int64", value: "1" } }] }
            proposed: { type: ":Profile", entries: [{ key: card, value: { type: ":Card", entries: [{ key: bio, value: { type: ":Text", value: "x" } }, { key: displayName, value: { type: ":Text", value: "y" } }] } }, { key: favorites, value: { type: ":List", items: [] } }, { key: level, value: { type: ":Number.int64", value: "4" } }] }
            fields: [card.bio, level, card.displayName]
```

---

## Test: a source that fails rejects a request and the frame goes on

A native source that throws an ordinary error, gives an invalid answer or does not list its entries rejects the request
with `#sourceFailed` and changes nothing, also the entries it gave before. The key stays free, so a repeat runs, and the
requests and messages behind it are processed in the same frame. The failure is no `#conflict` when a base mismatched before
it. A script that reads such an entry fails as before.

### Case description

```yaml
gesBlock: case
id: source-fails-in-change-request
sources:
  - name: source-fails-in-change-request.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:1", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:2", fail: true }
    - { handle: "@Target:2", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 7\n" }
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Gamma'\nstrength: 101\n" }
    - { handle: "@Target:4", fail: true }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        key: "'k'"
        operations:
          - { verb: add, type: Target, entry: "@Target:1", path: strength, value: "1" }
          - { verb: add, type: Target, entry: "@Target:2", path: strength, value: "1" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        key: "'k'"
        operations:
          - { verb: add, type: Target, entry: "@Target:1", path: strength, value: "1" }
          - { verb: add, type: Target, entry: "@Target:2", path: strength, value: "1" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: add, type: Target, entry: "@Target:3", path: strength, value: "1" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: removeAll, type: Target }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Target, entry: "@Target:1", path: strength, value: "3", base: "bytes:2a" }
          - { verb: set, type: Target, entry: "@Target:4", path: strength, value: "3" }
      expectResult: true
  after:
    - printStores: {}
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Target) {
  emit Out(strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |
| after | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:1" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "43" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: sourceFailed }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: sourceFailed }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: sourceFailed }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: sourceFailed }
  after:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }]
    local: []
    changeAnswers: []
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Target:4"
        programName: "main"
        handlerName: "Read(target)"
```
