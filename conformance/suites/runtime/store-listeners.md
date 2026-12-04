---
formatVersion: 1
suiteId: runtime.store-listeners
title: Store listeners and the watches a source reads
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, subscriptions]
---

# Store listeners and the watches a source reads

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the host's [store listeners](../../../specs/HostRuntime.md#store-listeners): a listener hears the
entries each commit or reported batch created, changed and removed in its store, once per commit, whether a block, a
reported batch, an accepted change request, a compensation or a store load made it; a failing listener is reported
and the commit stands. They also verify that [subscriptions](../../../specs/HostRuntime.md#subscriptions) of the host's
own types count as watches its source reads.

---

## Test: a listener hears each commit of a block

One call per commit lists the created, changed and removed entries of the listened store; a commit that changes
another store only is not heard.

### Case description

```yaml
gesBlock: case
id: listener-hears-block-commits
sources:
  - name: listener-hears-block-commits.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  listeners: { Unit: record }
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
record :Item as { mass: :Number default 1 }
handle @Unit of :Unit with id :Number integer between 1 and 99
handle @Item of :Item with id :Number integer between 1 and 99
on Seed {
  transaction {
    set @Unit(1).hp to 10
    set @Unit(2).hp to 20
    set @Unit(3).hp to 30
  }
}
on Change {
  transaction {
    set @Unit(3).hp to 1
    remove @Unit(1)
    set @Unit(4).hp to 5
    add 1 to @Unit(2).hp
  }
  transaction { set @Item(1).mass to 2 }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seed | Seed | completion | |
| change | Change | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seed:
    local: []
    storeChanges:
      - { type: Unit, created: ["@Unit:1", "@Unit:2", "@Unit:3"], changed: [], removed: [] }
  change:
    local: []
    storeChanges:
      - { type: Unit, created: ["@Unit:4"], changed: ["@Unit:3", "@Unit:2"], removed: ["@Unit:1"] }
```

---

## Test: a listener hears reports, change requests, compensations and loads

A reported batch is heard as one call, and so is an accepted change request, its compensation and a store load.

### Case description

```yaml
gesBlock: case
id: listener-hears-other-commits
sources:
  - name: listener-hears-other-commits.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
  compensationWindowMicroseconds: "1000000"
  listeners: { Target: record, Unit: record }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 5\n" }
stepActions:
  report:
    - reportChanges:
        - { handle: "@Target:5", kind: created, record: ":Record('Contact', [label: 'Gamma', strength: 9])" }
        - { handle: "@Target:3", kind: changed, record: ":Record('Contact', [label: 'Alpha', strength: 43])" }
      expectResult: true
  request:
    - submitChangeRequest:
        author: 2
        transaction: 11
        operations:
          - { verb: add, type: Target, entry: "@Target:4", field: strength, value: "3" }
          - { verb: remove, type: Target, entry: "@Target:5" }
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 11, type: Target }
      expectResult: true
  load:
    - loadStores: { document: ":Store(@Unit)\n1: [hp: 30]\n2: [hp: 40]\n" }
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| report | Tick | completion | |
| request | Tick | completion | |
| undo | Tick | completion | |
| load | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  report:
    local: []
    storeChanges:
      - { type: Target, created: ["@Target:5"], changed: ["@Target:3"], removed: [] }
  request:
    local: []
    storeChanges:
      - { type: Target, created: [], changed: ["@Target:4"], removed: ["@Target:5"] }
  undo:
    local: []
    storeChanges:
      - { type: Target, created: ["@Target:5"], changed: ["@Target:4"], removed: [] }
  load:
    local: []
    storeChanges:
      - { type: Unit, created: ["@Unit:1", "@Unit:2"], changed: [], removed: [] }
```

---

## Test: a failing listener is reported and the commit stands

A listener that throws is reported as `runtime.storeListenerFailure`; the block's changes stay committed and the
handler goes on.

### Case description

```yaml
gesBlock: case
id: failing-listener-keeps-commit
sources:
  - name: failing-listener-keeps-commit.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  listeners: { Unit: fail }
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  let t be transaction { set @Unit(1).hp to 7 }
  emit Out(hp: @Unit(1).hp, status: t.status)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local:
      - name: Out
        args:
          - { name: hp, value: { type: ":Number.int64", value: "7" } }
          - { name: status, value: { type: ":Tag", value: "applied" } }
    storeChanges:
      - { type: Unit, created: ["@Unit:1"], changed: [], removed: [] }
    diagnostics:
      - phase: runtime
        code: runtime.storeListenerFailure
```

---

## Test: subscriptions of an own type are watches the source reads

A subscription of the host's own type tells the source its watches changed for the first and the last holder of a
target; a store subscription makes the whole store watched. Unsubscribing a target no instance holds is `false` and
tells the source nothing.

### Case description

```yaml
gesBlock: case
id: owned-subscriptions-feed-watches
sources:
  - name: owned-subscriptions-feed-watches.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  sources: [Target]
  access: { Target: writable }
```

### Source code under test

```ges
module main
on Hold(target as @Target) {
  let a be subscribe target
  let b be subscribe target
  let c be subscribe @Target
  emit Out(a: a, b: b, c: c)
}
on Release(target as @Target) {
  let whole be unsubscribe @Target
  let entry be unsubscribe target
  let again be unsubscribe target
  emit Released(whole: whole, entry: entry, again: again)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| hold | Hold | completion | |
| release | Release | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  hold:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: [{ name: Out, args: [{ name: a, value: { type: ":Boolean", value: true } }, { name: b, value: { type: ":Boolean", value: true } }, { name: c, value: { type: ":Boolean", value: true } }] }]
    sourceWatches:
      - { type: Target, watched: true, handles: ["@Target:3"] }
      - { type: Target, watched: true, handles: null }
  release:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: [{ name: Released, args: [{ name: whole, value: { type: ":Boolean", value: true } }, { name: entry, value: { type: ":Boolean", value: true } }, { name: again, value: { type: ":Boolean", value: false } }] }]
    sourceWatches:
      - { type: Target, watched: true, handles: ["@Target:3"] }
      - { type: Target, watched: false, handles: [] }
```
