---
formatVersion: 1
suiteId: runtime.change-checks
title: The public change check
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, change-requests]
---

# The public change check

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the [change check](../../../specs/HostRuntime.md#change-checks), the owner's checks of a change
request as one public function. Each case checks requests with it against the types the host owns and submits the same
requests to the host: a request the check accepts reaches the host's participant with the same entries, and a request
the check rejects is answered with the same reason. The check runs at once and changes nothing; the host decides the
submitted requests at its next pump.

---

## Test: the check proposes and rejects as the owner host decides

A read-only type's participant refuses every proposal, so the host commits nothing and every request meets the same
state. A matching base passes with the entry's current and proposed state; a mismatched base conflicts unless the
replay leaves the committed value, which merges it away and changes nothing; a base `absent` conflicts with an existing
entry; a value outside the field's rule breaks the record rules; a type the host does not own is `#notOwned`.

### Case description

```yaml
gesBlock: case
id: check-agrees-with-host
sources:
  - name: check-agrees-with-host.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Other of :Contact with id :Number integer between 0 and 9\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  participants:
    Target: { reject: refused }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\ntags: ['a', 'bc']\n" }
stepActions:
  write:
    - checkChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7", base: "bytes:2a" }]
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9", base: "bytes:07" }]
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "42", base: "bytes:07" }]
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: label, value: "'B'", base: absent }]
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 5
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "300" }]
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 6
        operations: [{ verb: set, type: Other, entry: "@Other:1", field: strength, value: "1" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7", base: "bytes:2a" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "9", base: "bytes:07" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "42", base: "bytes:07" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: label, value: "'B'", base: absent }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "300" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations: [{ verb: set, type: Other, entry: "@Other:1", field: strength, value: "1" }]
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
    changeChecks:
      - status: accepted
        entries:
          - entry: "@Target:3"
            current:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "Alpha" } }
                - { key: strength, value: { type: ":Number.int64", value: "42" } }
                - { key: tags, value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "bc" }] } }
            proposed:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "Alpha" } }
                - { key: strength, value: { type: ":Number.int64", value: "7" } }
                - { key: tags, value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "bc" }] } }
            fields: [strength]
      - { status: rejected, reason: conflict, entries: [], issues: [{ operation: 0, detail: conflict }] }
      - { status: accepted, entries: [] }
      - { status: rejected, reason: conflict, entries: [], issues: [{ operation: 0, detail: conflict }] }
      - { status: rejected, reason: fieldRule, entries: [], issues: [{ operation: 0, detail: fieldRule }] }
      - { status: rejected, reason: notOwned, entries: [] }
    changeProposals:
      - id: 1
        author: 2
        transaction: 1
        entries:
          - entry: "@Target:3"
            current:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "Alpha" } }
                - { key: strength, value: { type: ":Number.int64", value: "42" } }
                - { key: tags, value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "bc" }] } }
            proposed:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "Alpha" } }
                - { key: strength, value: { type: ":Number.int64", value: "7" } }
                - { key: tags, value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "bc" }] } }
            fields: [strength]
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: refused }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 3, author: 2, transaction: 3, status: applied }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: notOwned }
```

---

## Test: the check applies the overwrite rule and creates missing entries

On a writable source of a type declared `without overwrite`, a `set` without a base is `#overwriteForbidden` for the
check as for the host. A base `absent` matches a missing entry, so the check proposes to create it with the field set and
the others at their defaults; the host commits the same state. A request that changes two native sources is
`#severalSources`. The check leaves the source unchanged: the script reads the entry the host created.

### Case description

```yaml
gesBlock: case
id: check-overwrite-and-create
sources:
  - name: check-overwrite-and-create.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16 default 'none', strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 without overwrite\nhandle @Other of :Contact with id :Number integer between 0 and 9\n"]
  resolvers: []
  sources: [Target, Other]
  access: { Target: writable, Other: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:5", missing: true }
    - { handle: "@Other:1", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 1\n" }
stepActions:
  write:
    - checkChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }]
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:5", field: strength, value: "9", base: absent }]
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "1" }
          - { verb: add, type: Other, entry: "@Other:1", field: strength, value: "1" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations: [{ verb: set, type: Target, entry: "@Target:3", field: strength, value: "7" }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations: [{ verb: set, type: Target, entry: "@Target:5", field: strength, value: "9", base: absent }]
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "1" }
          - { verb: add, type: Other, entry: "@Other:1", field: strength, value: "1" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(created as @Target) { emit Out(label: created.label, strength: created.strength) }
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
      args: [{ name: created, value: { type: ":Handle", value: "@Target:5" } }]
    local:
      - name: Out
        args:
          - { name: label, value: { type: ":Text", value: "none" } }
          - { name: strength, value: { type: ":Number.int64", value: "9" } }
    changeChecks:
      - { status: rejected, reason: overwriteForbidden, entries: [], issues: [{ operation: 0, detail: overwriteForbidden }] }
      - status: accepted
        entries:
          - entry: "@Target:5"
            current: { type: ":Nothing" }
            proposed:
              type: ":Contact"
              entries:
                - { key: label, value: { type: ":Text", value: "none" } }
                - { key: strength, value: { type: ":Number.int64", value: "9" } }
            fields: [strength]
      - { status: rejected, reason: severalSources, entries: [] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }] }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: severalSources }
```

---

## Test: the check names the operations it rejects

The check's result carries the same [issues](../../../specs/HostRuntime.md#answer-issues) as the host's answer:
every operation without a base on a type declared `without overwrite`, every conflicting operation, and the first
operation on an entry whose state breaks its type's rules.

### Case description

```yaml
gesBlock: case
id: check-issues
sources:
  - name: check-issues.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 without overwrite\nhandle @Peer of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target, Peer]
  access: { Target: writable, Peer: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Peer:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Peer:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 5\n" }
stepActions:
  write:
    - checkChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: "5" }
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: "1" }
          - { verb: remove, type: Target, entry: "@Target:3" }
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Peer, entry: "@Peer:3", field: strength, value: "7", base: "bytes:00" }
          - { verb: set, type: Peer, entry: "@Peer:3", field: label, value: "'Alpha'", base: "bytes:00" }
          - { verb: set, type: Peer, entry: "@Peer:3", field: label, value: "'Q'" }
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Peer, entry: "@Peer:3", field: strength, value: "9" }
          - { verb: add, type: Peer, entry: "@Peer:4", field: strength, value: "1" }
          - { verb: set, type: Peer, entry: "@Peer:4", field: strength, value: "300" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Peer, entry: "@Peer:3", field: strength, value: "7", base: "bytes:00" }
          - { verb: set, type: Peer, entry: "@Peer:3", field: label, value: "'Alpha'", base: "bytes:00" }
          - { verb: set, type: Peer, entry: "@Peer:3", field: label, value: "'Q'" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(target as @Peer) { emit Out(strength: target.strength) }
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
      args: [{ name: target, value: { type: ":Handle", value: "@Peer:3" } }]
    local:
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "42" } }] }
    changeChecks:
      - { status: rejected, reason: overwriteForbidden, entries: [], issues: [{ operation: 0, detail: overwriteForbidden }, { operation: 2, detail: overwriteForbidden }] }
      - { status: rejected, reason: conflict, entries: [], issues: [{ operation: 0, detail: conflict }, { operation: 1, detail: conflict }] }
      - { status: rejected, reason: fieldRule, entries: [], issues: [{ operation: 1, detail: fieldRule }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 2, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }, { operation: 1, detail: conflict }] }
```
