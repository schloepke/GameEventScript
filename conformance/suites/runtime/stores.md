---
formatVersion: 1
suiteId: runtime.stores
title: Store reads in scripts
kind: scriptApi
level: scenario
categories: [conformance]
tags: [handles, stores, host]
---

# Store reads in scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify [store reads](../../../specs/Language.md#stores): `@X[:count]`, `@X[:keys]`, `@X[:values]` and
`@X[:entries]` over every object of a handle type, the same over the parts of one root with `@X(root)`, and a type whose
resolver does not enumerate ([Host runtime](../../../specs/HostRuntime.md#stores)). Each case declares its handle setup,
the stores read from files and the scripted listings in a `handles` block
([Markdown format](../../../specs/Conformance/MarkdownFormat.md#handle-setup)).

---

## Test: a store read from files lists its entries in key order

A store answers for its type: the count, the handles without version, the states with the schema defaults applied and
the `key`/`value` entries, all in key order.

### Case description

```yaml
gesBlock: case
id: store-read-from-files
sources:
  - name: store-read-from-files.ges
    program: main
handles:
  schemas: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: []
  stores:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy']\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
```

### Source code under test

```ges
module main
on Look {
  emit Out(count: @Hull[:count], keys: @Hull[:keys], values: @Hull[:values], entries: @Hull[:entries])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: count
            value: { type: ":Number.int64", value: "2" }
          - name: keys
            value: { type: ":List", items: [{ type: ":Handle", value: "@Hull:heavy" }, { type: ":Handle", value: "@Hull:light" }] }
          - name: values
            value: { type: ":List", items: [{ type: ":Hull", entries: [{ key: "armor", value: { type: ":Number.int64", value: "10" } }, { key: "name", value: { type: ":Text", value: "Heavy" } }] }, { type: ":Hull", entries: [{ key: "armor", value: { type: ":Number.int64", value: "20" } }, { key: "name", value: { type: ":Text", value: "Light" } }] }] }
          - name: entries
            value: { type: ":List", items: [{ type: ":Map", entries: [{ key: "key", value: { type: ":Handle", value: "@Hull:heavy" } }, { key: "value", value: { type: ":Hull", entries: [{ key: "armor", value: { type: ":Number.int64", value: "10" } }, { key: "name", value: { type: ":Text", value: "Heavy" } }] } }] }, { type: ":Map", entries: [{ key: "key", value: { type: ":Handle", value: "@Hull:light" } }, { key: "value", value: { type: ":Hull", entries: [{ key: "armor", value: { type: ":Number.int64", value: "20" } }, { key: "name", value: { type: ":Text", value: "Light" } }] } }] }] }
```

---

## Test: store values compose with collection selectors

A store read is a List: further selectors, `for` loops and members of each state work on it like on any List.

### Case description

```yaml
gesBlock: case
id: store-read-composes
sources:
  - name: store-read-composes.ges
    program: main
handles:
  schemas: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: []
  stores:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy']\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
```

### Source code under test

```ges
module main
on Look {
  for hull in @Hull[:values] {
    emit Hull(name: hull.name, armor: hull.armor)
  }
  emit Out(first: @Hull[:keys][:first], isEmpty: @Hull[:count] = 0)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: []
    local:
      - name: Hull
        args:
          - name: name
            value: { type: ":Text", value: "Heavy" }
          - name: armor
            value: { type: ":Number.int64", value: "10" }
      - name: Hull
        args:
          - name: name
            value: { type: ":Text", value: "Light" }
          - name: armor
            value: { type: ":Number.int64", value: "20" }
      - name: Out
        args:
          - name: first
            value: { type: ":Handle", value: "@Hull:heavy" }
          - name: isEmpty
            value: { type: ":Boolean", value: "false" }
```

---

## Test: the parts of one root

`@Ship(fleet)` lists the parts of one root as the resolver lists them, sorted by part and without version; their states
resolve like any state read. A root without a listing reads as nothing, and so does a value that is no handle of the root
type.

### Case description

```yaml
gesBlock: case
id: store-parts-of-root
sources:
  - name: store-parts-of-root.ges
    program: main
handles:
  schemas: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  lists:
    - type: "Ship"
      root: "@Fleet:1"
      handles: ["@Ship:1/7", "@Ship:1/3"]
  answers:
    - { handle: "@Ship:1/3", document: ":Schema(:Contact)\nlabel: 'Corvette'\n" }
    - { handle: "@Ship:1/7", document: ":Schema(:Contact)\nlabel: 'Frigate'\n" }
```

### Source code under test

```ges
module main
on Look(fleet as @Fleet, other as @Fleet, target as @Target) {
  emit Out(count: @Ship(fleet)[:count], keys: @Ship(fleet)[:keys], values: @Ship(fleet)[:values], unlisted: @Ship(other)[:count], wrong: @Ship(target)[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args:
        - name: fleet
          value: { type: ":Handle", value: "@Fleet:1" }
        - name: other
          value: { type: ":Handle", value: "@Fleet:2" }
        - name: target
          value: { type: ":Handle", value: "@Target:1" }
    local:
      - name: Out
        args:
          - name: count
            value: { type: ":Number.int64", value: "2" }
          - name: keys
            value: { type: ":List", items: [{ type: ":Handle", value: "@Ship:1/3" }, { type: ":Handle", value: "@Ship:1/7" }] }
          - name: values
            value: { type: ":List", items: [{ type: ":Contact", entries: [{ key: "label", value: { type: ":Text", value: "Corvette" } }] }, { type: ":Contact", entries: [{ key: "label", value: { type: ":Text", value: "Frigate" } }] }] }
          - name: unlisted
            value: { type: ":Nothing" }
          - name: wrong
            value: { type: ":Nothing" }
```

---

## Test: a type whose resolver does not enumerate reads as nothing

A resolver that answers state reads but lists no handles makes every store read of its type `nothing`, as does a type
without a resolver.

### Case description

```yaml
gesBlock: case
id: store-not-enumerable
sources:
  - name: store-not-enumerable.ges
    program: main
handles:
  schemas: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: ["Target"]
```

### Source code under test

```ges
module main
on Look {
  emit Out(count: @Target[:count], keys: @Target[:keys], values: @Target[:values], entries: @Target[:entries], none: @Hull[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: count
            value: { type: ":Nothing" }
          - name: keys
            value: { type: ":Nothing" }
          - name: values
            value: { type: ":Nothing" }
          - name: entries
            value: { type: ":Nothing" }
          - name: none
            value: { type: ":Nothing" }
```

---

## Test: an invalid listing stops the handler

A listing that holds a handle of another root, of another type or one handle twice ends the read with
`runtime.handleResolveFailed`.

### Case description

```yaml
gesBlock: case
id: store-invalid-listing
sources:
  - name: store-invalid-listing.ges
    program: main
handles:
  schemas: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32\nschema :Contact as { label: :Text max 16 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  lists:
    - type: "Ship"
      root: "@Fleet:1"
      handles: ["@Ship:1/3", "@Ship:2/4"]
    - type: "Target"
      handles: ["@Target:1", "@Target:1"]
```

### Source code under test

```ges
module main
on Parts(fleet as @Fleet) {
  emit Out(count: @Ship(fleet)[:count])
}
on Targets {
  emit Out(count: @Target[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| parts | Parts | completion | |
| targets | Targets | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  parts:
    input:
      args:
        - name: fleet
          value: { type: ":Handle", value: "@Fleet:1" }
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Ship"
        programName: "main"
        handlerName: "Parts(fleet)"
  targets:
    input:
      args: []
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Target"
        programName: "main"
        handlerName: "Targets()"
```

---

## Test: a lazy chain reads only the states it reaches

A store read that only feeds an iterator chain is a lazy source: the entries are read in key order as the chain reaches
them, so the chain stops after the first hit and never reads the third entry, which has no answer.

### Case description

```yaml
gesBlock: case
id: store-lazy-reads-on-demand
sources:
  - name: store-lazy-reads-on-demand.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: [Target]
  streams: [Target]
  lists:
    - type: "Target"
      handles: ["@Target:3", "@Target:1", "@Target:2"]
  answers:
    - { handle: "@Target:1", record: ":Record('Contact', [label: 'Alpha', strength: 4])" }
    - { handle: "@Target:2", record: ":Record('Contact', [label: 'Beta', strength: 9])" }
```

### Source code under test

```ges
module main
on Find {
  let hit be @Target[:values][:first c where c.label = 'Beta']
  emit Out(hit: hit.strength, count: @Target[:count], keys: @Target[:keys])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| find | Find | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  find:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: hit
            value: { type: ":Number.int64", value: "9" }
          - name: count
            value: { type: ":Number.int64", value: "3" }
          - name: keys
            value: { type: ":List", items: [{ type: ":Handle", value: "@Target:1" }, { type: ":Handle", value: "@Target:2" }, { type: ":Handle", value: "@Target:3" }] }
```

---

## Test: a let read only by the next statement reads lazily

A `let` bound to a store read that only the next statement iterates reads like a direct source: the chain stops after
the hit and never reads the third entry, which has no answer.

### Case description

```yaml
gesBlock: case
id: store-lazy-let-binding
sources:
  - name: store-lazy-let-binding.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  streams: [Target]
  lists:
    - type: "Target"
      handles: ["@Target:3", "@Target:1", "@Target:2"]
  answers:
    - { handle: "@Target:1", record: ":Record('Contact', [label: 'Alpha', strength: 4])" }
    - { handle: "@Target:2", record: ":Record('Contact', [label: 'Beta', strength: 9])" }
```

### Source code under test

```ges
module main
on Find {
  let all be @Target[:values]
  let hit be all[:first c where c.label = 'Beta']
  let keys be @Target[:keys]
  for key in keys { emit Seen(key: key) }
  emit Out(hit: hit.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| find | Find | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  find:
    input:
      args: []
    local:
      - name: Seen
        args:
          - name: key
            value: { type: ":Handle", value: "@Target:1" }
      - name: Seen
        args:
          - name: key
            value: { type: ":Handle", value: "@Target:2" }
      - name: Seen
        args:
          - name: key
            value: { type: ":Handle", value: "@Target:3" }
      - name: Out
        args:
          - name: hit
            value: { type: ":Number.int64", value: "9" }
```

---

## Test: a count and the keys read no state

`[:count]` and `[:keys]` list the handles without reading a single state, of the store and of one root's parts, even
from a source that enumerates states: none of the listed objects has an answer.

### Case description

```yaml
gesBlock: case
id: store-count-reads-no-state
sources:
  - name: store-count-reads-no-state.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: [Target, Ship]
  streams: [Target, Ship]
  lists:
    - type: "Target"
      handles: ["@Target:2", "@Target:1"]
    - type: "Ship"
      root: "@Fleet:1"
      handles: ["@Ship:1/7", "@Ship:1/3"]
```

### Source code under test

```ges
module main
on Count(fleet as @Fleet) {
  for target in @Target[:keys] {
    emit Seen(target: target)
  }
  emit Out(count: @Target[:count], parts: @Ship(fleet)[:count], first: @Ship(fleet)[:keys][:first])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| count | Count | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  count:
    input:
      args:
        - name: fleet
          value: { type: ":Handle", value: "@Fleet:1" }
    local:
      - name: Seen
        args:
          - name: target
            value: { type: ":Handle", value: "@Target:1" }
      - name: Seen
        args:
          - name: target
            value: { type: ":Handle", value: "@Target:2" }
      - name: Out
        args:
          - name: count
            value: { type: ":Number.int64", value: "2" }
          - name: parts
            value: { type: ":Number.int64", value: "2" }
          - name: first
            value: { type: ":Handle", value: "@Ship:1/3" }
```

---

## Test: a store file is a lazy source

A store the host reads from files enumerates its entries in key order: loops, chains and `[:argmax]` read them one by
one.

### Case description

```yaml
gesBlock: case
id: store-file-lazy-source
sources:
  - name: store-file-lazy-source.ges
    program: main
handles:
  schemas: ["schema :Hull as { name: :Text max 32, armor: :Number integer between 0 and 100 default 10 }\nhandle @Hull of :Hull with id :Text max 32\n"]
  resolvers: []
  stores:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light', armor: 20]\nheavy: [name: 'Heavy']\nmedium: [name: 'Medium', armor: 15]\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
```

### Source code under test

```ges
module main
on Look {
  for entry in @Hull[:entries] {
    emit Hull(key: entry.key, armor: entry.value.armor)
  }
  let strong be @Hull[:values][:first h where h.armor > 12]
  emit Out(strong: strong.name, best: @Hull[:argmax h => h.armor], weakest: @Hull[:argmin h => h.armor])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: []
    local:
      - name: Hull
        args:
          - name: key
            value: { type: ":Handle", value: "@Hull:heavy" }
          - name: armor
            value: { type: ":Number.int64", value: "10" }
      - name: Hull
        args:
          - name: key
            value: { type: ":Handle", value: "@Hull:light" }
          - name: armor
            value: { type: ":Number.int64", value: "20" }
      - name: Hull
        args:
          - name: key
            value: { type: ":Handle", value: "@Hull:medium" }
          - name: armor
            value: { type: ":Number.int64", value: "15" }
      - name: Out
        args:
          - name: strong
            value: { type: ":Text", value: "Light" }
          - name: best
            value: { type: ":Handle", value: "@Hull:light" }
          - name: weakest
            value: { type: ":Handle", value: "@Hull:heavy" }
```

---

## Test: the owner lists its source, a cache lists what it holds

On the owner a store read lists the authoritative source; a host that reads the type through a cache lists only the
entries its cache holds and reads their states from the copy, without waiting. A listed handle reads `.@resolved` as
the cache's held handles say.

### Case description

```yaml
gesBlock: case
id: store-owner-and-cache
sources:
  - name: store-owner-and-cache.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: [Target, Fleet]
  streams: [Target]
  caches: [Fleet]
  held: ["@Fleet:2"]
  lists:
    - type: "Target"
      handles: ["@Target:5", "@Target:4"]
    - type: "Fleet"
      handles: ["@Fleet:2", "@Fleet:1"]
  answers:
    - { handle: "@Target:4", record: ":Record('Contact', [label: 'Four', strength: 4])" }
    - { handle: "@Target:5", record: ":Record('Contact', [label: 'Five', strength: 5])" }
    - { handle: "@Fleet:1", record: ":Record('Contact', [label: 'Old', strength: 1])" }
    - { handle: "@Fleet:2", record: ":Record('Contact', [label: 'Kept', strength: 2])" }
```

### Source code under test

```ges
module main
on Look {
  for target in @Target[:values] {
    emit Owned(label: target.label)
  }
  for entry in @Fleet[:entries] {
    emit Cached(fleet: entry.key, label: entry.value.label, resolved: entry.key.@resolved)
  }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: []
    local:
      - name: Owned
        args:
          - name: label
            value: { type: ":Text", value: "Four" }
      - name: Owned
        args:
          - name: label
            value: { type: ":Text", value: "Five" }
      - name: Cached
        args:
          - name: fleet
            value: { type: ":Handle", value: "@Fleet:1" }
          - name: label
            value: { type: ":Text", value: "Old" }
          - name: resolved
            value: { type: ":Boolean", value: "false" }
      - name: Cached
        args:
          - name: fleet
            value: { type: ":Handle", value: "@Fleet:2" }
          - name: label
            value: { type: ":Text", value: "Kept" }
          - name: resolved
            value: { type: ":Boolean", value: "false" }
```

---

## Test: a writable source shows its own commits at once and outside changes with the next report

A writable source that enumerates shows the host's own commit to the next read at once, in the same handler, and a
change from outside the host when it is reported; the enumeration shows the reported batch.

### Case description

```yaml
gesBlock: case
id: store-writable-source-enumerates
sources:
  - name: store-writable-source-enumerates.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  streams: [Target]
  access: { Target: writable }
  lists:
    - type: "Target"
      handles: ["@Target:9", "@Target:3"]
  answers:
    - { handle: "@Target:3", record: ":Record('Contact', [label: 'Alpha', strength: 42])" }
    - { handle: "@Target:9", record: ":Record('Contact', [label: 'Omega', strength: 1])" }
stepActions:
  reported:
    - reportChanges:
        - { handle: "@Target:9", kind: changed, record: ":Record('Contact', [label: 'Omega', strength: 5])" }
      expectResult: true
```

### Source code under test

```ges
module main
on Scan {
  emit Out(strengths: @Target[:values][:select c => c.strength])
}
on Commit(target as @Target) {
  let result be transaction { set target.strength to 7 }
  emit Out(status: result.status, strengths: @Target[:values][:select c => c.strength])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| scan | Scan | completion | |
| commit | Commit | completion | |
| reported | Scan | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  scan:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: strengths
            value: { type: ":List", items: [{ type: ":Number.int64", value: "42" }, { type: ":Number.int64", value: "1" }] }
  commit:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Out
        args:
          - name: status
            value: { type: ":Tag", value: "applied" }
          - name: strengths
            value: { type: ":List", items: [{ type: ":Number.int64", value: "7" }, { type: ":Number.int64", value: "1" }] }
  reported:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: strengths
            value: { type: ":List", items: [{ type: ":Number.int64", value: "7" }, { type: ":Number.int64", value: "5" }] }
```

---

## Test: an enumeration out of key order stops the handler

An enumerating source that yields one handle twice, or a handle of another root, ends the read with
`runtime.handleResolveFailed`, also when the read is lazy.

### Case description

```yaml
gesBlock: case
id: store-invalid-enumeration
sources:
  - name: store-invalid-enumeration.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: [Target, Ship]
  streams: [Target, Ship]
  lists:
    - type: "Target"
      handles: ["@Target:1", "@Target:1"]
    - type: "Ship"
      root: "@Fleet:1"
      handles: ["@Ship:1/3", "@Ship:2/4"]
  answers:
    - { handle: "@Target:1", record: ":Record('Contact', [label: 'Alpha', strength: 4])" }
    - { handle: "@Ship:1/3", record: ":Record('Contact', [label: 'Bow', strength: 3])" }
    - { handle: "@Ship:2/4", record: ":Record('Contact', [label: 'Stern', strength: 4])" }
```

### Source code under test

```ges
module main
on Targets {
  for target in @Target[:values] {
    emit Seen(label: target.label)
  }
}
on Parts(fleet as @Fleet) {
  emit Out(parts: @Ship(fleet)[:values])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| targets | Targets | completion | |
| parts | Parts | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  targets:
    input:
      args: []
    local:
      - name: Seen
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Target"
        programName: "main"
        handlerName: "Targets()"
  parts:
    input:
      args:
        - name: fleet
          value: { type: ":Handle", value: "@Fleet:1" }
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Ship"
        programName: "main"
        handlerName: "Parts(fleet)"
```

---

## Test: a store read through a filtered projection lists only its members

`@X(:P)` reads the store through a projection: the handles carry the view, the states are projected, and a filtered
projection lists only the entries that pass its rules, eagerly and lazily, while an unfiltered one lists them all. The
rule reads `limit`, which the projection leaves out.

### Case description

```yaml
gesBlock: case
id: store-filtered-projection
sources:
  - name: store-filtered-projection.ges
    program: main
handles:
  schemas: ["schema :Heat as { name: :Text max 16, temperature: :Number integer between 0 and 1000, limit: :Number integer between 0 and 1000 }\nprojection :Overheating of :Heat as { name, temperature } where temperature > limit\nprojection :Label of :Heat as { name }\nhandle @Reactor of :Heat with id :Text max 16\n"]
  resolvers: []
  stores:
    files:
      - root: "content"
        path: "reactors.gesd"
        text: ":Store(@Reactor)\nalpha: [name: 'Alpha', temperature: 300, limit: 200]\nbeta: [name: 'Beta', temperature: 100, limit: 200]\ngamma: [name: 'Gamma', temperature: 900, limit: 500]\n"
    stores:
      - type: "Reactor"
        roots:
          - name: "content"
            path: "reactors.gesd"
```

### Source code under test

```ges
module main
on Look {
  for reactor in @Reactor(:Overheating)[:values] {
    emit Hot(name: reactor.name)
  }
  emit Out(count: @Reactor(:Overheating)[:count], keys: @Reactor(:Overheating)[:keys], first: @Reactor(:Overheating)[:values][:first], labels: @Reactor(:Label)[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: []
    local:
      - name: Hot
        args:
          - name: name
            value: { type: ":Text", value: "Alpha" }
      - name: Hot
        args:
          - name: name
            value: { type: ":Text", value: "Gamma" }
      - name: Out
        args:
          - name: count
            value: { type: ":Number.int64", value: "2" }
          - name: keys
            value: { type: ":List", items: [{ type: ":Handle", value: "@Reactor:alpha" }, { type: ":Handle", value: "@Reactor:gamma" }] }
          - name: first
            value: { type: ":Overheating", entries: [{ key: "name", value: { type: ":Text", value: "Alpha" } }, { key: "temperature", value: { type: ":Number.int64", value: "300" } }] }
          - name: labels
            value: { type: ":Number.int64", value: "3" }
```

---

## Test: a handle outside a filtered projection reads as nothing

A handle passed to a filtered projection is checked against the rule with the current state: a member passes with the
view, a non-member passes as `nothing`, and so does a Record or handle converted with `as`.

### Case description

```yaml
gesBlock: case
id: store-filtered-membership
sources:
  - name: store-filtered-membership.ges
    program: main
handles:
  schemas: ["schema :Heat as { name: :Text max 16, temperature: :Number integer between 0 and 1000, limit: :Number integer between 0 and 1000 }\nprojection :Overheating of :Heat as { name, temperature } where temperature > limit\nhandle @Reactor of :Heat with id :Text max 16\n"]
  resolvers: []
  stores:
    files:
      - root: "content"
        path: "reactors.gesd"
        text: ":Store(@Reactor)\nalpha: [name: 'Alpha', temperature: 300, limit: 200]\nbeta: [name: 'Beta', temperature: 100, limit: 200]\n"
    stores:
      - type: "Reactor"
        roots:
          - name: "content"
            path: "reactors.gesd"
```

### Source code under test

```ges
module main
on Check(hot as @Reactor, cold as @Reactor) {
  emit View(member: hot, outside: cold)
  emit Data(data: (cold as :Heat) as :Overheating, kept: (hot as :Heat) as :Overheating, direct: cold as :Overheating)
}
on View(member as @Reactor(:Overheating), outside as @Reactor(:Overheating)) {
  emit Out(temperature: member.temperature, outside: outside)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| check | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  check:
    input:
      args:
        - name: hot
          value: { type: ":Handle", value: "@Reactor:alpha" }
        - name: cold
          value: { type: ":Handle", value: "@Reactor:beta" }
    local:
      - name: View
        args:
          - name: member
            value: { type: ":Handle", value: "@Reactor:alpha" }
          - name: outside
            value: { type: ":Handle", value: "@Reactor:beta" }
      - name: Data
        args:
          - name: data
            value: { type: ":Nothing" }
          - name: kept
            value: { type: ":Overheating", entries: [{ key: "name", value: { type: ":Text", value: "Alpha" } }, { key: "temperature", value: { type: ":Number.int64", value: "300" } }] }
          - name: direct
            value: { type: ":Nothing" }
      - name: Out
        args:
          - name: temperature
            value: { type: ":Number.int64", value: "300" }
          - name: outside
            value: { type: ":Nothing" }
```
