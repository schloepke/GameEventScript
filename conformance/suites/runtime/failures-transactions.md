---
formatVersion: 1
suiteId: runtime.failures-transactions
title: Failures in transactions
categories: [conformance]
tags: [failures, transactions, stores, change-requests]
---

# Failures in transactions

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify [failures in a transaction](../../../specs/Language.md#failures-in-a-transaction): a verb that writes a failure, or whose
target or key is one, rejects the whole block with `#failedValue`, before anything leaves the host.

---

## Test: every verb rejects a failure

`set`, `add`, `subtract`, `scale`, `raise`, `lower` and `append` reject the block with the entry, the path and the tag of the failure; the transaction keeps the failure with its details. No verb of the block takes effect.

### Case description

```yaml
gesBlock: case
id: verbs
kind: scriptApi
level: scenario
sources:
  - name: verbs.ges
    program: main
```

### Source code under test

```ges
module main
record :Step as { name: :Text, n: :Number }
record :Order as { price: :Number default 0, note: :Text, steps: :List(:Step) max 4 default [], tags: :List(:Text) max 4 default [], ok: :Boolean default false }
handle @Order of :Order with id :Text max 16
function bad(x) {
  if x = 0 { return 1 }
  fail #noGood with [x: x]
}
function show(t) be [t.status, t.reason, t.detail, failure of t.failure, failure details of t.failure, t.issues[:select i => [i.entry, i.path, i.detail]]]
function first() be :Order(price: 1, steps: [:Step(name: 's', n: 1)], tags: ['x'])
on Start {
  let t0 be transaction { set @Order('a') to first() }
  let t1 be transaction { set @Order('a').price to bad(x: 1) }
  let t2 be transaction { add bad(x: 2) to @Order('a').price }
  let t3 be transaction { subtract bad(x: 3) from @Order('a').price }
  let t4 be transaction { scale @Order('a').price by bad(x: 4) }
  let t5 be transaction { raise @Order('a').price to at least bad(x: 5) }
  let t6 be transaction { lower @Order('a').price to at most bad(x: 6) }
  let t7 be transaction { append bad(x: 7) to @Order('a').tags }
  let t8 be transaction { append bad(x: 8) to @Order('a').steps }
  emit Out(created: t0.status, set: show(t: t1), add: show(t: t2), subtract: show(t: t3), scale: show(t: t4))
  emit Out(raise: show(t: t5), lower: show(t: t6), text: show(t: t7), step: show(t: t8), price: @Order('a').price, tags: @Order('a').tags)
  let t9 be transaction {
    set @Order('a').price to 5
    set @Order('a').ok to bad(x: 9)
    set @Order('a').note to bad(x: 10)
  }
  emit First(result: show(t: t9), price: @Order('a').price)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Out", "args": [{"name": "created", "value": {"type": ":Tag", "value": "applied"}}, {"name": "set", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "price"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "add", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "2"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "price"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "subtract", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "price"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "scale", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "4"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "price"}, {"type": ":Tag", "value": "noGood"}]}]}]}}]}
      - {"name": "Out", "args": [{"name": "raise", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "5"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "price"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "lower", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "6"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "price"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "text", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "7"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "tags"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "step", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "8"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "steps"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "price", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "x"}]}}]}
      - {"name": "First", "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "9"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "ok"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "price", "value": {"type": ":Number.int64", "value": "1"}}]}
    diagnostics: []
```

---

## Test: a failure inside a written value

The path leads to the first failure of the value in its canonical order. A cast to a typed Text field drops the reason before the verb sees the value.

### Case description

```yaml
gesBlock: case
id: inside
kind: scriptApi
level: scenario
sources:
  - name: inside.ges
    program: main
```

### Source code under test

```ges
module main
record :Step as { name: :Text, n: :Number }
record :Order as { price: :Number default 0, note: :Text, steps: :List(:Step) max 4 default [], tags: :List(:Text) max 4 default [], ok: :Boolean default false }
handle @Order of :Order with id :Text max 16
function bad(x) {
  if x = 0 { return 1 }
  fail #noGood with [x: x]
}
function show(t) be [t.status, t.reason, t.detail, failure of t.failure, failure details of t.failure, t.issues[:select i => [i.entry, i.path, i.detail]]]
function first() be :Order(price: 1, steps: [:Step(name: 's', n: 1)], tags: ['x'])
on Start {
  let t0 be transaction { set @Order('a') to first() }
  let t1 be transaction { set @Order('b') to :Order(price: 1, steps: [:Step(name: 's', n: 1), :Step(name: 't', n: bad(x: 1))]) }
  let t2 be transaction { set @Order('a').steps to [:Step(name: 'x', n: 1), [name: bad(x: 2), n: bad(x: 3)]] }
  let t3 be transaction { append :Step(name: 'y', n: bad(x: 4)) to @Order('a').steps }
  let t4 be transaction { set @Order('b') to bad(x: 5) }
  let t5 be transaction { set @Order('a').steps[1].name to bad(x: 6) }
  let t6 be transaction { set @Order('b') to :Order(steps: [:Step(name: bad(x: 7), n: 2)]) }
  emit Out(state: show(t: t1), list: show(t: t2), append: show(t: t3), entry: show(t: t4), nested: show(t: t5))
  emit Out(cast: show(t: t6), name: @Order('b').steps[1].name)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Out", "args": [{"name": "state", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:b"}, {"type": ":Text", "value": "steps[2].n"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "list", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "steps[2].n"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "append", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "4"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "steps.n"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "entry", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "5"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:b"}, {"type": ":Text", "value": ""}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "nested", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "6"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "steps[1].name"}, {"type": ":Tag", "value": "noGood"}]}]}]}}]}
      - {"name": "Out", "args": [{"name": "cast", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "applied"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}, {"name": "name", "value": {"type": ":Text", "value": "nothing"}}]}
    diagnostics: []
```

---

## Test: a failure in the target or the key

A failure in place of the handle, of the id, of an index or of the key of `keyed by` rejects the block like a written one, with the path as far as it is known.

### Case description

```yaml
gesBlock: case
id: targets
kind: scriptApi
level: scenario
sources:
  - name: targets.ges
    program: main
```

### Source code under test

```ges
module main
record :Step as { name: :Text, n: :Number }
record :Order as { price: :Number default 0, note: :Text, steps: :List(:Step) max 4 default [], tags: :List(:Text) max 4 default [], ok: :Boolean default false }
handle @Order of :Order with id :Text max 16
function bad(x) {
  if x = 0 { return 1 }
  fail #noGood with [x: x]
}
function show(t) be [t.status, t.reason, t.detail, failure of t.failure, failure details of t.failure, t.issues[:select i => [i.entry, i.path, i.detail]]]
function first() be :Order(price: 1, steps: [:Step(name: 's', n: 1)], tags: ['x'])
on Start {
  let t0 be transaction { set @Order('a') to first() }
  emit Target(d: bad(x: 1))
  let t1 be transaction { set @Order(bad(x: 2)).price to 3 }
  let t2 be transaction { remove @Order(bad(x: 3)) }
  let t3 be transaction { set @Order('a').steps[bad(x: 4)].n to 3 }
  let t4 be transaction keyed by bad(x: 5) { set @Order('a').price to 9 }
  emit Out(id: show(t: t1), remove: show(t: t2), index: show(t: t3), key: show(t: t4), price: @Order('a').price)
}
on Target(d as @Order) {
  let t be transaction { set d.price to 2 }
  emit Handle(result: show(t: t))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Target", "args": [{"name": "d", "value": {"type": ":Nothing"}}]}
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "2"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Nothing"}, {"type": ":Text", "value": ""}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "remove", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Nothing"}, {"type": ":Text", "value": ""}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "index", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "4"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Order:a"}, {"type": ":Text", "value": "steps"}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "key", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "5"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Nothing"}, {"type": ":Text", "value": ""}, {"type": ":Tag", "value": "noGood"}]}]}]}}, {"name": "price", "value": {"type": ":Number.int64", "value": "1"}}]}
      - {"name": "Handle", "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGood"}, {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Nothing"}, {"type": ":Text", "value": ""}, {"type": ":Tag", "value": "noGood"}]}]}]}}]}
    diagnostics: []
```

---

## Test: a plain nothing stays as it is

`default nothing` drops the failure, so the block behaves as for a plain `nothing`; `default` with a value writes the value.

### Case description

```yaml
gesBlock: case
id: nothing
kind: scriptApi
level: scenario
sources:
  - name: nothing.ges
    program: main
```

### Source code under test

```ges
module main
record :Step as { name: :Text, n: :Number }
record :Order as { price: :Number default 0, note: :Text, steps: :List(:Step) max 4 default [], tags: :List(:Text) max 4 default [], ok: :Boolean default false }
handle @Order of :Order with id :Text max 16
function bad(x) {
  if x = 0 { return 1 }
  fail #noGood with [x: x]
}
function show(t) be [t.status, t.reason, t.detail, failure of t.failure, failure details of t.failure, t.issues[:select i => [i.entry, i.path, i.detail]]]
function first() be :Order(price: 1, steps: [:Step(name: 's', n: 1)], tags: ['x'])
on Start {
  let t0 be transaction { set @Order('a') to first() }
  let t1 be transaction { set @Order('a').note to bad(x: 1) default nothing }
  let t2 be transaction { set @Order('a').price to bad(x: 1) default 7 }
  let t3 be transaction { add bad(x: 1) default nothing to @Order('a').price }
  let t4 be transaction { set @Order('a').price to nothing }
  emit Out(note: show(t: t1), other: show(t: t2), add: show(t: t3), set: show(t: t4), price: @Order('a').price, plain: t2.failure is nothing)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Out", "args": [{"name": "note", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "applied"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}, {"name": "other", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "applied"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}, {"name": "add", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "typeMismatch"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}, {"name": "set", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "applied"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}, {"name": "price", "value": {"type": ":Number.int64", "value": "0"}}, {"name": "plain", "value": {"type": ":Boolean", "value": "true"}}]}
    diagnostics: []
```

---

## Test: the failure of a transaction

The failure watcher of the block runs, and `@Transaction` gives the reason to a `try`.

### Case description

```yaml
gesBlock: case
id: try-and-watch
kind: scriptApi
level: scenario
sources:
  - name: try-and-watch.ges
    program: main
```

### Source code under test

```ges
module main
record :Step as { name: :Text, n: :Number }
record :Order as { price: :Number default 0, note: :Text, steps: :List(:Step) max 4 default [], tags: :List(:Text) max 4 default [], ok: :Boolean default false }
handle @Order of :Order with id :Text max 16
function bad(x) {
  if x = 0 { return 1 }
  fail #noGood with [x: x]
}
function show(t) be [t.status, t.reason, t.detail, failure of t.failure, failure details of t.failure, t.issues[:select i => [i.entry, i.path, i.detail]]]
function first() be :Order(price: 1, steps: [:Step(name: 's', n: 1)], tags: ['x'])
on Start {
  let t be transaction { set @Order('a').price to bad(x: 1) }
  emit on failure of t Failed(t: t)
  emit on success of t Worked(t: t)
  try t.failure on failure as reason, details { emit Reason(reason: reason, details: details) }
}
on Failed(t) { emit Settled(status: t.status, tag: failure of t.failure) }
on Worked(t) { emit Settled(status: t.status) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Failed", "args": [{"name": "t", "value": {"type": ":Handle", "value": "@Transaction:1"}}]}
      - {"name": "Reason", "args": [{"name": "reason", "value": {"type": ":Tag", "value": "noGood"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "1"}}]}}]}
      - {"name": "Settled", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "tag", "value": {"type": ":Tag", "value": "noGood"}}]}
    diagnostics: []
```

---

## Test: a block for the store of another host

The block is checked before anything is sent: it is rejected at once and never `#pending`.

### Case description

```yaml
gesBlock: case
id: routed
kind: scriptApi
level: scenario
sources:
  - name: routed.ges
    program: main
handles: {"schemas": ["schema :Contact as { label: :Text max 16 optional, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"], "access": {"Target": "acceptsChanges"}, "routes": {"Target": "owner"}}
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction {
    set target.strength to 7
    append :Failure(#noTag, [n: 1]) to target.tags
  }
  emit Out(status: t.status, reason: t.reason, tag: failure of t.failure, details: failure details of t.failure, issues: t.issues[:select i => [i.entry, i.path, i.detail]])
  let u be transaction { set target.strength to 7 }
  emit Out(status: u.status)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "target", "value": {"type": ":Handle", "value": "@Target:3"}}]}
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "failedValue"}}, {"name": "tag", "value": {"type": ":Tag", "value": "noTag"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "issues", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Target:3"}, {"type": ":Text", "value": "tags"}, {"type": ":Tag", "value": "noTag"}]}]}}]}
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "pending"}}]}
    diagnostics: []
    changeSends:
      - {"id": 2, "route": "owner", "operations": [{"verb": "set", "type": "Target", "entry": "@Target:3", "path": "strength", "value": {"type": ":Number.int64", "value": "7"}}]}
```

---

## Test: the owner checks again

A request that carries a failure is rejected by the owner too, since a sender may not be trusted.

### Case description

```yaml
gesBlock: case
id: owner
kind: scriptApi
level: scenario
sources:
  - name: owner.ges
    program: main
handles: {"schemas": ["schema :Contact as { label: :Text max 16 optional, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"], "storage": ["Target"], "access": {"Target": "writable"}}
stepActions: {"write": [{"loadStores": {"document": ":Store(@Target)\n3: [strength: 42, tags: ['a']]\n"}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 1, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "set", "path": "strength", "value": ":Failure(#broken, [n: 1])"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 2, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "append", "path": "tags", "value": ":Failure(#broken)"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 3, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "set", "path": "tags", "value": "['a', :Failure(#inner)]"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 4, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "set", "path": "strength", "value": "nothing"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 5, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "set", "path": "strength", "value": "9"}]}, "expectResult": true}]}
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength, tags: target.tags) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "target", "value": {"type": ":Handle", "value": "@Target:3"}}]}
    local:
      - {"name": "Out", "args": [{"name": "strength", "value": {"type": ":Number.int64", "value": "9"}}, {"name": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "a"}]}}]}
    diagnostics: []
    changeAnswers:
      - {"id": 2, "author": 2, "transaction": 1, "status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "broken"}]}
      - {"id": 3, "author": 2, "transaction": 2, "status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "broken"}]}
      - {"id": 4, "author": 2, "transaction": 3, "status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "inner"}]}
      - {"id": 5, "author": 2, "transaction": 4, "status": "rejected", "reason": "fieldRule", "issues": [{"operation": 0, "detail": "fieldRule"}]}
      - {"id": 6, "author": 2, "transaction": 5, "status": "applied"}
```

---

## Test: the check of a request

The check that an owner runs without a script host rejects a failure in the same way.

### Case description

```yaml
gesBlock: case
id: checker
kind: scriptApi
level: scenario
sources:
  - name: checker.ges
    program: main
handles: {"schemas": ["schema :Contact as { label: :Text max 16 optional, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"], "resolvers": ["Target"], "access": {"Target": "readOnly"}, "participants": {"Target": {"reject": "refused"}}, "answers": [{"handle": "@Target:3", "document": ":Schema(:Contact)\nstrength: 42\ntags: ['a']\n"}]}
stepActions: {"write": [{"checkChangeRequest": {"author": 2, "transaction": 1, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "set", "path": "strength", "value": ":Failure(#broken, [n: 1])"}]}, "expectResult": true}, {"checkChangeRequest": {"author": 2, "transaction": 2, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "append", "path": "tags", "value": ":Failure(#broken)"}]}, "expectResult": true}, {"checkChangeRequest": {"author": 2, "transaction": 3, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "set", "path": "tags", "value": "['a', :Failure(#inner)]"}]}, "expectResult": true}, {"checkChangeRequest": {"author": 2, "transaction": 4, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "set", "path": "strength", "value": "nothing"}]}, "expectResult": true}, {"checkChangeRequest": {"author": 2, "transaction": 5, "operations": [{"type": "Target", "entry": "@Target:3", "verb": "set", "path": "strength", "value": "9"}]}, "expectResult": true}]}
```

### Source code under test

```ges
module main
on Read(target as @Target) { emit Out(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "target", "value": {"type": ":Handle", "value": "@Target:3"}}]}
    local:
      - {"name": "Out", "args": [{"name": "strength", "value": {"type": ":Number.int64", "value": "42"}}]}
    diagnostics: []
    changeChecks:
      - {"status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "broken"}], "entries": []}
      - {"status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "broken"}], "entries": []}
      - {"status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "inner"}], "entries": []}
      - {"status": "rejected", "reason": "fieldRule", "issues": [{"operation": 0, "detail": "fieldRule"}], "entries": []}
      - {"status": "accepted", "entries": [{"entry": "@Target:3", "current": {"type": ":Contact", "entries": [{"key": "strength", "value": {"type": ":Number.int64", "value": "42"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "a"}]}}]}, "proposed": {"type": ":Contact", "entries": [{"key": "strength", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "a"}]}}]}, "fields": ["strength"]}]}
```

---

## Test: the reason of the owner

A rejection for a failed value brings its issues; the failure of the transaction is made of the tag.

### Case description

```yaml
gesBlock: case
id: answered
kind: scriptApi
level: scenario
sources:
  - name: answered.ges
    program: main
handles: {"schemas": ["schema :Contact as { label: :Text max 16 optional, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"], "access": {"Target": "acceptsChanges"}, "routes": {"Target": "owner"}}
stepActions: {"answer": [{"receiveChangeAnswer": {"id": 1, "decision": {"reject": "failedValue", "issues": [{"operation": 0, "detail": "broken"}]}}, "expectResult": true}]}
```

### Source code under test

```ges
module main
on Write(target as @Target) {
  let t be transaction { set target.strength to 7 }
  emit on failure of t Failed(t: t)
}
on Failed(t) { emit Out(status: t.status, reason: t.reason, tag: failure of t.failure, details: failure details of t.failure, issues: t.issues[:select i => [i.entry, i.path, i.detail]]) }
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion |  |
| answer | Tick | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "target", "value": {"type": ":Handle", "value": "@Target:3"}}]}
    local: []
    diagnostics: []
  answer:
    local:
      - {"name": "Failed", "args": [{"name": "t", "value": {"type": ":Handle", "value": "@Transaction:1"}}]}
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "failedValue"}}, {"name": "tag", "value": {"type": ":Tag", "value": "broken"}}, {"name": "details", "value": {"type": ":Nothing"}}, {"name": "issues", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Target:3"}, {"type": ":Text", "value": "strength"}, {"type": ":Tag", "value": "broken"}]}]}}]}
    diagnostics: []
```

---

## Test: a loaded failure

No field takes a failure, so a state that enters by a load or by a model answer holds a plain `nothing` in its place.

### Case description

```yaml
gesBlock: case
id: loaded
kind: scriptApi
level: scenario
sources:
  - name: loaded.ges
    program: main
handles: {"schemas": ["schema :Contact as { label: :Text max 16 optional, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Other of :Contact with id :Number integer between 0 and 9\n"], "storage": ["Target"], "resolvers": ["Other"], "answers": [{"handle": "@Other:1", "document": ":Schema(:Contact)\nlabel: :Failure(#late)\nstrength: 4\ntags: []\n"}]}
stepActions: {"read": [{"loadStores": {"document": ":Store(@Target)\n3: [label: :Failure(#broken, [n: 1]), strength: 42, tags: ['a']]\n"}, "expectResult": true}]}
```

### Source code under test

```ges
module main
on Read(target as @Target, other as @Other) { emit Out(label: target.label, failed: target.label is failure, strength: target.strength, other: other.label is failure, nothing: other.label is nothing, size: other.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| read | Read | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  read:
    input: {"args": [{"name": "target", "value": {"type": ":Handle", "value": "@Target:3"}}, {"name": "other", "value": {"type": ":Handle", "value": "@Other:1"}}]}
    local:
      - {"name": "Out", "args": [{"name": "label", "value": {"type": ":Nothing"}}, {"name": "failed", "value": {"type": ":Boolean", "value": "false"}}, {"name": "strength", "value": {"type": ":Number.int64", "value": "42"}}, {"name": "other", "value": {"type": ":Boolean", "value": "false"}}, {"name": "nothing", "value": {"type": ":Boolean", "value": "true"}}, {"name": "size", "value": {"type": ":Number.int64", "value": "4"}}]}
    diagnostics: []
```
