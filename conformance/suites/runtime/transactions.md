---
formatVersion: 1
suiteId: runtime.transactions
title: Transactions over internal stores
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host]
---

# Transactions over internal stores

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: 0.7.0**

These cases verify [transactions](../../../specs/Language.md#transactions) over the
[internal stores](../../../specs/Language.md#internal-stores) a program declares with `handle`: the store verbs, the
all-or-nothing commit with its rejection reasons, the transaction log behind `@Transaction`
([Host runtime](../../../specs/HostRuntime.md#transaction-log)), `[:argmax]` and `[:argmin]` over Lists and stores, and
the size reads `@X[:bytes]` and `@X[:entryBytes]`.

---

## Test: a transaction applies its verbs and normalizes each entry

`set`, `add` and `append` create entries from the record defaults; the constructor clamps `hp` before the commit, and
parts belong to their root.

### Case description

```yaml
gesBlock: case
id: transaction-applies-verbs
sources:
  - name: transaction-applies-verbs.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
record :Part as { mass: :Number default 1 }
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
on Go {
  transaction {
    set @Unit(1).hp to 30
    add 200 to @Unit(2).hp
    append "a" to @Unit(1).tags
    append "b" to @Unit(1).tags
    set @Part(@Unit(1), 0).mass to 4
    set @Part(@Unit(1), 3).mass to 6
    set @Part(@Unit(2), 1).mass to 2
  }
  emit Out(first: @Unit(1).hp, second: @Unit(2).hp, tags: @Unit(1).tags, parts: @Part[:count], firstParts: @Part(@Unit(1))[:count])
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: first
            value: { type: ":Number.int64", value: "30" }
          - name: second
            value: { type: ":Number.int64", value: "100" }
          - name: tags
            value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "b" }] }
          - name: parts
            value: { type: ":Number.int64", value: "3" }
          - name: firstParts
            value: { type: ":Number.int64", value: "2" }
```

---

## Test: a rejected transaction changes nothing and reports its reason

Appending beyond the List bound rejects the whole block: the entry it created is not stored and the result reads
`#rejected` with `#indexOutOfBounds`.

### Case description

```yaml
gesBlock: case
id: transaction-rejects-whole-block
sources:
  - name: transaction-rejects-whole-block.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
record :Part as { mass: :Number default 1 }
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
on Go {
  transaction { append "a" to @Unit(1).tags; append "b" to @Unit(1).tags }
  let result be transaction {
    set @Unit(3).hp to 10
    append "c" to @Unit(1).tags
  }
  emit Out(status: result.status, reason: result.reason, conflicts: result.conflicts, count: @Unit[:count], tags: @Unit(1).tags)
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: status
            value: { type: ":Tag", value: "rejected" }
          - name: reason
            value: { type: ":Tag", value: "indexOutOfBounds" }
          - name: conflicts
            value: { type: ":Number.int64", value: "0" }
          - name: count
            value: { type: ":Number.int64", value: "1" }
          - name: tags
            value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "b" }] }
```

---

## Test: a value of the wrong type rejects the transaction

A value the field's type cannot hold is `#typeMismatch`; the applied transaction before it keeps its value.

### Case description

```yaml
gesBlock: case
id: transaction-type-mismatch
sources:
  - name: transaction-type-mismatch.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
record :Part as { mass: :Number default 1 }
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
on Go {
  let applied be transaction { set @Unit(1).hp to 30 }
  let rejected be transaction { set @Unit(1).hp to "x" }
  emit Out(applied: applied.status, appliedReason: applied.reason, status: rejected.status, reason: rejected.reason, hp: @Unit(1).hp)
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: applied
            value: { type: ":Tag", value: "applied" }
          - name: appliedReason
            value: { type: ":Nothing" }
          - name: status
            value: { type: ":Tag", value: "rejected" }
          - name: reason
            value: { type: ":Tag", value: "typeMismatch" }
          - name: hp
            value: { type: ":Number.int64", value: "30" }
```

---

## Test: remove takes a binding named first unless from follows on its line

`first` belongs to the verb only in `remove first from`; before a line break, a `;` or the end of the block it is the
binding, whatever the next line starts with.

### Case description

```yaml
gesBlock: case
id: transaction-remove-binding-first
sources:
  - name: transaction-remove-binding-first.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, tags: :List(:Text) max 3 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
on Go {
  transaction {
    set @Unit(1).hp to 1
    set @Unit(2).hp to 2
    set @Unit(3).hp to 3
    set @Unit(4).tags to ["a", "b"]
  }
  emit Next()
}
on Next {
  let first be @Unit(1)
  let other be @Unit(2)
  transaction {
    remove first
    set other.hp to 20
  }
  emit Out(units: @Unit[:count], hp: other.hp)
  emit Inline()
}
on Inline {
  let first be @Unit(3)
  let other be @Unit(4)
  transaction { remove first; remove first from other.tags }
  transaction { remove first }
  emit Out(units: @Unit[:count], tags: other.tags)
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
    input:
      args: []
    local:
      - name: Next
      - name: Out
        args:
          - name: units
            value: { type: ":Number.int64", value: "3" }
          - name: hp
            value: { type: ":Number.int64", value: "20" }
      - name: Inline
      - name: Out
        args:
          - name: units
            value: { type: ":Number.int64", value: "2" }
          - name: tags
            value: { type: ":List", items: [{ type: ":Text", value: "b" }] }
```

---

## Test: remove verbs remove a List head, the parts of a root, an entry and a store

`remove first from` shortens a List field, `remove @X(root)` removes the parts of one root, `remove @X(key)` one entry
and `remove @X` the whole store.

### Case description

```yaml
gesBlock: case
id: transaction-remove-verbs
sources:
  - name: transaction-remove-verbs.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
record :Part as { mass: :Number default 1 }
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
on Go {
  transaction {
    append "a" to @Unit(1).tags
    append "b" to @Unit(1).tags
    set @Unit(2).hp to 5
    set @Part(@Unit(1), 0).mass to 4
    set @Part(@Unit(2), 1).mass to 2
  }
  transaction {
    remove first from @Unit(1).tags
    remove @Part(@Unit(1))
    remove @Unit(2)
  }
  emit Out(tags: @Unit(1).tags, parts: @Part[:keys], units: @Unit[:keys])
  transaction { remove @Unit }
  emit Out(units: @Unit[:count])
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: tags
            value: { type: ":List", items: [{ type: ":Text", value: "b" }] }
          - name: parts
            value: { type: ":List", items: [{ type: ":Handle", value: "@Part:2/1" }] }
          - name: units
            value: { type: ":List", items: [{ type: ":Handle", value: "@Unit:1" }] }
      - name: Out
        args:
          - name: units
            value: { type: ":Number.int64", value: "0" }
```

---

## Test: the transaction log numbers transactions and forgets the oldest

Each transaction receives the next `@id` from 1. The log keeps the latest 64; a later handler reads an older
transaction as nothing.

### Case description

```yaml
gesBlock: case
id: transaction-log-eviction
sources:
  - name: transaction-log-eviction.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
record :Part as { mass: :Number default 1 }
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
on Go {
  let first be transaction { set @Unit(1).hp to 1 }
  for step in (from 1 to 64) as :Range {
    transaction { add 1 to @Unit(1).hp }
  }
  let last be transaction { add 1 to @Unit(1).hp }
  emit Later(first: first, last: last)
  emit Out(firstId: first.@id, lastId: last.@id, logged: @Transaction[:count], hp: @Unit(1).hp)
}
on Later(first as @Transaction, last as @Transaction) {
  emit Out(first: first.status, last: last.status)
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
    input:
      args: []
    local:
      - name: Later
        args:
          - name: first
            value: { type: ":Handle", value: "@Transaction:1" }
          - name: last
            value: { type: ":Handle", value: "@Transaction:66" }
      - name: Out
        args:
          - name: firstId
            value: { type: ":Number.int64", value: "1" }
          - name: lastId
            value: { type: ":Number.int64", value: "66" }
          - name: logged
            value: { type: ":Number.int64", value: "64" }
          - name: hp
            value: { type: ":Number.int64", value: "66" }
      - name: Out
        args:
          - name: first
            value: { type: ":Nothing" }
          - name: last
            value: { type: ":Tag", value: "applied" }
```

---

## Test: a handle literal of the transaction log reads its entry

`@Transaction(id)` names a log entry like the handle a block yields, although the log is no declared store.

### Case description

```yaml
gesBlock: case
id: transaction-log-literal
sources:
  - name: transaction-log-literal.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go {
  let result be transaction { set @Unit(1).hp to 3 }
  emit Out(status: @Transaction(1).status, same: @Transaction(1) = result, later: @Transaction(2).status)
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
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: same, value: { type: ":Boolean", value: "true" } }
          - { name: later, value: { type: ":Nothing" } }
```

---

## Test: argmax and argmin give the 1-based position in a List

Ties go to the first element, a key expression ranks by its result and an empty List gives nothing.

### Case description

```yaml
gesBlock: case
id: argmax-list
sources:
  - name: argmax-list.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let values be [3, 9, 2, 9, 1]
  emit Out(highest: values[:argmax], lowest: values[:argmin], keyed: values[:argmax v => 0 - v], nothingThere: [][:argmax], filtered: values[:filter v where v < 9][:argmax])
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: highest
            value: { type: ":Number.int64", value: "2" }
          - name: lowest
            value: { type: ":Number.int64", value: "5" }
          - name: keyed
            value: { type: ":Number.int64", value: "5" }
          - name: nothingThere
            value: { type: ":Nothing" }
          - name: filtered
            value: { type: ":Number.int64", value: "1" }
```

---

## Test: argmax and argmin over a store give a handle and the size reads count bytes

Over a store the winner is a handle; an empty store gives nothing. `@X[:entryBytes]` is the fixed size of one entry and
`@X[:bytes]` the logical size of the store.

### Case description

```yaml
gesBlock: case
id: argmax-store-bytes
sources:
  - name: argmax-store-bytes.ges
    program: main
```

### Source code under test

```ges
module main
record :Wave as { origin: :Number default 0, direction: :Number default 1, speed: :Number default 0 }
handle @Wave of :Wave with id :Number integer between 0 and 65535
record :Stats as { bins: :List(:Number) exactly 4 default 0, shots: :Number clamped between 0 and 5 default 0 }
handle @Stats of :Stats keyed by @Wave with part :Number integer between 0 and 44
on Go {
  emit Out(best: @Wave[:argmax w => w.speed], bytes: @Wave[:bytes], statsEntry: @Stats[:entryBytes], waveEntry: @Wave[:entryBytes])
  transaction {
    set @Wave(1).speed to 3
    set @Wave(4).speed to 7
    set @Wave(9).speed to 7
    add 1 to @Stats(@Wave(1), 2).bins[3]
  }
  emit Out(best: @Wave[:argmax w => w.speed], slowest: @Wave[:argmin w => w.speed], bytes: @Wave[:bytes], statsBytes: @Stats[:bytes], bin: @Stats(@Wave(1), 2).bins[:argmax])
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: best
            value: { type: ":Nothing" }
          - name: bytes
            value: { type: ":Number.int64", value: "0" }
          - name: statsEntry
            value: { type: ":Number.int64", value: "68" }
          - name: waveEntry
            value: { type: ":Number.int64", value: "40" }
      - name: Out
        args:
          - name: best
            value: { type: ":Handle", value: "@Wave:4" }
          - name: slowest
            value: { type: ":Handle", value: "@Wave:1" }
          - name: bytes
            value: { type: ":Number.int64", value: "120" }
          - name: statsBytes
            value: { type: ":Number.int64", value: "68" }
          - name: bin
            value: { type: ":Number.int64", value: "3" }
```

---

## Test: Text keys and List positions in a path

A store keyed by bounded Text accepts a key within its byte limit, and a List index in a verb path counts from 1 as in
a read; index 0 lies outside the List and rejects the block with `#indexOutOfBounds`.

### Case description

```yaml
gesBlock: case
id: transaction-text-key-positions
sources:
  - name: transaction-text-key-positions.ges
    program: main
```

### Source code under test

```ges
module main
record :Pilot as { scores: :List(:Number) exactly 3 default 0 }
handle @Pilot of :Pilot with id :Text max 8
on Go {
  transaction { add 5 to @Pilot("ada").scores[1] }
  let result be transaction { add 5 to @Pilot("ada").scores[0] }
  emit Out(scores: @Pilot("ada").scores, reason: result.reason, long: @Pilot("much too long") is nothing)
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: scores
            value: { type: ":List", items: [{ type: ":Number.int64", value: "5" }, { type: ":Number.int64", value: "0" }, { type: ":Number.int64", value: "0" }] }
          - name: reason
            value: { type: ":Tag", value: "indexOutOfBounds" }
          - name: long
            value: { type: ":Boolean", value: "true" }
```

---

## Test: an arithmetic result that is not a number rejects the block

Subtracting infinity from infinity, scaling an infinite element by 0 and `set` to `0 / 0` have no result, so each
rejects its block with `#failedValue` and every field keeps its value.

### Case description

```yaml
gesBlock: case
id: transaction-rejects-nan
sources:
  - name: transaction-rejects-nan.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 5, rate: :Number default 2, vals: :List(:Number) max 3 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).hp to 1 / 0; set @Unit(2).rate to 7; append 1 / 0 to @Unit(2).vals; append 4 to @Unit(2).vals }
  let field be transaction { add 1 to @Unit(2).rate; subtract 1 / 0 from @Unit(1).hp }
  let element be transaction { scale @Unit(2).vals by 0 }
  let written be transaction { set @Unit(2).rate to 0 / 0 }
  emit Out(field: field.reason, element: element.reason, written: written.reason, kept: @Unit(1).hp = infinity, first: @Unit(2).vals[1] = infinity, second: @Unit(2).vals[2], rate: @Unit(2).rate)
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
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: field, value: { type: ":Tag", value: "failedValue" } }
          - { name: element, value: { type: ":Tag", value: "failedValue" } }
          - { name: written, value: { type: ":Tag", value: "failedValue" } }
          - { name: kept, value: { type: ":Boolean", value: true } }
          - { name: first, value: { type: ":Boolean", value: true } }
          - { name: second, value: { type: ":Number.int64", value: "4" } }
          - { name: rate, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: the byte counts follow every commit

The store and host byte counts equal a recount of every entry after inserts, appends, removals of List heads, longer
Text, entry removals and the removal of a root's parts; a rejected block changes none. An entry counts 8, its key and
its fields: `@Log(1)` with `"abc"` and two numbers is 8 + 8 + 5 + 20 = 41, a `@Note` keyed by it with part `"ab"` is
8 + 8 + 4 + 1 = 21.

### Case description

```yaml
gesBlock: case
id: transaction-bytes-recount
sources:
  - name: transaction-bytes-recount.ges
    program: main
```

### Source code under test

```ges
module main
record :Log as { name: :Text default "", vals: :List(:Number) max 4 default [] }
handle @Log of :Log with id :Number integer between 1 and 9
record :Note as { flag: :Boolean default false }
handle @Note of :Note keyed by @Log with part :Text max 8
on Go {
  transaction {
    set @Log(1).name to "abc"
    append 1 to @Log(1).vals
    append 2 to @Log(1).vals
    set @Log(2).name to "x"
    set @Note(@Log(1), "ab").flag to true
  }
  emit Out(logs: @Log[:bytes], notes: @Note[:bytes], host: :host.storage().bytes)
  transaction {
    remove first from @Log(1).vals
    set @Log(1).name to "abcdef"
    remove @Log(2)
    set @Log(3).name to nothing
  }
  emit Out(logs: @Log[:bytes], notes: @Note[:bytes], host: :host.storage().bytes)
  let rejected be transaction { set @Log(4).name to "y"; remove first from @Log(3).vals }
  emit Out(logs: @Log[:bytes], notes: @Note[:bytes], host: :host.storage().bytes, reason: rejected.reason)
  transaction { remove @Note(@Log(1)) }
  emit Out(logs: @Log[:bytes], notes: @Note[:bytes], host: :host.storage().bytes)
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
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: logs, value: { type: ":Number.int64", value: "64" } }
          - { name: notes, value: { type: ":Number.int64", value: "21" } }
          - { name: host, value: { type: ":Number.int64", value: "85" } }
      - name: Out
        args:
          - { name: logs, value: { type: ":Number.int64", value: "58" } }
          - { name: notes, value: { type: ":Number.int64", value: "21" } }
          - { name: host, value: { type: ":Number.int64", value: "79" } }
      - name: Out
        args:
          - { name: logs, value: { type: ":Number.int64", value: "58" } }
          - { name: notes, value: { type: ":Number.int64", value: "21" } }
          - { name: host, value: { type: ":Number.int64", value: "79" } }
          - { name: reason, value: { type: ":Tag", value: "indexOutOfBounds" } }
      - name: Out
        args:
          - { name: logs, value: { type: ":Number.int64", value: "58" } }
          - { name: notes, value: { type: ":Number.int64", value: "0" } }
          - { name: host, value: { type: ":Number.int64", value: "58" } }
```

---

## Test: a commit refreshes the resolved state of the entries it wrote

A handler reads its `resolved` arguments from the message's snapshot. After a commit the entry it wrote reads the
committed state, in this handler and in the message's later handler; the entry it did not write keeps its snapshot,
and both stay resolved.

### Case description

```yaml
gesBlock: case
id: transaction-refreshes-resolved
sources:
  - name: transaction-refreshes-resolved.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 5 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Seed {
  transaction { set @Unit(1).hp to 10; set @Unit(2).hp to 20 }
}
on Hit(self as @Unit resolved, other as @Unit resolved) {
  let before be self.hp
  transaction { add 1 to self.hp }
  emit Out(before: before, after: self.hp, other: other.hp, resolved: self.@resolved, otherResolved: other.@resolved)
}
on Hit(self as @Unit resolved, other as @Unit resolved) {
  emit Later(hp: self.hp, other: other.hp)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seed | Seed | completion | |
| hit | Hit | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seed:
    input:
      args: []
    local: []
  hit:
    input:
      args:
        - { name: self, value: { type: ":Handle", value: "@Unit:1" } }
        - { name: other, value: { type: ":Handle", value: "@Unit:2" } }
    local:
      - name: Out
        args:
          - { name: before, value: { type: ":Number.int64", value: "10" } }
          - { name: after, value: { type: ":Number.int64", value: "11" } }
          - { name: other, value: { type: ":Number.int64", value: "20" } }
          - { name: resolved, value: { type: ":Boolean", value: true } }
          - { name: otherResolved, value: { type: ":Boolean", value: true } }
      - name: Later
        args:
          - { name: hp, value: { type: ":Number.int64", value: "11" } }
          - { name: other, value: { type: ":Number.int64", value: "20" } }
```

---

## Test: an internal type keyed by an external root

An internal type may be keyed by a handle type the host resolves: without a part one entry belongs to each root, with
a part several do.

### Case description

```yaml
gesBlock: case
id: transaction-external-root
sources:
  - name: transaction-external-root.ges
    program: main
handles:
  schemas: ["schema :Hull as { name: :Text max 32 }\nhandle @Hull of :Hull with id :Text max 32\n"]
  resolvers: []
  stores:
    files:
      - root: "content"
        path: "hulls.gesd"
        text: ":Store(@Hull)\nlight: [name: 'Light']\nheavy: [name: 'Heavy']\n"
    stores:
      - type: "Hull"
        roots:
          - name: "content"
            path: "hulls.gesd"
```

### Source code under test

```ges
module main
record :Crew as { size: :Number default 1 }
handle @Crew of :Crew keyed by @Hull
record :Slot as { mass: :Number default 0 }
handle @Slot of :Slot keyed by @Hull with part :Number integer between 0 and 3
on Go(light as @Hull, heavy as @Hull) {
  transaction {
    set @Crew(light).size to 4
    set @Slot(light, 2).mass to 3
    set @Slot(light, 0).mass to 2
    set @Slot(heavy, 1).mass to 1
  }
  emit Out(crew: @Crew(light).size, root: @Crew(light).@root.name, crews: @Crew[:keys], slots: @Slot(light)[:count], keys: @Slot[:keys])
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
    input:
      args: [{ name: light, value: { type: ":Handle", value: "@Hull:light" } }, { name: heavy, value: { type: ":Handle", value: "@Hull:heavy" } }]
    local:
      - name: Out
        args:
          - { name: crew, value: { type: ":Number.int64", value: "4" } }
          - { name: root, value: { type: ":Text", value: "Light" } }
          - { name: crews, value: { type: ":List", items: [{ type: ":Handle", value: "@Crew:light" }] } }
          - { name: slots, value: { type: ":Number.int64", value: "2" } }
          - { name: keys, value: { type: ":List", items: [{ type: ":Handle", value: "@Slot:heavy/1" }, { type: ":Handle", value: "@Slot:light/0" }, { type: ":Handle", value: "@Slot:light/2" }] } }
```

---

## Test: a repeated transaction key does nothing and binds the first transaction

A keyed block whose key is live does not run its body, even a different one, takes no id and binds the first
transaction. Text `"1"` and Number `1` are different keys, and an integral Number is the same key as its Int64.

### Case description

```yaml
gesBlock: case
id: transaction-key-repeat
sources:
  - name: transaction-key-repeat.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
on Go {
  let first be transaction keyed by "order-1" { add 1 to @Unit(1).hp }
  let again be transaction keyed by "order-1" { add 1 to @Unit(1).hp }
  let other be transaction keyed by "order-1" { set @Unit(1).hp to 0 }
  let number be transaction keyed by 1 { add 2 to @Unit(1).hp }
  let text be transaction keyed by "1" { add 3 to @Unit(1).hp }
  let whole be transaction keyed by 2 / 2 { add 4 to @Unit(1).hp }
  emit Out(first: first, again: again, other: other, number: number, text: text, whole: whole, hp: @Unit(1).hp, logged: @Transaction[:count])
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: first
            value: { type: ":Handle", value: "@Transaction:1" }
          - name: again
            value: { type: ":Handle", value: "@Transaction:1" }
          - name: other
            value: { type: ":Handle", value: "@Transaction:1" }
          - name: number
            value: { type: ":Handle", value: "@Transaction:2" }
          - name: text
            value: { type: ":Handle", value: "@Transaction:3" }
          - name: whole
            value: { type: ":Handle", value: "@Transaction:2" }
          - name: hp
            value: { type: ":Number.int64", value: "56" }
          - name: logged
            value: { type: ":Number.int64", value: "3" }
```

---

## Test: a rejected keyed transaction keeps its key and a repeat reports the rejection

A rejection the owner decided is the key's first result; a repeat binds it without running the body.

### Case description

```yaml
gesBlock: case
id: transaction-key-rejected
sources:
  - name: transaction-key-rejected.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
on Go {
  let first be transaction keyed by "k" { append "a" to @Unit(1).tags; append "b" to @Unit(1).tags; append "c" to @Unit(1).tags }
  let again be transaction keyed by "k" { set @Unit(1).hp to 1 }
  emit Out(first: first.@id, again: again.@id, status: again.status, reason: again.reason, count: @Unit[:count])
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: first
            value: { type: ":Number.int64", value: "1" }
          - name: again
            value: { type: ":Number.int64", value: "1" }
          - name: status
            value: { type: ":Tag", value: "rejected" }
          - name: reason
            value: { type: ":Tag", value: "indexOutOfBounds" }
          - name: count
            value: { type: ":Number.int64", value: "0" }
```

---

## Test: a transaction key lives for the idempotency window

The window starts when the first result settles; a key whose window has ended runs its block again.

### Case description

```yaml
gesBlock: case
id: transaction-key-window
runtimeLimits:
  idempotencyWindowMicroseconds: 1000000
sources:
  - name: transaction-key-window.ges
    program: main
stepActions:
  inside:
    - advanceMicroseconds: "999999"
  after:
    - advanceMicroseconds: "1"
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
on Go {
  let result be transaction keyed by "k" { add 1 to @Unit(1).hp }
  emit Out(id: result.@id, hp: @Unit(1).hp)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Go | completion | |
| inside | Go | completion | |
| after | Go | completion | |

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
          - name: id
            value: { type: ":Number.int64", value: "1" }
          - name: hp
            value: { type: ":Number.int64", value: "51" }
  inside:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: id
            value: { type: ":Number.int64", value: "1" }
          - name: hp
            value: { type: ":Number.int64", value: "51" }
  after:
    input:
      args: []
    local:
      - name: Out
        args:
          - name: id
            value: { type: ":Number.int64", value: "2" }
          - name: hp
            value: { type: ":Number.int64", value: "52" }
```

---

## Test: a new key beyond the key limit is rejected with ownerLimit and stays free

`#ownerLimit` is transient: the key stays free, so a retry is a new transaction.

### Case description

```yaml
gesBlock: case
id: transaction-key-limit
runtimeLimits:
  maxIdempotencyKeys: 1
sources:
  - name: transaction-key-limit.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
on Go {
  transaction keyed by "a" { add 1 to @Unit(1).hp }
  let full be transaction keyed by "b" { add 1 to @Unit(1).hp }
  let retry be transaction keyed by "b" { add 1 to @Unit(1).hp }
  let known be transaction keyed by "a" { add 1 to @Unit(1).hp }
  emit Out(full: full.@id, reason: full.reason, retry: retry.@id, known: known.@id, hp: @Unit(1).hp)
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: full
            value: { type: ":Number.int64", value: "2" }
          - name: reason
            value: { type: ":Tag", value: "ownerLimit" }
          - name: retry
            value: { type: ":Number.int64", value: "3" }
          - name: known
            value: { type: ":Number.int64", value: "1" }
          - name: hp
            value: { type: ":Number.int64", value: "51" }
```

---

## Test: a keyed result stays readable after the log forgets it

While its key lives, a keyed transaction reads its result from the key table; an unkeyed one the log dropped reads as
nothing.

### Case description

```yaml
gesBlock: case
id: transaction-key-outlives-log
runtimeLimits:
  maxTransactionLog: 1
sources:
  - name: transaction-key-outlives-log.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
on Go {
  let keyed be transaction keyed by 7 { add 1 to @Unit(1).hp }
  let plain be transaction { add 1 to @Unit(1).hp }
  transaction { add 1 to @Unit(1).hp }
  emit Out(keyed: keyed.status, plain: plain.status)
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
    input:
      args: []
    local:
      - name: Out
        args:
          - name: keyed
            value: { type: ":Tag", value: "applied" }
          - name: plain
            value: { type: ":Nothing" }
```

---

## Test: a key of another type stops the handler before the block

A key that is not a Text of 1 to 128 UTF-8 bytes or an integral unitless Int64 Number is a runtime error raised before
the block begins.

### Case description

```yaml
gesBlock: case
id: transaction-key-invalid
sources:
  - name: transaction-key-invalid.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number clamped between 0 and 100 default 50, tags: :List(:Text) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 999
on Go {
  emit Before
  let key be parse "1.5"
  transaction keyed by key { add 1 to @Unit(1).hp }
  emit After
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
    input:
      args: []
    local:
      - name: Before
    diagnostics:
      - phase: runtime
        code: runtime.invalidTransactionKey
        programName: "main"
        handlerName: "Go()"
```

---

## Test: free data without a document form

A `:List` without an element type and a `:Map` hold free data, which has to have a form in documents. A geometry value outside a
field that declares its shape has none, at any depth, so the transaction is rejected and the entry stays printable.

### Case description

```yaml
gesBlock: case
id: transaction-free-data
sources:
  - name: transaction-free-data.ges
    program: main
handles:
  schemas: ["schema :Bag as { items: :List default [], more: :Map default [:] }\nhandle @Bag of :Bag with id :Number integer between 1 and 9\n"]
  resolvers: []
  storage: [Bag]
  access: { Bag: writable }
```

### Source code under test

```ges
module main
on Fill(bag as @Bag) {
  let box be :Box(lower: :Point(0m, 0m), upper: :Point(1m, 1m))
  let plain be transaction { set bag.items to [1, [2]] }
  let list be transaction { set bag.items to [box] }
  let deep be transaction { set bag.items to [1, [box]] }
  let map be transaction { set bag.more to [a: [box]] }
  emit Out(plain: plain.reason, list: list.reason, deep: deep.reason, map: map.reason, items: bag.items)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: [{"name": "bag", "value": {"type": ":Handle", "value": "@Bag:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "plain", "value": {"type": ":Nothing"}}, {"name": "list", "value": {"type": ":Tag", "value": "fieldRule"}}, {"name": "deep", "value": {"type": ":Tag", "value": "fieldRule"}}, {"name": "map", "value": {"type": ":Tag", "value": "fieldRule"}}, {"name": "items", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "2"}]}]}}]}
```
