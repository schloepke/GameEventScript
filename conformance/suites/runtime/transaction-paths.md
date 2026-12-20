---
formatVersion: 1
suiteId: runtime.transaction-paths
title: Verbs inside the records of internal stores
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host]
---

# Verbs inside the records of internal stores

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the verbs of a [transaction block](../../../specs/Language.md#transactions) at a
[place inside a field](../../../specs/Language.md#places-inside-a-field) of an
[internal store](../../../specs/Language.md#internal-stores), whose records pass their constructors when the block ends.

---

## Test: every verb writes a place inside a field of an entry

Every verb works below a record and below one element of a List of records, whose index may be any expression. When the block
ends, the records on the paths pass their constructors from the inside out: `points` is clamped and `level` follows it, also in
the element, and then `first` of the entry follows the element. Until then a later verb of the block works on the values without
clamps, so `card.points` ends at 5 + 200 - 198 = 7. A value is cast to the type of its place.

### Case description

```yaml
gesBlock: case
id: path-verbs-apply
sources:
  - name: path-verbs-apply.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number clamped between 0 and 10 default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [], grid: :List(:Number) exactly 2 default 0, note: :Text default '' }
record :Step as { name: :Text default 'step', card: :Card }
record :Flow as { card: :Card default :Card(), spare: :Card, steps: :List(:Step) max 3 default [], first: :Number computed by steps[1].card.level }
handle @Flow of :Flow with id :Number integer between 0 and 99
on Go {
  transaction {
    append :Step(name: 'A', card: :Card(points: 1)) to @Flow(1).steps
    append :Step(name: 'B', card: :Card(points: 2)) to @Flow(1).steps
  }
  let at be 1
  let t be transaction {
    add 200 to @Flow(1).card.points
    subtract 198 from @Flow(1).card.points
    raise @Flow(1).steps[at].card.points to at least 50
    scale @Flow(1).steps[at + 1].card.points by 3
    lower @Flow(1).steps[at + 1].card.points to at most 4
    set @Flow(1).steps[at + 1].name to 'C'
    append 'x' to @Flow(1).steps[2].card.tags
    append 'y' to @Flow(1).steps[2].card.tags
    remove first from @Flow(1).steps[2].card.tags
    set @Flow(1).steps[2].card.tags[1] to 'z'
    set @Flow(1).steps[2].card.grid[2] to 9
    add 1 to @Flow(1).steps[2].card.grid
    set @Flow(1).card.note to 7
  }
  let flow be @Flow(1)
  emit Out(status: t.status, points: flow.card.points, level: flow.card.level, note: flow.card.note, first: flow.first)
  emit Out(one: flow.steps[1].card.points, level: flow.steps[1].card.level, name: flow.steps[2].name, two: flow.steps[2].card.points, double: flow.steps[2].card.level, tags: flow.steps[2].card.tags, grid: flow.steps[2].card.grid)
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
          - { name: points, value: { type: ":Number.int64", value: "7" } }
          - { name: level, value: { type: ":Number.int64", value: "14" } }
          - { name: note, value: { type: ":Text", value: "7" } }
          - { name: first, value: { type: ":Number.int64", value: "20" } }
      - name: Out
        args:
          - { name: one, value: { type: ":Number.int64", value: "10" } }
          - { name: level, value: { type: ":Number.int64", value: "20" } }
          - { name: name, value: { type: ":Text", value: "C" } }
          - { name: two, value: { type: ":Number.int64", value: "4" } }
          - { name: double, value: { type: ":Number.int64", value: "8" } }
          - { name: tags, value: { type: ":List", items: [{ type: ":Text", value: "z" }] } }
          - { name: grid, value: { type: ":List", items: [{ type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "10" }] } }
```

---

## Test: a write below an absent record makes it by its constructor

`spare` has no value: a verb at a place below it makes the record by its constructor without arguments and then works on its
defaults. `set` to `nothing` and `remove first from` make none, and the latter rejects the block. A field of the record set to
`nothing` takes the default it has there. A path creates the entry too, but no element.

### Case description

```yaml
gesBlock: case
id: path-absent-records
sources:
  - name: path-absent-records.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number clamped between 0 and 10 default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [], grid: :List(:Number) exactly 2 default 0, note: :Text default '' }
record :Step as { name: :Text default 'step', card: :Card }
record :Flow as { card: :Card default :Card(), spare: :Card, steps: :List(:Step) max 3 default [], first: :Number computed by steps[1].card.level }
handle @Flow of :Flow with id :Number integer between 0 and 99
on Go {
  transaction { add 1 to @Flow(1).spare.points }
  emit Out(points: @Flow(1).spare.points, level: @Flow(1).spare.level, tags: @Flow(1).spare.tags, grid: @Flow(1).spare.grid, note: @Flow(1).spare.note)
  transaction { set @Flow(1).spare.points to nothing; set @Flow(1).spare.note to 'n'; set @Flow(2).spare.note to nothing }
  emit Out(points: @Flow(1).spare.points, note: @Flow(1).spare.note, other: @Flow(2).spare, card: @Flow(2).card.points)
  let drained be transaction { remove first from @Flow(2).spare.tags }
  let element be transaction { set @Flow(2).spare.tags[1] to 'x' }
  let step be transaction { set @Flow(2).steps[1].name to 'x' }
  transaction { append :Step(name: nothing) to @Flow(2).steps; set @Flow(2).steps[1].card.points to 3; set @Flow(2).steps[1].name to nothing }
  emit Out(drained: drained.reason, element: element.reason, step: step.reason, name: @Flow(2).steps[1].name, points: @Flow(2).steps[1].card.points, first: @Flow(2).first)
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
          - { name: points, value: { type: ":Number.int64", value: "6" } }
          - { name: level, value: { type: ":Number.int64", value: "12" } }
          - { name: tags, value: { type: ":List", items: [] } }
          - { name: grid, value: { type: ":List", items: [{ type: ":Number.int64", value: "0" }, { type: ":Number.int64", value: "0" }] } }
          - { name: note, value: { type: ":Text", value: "" } }
      - name: Out
        args:
          - { name: points, value: { type: ":Number.int64", value: "5" } }
          - { name: note, value: { type: ":Text", value: "n" } }
          - { name: other, value: { type: ":Nothing" } }
          - { name: card, value: { type: ":Number.int64", value: "5" } }
      - name: Out
        args:
          - { name: drained, value: { type: ":Tag", value: "indexOutOfBounds" } }
          - { name: element, value: { type: ":Tag", value: "indexOutOfBounds" } }
          - { name: step, value: { type: ":Tag", value: "indexOutOfBounds" } }
          - { name: name, value: { type: ":Text", value: "step" } }
          - { name: points, value: { type: ":Number.int64", value: "3" } }
          - { name: first, value: { type: ":Number.int64", value: "6" } }
```

---

## Test: a field inside that the constructor turns into nothing rejects the block

A List longer than its bound, one of another length than `exactly` says and a computed field that loses its value reject the
block with `#fieldRule`, inside a record, inside an element and two records deep. Nothing of such a block is stored, also not what
it wrote to another entry.

### Case description

```yaml
gesBlock: case
id: path-field-rules
sources:
  - name: path-field-rules.ges
    program: main
```

### Source code under test

```ges
module main
record :Deck as { cards: :List(:Number) max 3 default [4, 5], at: :Number default 1, top: :Number computed by cards[at], pair: :List(:Number) exactly 2 default 0 }
record :Hand as { deck: :Deck default :Deck(), decks: :List(:Deck) max 2 default [] }
record :Seat as { hand: :Hand default :Hand(), chips: :Number default 10 }
handle @Seat of :Seat with id :Number integer between 0 and 9
on Go {
  transaction { append :Deck() to @Seat(1).hand.decks; set @Seat(1).hand.deck.at to 2 }
  emit Out(top: @Seat(1).hand.deck.top, element: @Seat(1).hand.decks[1].top)
  let long be transaction { set @Seat(2).chips to 1; set @Seat(1).hand.deck.cards to [1, 2, 3, 4] }
  let exact be transaction { set @Seat(1).hand.decks[1].pair to [1, 2, 3] }
  let computed be transaction { set @Seat(1).chips to 1; set @Seat(1).hand.decks[1].at to 3 }
  let inner be transaction { set @Seat(1).hand.deck.at to 3 }
  let mended be transaction { set @Seat(1).hand.deck.at to 3; append 6 to @Seat(1).hand.deck.cards }
  emit Out(long: long.reason, exact: exact.reason, computed: computed.reason, inner: inner.reason, mended: mended.status)
  emit Out(top: @Seat(1).hand.deck.top, element: @Seat(1).hand.decks[1].top, chips: @Seat(1).chips, seats: @Seat[:count])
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
          - { name: top, value: { type: ":Number.int64", value: "5" } }
          - { name: element, value: { type: ":Number.int64", value: "4" } }
      - name: Out
        args:
          - { name: long, value: { type: ":Tag", value: "fieldRule" } }
          - { name: exact, value: { type: ":Tag", value: "fieldRule" } }
          - { name: computed, value: { type: ":Tag", value: "fieldRule" } }
          - { name: inner, value: { type: ":Tag", value: "fieldRule" } }
          - { name: mended, value: { type: ":Tag", value: "applied" } }
      - name: Out
        args:
          - { name: top, value: { type: ":Number.int64", value: "6" } }
          - { name: element, value: { type: ":Number.int64", value: "4" } }
          - { name: chips, value: { type: ":Number.int64", value: "10" } }
          - { name: seats, value: { type: ":Number.int64", value: "1" } }
```

---

## Test: a verb that cannot apply inside a field rejects the block

The reasons are those of a verb at a field: a value its place cannot hold, an element set to `nothing` and arithmetic across units
are `#typeMismatch`; an index outside its List at any step, `append` beyond `max` and `remove first from` an empty List are
`#indexOutOfBounds`.

### Case description

```yaml
gesBlock: case
id: path-rejections
sources:
  - name: path-rejections.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number clamped between 0 and 10 default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [], grid: :List(:Number) exactly 2 default 0, note: :Text default '' }
record :Step as { name: :Text default 'step', card: :Card }
record :Flow as { card: :Card default :Card(), spare: :Card, steps: :List(:Step) max 3 default [], first: :Number computed by steps[1].card.level }
handle @Flow of :Flow with id :Number integer between 0 and 99
on Go {
  transaction { append :Step(card: :Card(tags: ['a'])) to @Flow(1).steps }
  let value be transaction { set @Flow(1).card.points to 'many' }
  let element be transaction { set @Flow(1).steps[1].card.tags[1] to nothing }
  let unit be transaction { add 1m to @Flow(1).card.points }
  emit Out(value: value.reason, element: element.reason, unit: unit.reason)
  let outer be transaction { set @Flow(1).steps[2].card.points to 1 }
  let inner be transaction { set @Flow(1).steps[1].card.tags[2] to 'x' }
  let zero be transaction { set @Flow(1).steps[0].name to 'x' }
  let full be transaction { append 'b' to @Flow(1).steps[1].card.tags; append 'c' to @Flow(1).steps[1].card.tags }
  let drained be transaction { remove first from @Flow(1).card.tags }
  emit Out(outer: outer.reason, inner: inner.reason, zero: zero.reason, full: full.reason, drained: drained.reason)
  emit Out(points: @Flow(1).card.points, tags: @Flow(1).steps[1].card.tags)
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
          - { name: value, value: { type: ":Tag", value: "typeMismatch" } }
          - { name: element, value: { type: ":Tag", value: "typeMismatch" } }
          - { name: unit, value: { type: ":Tag", value: "typeMismatch" } }
      - name: Out
        args:
          - { name: outer, value: { type: ":Tag", value: "indexOutOfBounds" } }
          - { name: inner, value: { type: ":Tag", value: "indexOutOfBounds" } }
          - { name: zero, value: { type: ":Tag", value: "indexOutOfBounds" } }
          - { name: full, value: { type: ":Tag", value: "indexOutOfBounds" } }
          - { name: drained, value: { type: ":Tag", value: "indexOutOfBounds" } }
      - name: Out
        args:
          - { name: points, value: { type: ":Number.int64", value: "5" } }
          - { name: tags, value: { type: ":List", items: [{ type: ":Text", value: "a" }] } }
```

---

## Test: reads, the log, the byte counts and watches treat a write inside a field like one of a field

A read inside the block sees the state before it. A binding and a key in the path are the same entry. The store's bytes follow the
longer Text and the watch fires once for the block. A block that writes the value that is there changes nothing, so the watch does
not fire.

### Case description

```yaml
gesBlock: case
id: path-staged-commit
sources:
  - name: path-staged-commit.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number clamped between 0 and 10 default 0, name: :Text default '' }
record :Unit as { card: :Card default :Card() }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go {
  transaction { set @Unit(1).card.points to 1 }
  let before be @Unit[:bytes]
  let unit be @Unit(1)
  emit on every change of unit named 'card' Changed()
  let t be transaction {
    add 4 to unit.card.points
    add unit.card.points to @Unit(1).card.points
    set unit.card.name to 'abc'
  }
  emit Out(points: unit.card.points, name: unit.card.name, more: @Unit[:bytes] - before, id: t.@id, count: @Transaction[:count])
}
on Same {
  let t be transaction { add 50 to @Unit(1).card.points; set @Unit(1).card.points to 6 }
  emit Out(status: t.status, points: @Unit(1).card.points)
}
on Changed { emit Heard(points: @Unit(1).card.points) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| same | Same | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args: []
    local:
      - name: Changed
        args: []
      - name: Out
        args:
          - { name: points, value: { type: ":Number.int64", value: "6" } }
          - { name: name, value: { type: ":Text", value: "abc" } }
          - { name: more, value: { type: ":Number.int64", value: "3" } }
          - { name: id, value: { type: ":Number.int64", value: "2" } }
          - { name: count, value: { type: ":Number.int64", value: "2" } }
      - name: Heard
        args:
          - { name: points, value: { type: ":Number.int64", value: "6" } }
  same:
    input:
      args: []
    local:
      - name: Out
        args:
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: points, value: { type: ":Number.int64", value: "6" } }
```

---

## Test: places inside a field of a type keyed by a root

The part of a root takes the same verbs. Two paths into one record and one to a field beside it
meet in one constructor call at the end.

### Case description

```yaml
gesBlock: case
id: path-keyed-root
sources:
  - name: path-keyed-root.ges
    program: main
```

### Source code under test

```ges
module main
record :Motor as { heat: :Number clamped between 0 and 100 default 20, load: :Number default 0, strain: :Number computed by heat + load }
record :Part as { motor: :Motor default :Motor(), mass: :Number default 1 }
record :Unit as { hp: :Number default 5 }
handle @Unit of :Unit with id :Number integer between 1 and 9
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 7
on Go {
  transaction {
    set @Unit(1).hp to 4
    add 90 to @Part(@Unit(1), 2).motor.heat
    set @Part(@Unit(1), 2).mass to 3
    add 7 to @Part(@Unit(1), 2).motor.load
  }
  let part be @Part(@Unit(1), 2)
  emit Out(heat: part.motor.heat, load: part.motor.load, strain: part.motor.strain, mass: part.mass)
  transaction { add 1 to @Part(@Unit(1), 2).motor.load; remove @Part(@Unit(1)) }
  emit Out(parts: @Part[:count], units: @Unit[:count])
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
          - { name: heat, value: { type: ":Number.int64", value: "100" } }
          - { name: load, value: { type: ":Number.int64", value: "7" } }
          - { name: strain, value: { type: ":Number.int64", value: "107" } }
          - { name: mass, value: { type: ":Number.int64", value: "3" } }
      - name: Out
        args:
          - { name: parts, value: { type: ":Number.int64", value: "0" } }
          - { name: units, value: { type: ":Number.int64", value: "1" } }
```

---

## Test: a longer Text inside a field counts toward the storage limit

The host may hold 64 bytes. The block whose Text inside the record grows beyond them is rejected and the old Text stays; a shorter
one fits.

### Case description

```yaml
gesBlock: case
id: path-storage-limit
sources:
  - name: path-storage-limit.ges
    program: main
stepActions:
  go:
    - setStorageLimit: "64"
      expectResult: true
```

### Source code under test

```ges
module main
record :Card as { name: :Text default '' }
record :Unit as { card: :Card default :Card() }
handle @Unit of :Unit with id :Number integer between 1 and 9
on Go {
  transaction { set @Unit(1).card.name to 'short' }
  let long be transaction { set @Unit(1).card.name to 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa' }
  emit Out(reason: long.reason, name: @Unit(1).card.name)
  let shorter be transaction { set @Unit(1).card.name to 'tiny' }
  emit Out(status: shorter.status, name: @Unit(1).card.name)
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
          - { name: reason, value: { type: ":Tag", value: "storageLimit" } }
          - { name: name, value: { type: ":Text", value: "short" } }
      - name: Out
        args:
          - { name: status, value: { type: ":Tag", value: "applied" } }
          - { name: name, value: { type: ":Text", value: "tiny" } }
```
