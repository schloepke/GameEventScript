---
formatVersion: 1
suiteId: runtime.change-path-verbs
title: Verbs at nested places
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, change-requests, handles]
---

# Verbs at nested places

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the verbs of a [transaction block](../../../specs/Language.md#transactions) at a place inside a field of an
external type: on an entry the host owns, and as operations of a change request with their
[bases](../../../specs/HostRuntime.md#change-bases).

---

## Test: a block writes places inside a field of an owned entry

Every verb works below a record and below one element of a List of records. An index may be any expression. The verbs run in
order, each on what the ones before left, while the expressions read the entry as it was before the block. A write below an
absent record creates it, also in an entry that does not exist.

### Case description

```yaml
gesBlock: case
id: owned-verbs-at-nested-places
sources:
  - name: owned-verbs-at-nested-places.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record('Card', [bio: 'a', points: 7, tags: ['x']])\nsteps: [:Record('Step', [badges: [], locked: false, name: 'A']), :Record('Step', [badges: ['r', 'g'], card: :Record('Card', [bio: 'q', points: 8, tags: []]), locked: false, name: 'B'])]\nwins: 3\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:3", missing: true }
```

### Source code under test

```ges
module main
on Write(flow as @Flow, at) {
  let t be transaction {
    set flow.card.bio to 'b'
    add 5 to flow.card.points
    subtract 2 from flow.card.points
    scale flow.card.points by 2
    raise flow.card.points to at least 30
    lower flow.card.points to at most 25
    append flow.card.bio to flow.card.tags
    append 'z' to flow.card.tags
    remove first from flow.card.tags
    set flow.card.tags[at] to 'y'
    set flow.steps[at - 1].locked to true
    append 'n' to flow.steps[1].badges
    set flow.steps[at].badges[flow.card.points - 5] to 'w'
    remove first from flow.steps[at].badges
    add 1 to flow.steps[at].card.points
    set flow.steps[at].card.bio to nothing
  }
  emit State(status: t.status, card: flow.card as :Text, steps: flow.steps as :Text, wins: flow.wins)
}
on Create(flow as @Flow) {
  let t be transaction {
    set flow.card.bio to nothing
    set flow.wins to 1
  }
  let before be flow.card
  let u be transaction {
    add 2 to flow.card.points
    append 'n' to flow.card.tags
  }
  emit Created(first: t.status, before: before, status: u.status, card: flow.card as :Text)
}
on Enter(flow as @Flow) {
  let t be transaction { set flow.card.bio to 'b' }
  emit Created(status: t.status, card: flow.card as :Text, wins: flow.wins)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| create | Create | completion | |
| enter | Enter | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:1" } }
        - { name: at, value: { type: ":Number.int64", value: "2" } }
    local:
      - { name: State, args: [{ name: status, value: { type: ":Tag", value: applied } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 25, tags: [\"a\", \"y\"]])" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [\"n\"], locked: true, name: \"A\"]), :Record(\"Step\", [badges: [\"w\"], card: :Record(\"Card\", [points: 9, tags: []]), locked: false, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "3" } }] }
  create:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:2" } }
    local:
      - { name: Created, args: [{ name: first, value: { type: ":Tag", value: "applied" } }, { name: before, value: { type: ":Nothing" } }, { name: status, value: { type: ":Tag", value: "applied" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 7, tags: [\"n\"]])" } }] }
  enter:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:3" } }
    local:
      - { name: Created, args: [{ name: status, value: { type: ":Tag", value: applied } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
```

---

## Test: a verb that cannot apply at a nested place rejects the block

An index outside its List or that is no whole number, `nothing` for an element, a List beyond its maximum, an empty List, arithmetic
across units and a broken rule of the record inside reject the whole block as at a field of the entry, and the other verb of
the block changes nothing.

### Case description

```yaml
gesBlock: case
id: owned-nested-rejections
sources:
  - name: owned-nested-rejections.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record('Card', [bio: 'a', points: 7, tags: ['x', 'y', 'z']])\nsteps: [:Record('Step', [badges: [], locked: false, name: 'A']), :Record('Step', [badges: [], locked: false, name: 'B'])]\nwins: 0\n" }
```

### Source code under test

```ges
module main
on Write(flow as @Flow) {
  let t1 be transaction { set flow.wins to 9; set flow.steps[3].name to 'C' }
  let t2 be transaction { set flow.wins to 9; set flow.steps[0].name to 'C' }
  let t3 be transaction { set flow.wins to 9; set flow.steps[1.5].name to 'C' }
  let t4 be transaction { set flow.wins to 9; set flow.steps['a'].name to 'C' }
  let t5 be transaction { set flow.wins to 9; set flow.card.tags[1] to nothing }
  let t6 be transaction { set flow.wins to 9; append nothing to flow.card.tags }
  let t7 be transaction { set flow.wins to 9; append 'v' to flow.card.tags }
  let t8 be transaction { set flow.wins to 9; remove first from flow.steps[1].badges }
  let t9 be transaction { set flow.wins to 9; remove first from flow.steps[1].card.tags }
  let t10 be transaction { set flow.wins to 9; add 1m to flow.card.points }
  let t11 be transaction { set flow.wins to 9; set flow.card.points to 200 }
  let t12 be transaction { set flow.wins to 9; set flow.steps[2].name to nothing }
  let t13 be transaction { set flow.wins to 9; set flow.card.bio to 12 }
  let t14 be transaction { set flow.wins to 9; set flow.card.points to 'abc' }
  let t15 be transaction { set flow.wins to 9; set flow.wins to 'abc' }
  emit Out(reasons: [t1.reason, t2.reason, t3.reason, t4.reason, t5.reason, t6.reason, t7.reason, t8.reason, t9.reason, t10.reason, t11.reason, t12.reason, t13.reason, t14.reason, t15.reason], wins: flow.wins, card: flow.card as :Text)
}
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
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:1" } }
    local:
      - { name: Out, args: [{ name: reasons, value: { type: ":List", items: [{ type: ":Tag", value: indexOutOfBounds }, { type: ":Tag", value: indexOutOfBounds }, { type: ":Tag", value: typeMismatch }, { type: ":Tag", value: typeMismatch }, { type: ":Tag", value: typeMismatch }, { type: ":Tag", value: typeMismatch }, { type: ":Tag", value: indexOutOfBounds }, { type: ":Tag", value: indexOutOfBounds }, { type: ":Tag", value: indexOutOfBounds }, { type: ":Tag", value: typeMismatch }, { type: ":Tag", value: fieldRule }, { type: ":Tag", value: fieldRule }, { type: ":Tag", value: fieldRule }, { type: ":Tag", value: fieldRule }, { type: ":Tag", value: fieldRule }] } }, { name: wins, value: { type: ":Number.int64", value: "0" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 7, tags: [\"x\", \"y\", \"z\"]])" } }] }
```

---

## Test: a routed verb at a nested place sends its path and base

On a type `without overwrite` a `set` below records carries the base of its value, and every verb below an element the base of the whole
element. An operation whose place an earlier one of the block replaced carries none. Below an absent record or a missing
entry the base is `absent`. Arithmetic below records carries none.

### Case description

```yaml
gesBlock: case
id: routed-verbs-at-nested-places
sources:
  - name: routed-verbs-at-nested-places.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 without overwrite\n"]
  resolvers: [Flow]
  caches: [Flow]
  access: { Flow: acceptsChanges }
  routes: { Flow: owner }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record('Card', [bio: 'a', points: 7, tags: ['x']])\nsteps: [:Record('Step', [badges: [], locked: false, name: 'A']), :Record('Step', [badges: ['r'], locked: false, name: 'B'])]\nwins: 3\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:3", missing: true }
```

### Source code under test

```ges
module main
on Write(flow as @Flow, bare as @Flow, gone as @Flow, at) {
  let seen be [flow.wins, bare.wins, gone.wins]
  transaction {
    set flow.card.bio to 'b'
    set flow.card.bio to 'c'
    add 1 to flow.card.points
    append 'y' to flow.card.tags
    remove first from flow.card.tags
    set flow.card.tags[1] to 'z'
    set flow.steps[at].name to 'N'
    set flow.steps[at - 1].badges[1] to 'w'
    append 'q' to flow.steps[at].badges
    add 1 to flow.steps[1].card.points
    set flow.steps[1] to :Record('Step', [name: 'S'])
    set flow.steps[1].locked to true
    set bare.card.bio to 'b'
    set gone.card.bio to 'b'
  }
}
on Overwrite(flow as @Flow) {
  let seen be flow.wins
  transaction overwrite { set flow.card.bio to 'b' }
}
on Reject(flow as @Flow, at) {
  let t be transaction { add 1 to flow.wins; set flow.steps[at].name to 'N' }
  let u be transaction { set flow.card.tags[1] to nothing }
  emit Out(first: t.reason, second: u.reason)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| overwrite | Overwrite | completion | |
| reject | Reject | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:1" } }
        - { name: bare, value: { type: ":Handle", value: "@Flow:2" } }
        - { name: gone, value: { type: ":Handle", value: "@Flow:3" } }
        - { name: at, value: { type: ":Number.int64", value: "2" } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: { type: ":Text", value: b }, base: "bytes:230c" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: { type: ":Text", value: c } }
          - { verb: add, type: Flow, entry: "@Flow:1", path: "card.points", value: { type: ":Number.int64", value: "1" } }
          - { verb: append, type: Flow, entry: "@Flow:1", path: "card.tags", value: { type: ":Text", value: y } }
          - { verb: removeFirst, type: Flow, entry: "@Flow:1", path: "card.tags", base: "bytes:050f" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.tags[1]", value: { type: ":Text", value: z } }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[2].name", value: { type: ":Text", value: N }, base: "bytes:21a4c801" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[1].badges[1]", value: { type: ":Text", value: w }, base: "bytes:1104" }
          - { verb: append, type: Flow, entry: "@Flow:1", path: "steps[2].badges", value: { type: ":Text", value: q }, base: "bytes:21a4c801" }
          - { verb: add, type: Flow, entry: "@Flow:1", path: "steps[1].card.points", value: { type: ":Number.int64", value: "1" }, base: "bytes:1104" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[1]", value: { type: ":Step", entries: [{ key: name, value: { type: ":Text", value: S } }] }, base: "bytes:1104" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[1].locked", value: { type: ":Boolean", value: "true" } }
          - { verb: set, type: Flow, entry: "@Flow:2", path: "card.bio", value: { type: ":Text", value: b }, base: absent }
          - { verb: set, type: Flow, entry: "@Flow:3", path: "card.bio", value: { type: ":Text", value: b }, base: absent }
  overwrite:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:1" } }
    changeSends:
      - id: 2
        route: owner
        overwrite: true
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: { type: ":Text", value: b } }
  reject:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:1" } }
        - { name: at, value: { type: ":Number.int64", value: "0" } }
    local:
      - { name: Out, args: [{ name: first, value: { type: ":Tag", value: indexOutOfBounds } }, { name: second, value: { type: ":Tag", value: typeMismatch } }] }
```

---

## Test: a verb through a view writes the place of the state it shows

The path starts at a field of the view and names the state's place, also through a projection of a projection. The base comes
from the state read through the view: a renamed record gives the base of what lies below it, `absent` when the state has no such record. A field taken from inside a record
gives the base of its value, and none when it is absent, since the view cannot tell whether the record is there.

### Case description

```yaml
gesBlock: case
id: routed-verbs-through-views
sources:
  - name: routed-verbs-through-views.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nprojection :Card2 of :Flow as { title: card, steps }\nprojection :Bio of :Flow as { bio: card.bio, score: card.points, wins }\nprojection :Deep of :Bio as { text: bio }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 without overwrite\n"]
  caches: [Flow]
  access: { Flow: acceptsChanges }
  routes: { Flow: owner }
  views:
    Flow:
      Card2:
        "@Flow:1": ":Record('Card2', [title: :Record('Card', [bio: 'a', points: 7, tags: []]), steps: [:Record('Step', [badges: [], locked: false, name: 'A'])]])"
        "@Flow:2": ":Record('Card2', [steps: []])"
      Bio:
        "@Flow:1": ":Record('Bio', [bio: 'a', score: 7, wins: 3])"
        "@Flow:2": ":Record('Bio', [wins: 0])"
      Deep:
        "@Flow:1": ":Record('Deep', [text: 'a'])"
```

### Source code under test

```ges
module main
on Renamed(flow as @Flow(:Card2), bare as @Flow(:Card2)) {
  let seen be [flow.title, bare.title]
  transaction {
    set flow.title.bio to 'b'
    set flow.steps[1].name to 'N'
    set bare.title.bio to 'b'
    add 1 to flow.title.points
  }
}
on Inside(flow as @Flow(:Bio), bare as @Flow(:Bio)) {
  let seen be [flow.wins, bare.wins]
  transaction {
    set flow.bio to 'b'
    set bare.bio to 'b'
    add 1 to flow.score
    set flow.wins to 4
  }
}
on Deep(flow as @Flow(:Deep)) {
  let seen be flow.text
  transaction { set flow.text to 'b' }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| renamed | Renamed | completion | |
| inside | Inside | completion | |
| deep | Deep | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  renamed:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:1" } }
        - { name: bare, value: { type: ":Handle", value: "@Flow:2" } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Flow, projection: Card2, entry: "@Flow:1", path: "card.bio", value: { type: ":Text", value: b }, base: "bytes:230c" }
          - { verb: set, type: Flow, projection: Card2, entry: "@Flow:1", path: "steps[1].name", value: { type: ":Text", value: N }, base: "bytes:1104" }
          - { verb: set, type: Flow, projection: Card2, entry: "@Flow:2", path: "card.bio", value: { type: ":Text", value: b }, base: absent }
          - { verb: add, type: Flow, projection: Card2, entry: "@Flow:1", path: "card.points", value: { type: ":Number.int64", value: "1" } }
  inside:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:1" } }
        - { name: bare, value: { type: ":Handle", value: "@Flow:2" } }
    changeSends:
      - id: 2
        route: owner
        operations:
          - { verb: set, type: Flow, projection: Bio, entry: "@Flow:1", path: "card.bio", value: { type: ":Text", value: b }, base: "bytes:230c" }
          - { verb: set, type: Flow, projection: Bio, entry: "@Flow:2", path: "card.bio", value: { type: ":Text", value: b } }
          - { verb: add, type: Flow, projection: Bio, entry: "@Flow:1", path: "card.points", value: { type: ":Number.int64", value: "1" } }
          - { verb: set, type: Flow, projection: Bio, entry: "@Flow:1", path: wins, value: { type: ":Number.int64", value: "4" }, base: "bytes:03" }
  deep:
    input:
      args:
        - { name: flow, value: { type: ":Handle", value: "@Flow:1" } }
    changeSends:
      - id: 3
        route: owner
        operations:
          - { verb: set, type: Flow, projection: Deep, entry: "@Flow:1", path: "card.bio", value: { type: ":Text", value: b }, base: "bytes:230c" }
```
