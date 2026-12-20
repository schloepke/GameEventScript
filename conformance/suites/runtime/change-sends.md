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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "2" } }
          - { verb: append, type: Target, entry: "@Target:3", path: tags, value: { type: ":Text", value: "x" } }
          - { verb: removeFirst, type: Target, entry: "@Target:3", path: tags }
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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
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

## Test: a parked request fires the conflict watcher

An owner that parks a sent request answers `#conflict` with the number of its
[parked conflicts](../../../specs/HostRuntime.md#parked-conflicts): the transaction is `#rejected` with that count in
`conflicts`, and both the conflict and the failure watcher fire. A plain `#conflict` rejection counts no conflicts, so a
conflict watcher set up after it yields false while a failure watcher fires at once.

### Case description

```yaml
gesBlock: case
id: parked-send-fires-conflict
sources:
  - name: parked-send-fires-conflict.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
stepActions:
  answer:
    - receiveChangeAnswer: { id: 1, decision: { reject: conflict, conflicts: 2 } }
      expectResult: true
    - receiveChangeAnswer: { id: 2, decision: { reject: conflict } }
      expectResult: true
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction { set target.strength to 7 }
  emit on conflict of t Parked(t: t)
  emit on failure of t Failed(t: t)
  let u be transaction { set target.label to 'B' }
  emit Later(t: u)
}
on Parked(t) { emit Settled(status: t.status, reason: t.reason, conflicts: t.conflicts) }
on Failed(t) {}
on Later(t) {}
on Check(t) {
  let parked be emit on conflict of t Never()
  let failed be emit on failure of t Failed(t: t)
  emit Watching(parked: parked, failed: failed, conflicts: t.conflicts)
}
on Never {}
on Watching(parked, failed, conflicts) {}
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
      - { name: Later, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:2" } }] }
  answer:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:2" } }]
    local:
      - { name: Parked, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Settled
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "conflict" } }
          - { name: conflicts, value: { type: ":Number.int64", value: "2" } }
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:2" } }] }
      - name: Watching
        args:
          - { name: parked, value: { type: ":Boolean", value: false } }
          - { name: failed, value: { type: ":Boolean", value: true } }
          - { name: conflicts, value: { type: ":Number.int64", value: "0" } }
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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: a keep type sends the bases a block read

On a `conflicts keep` type, a `set`, `remove first` or entry `remove` carries the
[base](../../../specs/HostRuntime.md#change-bases) the handler read: up to 8 wire bytes of the field, element or entry,
the FNV-1a 64 hash of longer encodings and `absent` for an entry the read found missing. An operation on a place that an
earlier one of the block replaced, the other verbs and an entry the handler did not read carry none. The set of one tag
replaces only that tag, so the removal of the first one carries the base of the List.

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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" }, base: "bytes:2a" }
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "2" } }
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "9" } }
          - { verb: set, type: Target, entry: "@Target:3", path: label, value: { type: ":Text", value: "B" }, base: "bytes:25880d0e2d0c" }
          - { verb: set, type: Target, entry: "@Target:3", path: "tags[2]", value: { type: ":Text", value: "x" }, base: "bytes:223606" }
          - { verb: removeFirst, type: Target, entry: "@Target:3", path: tags, base: "bytes:8a30111b03" }
          - { verb: remove, type: Target, entry: "@Target:4", base: "hash:c78c9e1549f60040" }
          - { verb: set, type: Target, entry: "@Target:5", path: strength, value: { type: ":Number.int64", value: "1" }, base: absent }
          - { verb: set, type: Target, entry: "@Target:6", path: strength, value: { type: ":Number.int64", value: "3" } }
          - { verb: removeFirst, type: Target, entry: "@Target:7", path: tags, base: "bytes:093d" }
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

## Test: a parameterised keep type sends hashed bases

A `conflicts keep` type whose state needs a parameter has no bound layout in the host, so each
[base](../../../specs/HostRuntime.md#change-bases) is the FNV-1a 64 hash of the read value's JSON with numbers written by
the [number writing rule](../../../specs/MessageFormat.md#number-writing), even where the value would fit into 8 wire bytes. The hashed JSON of `spot` writes its x component as
`10000000000000000`, of `marks[2]` the element and of the removed entry the whole normalized state.

### Case description

```yaml
gesBlock: case
id: keep-send-hashes-parameterised-bases
sources:
  - name: keep-send-hashes-parameterised-bases.ges
    program: main
handles:
  schemas: ["parameter cap: :Number\nschema :Gauge as { level: :Number between 0 and cap, spot: :Point(m), marks: :List(:Number) max 4 }\nhandle @Gauge of :Gauge with id :Number integer between 0 and 65535 conflicts keep\n"]
  resolvers: [Gauge]
  caches: [Gauge]
  access: { Gauge: acceptsChanges }
  routes: { Gauge: owner }
  answers:
    - { handle: "@Gauge:1", document: ":Schema(:Gauge)\nlevel: 0.1\nspot: :Point(x: 10000000000000000m, y: 0.5m, z: 0m)\nmarks: [3, 0.25]\n" }
    - { handle: "@Gauge:2", document: ":Schema(:Gauge)\nlevel: 2\nspot: :Point(x: 1m, y: 2m, z: 3m)\nmarks: []\n" }
```

### Source code under test

```ges
module main
on Write(gauge as @Gauge, gone as @Gauge) {
  let seen be [gauge.level, gauge.spot, gauge.marks[2], gone.level]
  transaction {
    set gauge.level to 0.5
    set gauge.spot to :Point(x: 1m, y: 1m, z: 1m)
    set gauge.marks[2] to 1
    remove gone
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
        - { name: gauge, value: { type: ":Handle", value: "@Gauge:1" } }
        - { name: gone, value: { type: ":Handle", value: "@Gauge:2" } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Gauge, entry: "@Gauge:1", path: level, value: { type: ":Number.binary64", value: "0.5" }, base: "hash:fa710cfbf691d390" }
          - { verb: set, type: Gauge, entry: "@Gauge:1", path: spot, value: { type: ":Point", x: "1", y: "1", z: "1", unit: ":meter" }, base: "hash:79337790e8bb24ab" }
          - { verb: set, type: Gauge, entry: "@Gauge:1", path: "marks[2]", value: { type: ":Number.int64", value: "1" }, base: "hash:a00dc20b2dcc2e6a" }
          - { verb: remove, type: Gauge, entry: "@Gauge:2", base: "hash:a376206ed6b739c8" }
    local:
      - name: Out
        args:
          - name: seen
            value:
              type: ":List"
              items:
                - { type: ":Number.binary64", value: "0.1" }
                - { type: ":Point", x: "1e16", y: "0.5", z: "0", unit: ":meter" }
                - { type: ":Number.binary64", value: "0.25" }
                - { type: ":Number.int64", value: "2" }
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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "43" } }
          - { verb: remove, type: Target, entry: "@Target:3" }
  plain:
    input:
      args: [{ name: plain, value: { type: ":Handle", value: "@Plain:3" } }]
    local: []
    changeSends:
      - id: 2
        route: owner
        operations:
          - { verb: set, type: Plain, entry: "@Plain:3", path: strength, value: { type: ":Number.int64", value: "43" } }
```

---

## Test: a type without overwrite sends the bases a block read

A block on a type declared `without overwrite` carries the [bases](../../../specs/HostRuntime.md#change-bases) its
handler read even though the type rejects conflicts, so that its owner accepts the `set` and the entry `remove`.

### Case description

```yaml
gesBlock: case
id: without-overwrite-send-carries-bases
sources:
  - name: without-overwrite-send-carries-bases.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 without overwrite\n"]
  resolvers: [Target]
  caches: [Target]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:4", missing: true }
```

### Source code under test

```ges
module main
on Write(target as @Target, gone as @Target) {
  let before be [target.strength, gone.strength]
  transaction {
    set target.strength to 7
    add 1 to target.strength
    remove gone
  }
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
    local: []
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" }, base: "bytes:2a" }
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "1" } }
          - { verb: remove, type: Target, entry: "@Target:4", base: absent }
```

---

## Test: a keyed block sends its key once

A keyed block on a routed type sends its key with the operations. A repeat with the same key while the request is
pending binds the same transaction and is not sent again; once the request settles `#unreachable`, the key is free and a
repeat is sent as a new request.

### Case description

```yaml
gesBlock: case
id: keyed-send-once
sources:
  - name: keyed-send-once.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let first be transaction keyed by "order-1" { set target.strength to 7 }
  let again be transaction keyed by "order-1" { set target.strength to 8 }
  let number be transaction keyed by 5 { add 1 to target.strength }
  emit Out(first: first, again: again, number: number, status: again.status)
}
on Retry(target as @Target) {
  let retry be transaction keyed by "order-1" { set target.strength to 7 }
  emit Out(retry: retry, status: retry.status)
}
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Tick | completion | |
| retry | Retry | completion | |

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
          - { name: first, value: { type: ":Handle", value: "@Transaction:1" } }
          - { name: again, value: { type: ":Handle", value: "@Transaction:1" } }
          - { name: number, value: { type: ":Handle", value: "@Transaction:2" } }
          - { name: status, value: { type: ":Tag", value: "pending" } }
    changeSends:
      - id: 1
        route: owner
        key: { type: ":Text", value: "order-1" }
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
      - id: 2
        route: owner
        key: { type: ":Number.int64", value: "5" }
        operations:
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "1" } }
  expire:
    local: []
    changeSends: []
  retry:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: retry, value: { type: ":Handle", value: "@Transaction:3" } }
          - { name: status, value: { type: ":Tag", value: "pending" } }
    changeSends:
      - id: 3
        route: owner
        key: { type: ":Text", value: "order-1" }
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
```


---

## Test: an owner's lease rejects a keyed request and frees its key

The owner answers that another session [leases](../../../specs/HostRuntime.md#leases) the entry: the transaction is
`#rejected` with `#leased` and the issue of its operation, and the key is free again, so the same block sends anew once the lease may
have ended. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leased-answer-frees-the-key
sources:
  - name: leased-answer-frees-the-key.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
stepActions:
  answer:
    - receiveChangeAnswer: { id: 1, decision: { reject: leased, issues: [{ operation: 0, detail: leased }] } }
      expectResult: true
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction keyed by "order-1" { set target.strength to 7 }
  emit on failure of t Failed(t: t)
  emit Out(t: t)
}
on Failed(t) { emit Settled(status: t.status, reason: t.reason, issue: t.issues[1].detail, path: t.issues[1].path) }
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| answer | Tick | completion | |
| again | Write | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
    changeSends:
      - id: 1
        route: owner
        key: { type: ":Text", value: "order-1" }
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
  answer:
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Settled
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "leased" } }
          - { name: issue, value: { type: ":Tag", value: "leased" } }
          - { name: path, value: { type: ":Text", value: "strength" } }
    changeSends: []
  again:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:2" } }] }
    changeSends:
      - id: 2
        route: owner
        key: { type: ":Text", value: "order-1" }
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: a late acceptance is compensated

A request the timeout settled `#unreachable` that the owner applies within the compensation window is compensated: the
host sends the compensation through the request's route once, and the owner's confirmation sets the transaction's
`compensated` field. The transaction stays `#unreachable`; a second confirmation is not taken.

### Case description

```yaml
gesBlock: case
id: late-acceptance-compensated
sources:
  - name: late-acceptance-compensated.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "5000"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
  late:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
  confirm:
    - receiveCompensationAnswer: { id: 1 }
      expectResult: true
    - receiveCompensationAnswer: { id: 1 }
      expectResult: false
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction { set target.strength to 7 }
  emit on failure of t Failed(t: t)
}
on Failed(t) {}
on Check(t) { emit Compensated(status: t.status, reason: t.reason, compensated: t.compensated) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Check | completion | |
| late | Check | completion | |
| confirm | Check | completion | |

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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
    compensations: []
  expire:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
  late:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations:
      - { event: compensate, id: 1, route: owner, type: Target }
  confirm:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: true } }
    compensations: []
```

---

## Test: a keyed retry decides the compensation of a late acceptance

A late acceptance of a keyed request whose retry with the same key is still pending is not compensated at once: the owner
answers the retry as a repeat of the same application. An accepted retry keeps it; a rejected retry leaves it to its
compensation.

### Case description

```yaml
gesBlock: case
id: keyed-retry-decides-late-compensation
sources:
  - name: keyed-retry-decides-late-compensation.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "5000"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
  late:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
    - receiveChangeAnswer: { id: 2, decision: accept }
      expectResult: false
  settle:
    - receiveChangeAnswer: { id: 3, decision: accept }
      expectResult: true
    - receiveChangeAnswer: { id: 4, decision: { reject: refused } }
      expectResult: true
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let kept be transaction keyed by "kept" { set target.strength to 7 }
  let undone be transaction keyed by "undone" { set target.strength to 8 }
}
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Tick | completion | |
| retry | Write | completion | |
| late | Tick | completion | |
| settle | Tick | completion | |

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
        key: { type: ":Text", value: "kept" }
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
      - id: 2
        route: owner
        key: { type: ":Text", value: "undone" }
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "8" } }
    compensations: []
  expire:
    local: []
    changeSends: []
    compensations: []
  retry:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    changeSends:
      - id: 3
        route: owner
        key: { type: ":Text", value: "kept" }
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
      - id: 4
        route: owner
        key: { type: ":Text", value: "undone" }
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "8" } }
    compensations: []
  late:
    local: []
    compensations: []
  settle:
    local: []
    compensations:
      - { event: compensate, id: 2, route: owner, type: Target }
```

---

## Test: a failed compensation is reported

An owner that cannot compensate answers with its reason; the host reports the failure to its observer, leaves
`compensated` false and takes no further late answer for the request.

### Case description

```yaml
gesBlock: case
id: late-compensation-fails
sources:
  - name: late-compensation-fails.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "5000"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
  late:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
    - receiveCompensationAnswer: { id: 1, reason: conflict }
      expectResult: true
  again:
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
on Failed(t) {}
on Check(t) { emit Compensated(status: t.status, reason: t.reason, compensated: t.compensated) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Check | completion | |
| late | Check | completion | |
| again | Check | completion | |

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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
    compensations: []
  expire:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
  late:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations:
      - { event: compensate, id: 1, route: owner, type: Target }
      - { event: failed, id: 1, reason: conflict }
  again:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
```

---

## Test: an unanswered compensation fails unreachable

A compensation the owner does not answer within the change request timeout fails `#unreachable`; the host does not
send it again.

### Case description

```yaml
gesBlock: case
id: late-compensation-unanswered
sources:
  - name: late-compensation-unanswered.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "5000"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
  late:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
  early:
    - advanceMicroseconds: "999"
  silent:
    - advanceMicroseconds: "1"
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction { set target.strength to 7 }
  emit on failure of t Failed(t: t)
}
on Failed(t) {}
on Check(t) { emit Compensated(status: t.status, reason: t.reason, compensated: t.compensated) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Check | completion | |
| late | Check | completion | |
| early | Check | completion | |
| silent | Check | completion | |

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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
    compensations: []
  expire:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
  late:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations:
      - { event: compensate, id: 1, route: owner, type: Target }
  early:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
  silent:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations:
      - { event: failed, id: 1, reason: unreachable }
```

---

## Test: a compensation answer after the timeout fails unreachable

An owner's confirmation that arrives after the change request timeout is late, even before a pump noticed the timeout:
the host does not take it, fails the compensation `#unreachable` and leaves `compensated` false.

### Case description

```yaml
gesBlock: case
id: late-compensation-answer-after-timeout
sources:
  - name: late-compensation-answer-after-timeout.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "5000"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
  late:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
  answer:
    - advanceMicroseconds: "1000"
    - receiveCompensationAnswer: { id: 1 }
      expectResult: false
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction { set target.strength to 7 }
  emit on failure of t Failed(t: t)
}
on Failed(t) {}
on Check(t) { emit Compensated(status: t.status, reason: t.reason, compensated: t.compensated) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Check | completion | |
| late | Check | completion | |
| answer | Check | completion | |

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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
    compensations: []
  expire:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
  late:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations:
      - { event: compensate, id: 1, route: owner, type: Target }
  answer:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations:
      - { event: failed, id: 1, reason: unreachable }
```

---

## Test: the writer forgets the oldest late request beyond the bound

The writer remembers at most `maxCompensationImages` requests its timeout settled and forgets the oldest beyond it: a
late acceptance of a forgotten request sends nothing, while the remembered one is still compensated.

### Case description

```yaml
gesBlock: case
id: late-requests-bounded
sources:
  - name: late-requests-bounded.ges
    program: main
runtimeLimits:
  maxCompensationImages: 1
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "5000"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
  late:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
    - receiveChangeAnswer: { id: 2, decision: accept }
      expectResult: false
```

### Source code under test

```ges
module main
on Write(target as @Target, peer as @Target) {
  let t be transaction { set target.strength to 7 }
  let u be transaction { set peer.strength to 8 }
}
on Check(target as @Target) {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Check | completion | |
| late | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: peer, value: { type: ":Handle", value: "@Target:4" } }]
    local: []
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
      - id: 2
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:4", path: strength, value: { type: ":Number.int64", value: "8" } }
    compensations: []
  expire:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    compensations: []
  late:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    compensations:
      - { event: compensate, id: 2, route: owner, type: Target }
```

---

## Test: a forgotten late request fails its compensation unreachable

When the bound forgets a late request whose compensation is still unanswered, the writer reports that compensation
`#unreachable` at once, while the remembered request is still compensated.

### Case description

```yaml
gesBlock: case
id: late-compensation-evicted
sources:
  - name: late-compensation-evicted.ges
    program: main
runtimeLimits:
  maxCompensationImages: 1
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "5000"
stepActions:
  write2:
    - advanceMicroseconds: "500"
  expire:
    - advanceMicroseconds: "500"
  late:
    - receiveChangeAnswer: { id: 1, decision: accept }
      expectResult: false
  evict:
    - advanceMicroseconds: "500"
  again:
    - receiveChangeAnswer: { id: 2, decision: accept }
      expectResult: false
```

### Source code under test

```ges
module main
on Write(target as @Target) { let t be transaction { set target.strength to 7 } }
on Check(target as @Target) {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write1 | Write | completion | |
| write2 | Write | completion | |
| expire | Check | completion | |
| late | Check | completion | |
| evict | Check | completion | |
| again | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write1:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
    compensations: []
  write2:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }]
    local: []
    changeSends:
      - id: 2
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:4", path: strength, value: { type: ":Number.int64", value: "7" } }
    compensations: []
  expire:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    compensations: []
  late:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    compensations:
      - { event: compensate, id: 1, route: owner, type: Target }
  evict:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    compensations:
      - { event: failed, id: 1, reason: unreachable }
  again:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
    compensations:
      - { event: compensate, id: 2, route: owner, type: Target }
```

---

## Test: a late acceptance after the window is not compensated

Once the compensation window has passed, the host has forgotten the request, and a late acceptance sends nothing.

### Case description

```yaml
gesBlock: case
id: late-acceptance-after-window
sources:
  - name: late-acceptance-after-window.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "1000"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
  late:
    - advanceMicroseconds: "1000"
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
on Failed(t) {}
on Check(t) { emit Compensated(status: t.status, reason: t.reason, compensated: t.compensated) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Check | completion | |
| late | Check | completion | |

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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
    compensations: []
  expire:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
  late:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
```

---

## Test: without a window a late acceptance is not compensated

With the default compensation window of zero the host remembers no request the timeout settled.

### Case description

```yaml
gesBlock: case
id: late-acceptance-without-window
sources:
  - name: late-acceptance-without-window.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  changeTimeoutMicroseconds: "1000"
  compensationWindowMicroseconds: "0"
stepActions:
  expire:
    - advanceMicroseconds: "1000"
  late:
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
on Failed(t) {}
on Check(t) { emit Compensated(status: t.status, reason: t.reason, compensated: t.compensated) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| expire | Check | completion | |
| late | Check | completion | |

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
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" } }
    compensations: []
  expire:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
  late:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }]
    local:
      - name: Compensated
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "unreachable" } }
          - { name: compensated, value: { type: ":Boolean", value: false } }
    compensations: []
```

---

## Test: the writer lists the issues of a rejection with their entries and paths

The writer keeps the operations of a sent block, so the `@Transaction` entry of a rejection lists each
[issue](../../../specs/HostRuntime.md#answer-issues) with the entry and path of the operation it names and its detail,
`nothing` without one. An issue that names an operation the block did not send is left out; an applied transaction and
a local block list none.

### Case description

```yaml
gesBlock: case
id: rejected-send-lists-issues
sources:
  - name: rejected-send-lists-issues.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
stepActions:
  answer:
    - receiveChangeAnswer: { id: 1, decision: { reject: refused, detail: invalid, issues: [{ operation: 0, detail: nameTaken }, { operation: 2 }, { operation: 7, detail: unknown }] } }
      expectResult: true
    - receiveChangeAnswer: { id: 2, decision: accept }
      expectResult: true
```

### Source code under test

```ges
module main
record :Note as { text: :Text default '' }
handle @Note of :Note with id :Number integer between 1 and 9
on Write(target as @Target, gone as @Target) {
  let t be transaction {
    set target.label to 'Q'
    add 2 to target.strength
    remove gone
  }
  let u be transaction { set target.strength to 9 }
  let v be transaction { set @Note(1).text to 'x' }
  emit on failure of t Failed(t: t)
  emit on success of u Done(t: u)
  emit Local(status: v.status, issues: v.issues)
}
on Failed(t) { emit Issues(reason: t.reason, issues: t.issues) }
on Done(t) { emit Issues(reason: t.reason, issues: t.issues) }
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
      - name: Local
        args:
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: issues, value: { type: ":List", items: [] } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: label, value: { type: ":Text", value: "Q" } }
          - { verb: add, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "2" } }
          - { verb: remove, type: Target, entry: "@Target:4" }
      - id: 2
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "9" } }
  answer:
    local:
      - { name: Failed, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - { name: Done, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:2" } }] }
      - name: Issues
        args:
          - { name: reason, value: { type: ":Tag", value: "refused" } }
          - name: issues
            value:
              type: ":List"
              items:
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Tag", value: "nameTaken" } }, { key: entry, value: { type: ":Handle", value: "@Target:3" } }, { key: path, value: { type: ":Text", value: "label" } }] }
                - { type: ":ChangeIssue", entries: [{ key: detail, value: { type: ":Nothing" } }, { key: entry, value: { type: ":Handle", value: "@Target:4" } }, { key: path, value: { type: ":Text", value: "" } }] }
      - name: Issues
        args:
          - { name: reason, value: { type: ":Nothing" } }
          - { name: issues, value: { type: ":List", items: [] } }
    changeSends: []
```

---

## Test: a place written twice carries one base

Only an operation that replaces a place, a `set` or a `removeFirst`, covers it: a second `set` of the place goes without a
[base](../../../specs/HostRuntime.md#change-bases), since the first carried it. An `append` and an element replace no
List, so the `set` of the List after them carries the base the block read, and `removeFirst` covers the elements of its List.
*Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: place-written-twice-sends-one-base
sources:
  - name: place-written-twice-sends-one-base.ges
    program: main
handles:
  schemas: ["schema :Contact as { strength: :Number integer between 0 and 100, tags: :List(:Number integer between 0 and 255) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 without overwrite\n"]
  resolvers: [Target]
  caches: [Target]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nstrength: 42\ntags: []\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nstrength: 42\ntags: []\n" }
```

### Source code under test

```ges
module main
on Write(target as @Target, other as @Target) {
  let before be [target.strength, other.strength]
  transaction {
    set target.strength to 7
    set target.strength to 8
    append 1 to target.tags
    set target.tags to [2]
    set target.tags[1] to 3
    remove first from other.tags
    set other.tags[1] to 4
  }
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
        - { name: other, value: { type: ":Handle", value: "@Target:4" } }
    local: []
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "7" }, base: "bytes:2a" }
          - { verb: set, type: Target, entry: "@Target:3", path: strength, value: { type: ":Number.int64", value: "8" } }
          - { verb: append, type: Target, entry: "@Target:3", path: tags, value: { type: ":Number.int64", value: "1" } }
          - { verb: set, type: Target, entry: "@Target:3", path: tags, value: { type: ":List", items: [{ type: ":Number.int64", value: "2" }] }, base: "bytes:00" }
          - { verb: set, type: Target, entry: "@Target:3", path: "tags[1]", value: { type: ":Number.int64", value: "3" } }
          - { verb: removeFirst, type: Target, entry: "@Target:4", path: tags, base: "bytes:00" }
          - { verb: set, type: Target, entry: "@Target:4", path: "tags[1]", value: { type: ":Number.int64", value: "4" } }
```
