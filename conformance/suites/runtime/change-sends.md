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
