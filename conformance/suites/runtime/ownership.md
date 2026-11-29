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
`#readOnly` on a type only a read-only source serves and with `#notOwned` on a type no source serves, and the
[standard host library](../../../specs/Language.md#standard-libraries) reads the host's own storage.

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
on Seen(target as @Target) {
  let before be target.strength
  let watching be emit on change of target Changed()
  let result be transaction { set target.strength to 7 }
  emit Out(before: before, status: result.status, after: target.strength, label: target.label, watching: watching)
}
on Read(target as @Target) { emit Out(after: target.strength) }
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
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local:
      - { name: Out, args: [{ name: after, value: { type: ":Number.int64", value: "7" } }] }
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

## Test: a reset clears the host's own storage and leaves native sources alone

One block writes an internal store and a writable source together. After `Reset()` the internal store is empty, while
the source still holds what the block committed to it.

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
  let result be transaction { set @Unit(1).hp to 10; set target.strength to 7 }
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
