---
formatVersion: 1
suiteId: runtime.change-sends
title: Change requests sent to an owner elsewhere
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, change-requests]
---

# Change requests sent to an owner elsewhere

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify how a host [sends change requests](../../../specs/HostRuntime.md#change-requests) for a type another
host owns: a block on a routed type stages no state, sends its operations in block order through the route and stays
`#pending` until the owner's answer arrives, which fires the transaction's outcome watchers. A failing route, the
timeout and a reset settle it `#unreachable`; a block that also writes another source is `#severalSources`, and a block
beyond `MaxPendingTransactions` is `#pendingLimit`, neither of them sent.

---

## Test: an accepted request fires the success watcher

The block's verbs reach the route as operations, with an operand for every verb that takes one; the transaction is
`#pending` until the answer, and both outcome watchers are set up. The accepting answer settles it `#applied`, fires the
success watcher and ends the failure watch; a second answer for the same id is not taken.

### Case description

```yaml
gesBlock: case
id: accepted-send-fires-success
sources:
  - name: accepted-send-fires-success.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
stepActions:
  answer:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: true
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
```

### Source code under test

```ges
module main
on Write(target as @Target, gone as @Target) {
  let t be transaction {
    set target.strength to 7
    add 2 to target.strength
    append 'x' to target.tags
    remove first from target.tags
    remove gone
  }
  let s be emit on success of t Done(t: t)
  let f be emit on failure of t Failed(t: t)
  emit Out(status: t.status, s: s, f: f)
}
on Done(t) { emit Settled(status: t.status, reason: t.reason) }
on Failed(t) { emit Settled(status: t.status, reason: t.reason) }
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| answer | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
        - { name: gone, value: { type: ":Handle", value: "@Target:4" } }
    local:
      - name: Out
        args:
          - { name: status, value: { type: ":Tag", value: "pending" } }
          - { name: s, value: { type: ":Boolean", value: true } }
          - { name: f, value: { type: ":Boolean", value: true } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "7" } }
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "2" } }
          - { verb: append, type: Target, entry: "@Target:3", field: tags, value: { type: ":Text", value: "x" } }
          - { verb: removeFirst, type: Target, entry: "@Target:3", field: tags }
          - { verb: remove, type: Target, entry: "@Target:4" }
  answer:
    local:
      - { name: Done, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Settled
        args:
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: reason, value: { type: ":Nothing" } }
    changeSends: []
```

---

## Test: a rejected request carries the owner's reason and detail

The owner's rejection settles the transaction `#rejected` with its reason and detail and fires the failure watcher; a
watcher set up after the answer for an outcome that holds fires at once, one that does not hold yields false.

### Case description

```yaml
gesBlock: case
id: rejected-send-fires-failure
sources:
  - name: rejected-send-fires-failure.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
stepActions:
  answer:
    - receiveChangeAnswer: { id: 1, decision: { reject: noRight, detail: notYours } }
      expectResult: true
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction { set target.strength to 7 }
  emit on failure of t Failed(t: t)
  emit Later(t: t)
}
on Failed(t) { emit Settled(status: t.status, reason: t.reason, detail: t.detail) }
on Later(t) {}
on Check(t) {
  let again be emit on failure of t Failed(t: t)
  let wrong be emit on success of t Never()
  emit Watching(again: again, wrong: wrong)
}
on Never {}
on Watching(again, wrong) {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| answer | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Later, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "7" } }
  answer:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Settled
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "noRight" } }
          - { name: detail, value: { type: ":Tag", value: "notYours" } }
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Watching
        args:
          - { name: again, value: { type: ":Boolean", value: true } }
          - { name: wrong, value: { type: ":Boolean", value: false } }
      - name: Settled
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "noRight" } }
          - { name: detail, value: { type: ":Tag", value: "notYours" } }
```

---

## Test: a failing route settles the request unreachable

A route that throws during the send settles the transaction at once as `#unreachable`, before the block's result is
read; no answer is awaited and a later one is not taken.

### Case description

```yaml
gesBlock: case
id: failing-route-unreachable
sources:
  - name: failing-route-unreachable.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: fail }
stepActions:
  answer:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction { set target.strength to 7 }
  emit Out(status: t.status, reason: t.reason)
}
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| answer | Tick | completion | |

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
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
    changeSends:
      - id: 1
        route: fail
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "7" } }
  answer:
    local: []
```

---

## Test: an unanswered request times out unreachable

With a change request timeout, a sent request without an answer is settled `#unreachable` once the timeout passes and
fires the failure watcher; an answer after that is not taken.

### Case description

```yaml
gesBlock: case
id: sent-request-times-out
sources:
  - name: sent-request-times-out.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
stepActions:
  early:
    - advanceMicroseconds: "999"
  expire:
    - advanceMicroseconds: "1"
  answer:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction { set target.strength to 7 }
  emit on failure of t Failed(t: t)
}
on Failed(t) { emit Settled(status: t.status, reason: t.reason) }
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| early | Tick | completion | |
| expire | Tick | completion | |
| answer | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "7" } }
  early:
    local: []
  expire:
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Settled
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
  answer:
    local: []
```

---

## Test: a block on a routed and another source is not sent

A block that writes a routed type and an internal store has two sources: it is rejected `#severalSources` without a
send and without changing the internal store.

### Case description

```yaml
gesBlock: case
id: routed-and-owned-several-sources
sources:
  - name: routed-and-owned-several-sources.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Write(target as @Target) {
  let t be transaction {
    set @Unit(1).hp to 10
    set target.strength to 7
  }
  emit Out(status: t.status, reason: t.reason, own: @Unit[:bytes])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |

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
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "severalSources" } }
          - { name: own, value: { type: ":Number.int64", value: "0" } }
    changeSends: []
```

---

## Test: the pending limit rejects further sends

With `maxPendingTransactions` at 1, a second block while the first request waits is rejected `#pendingLimit` without a
send; after the answer, a further block is sent again.

### Case description

```yaml
gesBlock: case
id: pending-limit-rejects-sends
sources:
  - name: pending-limit-rejects-sends.ges
    program: main
runtimeLimits:
  maxPendingTransactions: 1
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
stepActions:
  again:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: true
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let first be transaction { set target.strength to 7 }
  let second be transaction { set target.strength to 8 }
  emit Out(first: first.status, second: second.reason)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| again | Write | completion | |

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
          - { name: first, value: { type: ":Tag", value: "pending" } }
          - { name: second, value: { type: ":Tag", value: "pendingLimit" } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "7" } }
  again:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: first, value: { type: ":Tag", value: "pending" } }
          - { name: second, value: { type: ":Tag", value: "pendingLimit" } }
    changeSends:
      - id: 3
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: a keep type sends the bases a block read

On a `conflicts keep` type, the first `set`, `remove first` or entry `remove` of each path carries the
[base](../../../specs/HostRuntime.md#change-bases) the handler read: up to 8 wire bytes of the field, element or entry,
the FNV-1a 64 hash of longer encodings and `absent` for an entry the read found missing. A later operation on the same
path, the other verbs and an entry the handler did not read carry none. The removal of the first tag follows a set of
one of them, so it is no longer the first operation on that path.

### Case description

```yaml
gesBlock: case
id: keep-send-carries-bases
sources:
  - name: keep-send-carries-bases.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  resolvers: [Target]
  caches: [Target]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\ntags: ['a', 'bc']\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'A long label'\nstrength: 1\ntags: []\n" }
    - { handle: "@Target:5", missing: true }
    - { handle: "@Target:7", document: ":Schema(:Contact)\nlabel: 'K'\nstrength: 0\ntags: ['z']\n" }
```

### Source code under test

```ges
module main
on Write(target as @Target, gone as @Target, fresh as @Target, other as @Target, keeper as @Target) {
  let seen be [target.strength, gone.strength, fresh.strength, keeper.label]
  transaction {
    set target.strength to 7
    add 2 to target.strength
    set target.strength to 9
    set target.label to 'B'
    set target.tags[2] to 'x'
    remove first from target.tags
    remove gone
    set fresh.strength to 1
    set other.strength to 3
    remove first from keeper.tags
  }
  emit Out(seen: seen)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
        - { name: gone, value: { type: ":Handle", value: "@Target:4" } }
        - { name: fresh, value: { type: ":Handle", value: "@Target:5" } }
        - { name: other, value: { type: ":Handle", value: "@Target:6" } }
        - { name: keeper, value: { type: ":Handle", value: "@Target:7" } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "7" }, base: "bytes:2a" }
          - { verb: add, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "2" } }
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "9" } }
          - { verb: set, type: Target, entry: "@Target:3", field: label, value: { type: ":Text", value: "B" }, base: "bytes:25880d0e2d0c" }
          - { verb: set, type: Target, entry: "@Target:3", field: tags, index: 2, value: { type: ":Text", value: "x" }, base: "bytes:223606" }
          - { verb: removeFirst, type: Target, entry: "@Target:3", field: tags }
          - { verb: remove, type: Target, entry: "@Target:4", base: "hash:c78c9e1549f60040" }
          - { verb: set, type: Target, entry: "@Target:5", field: strength, value: { type: ":Number.int64", value: "1" }, base: absent }
          - { verb: set, type: Target, entry: "@Target:6", field: strength, value: { type: ":Number.int64", value: "3" } }
          - { verb: removeFirst, type: Target, entry: "@Target:7", field: tags, base: "bytes:093d" }
    local:
      - name: Out
        args:
          - name: seen
            value:
              type: ":List"
              items:
                - { type: ":Number.int64", value: "42" }
                - { type: ":Number.int64", value: "1" }
                - { type: ":Nothing" }
                - { type: ":Text", value: "K" }
```

---

## Test: an overwrite block and a reject type send no bases

A `transaction overwrite` block on a keep type sends its request with the overwrite flag and without bases; a block on a
`conflicts reject` type sends no bases even for an entry its handler read.

### Case description

```yaml
gesBlock: case
id: overwrite-and-reject-send-no-bases
sources:
  - name: overwrite-and-reject-send-no-bases.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\nhandle @Plain of :Contact with id :Number integer between 0 and 65535 conflicts reject\n"]
  resolvers: [Target, Plain]
  caches: [Target, Plain]
  access: { Target: acceptsChanges, Plain: acceptsChanges }
  routes: { Target: owner, Plain: owner }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Plain:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let before be target.strength
  transaction overwrite {
    set target.strength to before + 1
    remove target
  }
}
on Plain(plain as @Plain) {
  let before be plain.strength
  transaction { set plain.strength to before + 1 }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| plain | Plain | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    changeSends:
      - id: 1
        route: owner
        overwrite: true
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: strength, value: { type: ":Number.int64", value: "43" } }
          - { verb: remove, type: Target, entry: "@Target:3" }
  plain:
    input:
      args: [{ name: plain, value: { type: ":Handle", value: "@Plain:3" } }]
    local: []
    changeSends:
      - id: 2
        route: owner
        operations:
          - { verb: set, type: Plain, entry: "@Plain:3", field: strength, value: { type: ":Number.int64", value: "43" } }
```
