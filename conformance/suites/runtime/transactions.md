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

> **Since: Unreleased**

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
