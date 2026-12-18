---
formatVersion: 1
suiteId: runtime.ownership
title: Ownership of external stores and the host library
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership]
---

# Ownership of external stores and the host library

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify [ownership](../../../specs/Language.md#ownership) of external handle types: a transaction block
commits to a type the host owns through a writable [source](../../../specs/HostRuntime.md#sources), is rejected with
`#readOnly` on a type only a read-only source serves, with `#notOwned` on a type no source serves and with
`#severalSources` when it writes more than one source, deferred sends
watch exactly the types the host owns and fire once per reported batch, and the
[standard host library](../../../specs/Language.md#standard-host-library) reads the host's own storage.

---

## Test: a writable source takes the commit and reads it back

The block changes the source's object; the watcher's send is queued once, at the commit, and the object reads the
committed state at once, also after a reset of the host, which leaves native sources untouched.

### Case description

```yaml
gesBlock: case
id: writable-source-commits
sources:
  - name: writable-source-commits.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  lists:
    - type: "Target"
      handles: ["@Target:9", "@Target:3"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:9", document: ":Schema(:Contact)\nlabel: 'Omega'\nstrength: 1\n" }
    - { handle: "@Target:5", missing: true }
stepActions:
  read:
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  let before be target.strength
  let watching be emit on change of target Changed()
  let result be transaction { set target.strength to 7 }
  emit Out(before: before, status: result.status, after: target.strength, label: target.label, watching: watching)
}
on Read(target as @Target, gone as @Target, fresh as @Target) {
  let changed be transaction {
    remove gone
    set fresh.label to 'Echo'
    set fresh.strength to 5
  }
  emit Out(after: target.strength, changed: changed.status, keys: @Target[:keys])
}
on Changed { emit Noticed() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |
| read | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Changed }
      - name: Out
        args:
          - { name: before, value: { type: ":Number.int64", value: "42" } }
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: after, value: { type: ":Number.int64", value: "7" } }
          - { name: label, value: { type: ":Text", value: "Alpha" } }
          - { name: watching, value: { type: ":Boolean", value: true } }
      - { name: Noticed }
  read:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
        - { name: gone, value: { type: ":Handle", value: "@Target:9" } }
        - { name: fresh, value: { type: ":Handle", value: "@Target:5" } }
    local:
      - name: Out
        args:
          - { name: after, value: { type: ":Number.int64", value: "7" } }
          - { name: changed, value: { type: ":Tag", value: "applied" } }
          - { name: keys, value: { type: ":List", items: [{ type: ":Handle", value: "@Target:3" }, { type: ":Handle", value: "@Target:5" }] } }
```

---

## Test: a reported batch fires each watcher once

An authoritative read-only resolver serves `@Target`, marked `readOnly`, so the host owns it and its watches compile.
One reported batch changes entry 3 twice and creates entry 4: the entry watcher fires once, the store's `every`
watcher once per distinct entry, and the once watcher of the store once. The next batch fires only the repeating
watchers again; a batch the host rejects, because it names a type without a native source, reports `false` and changes
no state. The batch is applied when the host's next frame starts, so its firings queue behind `Read`, and reads
show the last reported states.

### Case description

```yaml
gesBlock: case
id: reported-batch-fires-watchers
sources:
  - name: reported-batch-fires-watchers.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  access: { Target: readOnly }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  first:
    - reportChanges:
        - { handle: "@Target:3", kind: changed, record: ":Record('Contact', [label: 'Alpha', strength: 6])" }
        - { handle: "@Target:4", kind: created, record: ":Record('Contact', [label: 'Beta', strength: 5])" }
        - { handle: "@Target:3", kind: changed, record: ":Record('Contact', [label: 'Alpha', strength: 7])" }
      expectResult: true
  second:
    - reportChanges:
        - { handle: "@Target:3", kind: changed, record: ":Record('Contact', [label: 'Alpha', strength: 8])" }
      expectResult: true
    - reportChanges:
        - { handle: "@Target:3", kind: changed, record: ":Record('Contact', [label: 'Alpha', strength: 99])" }
        - { handle: "@Other:1", kind: created, record: ":Record('Contact', [label: 'Gamma', strength: 1])" }
      expectResult: false
```

### Source code under test

```ges
module main
on Watch(target as @Target) {
  let entry be emit on every change of target named 'entry' Entry()
  let store be emit on every change of @Target as changed named 'store' Store(target: changed)
  let once be emit on change of @Target Once()
  emit Out(entry: entry, store: store, once: once, strength: target.strength)
}
on Read(target as @Target) { emit Out(strength: target.strength) }
on Entry { emit Fired(watch: 'entry') }
on Store(target as @Target) { emit Fired(watch: 'store', target: target, strength: target.strength) }
on Once { emit Fired(watch: 'once') }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| watch | Watch | completion | |
| first | Read | completion | |
| second | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  watch:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: entry, value: { type: ":Boolean", value: true } }
          - { name: store, value: { type: ":Boolean", value: true } }
          - { name: once, value: { type: ":Boolean", value: true } }
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
  first:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Entry }
      - { name: Store, args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }] }
      - { name: Store, args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }] }
      - { name: Once }
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "7" } }] }
      - name: Fired
        args:
          - { name: watch, value: { type: ":Text", value: "entry" } }
      - name: Fired
        args:
          - { name: watch, value: { type: ":Text", value: "store" } }
          - { name: target, value: { type: ":Handle", value: "@Target:3" } }
          - { name: strength, value: { type: ":Number.int64", value: "7" } }
      - name: Fired
        args:
          - { name: watch, value: { type: ":Text", value: "store" } }
          - { name: target, value: { type: ":Handle", value: "@Target:4" } }
          - { name: strength, value: { type: ":Number.int64", value: "5" } }
      - name: Fired
        args:
          - { name: watch, value: { type: ":Text", value: "once" } }
  second:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Entry }
      - { name: Store, args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }] }
      - { name: Out, args: [{ name: strength, value: { type: ":Number.int64", value: "8" } }] }
      - name: Fired
        args:
          - { name: watch, value: { type: ":Text", value: "entry" } }
      - name: Fired
        args:
          - { name: watch, value: { type: ":Text", value: "store" } }
          - { name: target, value: { type: ":Handle", value: "@Target:3" } }
          - { name: strength, value: { type: ":Number.int64", value: "8" } }
```

---

## Test: a watch of a type the host does not own yields false

A cache resolver serves `@Target` and nothing serves `@Drone`: neither type is owned, so no commit or report could fire
a watcher. Where the compiler does not know the access, each send yields false at run time and registers nothing.

### Case description

```yaml
gesBlock: case
id: unowned-watch-yields-false
sources:
  - name: unowned-watch-yields-false.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Drone of :Contact with id :Number integer between 0 and 255\n"]
  resolvers: [Target]
  caches: [Target]
  held: ["@Target:3"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target, drone as @Drone) {
  emit Out(cached: emit on change of target Changed(), store: emit on creation of @Target Created(), unserved: emit on removal of drone Removed())
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
        - { name: drone, value: { type: ":Handle", value: "@Drone:5" } }
    local:
      - name: Out
        args:
          - { name: cached, value: { type: ":Boolean", value: false } }
          - { name: store, value: { type: ":Boolean", value: false } }
          - { name: unserved, value: { type: ":Boolean", value: false } }
```

---

## Test: a read-only source rejects the block

An authoritative resolver is the truth for its type but takes no commits: a block that writes it is rejected with
`#readOnly` where the compiler did not know the type's access, and the object keeps its state.

### Case description

```yaml
gesBlock: case
id: read-only-source-rejects
sources:
  - name: read-only-source-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  let result be transaction { set target.strength to 7 }
  emit Out(status: result.status, reason: result.reason, after: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: status, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "readOnly" } }
          - { name: after, value: { type: ":Number.int64", value: "42" } }
```

---

## Test: a type no authoritative source serves is not owned

A cache resolver never makes its host the owner, and a type without a resolver has no store here: both blocks are
rejected with `#notOwned`.

### Case description

```yaml
gesBlock: case
id: unowned-type-rejects
sources:
  - name: unowned-type-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Drone of :Contact with id :Number integer between 0 and 255\n"]
  resolvers: [Target]
  caches: [Target]
  held: ["@Target:3"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target, drone as @Drone) {
  let cached be transaction { set target.strength to 7 }
  let unserved be transaction { set drone.strength to 7 }
  emit Out(cached: cached.reason, unserved: unserved.reason)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
        - { name: drone, value: { type: ":Handle", value: "@Drone:5" } }
    local:
      - name: Out
        args:
          - { name: cached, value: { type: ":Tag", value: "notOwned" } }
          - { name: unserved, value: { type: ":Tag", value: "notOwned" } }
```

---

## Test: the host library reads the host's own storage

`:host.storage()` gives Integer logical bytes: `free` falls after an insert and rises after a removal, and agrees with
`@Unit[:bytes]`. Without a storage limit, `limit` and `free` are nothing.

### Case description

```yaml
gesBlock: case
id: host-storage-reads-bytes
sources:
  - name: host-storage-reads-bytes.ges
    program: main
stepActions:
  limited:
    - setStorageLimit: "4096"
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Unlimited {
  let initial be :host.storage()
  emit Out(bytes: initial.bytes, limit: initial.limit, free: initial.free)
}
on Limited {
  let initial be :host.storage()
  transaction { set @Unit(1).hp to 10; set @Unit(2).hp to 20 }
  let filled be :host.storage()
  transaction { remove @Unit(2) }
  let drained be :host.storage()
  emit Out(initial: initial.free, limit: filled.limit, fell: filled.free < initial.free, rose: drained.free > filled.free, total: filled.limit - filled.free = filled.bytes, store: drained.bytes = @Unit[:bytes])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| unlimited | Unlimited | completion | |
| limited | Limited | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  unlimited:
    local:
      - name: Out
        args:
          - { name: bytes, value: { type: ":Number.int64", value: "0" } }
          - { name: limit, value: { type: ":Nothing" } }
          - { name: free, value: { type: ":Nothing" } }
  limited:
    local:
      - name: Out
        args:
          - { name: initial, value: { type: ":Number.int64", value: "4096" } }
          - { name: limit, value: { type: ":Number.int64", value: "4096" } }
          - { name: fell, value: { type: ":Boolean", value: true } }
          - { name: rose, value: { type: ":Boolean", value: true } }
          - { name: total, value: { type: ":Boolean", value: true } }
          - { name: store, value: { type: ":Boolean", value: true } }
```

---

## Test: a block that writes several sources is rejected as a whole

The host's own storage, its internal stores included, is one source and a writable native source another. A block that
writes both is rejected with `#severalSources` before the source sees any change: neither store changes and the
watcher does not fire. Two blocks, one per source, both commit. A row that leaves its entry as it found it writes no
source: a later block that sets `@Unit(1).hp` to its current value besides changing the target commits.

### Case description

```yaml
gesBlock: case
id: several-sources-rejects
sources:
  - name: several-sources-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Write(target as @Target) {
  emit on change of target Changed()
  let both be transaction { set @Unit(1).hp to 10; set target.strength to 7 }
  emit Out(status: both.status, reason: both.reason, own: @Unit[:bytes], strength: target.strength)
  let own be transaction { set @Unit(1).hp to 10 }
  let theirs be transaction { set target.strength to 7 }
  let same be transaction { set @Unit(1).hp to 10; set target.strength to 9 }
  emit Out(own: own.status, theirs: theirs.status, same: same.status, strength: target.strength)
}
on Changed { emit Noticed() }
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
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
      - { name: Changed }
      - name: Out
        args:
          - { name: own, value: { type: ":Tag", value: "applied" } }
          - { name: theirs, value: { type: ":Tag", value: "applied" } }
          - { name: same, value: { type: ":Tag", value: "applied" } }
          - { name: strength, value: { type: ":Number.int64", value: "9" } }
      - { name: Noticed }
```

---

## Test: a reset clears the host's own storage and leaves native sources alone

One block writes an internal store and another a writable source. After `Reset()` the internal store is empty, while
the source still holds what its block committed to it.

### Case description

```yaml
gesBlock: case
id: reset-keeps-native-sources
sources:
  - name: reset-keeps-native-sources.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  read:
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
on Write(target as @Target) {
  let own be transaction { set @Unit(1).hp to 10 }
  let result be transaction { set target.strength to 7 }
  emit Out(status: result.status, own: @Unit[:bytes] > 0, strength: target.strength)
}
on Read(target as @Target) { emit Out(own: @Unit[:bytes], strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| read | Read | completion | |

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
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: own, value: { type: ":Boolean", value: true } }
          - { name: strength, value: { type: ":Number.int64", value: "7" } }
  read:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - name: Out
        args:
          - { name: own, value: { type: ":Number.int64", value: "0" } }
          - { name: strength, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: a verb through a filtered projection changes the entry of its type

A binding read through `:Hot` writes the entry of `@Reactor`: `title` changes the state's `name`, and a write that
takes the reactor out of the view still commits. `remove` through the view removes the entry.

### Case description

```yaml
gesBlock: case
id: filtered-projection-verbs
sources:
  - name: filtered-projection-verbs.ges
    program: main
handles:
  schemas: ["schema :Heat as { name: :Text max 16, temperature: :Number integer between 0 and 1000, limit: :Number integer between 0 and 1000 }\nprojection :Hot of :Heat as { title: name, temperature } where temperature > limit\nhandle @Reactor of :Heat with id :Number integer between 0 and 255\n"]
  resolvers: []
  sources: [Reactor]
  access: { Reactor: writable }
  lists:
    - type: "Reactor"
      handles: ["@Reactor:1", "@Reactor:2", "@Reactor:3"]
  answers:
    - { handle: "@Reactor:1", record: ":Record('Heat', [name: 'Alpha', temperature: 300, limit: 200])" }
    - { handle: "@Reactor:2", record: ":Record('Heat', [name: 'Beta', temperature: 100, limit: 200])" }
    - { handle: "@Reactor:3", record: ":Record('Heat', [name: 'Gamma', temperature: 900, limit: 500])" }
```

### Source code under test

```ges
module main
on Cool(reactor as @Reactor(:Hot)) {
  let t be transaction {
    set reactor.title to 'Cooled'
    subtract 250 from reactor.temperature
  }
  emit Cooled(status: t.status, hot: @Reactor(:Hot)[:count])
}
on Check(reactor as @Reactor) { emit State(name: reactor.name, temperature: reactor.temperature) }
on Drop(reactor as @Reactor(:Hot)) {
  let t be transaction { remove reactor }
  emit Dropped(status: t.status, count: @Reactor[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| cool | Cool | completion | |
| check | Check | completion | |
| drop | Drop | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  cool:
    input:
      args:
        - name: reactor
          value: { type: ":Handle", value: "@Reactor:1" }
    local:
      - name: Cooled
        args:
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: hot, value: { type: ":Number.int64", value: "1" } }
  check:
    input:
      args:
        - name: reactor
          value: { type: ":Handle", value: "@Reactor:1" }
    local:
      - name: State
        args:
          - { name: name, value: { type: ":Text", value: "Cooled" } }
          - { name: temperature, value: { type: ":Number.int64", value: "50" } }
  drop:
    input:
      args:
        - name: reactor
          value: { type: ":Handle", value: "@Reactor:3" }
    local:
      - name: Dropped
        args:
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: count, value: { type: ":Number.int64", value: "2" } }
```
