---
formatVersion: 1
suiteId: runtime.deferred-sends
title: Deferred sends on store events and transaction outcomes
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, deferred-sends]
---

# Deferred sends on store events and transaction outcomes

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify [deferred sends](../../../specs/Language.md#deferred-sends) and their
[host behavior](../../../specs/HostRuntime.md#deferred-sends): `emit on` a change, creation or removal of an entry, a
root's parts or a store, `emit on success of` and `failure of` a transaction, `every` watchers with their names, the
`as` binding, the Boolean result, coalescing, the queue limit and reset.

---

## Test: a change watcher fires once, after the handler

The send fires after the handler that commits the change, once, although two commits change the entry.

### Case description

```yaml
gesBlock: case
id: change-fires-once-after-handler
sources:
  - name: change-fires-once-after-handler.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).hp to 10 }
  let watching be emit on change of @Unit(1) Changed(hp: 1)
  transaction { set @Unit(1).hp to 20 }
  emit Before()
  transaction { set @Unit(1).hp to 30 }
  emit Watching(value: watching)
}
on Again { transaction { set @Unit(1).hp to 40 } }
on Before {}
on Changed(hp) { emit Seen() }
on Watching(value) {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| again | Again | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local:
      - { name: Changed, args: [{ name: hp, value: { type: ":Number.int64", value: "1" } }] }
      - { name: Before }
      - { name: Watching, args: [{ name: value, value: { type: ":Boolean", value: true } }] }
      - { name: Seen }
  again:
    local: []
```

---

## Test: an every change watcher coalesces commits and ends with cancel

Two commits in one handler deliver one firing; a later commit fires again until `cancel` ends the watcher.

### Case description

```yaml
gesBlock: case
id: every-change-coalesces-and-cancels
sources:
  - name: every-change-coalesces-and-cancels.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).hp to 10 }
  emit on every change of @Unit(1) named 'w' Changed()
}
on Twice {
  transaction { set @Unit(1).hp to 20 }
  transaction { set @Unit(1).hp to 30 }
}
on Stop { cancel 'w' }
on Changed {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| twice | Twice | completion | |
| again | Twice | completion | |
| stop | Stop | completion | |
| after | Twice | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
  twice:
    local:
      - { name: Changed }
  again:
    local:
      - { name: Changed }
  stop:
    local: []
  after:
    local: []
```

---

## Test: an every change watcher ends with its entry's removal

The removal is not a change; it ends the watcher, so a recreated entry does not fire.

### Case description

```yaml
gesBlock: case
id: every-change-ends-with-removal
sources:
  - name: every-change-ends-with-removal.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).hp to 10 }
  emit on every change of @Unit(1) named 'w' Changed()
}
on Remove { transaction { remove @Unit(1) } }
on Recreate { transaction { set @Unit(1).hp to 5 } }
on Changed {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| remove | Remove | completion | |
| recreate | Recreate | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
  remove:
    local: []
  recreate:
    local: []
```

---

## Test: removal watchers on an entry, a root's parts and a store

`on removal of` fires for the entry, for any part of the root and for any entry of the store.

### Case description

```yaml
gesBlock: case
id: removal-of-entry-parts-and-store
sources:
  - name: removal-of-entry-parts-and-store.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
record :Part as { mass: :Number default 1 }
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
on Go {
  transaction { set @Unit(1).hp to 10; set @Unit(2).hp to 20; set @Part(@Unit(1), 0).mass to 2 }
  emit on removal of @Unit(1) EntryRemoved()
  emit on removal of @Part(@Unit(1)) PartRemoved()
  emit on removal of @Unit StoreRemoved()
}
on Remove { transaction { remove @Part(@Unit(1), 0); remove @Unit(2) } }
on RemoveFirst { transaction { remove @Unit(1) } }
on EntryRemoved {}
on PartRemoved {}
on StoreRemoved {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| remove | Remove | completion | |
| first | RemoveFirst | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
  remove:
    local:
      - { name: PartRemoved }
      - { name: StoreRemoved }
  first:
    local:
      - { name: EntryRemoved }
```

---

## Test: a deferred send's result and immediate firings

A watched operand that is nothing or of the wrong kind at run time yields `false` and watches nothing; `on removal of` an absent entry and `on creation of` a present one are queued at once.

### Case description

```yaml
gesBlock: case
id: deferred-send-result-and-immediate
sources:
  - name: deferred-send-result-and-immediate.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).hp to 10 }
  emit Check(x: nothing, y: 5)
}
on Check(x, y) {
  let a be emit on change of x Never()
  let c be emit on change of y Never()
  let d be emit on removal of @Unit(2) Absent()
  let p be emit on creation of @Unit(1) Present()
  emit Results(a: a, c: c, d: d, p: p)
}
on Absent {}
on Never {}
on Present {}
on Results(a, c, d, p) {}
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
      - { name: Check, args: [{ name: x, value: { type: ":Nothing" } }, { name: y, value: { type: ":Number.int64", value: "5" } }] }
      - { name: Absent }
      - { name: Present }
      - { name: Results, args: [{ name: a, value: { type: ":Boolean", value: false } }, { name: c, value: { type: ":Boolean", value: false } }, { name: d, value: { type: ":Boolean", value: true } }, { name: p, value: { type: ":Boolean", value: true } }] }
```

---

## Test: change fires on an insert and not on a removal; creation only on an insert

A modify that leaves the fields unchanged is no change either.

### Case description

```yaml
gesBlock: case
id: change-and-creation-events
sources:
  - name: change-and-creation-events.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  emit on change of @Unit(1) Changed()
  emit on creation of @Unit(1) Created()
}
on Insert { transaction { set @Unit(1).hp to 10 } }
on WatchAgain {
  emit on change of @Unit(1) Changed()
  emit on creation of @Unit(1) Created()
  transaction { set @Unit(1).hp to 10 }
}
on Remove { transaction { remove @Unit(1) } }
on Changed {}
on Created {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| insert | Insert | completion | |
| same | WatchAgain | completion | |
| remove | Remove | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
  insert:
    local:
      - { name: Changed }
      - { name: Created }
  same:
    local:
      - { name: Created }
  remove:
    local: []
```

---

## Test: an every creation watcher binds each new entry

Each new entry fires once with `wave` bound to it, in key order; the other arguments are captured at setup.

### Case description

```yaml
gesBlock: case
id: every-creation-binds-entry
sources:
  - name: every-creation-binds-entry.ges
    program: main
```

### Source code under test

```ges
module main
record :Wave as { size: :Number default 1 }
handle @Wave of :Wave with id :Number integer between 1 and 99
on Go {
  let base be 7
  emit on every creation of @Wave as wave named 'spawn' Spawned(wave: wave, base: base)
}
on Spawn { transaction { set @Wave(3).size to 2; set @Wave(1).size to 4 } }
on Modify { transaction { set @Wave(3).size to 9 } }
on Spawned(wave, base) {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| spawn | Spawn | completion | |
| modify | Modify | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
  spawn:
    local:
      - { name: Spawned, args: [{ name: wave, value: { type: ":Handle", value: "@Wave:1" } }, { name: base, value: { type: ":Number.int64", value: "7" } }] }
      - { name: Spawned, args: [{ name: wave, value: { type: ":Handle", value: "@Wave:3" } }, { name: base, value: { type: ":Number.int64", value: "7" } }] }
  modify:
    local: []
```

---

## Test: success and failure of a transaction are known at setup

A local transaction's outcome is known, so the matching send is queued at once and delivered after the handler; the other one yields `false`. The same holds in a later handler.

### Case description

```yaml
gesBlock: case
id: transaction-outcome-sends
sources:
  - name: transaction-outcome-sends.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { tags: :List(:Text) max 1 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  let ok be transaction { append "a" to @Unit(1).tags }
  let bad be transaction { append "b" to @Unit(1).tags }
  let s be emit on success of ok Succeeded()
  let f be emit on failure of bad Failed()
  let wrong be emit on failure of ok Never()
  emit Results(s: s, f: f, wrong: wrong)
  emit Later(t: ok)
}
on Later(t) {
  let again be emit on success of t SucceededLater()
  emit Again(value: again)
}
on Again(value) {}
on Failed {}
on Never {}
on Results(s, f, wrong) {}
on Succeeded {}
on SucceededLater {}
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
      - { name: Succeeded }
      - { name: Failed }
      - { name: Results, args: [{ name: s, value: { type: ":Boolean", value: true } }, { name: f, value: { type: ":Boolean", value: true } }, { name: wrong, value: { type: ":Boolean", value: false } }] }
      - { name: Later, args: [{ name: t, value: { type: ":Handle", value: "@Transaction:1" } }] }
      - { name: SucceededLater }
      - { name: Again, args: [{ name: value, value: { type: ":Boolean", value: true } }] }
```

---

## Test: watchers count against the queue limit and a name replaces its watcher

Two named setups with one name hold one slot, so a third, unnamed watcher still fits; the fourth finds `MaxQueuedMessages` reached and the handler ends with the limit.

### Case description

```yaml
gesBlock: case
id: deferred-send-queue-limit
sources:
  - name: deferred-send-queue-limit.ges
    program: main
runtimeLimits:
  maxQueuedMessages: 2
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).hp to 10 }
  let a be emit on change of @Unit(1) named 'w' First()
  let b be emit on change of @Unit(1) named 'w' Second()
  let c be emit on change of @Unit(1) Third()
  emit Results(a: a, b: b, c: c)
  emit on change of @Unit(1) Fourth()
}
on First {}
on Second {}
on Third {}
on Fourth {}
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
    runtimeLimits:
      include:
        - name: MaxQueuedMessages
          limit: 2
    local:
      - { name: Results, args: [{ name: a, value: { type: ":Boolean", value: true } }, { name: b, value: { type: ":Boolean", value: true } }, { name: c, value: { type: ":Boolean", value: true } }] }
```

---

## Test: reset clears watchers

After `Reset()` the watcher of the earlier run no longer fires.

### Case description

```yaml
gesBlock: case
id: reset-clears-watchers
sources:
  - name: reset-clears-watchers.ges
    program: main
stepActions:
  reset:
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).hp to 10 }
  emit on every change of @Unit(1) named 'w' Changed()
}
on Change { transaction { set @Unit(1).hp to 30 } }
on Changed {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| reset | Change | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
  reset:
    local: []
```

---

## Test: a publication carries no internal handle

A publishing watcher without `as` publishes on the change; one whose `as` binds an internal entry drops its firing
with `runtime.internalHandleOutbound`.

### Case description

```yaml
gesBlock: case
id: publish-watch-internal-binding
sources:
  - name: publish-watch-internal-binding.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  publish on change of @Unit(1) Remote(hp: 1)
  publish on creation of @Unit as unit named 'u' Spawned(unit: unit)
}
on Insert { transaction { set @Unit(1).hp to 10 } }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| insert | Insert | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
  insert:
    local:
      - { name: Remote, args: [{ name: hp, value: { type: ":Number.int64", value: "1" } }] }
    outbound:
      - { name: Remote, args: [{ name: hp, value: { type: ":Number.int64", value: "1" } }] }
    diagnostics:
      - phase: runtime
        code: runtime.internalHandleOutbound
```

---

## Test: detaching the owner ends its watchers

The watcher belongs to the program that set it up; after its detachment the other program's commit fires nothing.

### Case description

```yaml
gesBlock: case
id: detach-ends-watchers
sources:
  - name: owner.ges
    program: main
  - name: writer.ges
    program: writer
stepActions:
  detached:
    - detachProgram: main
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go { emit on every change of @Unit(1) named 'w' Changed() }
on Changed { emit Seen() }
```

```ges
module writer
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Write { transaction { add 1 to @Unit(1).hp } }
on Changed { emit Noted() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| first | Write | completion | |
| detached | Write | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
  first:
    local: [{ name: Changed }, { name: Seen }, { name: Noted }]
  detached:
    local: []
```
