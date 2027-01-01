---
formatVersion: 1
suiteId: runtime.store-loading
title: Loading store documents into a host
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, documents]
---

# Loading store documents into a host

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: 0.7.0**

These cases verify [loading stores](../../../specs/HostRuntime.md#loading-stores): a store document replaces the
entries of the requested types as one ordinary transaction, reads internal types against the Program that declares them
([Documents](../../../specs/Documents.md#reading-a-store)), fires the creation, change and removal sends of the
replaced entries and is refused where a block could not write or the host is not idle. They also verify [printing stores](../../../specs/HostRuntime.md#printing-stores):
the printed text of the owned types loads back into the same entries, and a print of a type the host does not own or
from a host callback is refused.

---

## Test: an internal type is read against its Program

The entries take the defaults of the state's record, a field equal to its default may be omitted, and the load is one
transaction with an `@Transaction` entry.

### Case description

```yaml
gesBlock: case
id: store-load-internal-type
sources:
  - name: store-load-internal-type.ges
    program: main
stepActions:
  look:
    - loadStores: { document: ":Store(@Unit)\n1: [hp: 30, name: 'One']\n2: [name: 'Two']\n" }
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, name: :Text default '' }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Look {
  emit Out(keys: @Unit[:keys], hp: @Unit(1).hp, name: @Unit(2).name, other: @Unit(2).hp, logged: @Transaction[:count], status: @Transaction(1).status)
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
          - name: keys
            value: { type: ":List", items: [{ type: ":Handle", value: "@Unit:1" }, { type: ":Handle", value: "@Unit:2" }] }
          - { name: hp, value: { type: ":Number.int64", value: "30" } }
          - { name: name, value: { type: ":Text", value: "Two" } }
          - { name: other, value: { type: ":Number.int64", value: "50" } }
          - { name: logged, value: { type: ":Number.int64", value: "1" } }
          - { name: status, value: { type: ":Tag", value: "applied" } }
```

---

## Test: a key outside the declared range or a broken field rule loads nothing

An id outside the handle's range is `store.invalidId` at the key, a List longer than its field's bound is
`document.outOfRange`, and a bare name keeps its plain reading error, since an internal type has no schema that reads
names; no load starts a transaction.

### Case description

```yaml
gesBlock: case
id: store-load-internal-rules
sources:
  - name: store-load-internal-rules.ges
    program: main
stepActions:
  look:
    - loadStores: { document: ":Store(@Unit)\n1: [hp: 30]\n100: [hp: 1]\n" }
      expectError: { phase: store, code: store.invalidId, line: 3, column: 1 }
    - loadStores: { document: ":Store(@Unit)\n1: [tags: ['a', 'b', 'c']]\n" }
      expectError: { phase: store, code: document.outOfRange }
    - loadStores: { document: ":Store(@Unit)\n1: [hp: level]\n" }
      expectError: { phase: store, code: document.unquotedText, line: 2, column: 9 }
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Look {
  emit Out(count: @Unit[:count], logged: @Transaction[:count])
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
          - { name: count, value: { type: ":Number.int64", value: "0" } }
          - { name: logged, value: { type: ":Number.int64", value: "0" } }
```

---

## Test: several types load as one commit and a failing type loads nothing

A document of two types replaces both in one transaction. A later document whose second type cannot be read loads
neither type, and a load of only `@Squad` leaves `@Unit` untouched. A requested type the header does not name is
`store.typeNotInHeader`.

### Case description

```yaml
gesBlock: case
id: store-load-several-types
sources:
  - name: store-load-several-types.ges
    program: main
stepActions:
  first:
    - loadStores: { document: ":Store(@Unit, @Squad)\n@Unit {\n  1: [hp: 5]\n  2: [hp: 6]\n}\n@Squad {\n  1: [size: 3]\n}\n" }
      expectResult: true
  second:
    - loadStores: { document: ":Store(@Unit, @Squad)\n@Unit {\n  3: [hp: 7]\n}\n@Squad {\n  1: [weight: 3]\n}\n" }
      expectError: { phase: store, code: document.unknownField, line: 6, column: 7 }
    - loadStores: { document: ":Store(@Unit, @Squad)\n@Unit {\n  3: [hp: 7]\n}\n@Squad {\n  2: [size: 4]\n}\n", types: [Squad] }
      expectResult: true
    - loadStores: { document: ":Store(@Unit)\n3: [hp: 7]\n", types: [Squad] }
      expectError: { phase: store, code: store.typeNotInHeader, line: 1, column: 1 }
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
record :Squad as { size: :Number default 0 }
handle @Squad of :Squad with id :Number integer between 1 and 9
on Look {
  emit Out(units: @Unit[:keys], squads: @Squad[:keys], logged: @Transaction[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Look | completion | |
| second | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: units
            value: { type: ":List", items: [{ type: ":Handle", value: "@Unit:1" }, { type: ":Handle", value: "@Unit:2" }] }
          - name: squads
            value: { type: ":List", items: [{ type: ":Handle", value: "@Squad:1" }] }
          - { name: logged, value: { type: ":Number.int64", value: "1" } }
  second:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: units
            value: { type: ":List", items: [{ type: ":Handle", value: "@Unit:1" }, { type: ":Handle", value: "@Unit:2" }] }
          - name: squads
            value: { type: ":List", items: [{ type: ":Handle", value: "@Squad:2" }] }
          - { name: logged, value: { type: ":Number.int64", value: "2" } }
```

---

## Test: a load replaces a store and fires its sends

Entry 1 is removed, entry 2 changes and entry 3 is created, which is a change too; the watchers of the store fire after the load like after a
block. A second load of the same entries changes nothing and fires no change.

### Case description

```yaml
gesBlock: case
id: store-load-fires-sends
sources:
  - name: store-load-fires-sends.ges
    program: main
stepActions:
  load:
    - loadStores: { document: ":Store(@Unit)\n2: [hp: 30]\n3: [hp: 40]\n" }
      expectResult: true
  again:
    - loadStores: { document: ":Store(@Unit)\n2: [hp: 30]\n3: [hp: 40]\n" }
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Seed {
  transaction { set @Unit(1).hp to 10; set @Unit(2).hp to 20 }
  emit on every creation of @Unit as unit named 'created' Created(unit: unit)
  emit on every change of @Unit as unit named 'changed' Changed(unit: unit)
  emit on every removal of @Unit as unit named 'removed' Removed(unit: unit)
}
on Look {
  emit Out(keys: @Unit[:keys], hp: @Unit(2).hp)
}
on Created(unit as @Unit) { emit Seen(kind: 'created', unit: unit) }
on Changed(unit as @Unit) { emit Seen(kind: 'changed', unit: unit) }
on Removed(unit as @Unit) { emit Seen(kind: 'removed', unit: unit) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seed | Seed | completion | |
| load | Look | completion | |
| again | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seed:
    input:
      args: []
  load:
    input:
      args: []
    local:
      - { name: Created, args: [{ name: unit, value: { type: ":Handle", value: "@Unit:3" } }] }
      - { name: Changed, args: [{ name: unit, value: { type: ":Handle", value: "@Unit:2" } }] }
      - { name: Changed, args: [{ name: unit, value: { type: ":Handle", value: "@Unit:3" } }] }
      - { name: Removed, args: [{ name: unit, value: { type: ":Handle", value: "@Unit:1" } }] }
      - name: Seen
        args:
          - { name: kind, value: { type: ":Text", value: created } }
          - { name: unit, value: { type: ":Handle", value: "@Unit:3" } }
      - name: Seen
        args:
          - { name: kind, value: { type: ":Text", value: changed } }
          - { name: unit, value: { type: ":Handle", value: "@Unit:2" } }
      - name: Seen
        args:
          - { name: kind, value: { type: ":Text", value: changed } }
          - { name: unit, value: { type: ":Handle", value: "@Unit:3" } }
      - name: Seen
        args:
          - { name: kind, value: { type: ":Text", value: removed } }
          - { name: unit, value: { type: ":Handle", value: "@Unit:1" } }
      - name: Out
        args:
          - name: keys
            value: { type: ":List", items: [{ type: ":Handle", value: "@Unit:2" }, { type: ":Handle", value: "@Unit:3" }] }
          - { name: hp, value: { type: ":Number.int64", value: "30" } }
  again:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: keys
            value: { type: ":List", items: [{ type: ":Handle", value: "@Unit:2" }, { type: ":Handle", value: "@Unit:3" }] }
          - { name: hp, value: { type: ":Number.int64", value: "30" } }
```

---

## Test: a load over the storage limit loads nothing

The commit checks the storage limit like a block's; the rejected load keeps the store and logs its reason.

### Case description

```yaml
gesBlock: case
id: store-load-storage-limit
sources:
  - name: store-load-storage-limit.ges
    program: main
stepActions:
  look:
    - setStorageLimit: "64"
      expectResult: true
    - loadStores: { document: ":Store(@Unit)\n1: [name: 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa']\n2: [name: 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb']\n" }
      expectResult: false
```

### Source code under test

```ges
module main
record :Unit as { name: :Text default '' }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Look {
  emit Out(count: @Unit[:count], logged: @Transaction[:count], reason: @Transaction(1).reason)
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
          - { name: count, value: { type: ":Number.int64", value: "0" } }
          - { name: logged, value: { type: ":Number.int64", value: "1" } }
          - { name: reason, value: { type: ":Tag", value: "storageLimit" } }
```

---

## Test: a load or a print from a host callback is refused

A native handler runs while the host pumps, so its load and its print are refused and nothing changes.

### Case description

```yaml
gesBlock: case
id: store-load-from-callback
sources:
  - name: store-load-from-callback.ges
    program: main
nativeHandlers:
  - id: loader
    message: Load
    actions:
      - loadStores: { document: ":Store(@Unit)\n1: [hp: 5]\n" }
        expectResult: false
      - printStores: {}
        expectResult: false
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go { emit Load() }
on Look { emit Out(count: @Unit[:count], logged: @Transaction[:count]) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args: []
    local:
      - { name: Load }
  look:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: count, value: { type: ":Number.int64", value: "0" } }
          - { name: logged, value: { type: ":Number.int64", value: "0" } }
```

---

## Test: a read-only or cached type refuses a load

A load into a type only a read-only source serves is rejected with `#readOnly`, a load into a cached type with
`#notOwned`; both are logged transactions that change nothing.

### Case description

```yaml
gesBlock: case
id: store-load-refused-types
sources:
  - name: store-load-refused-types.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Drone of :Contact with id :Number integer between 0 and 255\n"]
  resolvers: [Target, Drone]
  access: { Target: readOnly }
  caches: [Drone]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  look:
    - loadStores: { document: ":Store(@Target)\n3: [label: 'Beta', strength: 1]\n" }
      expectResult: false
    - loadStores: { document: ":Store(@Drone)\n3: [label: 'Beta', strength: 1]\n" }
      expectResult: false
```

### Source code under test

```ges
module main
on Look(target as @Target) {
  emit Out(strength: target.strength, first: @Transaction(1).reason, second: @Transaction(2).reason)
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
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local:
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
          - { name: first, value: { type: ":Tag", value: "readOnly" } }
          - { name: second, value: { type: ":Tag", value: "notOwned" } }
```

---

## Test: a writable native source takes a load as one commit

The source lists entries 3 and 9; the load keeps 3 with new fields, removes 9 and creates 5, and the source answers
the loaded states.

### Case description

```yaml
gesBlock: case
id: store-load-writable-source
sources:
  - name: store-load-writable-source.ges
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
stepActions:
  look:
    - loadStores: { document: ":Store(@Target)\n3: [label: 'Alpha', strength: 7]\n5: [label: 'Five', strength: 5]\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(kept as @Target, gone as @Target, fresh as @Target) {
  emit Out(kept: kept.strength, gone: gone.label has value, fresh: fresh.label, status: @Transaction(1).status)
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
        - { name: kept, value: { type: ":Handle", value: "@Target:3" } }
        - { name: gone, value: { type: ":Handle", value: "@Target:9" } }
        - { name: fresh, value: { type: ":Handle", value: "@Target:5" } }
    local:
      - name: Out
        args:
          - { name: kept, value: { type: ":Number.int64", value: "7" } }
          - { name: gone, value: { type: ":Boolean", value: false } }
          - { name: fresh, value: { type: ":Text", value: "Five" } }
          - { name: status, value: { type: ":Tag", value: "applied" } }
```

---

## Test: a source that fails rejects a load

A writable native source that cannot resolve a current entry rejects the load with `#sourceFailed` and changes nothing; the next load
reads the source again.

### Case description

```yaml
gesBlock: case
id: store-load-source-fails
sources:
  - name: store-load-source-fails.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  lists:
    - type: "Target"
      handles: ["@Target:3"]
  answers:
    - { handle: "@Target:3", fail: true }
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  look:
    - loadStores: { document: ":Store(@Target)\n3: [label: 'Alpha', strength: 7]\n" }
      expectResult: false
    - loadStores: { document: ":Store(@Target)\n3: [label: 'Alpha', strength: 7]\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(target as @Target) {
  emit Out(first: @Transaction(1).reason, second: @Transaction(2).status, now: target.strength)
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
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local:
      - name: Out
        args:
          - { name: first, value: { type: ":Tag", value: "sourceFailed" } }
          - { name: second, value: { type: ":Tag", value: "applied" } }
          - { name: now, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: an invalid answer of a source rejects a load

A state that breaks a field rule of the schema is no answer, so the load ends with `#sourceFailed` like a failure of the source.

### Case description

```yaml
gesBlock: case
id: store-load-source-answers-wrong
sources:
  - name: store-load-source-answers-wrong.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  sources: [Target]
  access: { Target: writable }
  lists:
    - type: "Target"
      handles: ["@Target:3"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 101\n" }
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  look:
    - loadStores: { document: ":Store(@Target)\n3: [label: 'Alpha', strength: 7]\n" }
      expectResult: false
    - loadStores: { document: ":Store(@Target)\n3: [label: 'Alpha', strength: 7]\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(target as @Target) {
  emit Out(first: @Transaction(1).reason, second: @Transaction(2).status, now: target.strength)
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
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local:
      - name: Out
        args:
          - { name: first, value: { type: ":Tag", value: "sourceFailed" } }
          - { name: second, value: { type: ":Tag", value: "applied" } }
          - { name: now, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: printed stores load back into the same entries

The print covers both internal types; after a reset empties the stores, loading the printed text restores every entry,
fields left at their default included, as one transaction.

### Case description

```yaml
gesBlock: case
id: store-print-load-back
sources:
  - name: store-print-load-back.ges
    program: main
stepActions:
  look:
    - printStores: {}
      expectResult: true
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50, name: :Text default '' }
record :Squad as { size: :Number default 1 }
handle @Unit of :Unit with id :Number integer between 1 and 99
handle @Squad of :Squad with id :Number integer between 1 and 99
on Fill {
  transaction { set @Unit(2).hp to 30; set @Unit(3).name to "Three's"; set @Squad(1).size to 4 }
}
on Look {
  emit Out(units: @Unit[:keys], hp: @Unit(2).hp, name: @Unit(3).name, defaulted: @Unit(3).hp, size: @Squad(1).size, logged: @Transaction[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: []
    local: []
  look:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: units
            value: { type: ":List", items: [{ type: ":Handle", value: "@Unit:2" }, { type: ":Handle", value: "@Unit:3" }] }
          - { name: hp, value: { type: ":Number.int64", value: "30" } }
          - { name: name, value: { type: ":Text", value: "Three's" } }
          - { name: defaulted, value: { type: ":Number.int64", value: "50" } }
          - { name: size, value: { type: ":Number.int64", value: "4" } }
          - { name: logged, value: { type: ":Number.int64", value: "1" } }
```

---

## Test: stores print and load after a fault inside a transaction block

The extension call fails after the block's first verb, so the handler ends inside the block. The block writes nothing and
is closed at once: the stores print and load right afterwards, its key stays free and the next block starts clean.

### Case description

```yaml
gesBlock: case
id: store-print-after-fault
sources:
  - name: store-print-after-fault.ges
    program: main
stepActions:
  look:
    - printStores: {}
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module blockfault
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Fill {
  transaction { set @Count(2).n to 5 }
}
on Break {
  let result be transaction keyed by 'once' {
    add 1 to @Count(2).n
    set @Count(3).n to :test.fail()
  }
  emit Out(reason: result.reason)
}
on Look {
  let result be transaction keyed by 'once' { add 1 to @Count(3).n }
  emit Out(second: @Count(2).n, third: @Count(3).n, id: result.@id as :Text, logged: @Transaction[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| break | Break | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: []
    local: []
  break:
    input:
      args: []
    local: []
    diagnostics:
      - phase: runtime
        programName: "blockfault"
        handlerName: "Break()"
        code: runtime.extensionCallFailed
  look:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: second, value: { type: ":Number.int64", value: "5" } }
          - { name: third, value: { type: ":Number.int64", value: "1" } }
          - { name: id, value: { type: ":Text", value: "3" } }
          - { name: logged, value: { type: ":Number.int64", value: "3" } }
```

---

## Test: stores print and load after a runtime limit inside a transaction block

The step limit stops the handler inside its block, which writes nothing and is closed at once, as after a fault.

### Case description

```yaml
gesBlock: case
id: store-print-after-limit
runtimeLimits:
  maxExecutionSteps: 60
sources:
  - name: store-print-after-limit.ges
    program: main
stepActions:
  look:
    - printStores: {}
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Fill {
  transaction { set @Count(2).n to 5 }
}
on Break {
  let result be transaction keyed by 'once' {
    add 1 to @Count(2).n
    for step from 1 to 100 { add 1 to @Count(3).n }
  }
  emit Out(reason: result.reason)
}
on Look {
  let result be transaction keyed by 'once' { add 1 to @Count(3).n }
  emit Out(second: @Count(2).n, third: @Count(3).n, id: result.@id as :Text, logged: @Transaction[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| break | Break | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: []
    local: []
  break:
    input:
      args: []
    local: []
    runtimeLimits:
      include:
        - name: "MaxExecutionSteps"
  look:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: second, value: { type: ":Number.int64", value: "5" } }
          - { name: third, value: { type: ":Number.int64", value: "1" } }
          - { name: id, value: { type: ":Text", value: "3" } }
          - { name: logged, value: { type: ":Number.int64", value: "3" } }
```

---

## Test: a type with a state schema loads and prints bare names

Fields that read names load them bare; the print writes them bare again, nested records as Maps, and loads back into the
same entries. A block that writes a type value checks it against the field's bound.

### Case description

```yaml
gesBlock: case
id: store-load-bare-names
sources:
  - name: store-load-bare-names.ges
    program: main
handles:
  schemas: ["schema :GeneratorState as { level: :Percentage, mode: :Tag(#eco, #boost) }\nhandle @Generator of :GeneratorState with id :Number integer between 0 and 7\nmessage SetLevel(level: :Percentage)\nmessage Stop()\nmessages GeneratorActions as (SetLevel, Stop)\nschema :ViewState as { source: :Type handle, actions: :HandlerSet optional, body: :Node optional }\nschema :Node as { path: :Text max 64 path in source optional, send: :Handler in actions optional }\nhandle @View of :ViewState with id :Text max 32\n"]
  resolvers: []
  sources: [View]
  access: { View: writable }
  lists:
    - type: "View"
      handles: []
  answers: []
stepActions:
  look:
    - loadStores: { document: ":Store(@View)\nmain: [body: [path: level, send: SetLevel(level)], source: @Generator, actions: GeneratorActions]\n" }
      expectResult: true
    - printStores: { types: [View] }
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(view as @View) {
  emit Out(source: view.source, actions: view.actions, path: view.body.path, send: view.body.send, logged: @Transaction[:count])
}
on Write(view as @View) {
  let wrong be transaction { set view.source to :Type(:Number) }
  let right be transaction { set view.source to :Type(@View) }
  emit Out(wrong: wrong.status, reason: wrong.reason, right: right.status, source: view.source)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |
| write | Write | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args:
        - { name: view, value: { type: ":Handle", value: "@View:main" } }
    local:
      - name: Out
        args:
          - { name: source, value: { type: ":Type", value: "@Generator" } }
          - { name: actions, value: { type: ":HandlerSet", value: ":HandlerSet(SetLevel(level), Stop())" } }
          - { name: path, value: { type: ":Text", value: "level" } }
          - { name: send, value: { type: ":Handler", value: ":Handler(SetLevel(level))" } }
          - { name: logged, value: { type: ":Number.int64", value: "2" } }
  write:
    input:
      args:
        - { name: view, value: { type: ":Handle", value: "@View:main" } }
    local:
      - name: Out
        args:
          - { name: wrong, value: { type: ":Tag", value: "rejected" } }
          - { name: reason, value: { type: ":Tag", value: "fieldRule" } }
          - { name: right, value: { type: ":Tag", value: "applied" } }
          - { name: source, value: { type: ":Type", value: "@View" } }
```

---

## Test: a state with geometry prints and loads back

A Box, Poly or Disc field prints as the Map of its corners, the List of its points and the Map of its centre and radius,
as a document writes them, so the printed store loads back into the same entries.

### Case description

```yaml
gesBlock: case
id: store-print-geometry
sources:
  - name: store-print-geometry.ges
    program: main
handles:
  schemas: ["schema :ZoneState as { area: :Box(m), outline: :Poly(m), reach: :Disc(m) }\nhandle @Zone of :ZoneState with id :Text max 32\n"]
  resolvers: []
  sources: [Zone]
  access: { Zone: writable }
  lists:
    - type: "Zone"
      handles: []
  answers: []
stepActions:
  look:
    - loadStores: { document: ":Store(@Zone)\nnorth: [area: [lower: :Point(0m, 0m), upper: :Point(4m, 2m)], outline: [:Point(0m, 0m), :Point(4m, 0m), :Point(0m, 2m)], reach: [center: :Point(1m, 1m), radius: 3m]]\n" }
      expectResult: true
    - printStores: { types: [Zone] }
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(zone as @Zone) {
  emit Out(upper: zone.area.upper, center: zone.reach.center, radius: zone.reach.radius)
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
        - { name: zone, value: { type: ":Handle", value: "@Zone:north" } }
    local:
      - name: Out
        args:
          - { name: upper, value: { type: ":Point", x: "4", y: "2", z: "0", unit: ":meter" } }
          - { name: center, value: { type: ":Point", x: "1", y: "1", z: "0", unit: ":meter" } }
          - { name: radius, value: { type: ":Quantity.int64", value: "3", unit: ":meter" } }
```

---

## Test: a state with a block form prints blocks and loads back

With blocks, the records of a state schema with a block form print as blocks inside the entry's Map, so the printed store
loads back into the same entries.

### Case description

```yaml
gesBlock: case
id: store-print-blocks
sources:
  - name: store-print-blocks.ges
    program: main
handles:
  schemas: ["tags :Kind as (#column, #row, #text, #spacer)\nschema :Node as {\n  kind: :Kind block word\n  path: :Text max 32 optional block value\n  gap: :Number integer between 0 and 8 optional\n  children: :List(:Node) max 8 depth 4 optional block body\n}\nschema :ViewState as { body: :Node }\nhandle @View of :ViewState with id :Text max 32\n"]
  resolvers: []
  sources: [View]
  access: { View: writable }
  lists:
    - type: "View"
      handles: []
  answers: []
stepActions:
  look:
    - loadStores: { document: ":Store(@View)\nmain: [body: [kind: #column, gap: 2, children: [[kind: #row, path: 'rows', children: [[kind: #text, path: 'label']]], [kind: #spacer]]]]\n" }
      expectResult: true
    - printStores: { types: [View], blocks: true }
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(view as @View) {
  emit Out(kind: view.body.kind, gap: view.body.gap, row: view.body.children[1].path, text: view.body.children[1].children[1].path, spacer: view.body.children[2].kind, logged: @Transaction[:count])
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
        - { name: view, value: { type: ":Handle", value: "@View:main" } }
    local:
      - name: Out
        args:
          - { name: kind, value: { type: ":Tag", value: "column" } }
          - { name: gap, value: { type: ":Number.int64", value: "2" } }
          - { name: row, value: { type: ":Text", value: "rows" } }
          - { name: text, value: { type: ":Text", value: "label" } }
          - { name: spacer, value: { type: ":Tag", value: "spacer" } }
          - { name: logged, value: { type: ":Number.int64", value: "2" } }
```

---

## Test: a handle whose entry a transaction removed prints and loads back

A transaction may remove an entry another entry still names; the printed handle names a missing entry, and the load
takes it back unchanged, so the field still holds the handle and reading through it yields `nothing`.

### Case description

```yaml
gesBlock: case
id: store-print-dangling-handle
sources:
  - name: store-print-dangling-handle.ges
    program: main
stepActions:
  look:
    - printStores: {}
      expectResult: true
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
record :Squad as { leader: @Unit }
handle @Unit of :Unit with id :Number integer between 1 and 99
handle @Squad of :Squad with id :Number integer between 1 and 99
on Fill {
  transaction { set @Unit(2).hp to 30; set @Squad(1).leader to @Unit(2) }
  transaction { remove @Unit(2) }
}
on Look {
  emit Out(units: @Unit[:count], leader: @Squad(1).leader, hp: @Squad(1).leader.hp)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: []
    local: []
  look:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: units, value: { type: ":Number.int64", value: "0" } }
          - { name: leader, value: { type: ":Handle", value: "@Unit:2" } }
          - { name: hp, value: { type: ":Nothing" } }
```

---

## Test: a part whose root a transaction removed prints and loads back

Removing a root keeps its parts; the print writes the part under its missing root, and the load takes it back instead
of reporting `store.unknownReference`.

### Case description

```yaml
gesBlock: case
id: store-print-missing-root
sources:
  - name: store-print-missing-root.ges
    program: main
stepActions:
  look:
    - printStores: {}
      expectResult: true
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
record :Part as { mass: :Number default 1 }
handle @Unit of :Unit with id :Number integer between 1 and 99
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
on Fill {
  transaction { set @Unit(2).hp to 30; set @Unit(3).hp to 40; set @Part(@Unit(2), 1).mass to 4 }
  transaction { remove @Unit(2) }
}
on Look {
  emit Out(units: @Unit[:count], parts: @Part[:count], mass: @Part(@Unit(2), 1).mass)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: []
    local: []
  look:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: units, value: { type: ":Number.int64", value: "1" } }
          - { name: parts, value: { type: ":Number.int64", value: "1" } }
          - { name: mass, value: { type: ":Number.int64", value: "4" } }
```

---

## Test: Text ids that differ in their Unicode scalars load back as separate entries

`é` as one scalar and `e` with a combining acute are different ids, which the print keeps and the load reads back
as two entries.

### Case description

```yaml
gesBlock: case
id: store-print-scalar-ids
sources:
  - name: store-print-scalar-ids.ges
    program: main
stepActions:
  look:
    - printStores: {}
      expectResult: true
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
record :Label as { size: :Number default 0 }
handle @Tag of :Label with id :Text max 16
on Fill(one as :Text, two as :Text) {
  transaction { set @Tag(one).size to 1; set @Tag(two).size to 2 }
}
on Look(one as :Text, two as :Text) {
  emit Out(tags: @Tag[:count], one: @Tag(one).size, two: @Tag(two).size)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: [{ name: one, value: { type: ":Text", value: "é" } }, { name: two, value: { type: ":Text", value: "é" } }]
    local: []
  look:
    input:
      args: [{ name: one, value: { type: ":Text", value: "é" } }, { name: two, value: { type: ":Text", value: "é" } }]
    local:
      - name: Out
        args:
          - { name: tags, value: { type: ":Number.int64", value: "2" } }
          - { name: one, value: { type: ":Number.int64", value: "1" } }
          - { name: two, value: { type: ":Number.int64", value: "2" } }
```

---

## Test: a print without names holds the host's own storage and loads back

The host keeps the internal type `@Unit`, the external type `@Drone` and a parked conflict, beside the writable source of
`@Target` and the read-only one of `@Probe`. The print without names holds the first three, so the load changes one source and
commits; the print of every owned type does not load back, since it names a read-only source, and neither does one of own storage
and the writable source whose entries both change (`#severalSources`). *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-print-own-storage
sources:
  - name: store-print-own-storage.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\nhandle @Drone of :Contact with id :Number integer between 0 and 255\nhandle @Probe of :Contact with id :Number integer between 0 and 255\n"]
  resolvers: [Target, Probe]
  sources: [Target]
  storage: [Drone]
  access: { Target: writable, Drone: writable, Probe: readOnly }
  lists:
    - { type: Target, handles: ["@Target:3"] }
    - { type: Probe, handles: ["@Probe:5"] }
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Probe:5", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 7\n" }
stepActions:
  fill:
    - submitChangeRequest:
        author: 4
        transaction: 6
        operations: [{ verb: set, type: Target, entry: "@Target:3", path: label, value: "'Gamma'", base: "bytes:00" }]
      expectResult: true
  look:
    - printStores: {}
      expectResult: true
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
  refused:
    - printStores: { types: [Conflict, Drone, Probe, Target, Unit] }
      expectResult: true
    - loadStores: { printed: true }
      expectResult: false
    - printStores: { types: [Target, Unit] }
      expectResult: true
  mixed:
    - loadStores: { printed: true }
      expectResult: false
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Fill(drone as @Drone) {
  transaction { set @Unit(2).hp to 30; set drone.label to 'Seven'; set drone.strength to 1 }
}
on Change(target as @Target) {
  transaction { set @Unit(2).hp to 31 }
  transaction { set target.strength to 43 }
}
on Look(drone as @Drone, target as @Target, probe as @Probe) {
  emit Out(hp: @Unit(2).hp, drone: drone.label, parked: @Conflict[:count], target: target.strength, probe: probe.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| look | Look | completion | |
| refused | Change | completion | |
| mixed | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: [{ name: drone, value: { type: ":Handle", value: "@Drone:7" } }]
    local: []
  look:
    input:
      args: [{ name: drone, value: { type: ":Handle", value: "@Drone:7" } }, { name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: probe, value: { type: ":Handle", value: "@Probe:5" } }]
    local:
      - name: Out
        args:
          - { name: hp, value: { type: ":Number.int64", value: "30" } }
          - { name: drone, value: { type: ":Text", value: "Seven" } }
          - { name: parked, value: { type: ":Number.int64", value: "1" } }
          - { name: target, value: { type: ":Number.int64", value: "42" } }
          - { name: probe, value: { type: ":Number.int64", value: "7" } }
  refused:
    input:
      args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }]
    local: []
  mixed:
    input:
      args: [{ name: drone, value: { type: ":Handle", value: "@Drone:7" } }, { name: target, value: { type: ":Handle", value: "@Target:3" } }, { name: probe, value: { type: ":Handle", value: "@Probe:5" } }]
    local:
      - name: Out
        args:
          - { name: hp, value: { type: ":Number.int64", value: "31" } }
          - { name: drone, value: { type: ":Text", value: "Seven" } }
          - { name: parked, value: { type: ":Number.int64", value: "1" } }
          - { name: target, value: { type: ":Number.int64", value: "43" } }
          - { name: probe, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: a print of a type the host does not own is refused

An unknown type, a cached type and `@Transaction` are refused; a type only a read-only source serves prints before its
first report.

### Case description

```yaml
gesBlock: case
id: store-print-refused-types
sources:
  - name: store-print-refused-types.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Drone of :Contact with id :Number integer between 0 and 255\n"]
  resolvers: [Target, Drone]
  access: { Target: readOnly }
  caches: [Drone]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
stepActions:
  look:
    - printStores: { types: [Missing] }
      expectResult: false
    - printStores: { types: [Drone] }
      expectResult: false
    - printStores: { types: [Transaction] }
      expectResult: false
    - printStores: { types: [Target] }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(target as @Target) { emit Out(strength: target.strength) }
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
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local:
      - name: Out
        args:
          - { name: strength, value: { type: ":Number.int64", value: "42" } }
```

---

## Test: names under `or first` and `when` are checked when a document loads

A load checks each entry against its own List as any document is checked: a name its List does not declare and a first
name an empty List lacks load nothing. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-load-conditional-names
sources:
  - name: store-load-conditional-names.ges
    program: main
handles:
  schemas: ["schema :View as {\n  slots: :List(:Slot) max 4\n  kind: :Tag(#slot, #fill)\n  slot: :Tag max 8 name in slots or first when kind (#slot) optional\n}\nschema :Slot as { name: :Tag max 8 key }\nhandle @View of :View with id :Number integer between 0 and 99\n"]
  resolvers: []
  storage: [View]
stepActions:
  look:
    - loadStores: { document: ":Store(@View)\n1: [slots: [[name: #a]], kind: #fill, slot: #b]\n2: [slots: [[name: #a]], kind: #slot, slot: #b]\n" }
      expectError: { phase: store, code: document.unknownName, line: 3, column: 45 }
    - loadStores: { document: ":Store(@View)\n1: [slots: [], kind: #slot]\n" }
      expectError: { phase: store, code: document.unknownName, line: 2, column: 4 }
    - loadStores: { document: ":Store(@View)\n1: [slots: [], kind: #fill, slot: #b]\n2: [slots: [[name: #a]], kind: #slot]\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Look {
  emit Out(count: @View[:count])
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
          - { name: count, value: { type: ":Number.int64", value: "2" } }
```

---

## Test: names in other entries are not checked when a document loads

A load takes a document whose names no longer fit the entries they are meant for, as a printed store may hold them after
a commit; only reading a store compares them. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-load-entry-names
sources:
  - name: store-load-entry-names.ges
    program: main
handles:
  schemas: ["schema :View as {\n  slots: :List(:Slot) max 4 default []\n  view: @View optional\n  fills: :List(:Slot) max 4 covering view.slots by name optional\n}\nschema :Slot as { name: :Tag max 8 key }\nhandle @View of :View with id :Number integer between 0 and 99\n"]
  resolvers: []
  storage: [View]
stepActions:
  look:
    - loadStores: { document: ":Store(@View)\n1: [slots: [[name: #a]]]\n2: [view: @1, fills: [[name: #b]]]\n3: [fills: [[name: #c]]]\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Look {
  emit Out(count: @View[:count])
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
          - { name: count, value: { type: ":Number.int64", value: "3" } }
```

---

## Test: a restricted handle takes every entry when a document loads

A load takes a handle whose entry does not pass the rule of its projection, as a printed store may hold it after a commit;
only reading a store tests the rule. *Since: 0.7.0.*

### Case description

```yaml
gesBlock: case
id: store-load-restricted-handles
sources:
  - name: store-load-restricted-handles.ges
    program: main
handles:
  schemas: ["schema :View as {\n  size: :Number default 0\n  view: @View in :Big optional\n}\nprojection :Big of :View where size > 10\nhandle @View of :View with id :Number integer between 0 and 99\n"]
  resolvers: []
  storage: [View]
stepActions:
  look:
    - loadStores: { document: ":Store(@View)\n1: [size: 5]\n2: [view: @1]\n3: [size: 20, view: @3]\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Look {
  emit Out(count: @View[:count])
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
          - { name: count, value: { type: ":Number.int64", value: "3" } }
```

---

## Test: a required field that takes nothing keeps it in the stored state

A field `:Number | :Nothing` holds `nothing` in the state whether the document says so or leaves it out, also in the record
of a record default, and with and without computed fields. A block writes the entry like any other, the print leaves the
field out like every `nothing`, and the printed text loads back into the same state. An optional field without a value is no
part of the state.

### Case description

```yaml
gesBlock: case
id: store-load-required-nothing
sources:
  - name: store-load-required-nothing.ges
    program: main
handles:
  schemas: ["schema :Inner as { n: :Number | :Nothing, k: :Number default 1 }\nschema :Plain as { a: :Number | :Nothing, o: :Number optional, b: :Number default 0, inner: :Inner default [k: 2] }\nschema :Counted as {\n  a: :Number | :Nothing, o: :Number optional, b: :Number default 0, inner: :Inner default [k: 2]\n  c: :Number computed by b + 1\n}\nhandle @Plain of :Plain with id :Number integer between 0 and 9\nhandle @Counted of :Counted with id :Number integer between 0 and 9 versioned by revision\n"]
  resolvers: []
  storage: [Plain, Counted]
  access: { Plain: writable, Counted: writable }
stepActions:
  loaded:
    - loadStores: { document: ":Store(@Counted, @Plain)\n@Counted {\n  1: [b: 3]\n  2: [a: nothing, b: 3]\n  3: [a: 7]\n}\n@Plain {\n  1: [b: 3]\n  2: [a: nothing, b: 3]\n}\n" }
      expectResult: true
  printed:
    - printStores: {}
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(plain as @Plain, counted as @Counted) {
  emit Out(plain: plain as :Plain, counted: counted as :Counted)
}
on Write(plain as @Plain, counted as @Counted) {
  let first be transaction { add 1 to plain.b }
  let second be transaction { add 1 to counted.b }
  emit Out(first: first.reason, second: second.reason, plain: plain as :Plain, counted: counted as :Counted)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| loaded | Look | completion | |
| given | Look | completion | |
| written | Write | completion | |
| printed | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  loaded:
    input:
      args:
        - { name: plain, value: { type: ":Handle", value: "@Plain:1" } }
        - { name: counted, value: { type: ":Handle", value: "@Counted:1" } }
    local:
      - name: Out
        args:
          - { name: plain, value: { type: ":Plain", entries: [{ key: a, value: { type: ":Nothing" } }, { key: b, value: { type: ":Number.int64", value: "3" } }, { key: inner, value: { type: ":Inner", entries: [{ key: k, value: { type: ":Number.int64", value: "2" } }, { key: n, value: { type: ":Nothing" } }] } }] } }
          - { name: counted, value: { type: ":Counted", entries: [{ key: a, value: { type: ":Nothing" } }, { key: b, value: { type: ":Number.int64", value: "3" } }, { key: c, value: { type: ":Number.int64", value: "4" } }, { key: inner, value: { type: ":Inner", entries: [{ key: k, value: { type: ":Number.int64", value: "2" } }, { key: n, value: { type: ":Nothing" } }] } }] } }
  given:
    input:
      args:
        - { name: plain, value: { type: ":Handle", value: "@Plain:2" } }
        - { name: counted, value: { type: ":Handle", value: "@Counted:2" } }
    local:
      - name: Out
        args:
          - { name: plain, value: { type: ":Plain", entries: [{ key: a, value: { type: ":Nothing" } }, { key: b, value: { type: ":Number.int64", value: "3" } }, { key: inner, value: { type: ":Inner", entries: [{ key: k, value: { type: ":Number.int64", value: "2" } }, { key: n, value: { type: ":Nothing" } }] } }] } }
          - { name: counted, value: { type: ":Counted", entries: [{ key: a, value: { type: ":Nothing" } }, { key: b, value: { type: ":Number.int64", value: "3" } }, { key: c, value: { type: ":Number.int64", value: "4" } }, { key: inner, value: { type: ":Inner", entries: [{ key: k, value: { type: ":Number.int64", value: "2" } }, { key: n, value: { type: ":Nothing" } }] } }] } }
  written:
    input:
      args:
        - { name: plain, value: { type: ":Handle", value: "@Plain:1" } }
        - { name: counted, value: { type: ":Handle", value: "@Counted:1" } }
    local:
      - name: Out
        args:
          - { name: first, value: { type: ":Nothing" } }
          - { name: second, value: { type: ":Nothing" } }
          - { name: plain, value: { type: ":Plain", entries: [{ key: a, value: { type: ":Nothing" } }, { key: b, value: { type: ":Number.int64", value: "4" } }, { key: inner, value: { type: ":Inner", entries: [{ key: k, value: { type: ":Number.int64", value: "2" } }, { key: n, value: { type: ":Nothing" } }] } }] } }
          - { name: counted, value: { type: ":Counted", entries: [{ key: a, value: { type: ":Nothing" } }, { key: b, value: { type: ":Number.int64", value: "4" } }, { key: c, value: { type: ":Number.int64", value: "5" } }, { key: inner, value: { type: ":Inner", entries: [{ key: k, value: { type: ":Number.int64", value: "2" } }, { key: n, value: { type: ":Nothing" } }] } }] } }
  printed:
    input:
      args:
        - { name: plain, value: { type: ":Handle", value: "@Plain:1" } }
        - { name: counted, value: { type: ":Handle", value: "@Counted:1" } }
    local:
      - name: Out
        args:
          - { name: plain, value: { type: ":Plain", entries: [{ key: a, value: { type: ":Nothing" } }, { key: b, value: { type: ":Number.int64", value: "4" } }, { key: inner, value: { type: ":Inner", entries: [{ key: k, value: { type: ":Number.int64", value: "2" } }, { key: n, value: { type: ":Nothing" } }] } }] } }
          - { name: counted, value: { type: ":Counted", entries: [{ key: a, value: { type: ":Nothing" } }, { key: b, value: { type: ":Number.int64", value: "4" } }, { key: c, value: { type: ":Number.int64", value: "5" } }, { key: inner, value: { type: ":Inner", entries: [{ key: k, value: { type: ":Number.int64", value: "2" } }, { key: n, value: { type: ":Nothing" } }] } }] } }
```

---

## Test: a Map of a Map or Flags alternative stays a Map beside a schema

The first alternative that holds a Map without a type name decides, also in the stored state: a Map that `:Map` or
`:Flags` took is no Record of the schema beside it, with its computed fields or without the keys the schema lacks. A Record
of the schema stays one, a block that writes another field keeps both, and the printed text loads back into the same state.

### Case description

```yaml
gesBlock: case
id: store-load-map-beside-schema
sources:
  - name: store-load-map-beside-schema.ges
    program: main
handles:
  schemas: ["schema :Leaf as { a: :Number, twice: :Number computed by a * 2 }\nschema :Part as { free: :Map | :Leaf, late: :Leaf | :Map }\nschema :Plain as { flags: :Flags(#a, #b) | :Leaf, items: :List(:Map | :Leaf) max 4, part: :Part, b: :Number default 0 }\nhandle @Plain of :Plain with id :Number integer between 0 and 9\n"]
  resolvers: []
  storage: [Plain]
  access: { Plain: writable }
stepActions:
  loaded:
    - loadStores: { document: ":Store(@Plain)\n@Plain {\n  1: [flags: [a: true], items: [[a: 1], :Record(\"Leaf\", [a: 2]), [k: 3]], part: [free: [a: 4], late: [k: 5]]]\n  2: [flags: [a: 6], items: [], part: [free: :Record(\"Leaf\", [a: 7]), late: [a: 8]]]\n}\n" }
      expectResult: true
  printed:
    - printStores: {}
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(plain as @Plain) {
  emit Out(flags: plain.flags, items: plain.items, part: plain.part)
}
on Write(plain as @Plain) {
  let block be transaction { add 1 to plain.b }
  emit Out(reason: block.reason, flags: plain.flags, items: plain.items, part: plain.part)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| loaded | Look | completion | |
| schema | Look | completion | |
| written | Write | completion | |
| printed | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  loaded:
    input:
      args:
        - { name: plain, value: { type: ":Handle", value: "@Plain:1" } }
    local:
      - name: Out
        args:
          - { name: flags, value: { type: ":Map", entries: [{ key: a, value: { type: ":Boolean", value: true } }] } }
          - { name: items, value: { type: ":List", items: [{ type: ":Map", entries: [{ key: a, value: { type: ":Number.int64", value: "1" } }] }, { type: ":Leaf", entries: [{ key: a, value: { type: ":Number.int64", value: "2" } }, { key: twice, value: { type: ":Number.int64", value: "4" } }] }, { type: ":Map", entries: [{ key: k, value: { type: ":Number.int64", value: "3" } }] }] } }
          - { name: part, value: { type: ":Part", entries: [{ key: free, value: { type: ":Map", entries: [{ key: a, value: { type: ":Number.int64", value: "4" } }] } }, { key: late, value: { type: ":Map", entries: [{ key: k, value: { type: ":Number.int64", value: "5" } }] } }] } }
  schema:
    input:
      args:
        - { name: plain, value: { type: ":Handle", value: "@Plain:2" } }
    local:
      - name: Out
        args:
          - { name: flags, value: { type: ":Leaf", entries: [{ key: a, value: { type: ":Number.int64", value: "6" } }, { key: twice, value: { type: ":Number.int64", value: "12" } }] } }
          - { name: items, value: { type: ":List", items: [] } }
          - { name: part, value: { type: ":Part", entries: [{ key: free, value: { type: ":Leaf", entries: [{ key: a, value: { type: ":Number.int64", value: "7" } }, { key: twice, value: { type: ":Number.int64", value: "14" } }] } }, { key: late, value: { type: ":Leaf", entries: [{ key: a, value: { type: ":Number.int64", value: "8" } }, { key: twice, value: { type: ":Number.int64", value: "16" } }] } }] } }
  written:
    input:
      args:
        - { name: plain, value: { type: ":Handle", value: "@Plain:1" } }
    local:
      - name: Out
        args:
          - { name: reason, value: { type: ":Nothing" } }
          - { name: flags, value: { type: ":Map", entries: [{ key: a, value: { type: ":Boolean", value: true } }] } }
          - { name: items, value: { type: ":List", items: [{ type: ":Map", entries: [{ key: a, value: { type: ":Number.int64", value: "1" } }] }, { type: ":Leaf", entries: [{ key: a, value: { type: ":Number.int64", value: "2" } }, { key: twice, value: { type: ":Number.int64", value: "4" } }] }, { type: ":Map", entries: [{ key: k, value: { type: ":Number.int64", value: "3" } }] }] } }
          - { name: part, value: { type: ":Part", entries: [{ key: free, value: { type: ":Map", entries: [{ key: a, value: { type: ":Number.int64", value: "4" } }] } }, { key: late, value: { type: ":Map", entries: [{ key: k, value: { type: ":Number.int64", value: "5" } }] } }] } }
  printed:
    input:
      args:
        - { name: plain, value: { type: ":Handle", value: "@Plain:1" } }
    local:
      - name: Out
        args:
          - { name: flags, value: { type: ":Map", entries: [{ key: a, value: { type: ":Boolean", value: true } }] } }
          - { name: items, value: { type: ":List", items: [{ type: ":Map", entries: [{ key: a, value: { type: ":Number.int64", value: "1" } }] }, { type: ":Leaf", entries: [{ key: a, value: { type: ":Number.int64", value: "2" } }, { key: twice, value: { type: ":Number.int64", value: "4" } }] }, { type: ":Map", entries: [{ key: k, value: { type: ":Number.int64", value: "3" } }] }] } }
          - { name: part, value: { type: ":Part", entries: [{ key: free, value: { type: ":Map", entries: [{ key: a, value: { type: ":Number.int64", value: "4" } }] } }, { key: late, value: { type: ":Map", entries: [{ key: k, value: { type: ":Number.int64", value: "5" } }] } }] } }
```

---

## Test: a load of many entries keeps the key order and replaces the store

A document of a hundred entries, written in the order of its keys' texts, fills the store in the order of the Numbers. A second one,
written backwards on one line, removes some entries, changes some, keeps the others and adds new ones between and behind them. A
document that repeats a key far behind the first loads nothing.

### Case description

```yaml
gesBlock: case
id: store-load-many-entries
sources:
  - name: store-load-many-entries.ges
    program: main
stepActions:
  first:
    - loadStores: { document: ":Store(@Unit)\n1: [hp: 1]\n10: [hp: 10]\n100: [hp: 100]\n11: [hp: 11]\n12: [hp: 12]\n13: [hp: 13]\n14: [hp: 14]\n15: [hp: 15]\n16: [hp: 16]\n17: [hp: 17]\n18: [hp: 18]\n19: [hp: 19]\n2: [hp: 2]\n20: [hp: 20]\n21: [hp: 21]\n22: [hp: 22]\n23: [hp: 23]\n24: [hp: 24]\n25: [hp: 25]\n26: [hp: 26]\n27: [hp: 27]\n28: [hp: 28]\n29: [hp: 29]\n3: [hp: 3]\n30: [hp: 30]\n31: [hp: 31]\n32: [hp: 32]\n33: [hp: 33]\n34: [hp: 34]\n35: [hp: 35]\n36: [hp: 36]\n37: [hp: 37]\n38: [hp: 38]\n39: [hp: 39]\n4: [hp: 4]\n40: [hp: 40]\n41: [hp: 41]\n42: [hp: 42]\n43: [hp: 43]\n44: [hp: 44]\n45: [hp: 45]\n46: [hp: 46]\n47: [hp: 47]\n48: [hp: 48]\n49: [hp: 49]\n5: [hp: 5]\n50: [hp: 50]\n51: [hp: 51]\n52: [hp: 52]\n53: [hp: 53]\n54: [hp: 54]\n55: [hp: 55]\n56: [hp: 56]\n57: [hp: 57]\n58: [hp: 58]\n59: [hp: 59]\n6: [hp: 6]\n60: [hp: 60]\n61: [hp: 61]\n62: [hp: 62]\n63: [hp: 63]\n64: [hp: 64]\n65: [hp: 65]\n66: [hp: 66]\n67: [hp: 67]\n68: [hp: 68]\n69: [hp: 69]\n7: [hp: 7]\n70: [hp: 70]\n71: [hp: 71]\n72: [hp: 72]\n73: [hp: 73]\n74: [hp: 74]\n75: [hp: 75]\n76: [hp: 76]\n77: [hp: 77]\n78: [hp: 78]\n79: [hp: 79]\n8: [hp: 8]\n80: [hp: 80]\n81: [hp: 81]\n82: [hp: 82]\n83: [hp: 83]\n84: [hp: 84]\n85: [hp: 85]\n86: [hp: 86]\n87: [hp: 87]\n88: [hp: 88]\n89: [hp: 89]\n9: [hp: 9]\n90: [hp: 90]\n91: [hp: 91]\n92: [hp: 92]\n93: [hp: 93]\n94: [hp: 94]\n95: [hp: 95]\n96: [hp: 96]\n97: [hp: 97]\n98: [hp: 98]\n99: [hp: 99]\n" }
      expectResult: true
  second:
    - loadStores: { document: ":Store(@Unit)\n130: [hp: 230], 128: [hp: 128], 127: [hp: 127], 125: [hp: 225], 124: [hp: 124], 122: [hp: 122], 121: [hp: 121], 119: [hp: 119], 118: [hp: 118], 116: [hp: 116], 115: [hp: 215], 113: [hp: 113], 112: [hp: 112], 110: [hp: 210], 109: [hp: 109], 107: [hp: 107], 106: [hp: 106], 104: [hp: 104], 103: [hp: 103], 101: [hp: 101], 100: [hp: 200], 98: [hp: 98], 97: [hp: 97], 95: [hp: 195], 94: [hp: 94], 92: [hp: 92], 91: [hp: 91], 89: [hp: 89], 88: [hp: 88], 86: [hp: 86], 85: [hp: 185], 83: [hp: 83], 82: [hp: 82], 80: [hp: 180], 79: [hp: 79], 77: [hp: 77], 76: [hp: 76], 74: [hp: 74], 73: [hp: 73], 71: [hp: 71], 70: [hp: 170], 68: [hp: 68], 67: [hp: 67], 65: [hp: 165], 64: [hp: 64], 62: [hp: 62], 61: [hp: 61], 59: [hp: 59], 58: [hp: 58], 56: [hp: 56], 55: [hp: 155], 53: [hp: 53], 52: [hp: 52], 50: [hp: 150], 49: [hp: 49], 47: [hp: 47], 46: [hp: 46], 44: [hp: 44], 43: [hp: 43], 41: [hp: 41], 40: [hp: 140], 38: [hp: 38], 37: [hp: 37], 35: [hp: 135], 34: [hp: 34], 32: [hp: 32], 31: [hp: 31], 30: [hp: 130], 29: [hp: 29], 28: [hp: 28], 27: [hp: 27], 26: [hp: 26], 25: [hp: 125], 24: [hp: 24], 23: [hp: 23], 22: [hp: 22], 21: [hp: 21], 20: [hp: 120], 19: [hp: 19], 18: [hp: 18], 17: [hp: 17], 16: [hp: 16], 15: [hp: 115], 14: [hp: 14], 13: [hp: 13], 12: [hp: 12], 11: [hp: 11], 10: [hp: 110], 9: [hp: 9], 8: [hp: 8], 7: [hp: 7], 6: [hp: 6], 5: [hp: 105], 4: [hp: 4], 3: [hp: 3], 2: [hp: 2], 1: [hp: 1]\n" }
      expectResult: true
  repeated:
    - loadStores: { document: ":Store(@Unit)\n1: [hp: 1]\n10: [hp: 10]\n100: [hp: 100]\n11: [hp: 11]\n12: [hp: 12]\n13: [hp: 13]\n14: [hp: 14]\n15: [hp: 15]\n16: [hp: 16]\n17: [hp: 17]\n18: [hp: 18]\n19: [hp: 19]\n2: [hp: 2]\n20: [hp: 20]\n21: [hp: 21]\n22: [hp: 22]\n23: [hp: 23]\n24: [hp: 24]\n25: [hp: 25]\n26: [hp: 26]\n27: [hp: 27]\n28: [hp: 28]\n29: [hp: 29]\n3: [hp: 3]\n30: [hp: 30]\n31: [hp: 31]\n32: [hp: 32]\n33: [hp: 33]\n34: [hp: 34]\n35: [hp: 35]\n36: [hp: 36]\n37: [hp: 37]\n38: [hp: 38]\n39: [hp: 39]\n4: [hp: 4]\n40: [hp: 40]\n41: [hp: 41]\n42: [hp: 42]\n43: [hp: 43]\n44: [hp: 44]\n45: [hp: 45]\n46: [hp: 46]\n47: [hp: 47]\n48: [hp: 48]\n49: [hp: 49]\n5: [hp: 5]\n50: [hp: 50]\n51: [hp: 51]\n52: [hp: 52]\n53: [hp: 53]\n54: [hp: 54]\n55: [hp: 55]\n56: [hp: 56]\n57: [hp: 57]\n58: [hp: 58]\n59: [hp: 59]\n6: [hp: 6]\n60: [hp: 60]\n61: [hp: 61]\n62: [hp: 62]\n63: [hp: 63]\n64: [hp: 64]\n65: [hp: 65]\n66: [hp: 66]\n67: [hp: 67]\n68: [hp: 68]\n69: [hp: 69]\n7: [hp: 7]\n70: [hp: 70]\n71: [hp: 71]\n72: [hp: 72]\n73: [hp: 73]\n74: [hp: 74]\n75: [hp: 75]\n76: [hp: 76]\n77: [hp: 77]\n78: [hp: 78]\n79: [hp: 79]\n8: [hp: 8]\n80: [hp: 80]\n81: [hp: 81]\n82: [hp: 82]\n83: [hp: 83]\n84: [hp: 84]\n85: [hp: 85]\n86: [hp: 86]\n87: [hp: 87]\n88: [hp: 88]\n89: [hp: 89]\n9: [hp: 9]\n90: [hp: 90]\n91: [hp: 91]\n92: [hp: 92]\n93: [hp: 93]\n94: [hp: 94]\n95: [hp: 95]\n96: [hp: 96]\n97: [hp: 97]\n98: [hp: 98]\n99: [hp: 99]\n7: [hp: 1]" }
      expectError: { phase: store, code: store.duplicateId, line: 102, column: 1 }
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0 }
handle @Unit of :Unit with id :Number integer between 1 and 999
on Look {
  emit Out(entries: @Unit[:keys][:fold text be '', unit => text + (unit as :Text) + '=' + unit.hp + ' '])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Look | completion | |
| second | Look | completion | |
| repeated | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: entries, value: { type: ":Text", value: "@Unit:1=1 @Unit:2=2 @Unit:3=3 @Unit:4=4 @Unit:5=5 @Unit:6=6 @Unit:7=7 @Unit:8=8 @Unit:9=9 @Unit:10=10 @Unit:11=11 @Unit:12=12 @Unit:13=13 @Unit:14=14 @Unit:15=15 @Unit:16=16 @Unit:17=17 @Unit:18=18 @Unit:19=19 @Unit:20=20 @Unit:21=21 @Unit:22=22 @Unit:23=23 @Unit:24=24 @Unit:25=25 @Unit:26=26 @Unit:27=27 @Unit:28=28 @Unit:29=29 @Unit:30=30 @Unit:31=31 @Unit:32=32 @Unit:33=33 @Unit:34=34 @Unit:35=35 @Unit:36=36 @Unit:37=37 @Unit:38=38 @Unit:39=39 @Unit:40=40 @Unit:41=41 @Unit:42=42 @Unit:43=43 @Unit:44=44 @Unit:45=45 @Unit:46=46 @Unit:47=47 @Unit:48=48 @Unit:49=49 @Unit:50=50 @Unit:51=51 @Unit:52=52 @Unit:53=53 @Unit:54=54 @Unit:55=55 @Unit:56=56 @Unit:57=57 @Unit:58=58 @Unit:59=59 @Unit:60=60 @Unit:61=61 @Unit:62=62 @Unit:63=63 @Unit:64=64 @Unit:65=65 @Unit:66=66 @Unit:67=67 @Unit:68=68 @Unit:69=69 @Unit:70=70 @Unit:71=71 @Unit:72=72 @Unit:73=73 @Unit:74=74 @Unit:75=75 @Unit:76=76 @Unit:77=77 @Unit:78=78 @Unit:79=79 @Unit:80=80 @Unit:81=81 @Unit:82=82 @Unit:83=83 @Unit:84=84 @Unit:85=85 @Unit:86=86 @Unit:87=87 @Unit:88=88 @Unit:89=89 @Unit:90=90 @Unit:91=91 @Unit:92=92 @Unit:93=93 @Unit:94=94 @Unit:95=95 @Unit:96=96 @Unit:97=97 @Unit:98=98 @Unit:99=99 @Unit:100=100 " } }
  second:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: entries, value: { type: ":Text", value: "@Unit:1=1 @Unit:2=2 @Unit:3=3 @Unit:4=4 @Unit:5=105 @Unit:6=6 @Unit:7=7 @Unit:8=8 @Unit:9=9 @Unit:10=110 @Unit:11=11 @Unit:12=12 @Unit:13=13 @Unit:14=14 @Unit:15=115 @Unit:16=16 @Unit:17=17 @Unit:18=18 @Unit:19=19 @Unit:20=120 @Unit:21=21 @Unit:22=22 @Unit:23=23 @Unit:24=24 @Unit:25=125 @Unit:26=26 @Unit:27=27 @Unit:28=28 @Unit:29=29 @Unit:30=130 @Unit:31=31 @Unit:32=32 @Unit:34=34 @Unit:35=135 @Unit:37=37 @Unit:38=38 @Unit:40=140 @Unit:41=41 @Unit:43=43 @Unit:44=44 @Unit:46=46 @Unit:47=47 @Unit:49=49 @Unit:50=150 @Unit:52=52 @Unit:53=53 @Unit:55=155 @Unit:56=56 @Unit:58=58 @Unit:59=59 @Unit:61=61 @Unit:62=62 @Unit:64=64 @Unit:65=165 @Unit:67=67 @Unit:68=68 @Unit:70=170 @Unit:71=71 @Unit:73=73 @Unit:74=74 @Unit:76=76 @Unit:77=77 @Unit:79=79 @Unit:80=180 @Unit:82=82 @Unit:83=83 @Unit:85=185 @Unit:86=86 @Unit:88=88 @Unit:89=89 @Unit:91=91 @Unit:92=92 @Unit:94=94 @Unit:95=195 @Unit:97=97 @Unit:98=98 @Unit:100=200 @Unit:101=101 @Unit:103=103 @Unit:104=104 @Unit:106=106 @Unit:107=107 @Unit:109=109 @Unit:110=210 @Unit:112=112 @Unit:113=113 @Unit:115=215 @Unit:116=116 @Unit:118=118 @Unit:119=119 @Unit:121=121 @Unit:122=122 @Unit:124=124 @Unit:125=225 @Unit:127=127 @Unit:128=128 @Unit:130=230 " } }
  repeated:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: entries, value: { type: ":Text", value: "@Unit:1=1 @Unit:2=2 @Unit:3=3 @Unit:4=4 @Unit:5=105 @Unit:6=6 @Unit:7=7 @Unit:8=8 @Unit:9=9 @Unit:10=110 @Unit:11=11 @Unit:12=12 @Unit:13=13 @Unit:14=14 @Unit:15=115 @Unit:16=16 @Unit:17=17 @Unit:18=18 @Unit:19=19 @Unit:20=120 @Unit:21=21 @Unit:22=22 @Unit:23=23 @Unit:24=24 @Unit:25=125 @Unit:26=26 @Unit:27=27 @Unit:28=28 @Unit:29=29 @Unit:30=130 @Unit:31=31 @Unit:32=32 @Unit:34=34 @Unit:35=135 @Unit:37=37 @Unit:38=38 @Unit:40=140 @Unit:41=41 @Unit:43=43 @Unit:44=44 @Unit:46=46 @Unit:47=47 @Unit:49=49 @Unit:50=150 @Unit:52=52 @Unit:53=53 @Unit:55=155 @Unit:56=56 @Unit:58=58 @Unit:59=59 @Unit:61=61 @Unit:62=62 @Unit:64=64 @Unit:65=165 @Unit:67=67 @Unit:68=68 @Unit:70=170 @Unit:71=71 @Unit:73=73 @Unit:74=74 @Unit:76=76 @Unit:77=77 @Unit:79=79 @Unit:80=180 @Unit:82=82 @Unit:83=83 @Unit:85=185 @Unit:86=86 @Unit:88=88 @Unit:89=89 @Unit:91=91 @Unit:92=92 @Unit:94=94 @Unit:95=195 @Unit:97=97 @Unit:98=98 @Unit:100=200 @Unit:101=101 @Unit:103=103 @Unit:104=104 @Unit:106=106 @Unit:107=107 @Unit:109=109 @Unit:110=210 @Unit:112=112 @Unit:113=113 @Unit:115=215 @Unit:116=116 @Unit:118=118 @Unit:119=119 @Unit:121=121 @Unit:122=122 @Unit:124=124 @Unit:125=225 @Unit:127=127 @Unit:128=128 @Unit:130=230 " } }
```
