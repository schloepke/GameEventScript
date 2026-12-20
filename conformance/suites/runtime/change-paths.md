---
formatVersion: 1
suiteId: runtime.change-paths
title: Change requests at nested places
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, change-requests, handles]
---

# Change requests at nested places

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify how an owner reads, checks and writes a [change path](../../../specs/HostRuntime.md#change-paths) that goes on
below a record or an element of a List: the verbs, records that are absent on the way, the bases and conflicts of a
place, the issues, parked conflicts and compensation.

---

## Test: every verb works below a record and a List element

Each request is one operation on its own entry. A path goes on through a record or through one element of a List of
records; every verb then does there what it does on a field of the entry, and everything beside the place stays. `append`
respects the maximum of the List at the path.

### Case description

```yaml
gesBlock: case
id: verbs-at-nested-places
sources:
  - name: verbs-at-nested-places.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: [\"x\"]])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 3\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:6", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:7", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:8", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:9", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: [\"x\"]])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:10", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: [\"x\", \"y\", \"z\"]])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:11", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: [\"x\", \"y\"]])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:12", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:13", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: [\"x\", \"y\"]])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:14", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: [\"x\", \"y\"]])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:15", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:16", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:17", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [\"r\", \"g\"], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:18", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [\"r\", \"g\"], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:19", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], card: :Record(\"Card\", [bio: \"q\", points: 8, tags: []]), locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:20", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:21", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
stepActions:
  write:
    # 1: set below a record
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'b'" }
      expectResult: true
    # 2: set nothing to an optional field
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "card.bio", value: "nothing" }
      expectResult: true
    # 3: set nothing to a field with a default
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Flow, entry: "@Flow:3", path: "card.points", value: "nothing" }
      expectResult: true
    # 4: add
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: add, type: Flow, entry: "@Flow:4", path: "card.points", value: "3" }
      expectResult: true
    # 5: subtract
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: subtract, type: Flow, entry: "@Flow:5", path: "card.points", value: "3" }
      expectResult: true
    # 6: scale
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: scale, type: Flow, entry: "@Flow:6", path: "card.points", value: "2" }
      expectResult: true
    # 7: raise
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations:
          - { verb: raise, type: Flow, entry: "@Flow:7", path: "card.points", value: "9" }
      expectResult: true
    # 8: lower
    - submitChangeRequest:
        author: 2
        transaction: 8
        operations:
          - { verb: lower, type: Flow, entry: "@Flow:8", path: "card.points", value: "2" }
      expectResult: true
    # 9: append to a List in a record
    - submitChangeRequest:
        author: 2
        transaction: 9
        operations:
          - { verb: append, type: Flow, entry: "@Flow:9", path: "card.tags", value: "'y'" }
      expectResult: true
    # 10: append to a full List in a record
    - submitChangeRequest:
        author: 2
        transaction: 10
        operations:
          - { verb: append, type: Flow, entry: "@Flow:10", path: "card.tags", value: "'w'" }
      expectResult: true
    # 11: removeFirst from a List in a record
    - submitChangeRequest:
        author: 2
        transaction: 11
        operations:
          - { verb: removeFirst, type: Flow, entry: "@Flow:11", path: "card.tags" }
      expectResult: true
    # 12: removeFirst from an empty List
    - submitChangeRequest:
        author: 2
        transaction: 12
        operations:
          - { verb: removeFirst, type: Flow, entry: "@Flow:12", path: "card.tags" }
      expectResult: true
    # 13: set one element of a List in a record
    - submitChangeRequest:
        author: 2
        transaction: 13
        operations:
          - { verb: set, type: Flow, entry: "@Flow:13", path: "card.tags[2]", value: "'z'" }
      expectResult: true
    # 14: an element takes no nothing
    - submitChangeRequest:
        author: 2
        transaction: 14
        operations:
          - { verb: set, type: Flow, entry: "@Flow:14", path: "card.tags[2]", value: "nothing" }
      expectResult: true
    # 15: set below an element
    - submitChangeRequest:
        author: 2
        transaction: 15
        operations:
          - { verb: set, type: Flow, entry: "@Flow:15", path: "steps[2].locked", value: "true" }
      expectResult: true
    # 16: append below an element, to its maximum
    - submitChangeRequest:
        author: 2
        transaction: 16
        operations:
          - { verb: append, type: Flow, entry: "@Flow:16", path: "steps[1].badges", value: "'r'" }
          - { verb: append, type: Flow, entry: "@Flow:16", path: "steps[1].badges", value: "'g'" }
      expectResult: true
    # 17: append below an element, beyond the maximum
    - submitChangeRequest:
        author: 2
        transaction: 17
        operations:
          - { verb: append, type: Flow, entry: "@Flow:17", path: "steps[1].badges", value: "'b'" }
      expectResult: true
    # 18: an element of a List in an element
    - submitChangeRequest:
        author: 2
        transaction: 18
        operations:
          - { verb: set, type: Flow, entry: "@Flow:18", path: "steps[1].badges[2]", value: "'b'" }
      expectResult: true
    # 19: add below a record in an element
    - submitChangeRequest:
        author: 2
        transaction: 19
        operations:
          - { verb: add, type: Flow, entry: "@Flow:19", path: "steps[2].card.points", value: "1" }
      expectResult: true
    # 20: a number added to a Text
    - submitChangeRequest:
        author: 2
        transaction: 20
        operations:
          - { verb: add, type: Flow, entry: "@Flow:20", path: "card.bio", value: "1" }
      expectResult: true
    # 21: several places of one entry
    - submitChangeRequest:
        author: 2
        transaction: 21
        operations:
          - { verb: set, type: Flow, entry: "@Flow:21", path: "card.bio", value: "'b'" }
          - { verb: set, type: Flow, entry: "@Flow:21", path: "steps[2].name", value: "'C'" }
          - { verb: add, type: Flow, entry: "@Flow:21", path: "wins", value: "1" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, card: flow.card as :Text, steps: flow.steps as :Text, wins: flow.wins) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }, { type: ":Handle", value: "@Flow:6" }, { type: ":Handle", value: "@Flow:7" }, { type: ":Handle", value: "@Flow:8" }, { type: ":Handle", value: "@Flow:9" }, { type: ":Handle", value: "@Flow:10" }, { type: ":Handle", value: "@Flow:11" }, { type: ":Handle", value: "@Flow:12" }, { type: ":Handle", value: "@Flow:13" }, { type: ":Handle", value: "@Flow:14" }, { type: ":Handle", value: "@Flow:15" }, { type: ":Handle", value: "@Flow:16" }, { type: ":Handle", value: "@Flow:17" }, { type: ":Handle", value: "@Flow:18" }, { type: ":Handle", value: "@Flow:19" }, { type: ":Handle", value: "@Flow:20" }, { type: ":Handle", value: "@Flow:21" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 7, tags: [\"x\"]])" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "3" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 10, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 4, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:6" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 14, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:7" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 9, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:8" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 2, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:9" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: [\"x\", \"y\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:10" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: [\"x\", \"y\", \"z\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:11" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: [\"y\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:12" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:13" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: [\"x\", \"z\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:14" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: [\"x\", \"y\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:15" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: true, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:16" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [\"r\", \"g\"], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:17" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [\"r\", \"g\"], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:18" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [\"r\", \"b\"], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:19" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], card: :Record(\"Card\", [bio: \"q\", points: 9, tags: []]), locked: false, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:20" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:21" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"C\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "1" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: applied }
      - { id: 4, author: 2, transaction: 4, status: applied }
      - { id: 5, author: 2, transaction: 5, status: applied }
      - { id: 6, author: 2, transaction: 6, status: applied }
      - { id: 7, author: 2, transaction: 7, status: applied }
      - { id: 8, author: 2, transaction: 8, status: applied }
      - { id: 9, author: 2, transaction: 9, status: applied }
      - { id: 10, author: 2, transaction: 10, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 11, author: 2, transaction: 11, status: applied }
      - { id: 12, author: 2, transaction: 12, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 13, author: 2, transaction: 13, status: applied }
      - { id: 14, author: 2, transaction: 14, status: rejected, reason: typeMismatch, issues: [{ operation: 0, detail: typeMismatch }] }
      - { id: 15, author: 2, transaction: 15, status: applied }
      - { id: 16, author: 2, transaction: 16, status: applied }
      - { id: 17, author: 2, transaction: 17, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 18, author: 2, transaction: 18, status: applied }
      - { id: 19, author: 2, transaction: 19, status: applied }
      - { id: 20, author: 2, transaction: 20, status: rejected, reason: typeMismatch, issues: [{ operation: 0, detail: typeMismatch }] }
      - { id: 21, author: 2, transaction: 21, status: applied }
```

---

## Test: a write below an absent record creates it

A write below an absent record creates the record with the defaults of its schema, also on an entry that does not exist.
Several operations may fill it; only the final state must satisfy the schema. `set` to `nothing` and `removeFirst` create
nothing, and no write creates an element of a List.

### Case description

```yaml
gesBlock: case
id: absent-records-on-the-way
sources:
  - name: absent-records-on-the-way.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:6", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:7", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:8", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:9", missing: true }
    - { handle: "@Flow:10", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 9, tags: [\"x\"]])\nsteps: []\nwins: 0\n" }
stepActions:
  write:
    # 1: set creates the record
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'b'" }
      expectResult: true
    # 2: add starts from the default
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: add, type: Flow, entry: "@Flow:2", path: "card.points", value: "1" }
      expectResult: true
    # 3: append starts from the empty List
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: append, type: Flow, entry: "@Flow:3", path: "card.tags", value: "'x'" }
      expectResult: true
    # 4: nothing creates nothing
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "card.bio", value: "nothing" }
      expectResult: true
    # 5: removeFirst finds no List
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: removeFirst, type: Flow, entry: "@Flow:5", path: "card.tags" }
      expectResult: true
    # 6: an element below the absent record
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Flow, entry: "@Flow:6", path: "card.tags[1]", value: "'x'" }
      expectResult: true
    # 7: no element is created
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations:
          - { verb: set, type: Flow, entry: "@Flow:7", path: "steps[1].name", value: "'A'" }
      expectResult: true
    # 8: below an element
    - submitChangeRequest:
        author: 2
        transaction: 8
        operations:
          - { verb: set, type: Flow, entry: "@Flow:8", path: "steps[1].card.bio", value: "'b'" }
          - { verb: add, type: Flow, entry: "@Flow:8", path: "steps[1].card.points", value: "2" }
      expectResult: true
    # 9: a missing entry
    - submitChangeRequest:
        author: 2
        transaction: 9
        operations:
          - { verb: set, type: Flow, entry: "@Flow:9", path: "card.bio", value: "'b'" }
      expectResult: true
    # 10: the record set to nothing and filled again
    - submitChangeRequest:
        author: 2
        transaction: 10
        operations:
          - { verb: set, type: Flow, entry: "@Flow:10", path: "card", value: "nothing" }
          - { verb: set, type: Flow, entry: "@Flow:10", path: "card.bio", value: "'b'" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, card: flow.card as :Text, steps: flow.steps as :Text, wins: flow.wins) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }, { type: ":Handle", value: "@Flow:6" }, { type: ":Handle", value: "@Flow:7" }, { type: ":Handle", value: "@Flow:8" }, { type: ":Handle", value: "@Flow:9" }, { type: ":Handle", value: "@Flow:10" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 6, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: [\"x\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:6" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:7" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:8" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], card: :Record(\"Card\", [bio: \"b\", points: 7, tags: []]), locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:9" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:10" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: applied }
      - { id: 4, author: 2, transaction: 4, status: applied }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 7, author: 2, transaction: 7, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 8, author: 2, transaction: 8, status: applied }
      - { id: 9, author: 2, transaction: 9, status: applied }
      - { id: 10, author: 2, transaction: 10, status: applied }
```

---

## Test: a path the state does not have rejects

A name the schema lacks is `#fieldRule`, an index on something that is no List `#typeMismatch`, and an index beyond the
List `#indexOutOfBounds`. A value the field's rule refuses is `#fieldRule`. A place the schema lacks rejects before the base
is compared, so a base that does not match changes nothing.

### Case description

```yaml
gesBlock: case
id: nested-places-the-state-lacks
sources:
  - name: nested-places-the-state-lacks.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: [\"x\"]])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:6", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:7", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:8", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:9", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:10", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:11", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:12", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:13", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
stepActions:
  write:
    # 1: no such field in the record
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.nick", value: "'b'" }
      expectResult: true
    # 2: no such field in the element
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "steps[1].nick", value: "'b'" }
      expectResult: true
    # 3: below a Text
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Flow, entry: "@Flow:3", path: "card.bio.more", value: "'b'" }
      expectResult: true
    # 4: below an element that is no record
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "card.tags[1].more", value: "'b'" }
      expectResult: true
    # 5: below a List without an index
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Flow, entry: "@Flow:5", path: "steps.name", value: "'b'" }
      expectResult: true
    # 6: an index on a record on the way
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Flow, entry: "@Flow:6", path: "card[1].bio", value: "'b'" }
      expectResult: true
    # 7: an index on a Text at the end
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations:
          - { verb: set, type: Flow, entry: "@Flow:7", path: "card.bio[1]", value: "'b'" }
      expectResult: true
    # 8: an index beyond the List on the way
    - submitChangeRequest:
        author: 2
        transaction: 8
        operations:
          - { verb: set, type: Flow, entry: "@Flow:8", path: "steps[2].name", value: "'b'" }
      expectResult: true
    # 9: an index beyond the List at the end
    - submitChangeRequest:
        author: 2
        transaction: 9
        operations:
          - { verb: set, type: Flow, entry: "@Flow:9", path: "steps[1].badges[1]", value: "'b'" }
      expectResult: true
    # 10: a value outside its rule
    - submitChangeRequest:
        author: 2
        transaction: 10
        operations:
          - { verb: set, type: Flow, entry: "@Flow:10", path: "card.points", value: "101" }
      expectResult: true
    # 11: a Text too long in an element
    - submitChangeRequest:
        author: 2
        transaction: 11
        operations:
          - { verb: set, type: Flow, entry: "@Flow:11", path: "steps[1].name", value: "'123456789'" }
      expectResult: true
    # 12: append to a Text
    - submitChangeRequest:
        author: 2
        transaction: 12
        operations:
          - { verb: append, type: Flow, entry: "@Flow:12", path: "card.bio", value: "'b'" }
      expectResult: true
    # 13: an unknown place with a base that does not match
    - submitChangeRequest:
        author: 2
        transaction: 13
        operations:
          - { verb: set, type: Flow, entry: "@Flow:13", path: "card.bio.more", value: "'b'" }
          - { verb: set, type: Flow, entry: "@Flow:13", path: "card.bio", value: "'b'", base: "bytes:430f" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, card: flow.card as :Text, steps: flow.steps as :Text, wins: flow.wins) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }, { type: ":Handle", value: "@Flow:6" }, { type: ":Handle", value: "@Flow:7" }, { type: ":Handle", value: "@Flow:8" }, { type: ":Handle", value: "@Flow:9" }, { type: ":Handle", value: "@Flow:10" }, { type: ":Handle", value: "@Flow:11" }, { type: ":Handle", value: "@Flow:12" }, { type: ":Handle", value: "@Flow:13" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: [\"x\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:6" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:7" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:8" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:9" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:10" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:11" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:12" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:13" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: typeMismatch, issues: [{ operation: 0, detail: typeMismatch }] }
      - { id: 7, author: 2, transaction: 7, status: rejected, reason: typeMismatch, issues: [{ operation: 0, detail: typeMismatch }] }
      - { id: 8, author: 2, transaction: 8, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 9, author: 2, transaction: 9, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 10, author: 2, transaction: 10, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 11, author: 2, transaction: 11, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 12, author: 2, transaction: 12, status: rejected, reason: typeMismatch, issues: [{ operation: 0, detail: typeMismatch }] }
      - { id: 13, author: 2, transaction: 13, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
```

---

## Test: conflicts of nested places follow values, not names

Every request carries the [base](../../../specs/HostRuntime.md#change-bases) of the state its author read; the entry
already holds what somebody else changed in the meantime. Different places of one record do not conflict, the same place
does unless the owner already holds the proposed value. Below an element of a List the base is the whole element, so a
change of that element and a List that moved are conflicts, which are never merged away.

### Case description

```yaml
gesBlock: case
id: nested-bases-follow-values
sources:
  - name: nested-bases-follow-values.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 9, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"c\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"b\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 9, tags: [\"x\"]])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"c\", points: 9, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:6", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"c\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:7", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:8", document: ":Schema(:Flow)\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:9", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:10", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"b\", points: 9, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:11", document: ":Schema(:Flow)\nsteps: []\nwins: 4\n" }
    - { handle: "@Flow:12", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: true, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"R\"])]\nwins: 0\n" }
    - { handle: "@Flow:13", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: true, name: \"R\"])]\nwins: 0\n" }
    - { handle: "@Flow:14", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"R\"]), :Record(\"Step\", [badges: [], locked: false, name: \"S\"])]\nwins: 0\n" }
    - { handle: "@Flow:15", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"X\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"R\"])]\nwins: 0\n" }
    - { handle: "@Flow:16", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"R\"]), :Record(\"Step\", [badges: [], locked: false, name: \"S\"])]\nwins: 0\n" }
    - { handle: "@Flow:17", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"])]\nwins: 0\n" }
    - { handle: "@Flow:18", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [\"r\"], locked: false, name: \"Z\"])]\nwins: 0\n" }
    - { handle: "@Flow:19", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: true, name: \"Q\"])]\nwins: 0\n" }
    - { handle: "@Flow:20", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: true, name: \"Q\"])]\nwins: 0\n" }
    - { handle: "@Flow:21", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"X\"])]\nwins: 0\n" }
    - { handle: "@Flow:22", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Z\"])]\nwins: 0\n" }
    - { handle: "@Flow:23", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 20, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:24", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: [\"z\", \"y\"]])\nsteps: []\nwins: 0\n" }
stepActions:
  write:
    # 1: another field of the record changed
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'b'", base: "bytes:230c" }
      expectResult: true
    # 2: the same place, another text
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "card.bio", value: "'b'", base: "bytes:230c" }
      expectResult: true
    # 3: the same place, the same text
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Flow, entry: "@Flow:3", path: "card.bio", value: "'b'", base: "bytes:230c" }
      expectResult: true
    # 4: a new record with the same value there
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "card.bio", value: "'b'", base: "bytes:230c" }
      expectResult: true
    # 5: the record above changed the value
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Flow, entry: "@Flow:5", path: "card.bio", value: "'b'", base: "bytes:230c" }
      expectResult: true
    # 6: the whole record against a field in it
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Flow, entry: "@Flow:6", path: "card", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])", base: "bytes:475801" }
      expectResult: true
    # 7: the record was removed
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations:
          - { verb: set, type: Flow, entry: "@Flow:7", path: "card.bio", value: "'b'", base: "bytes:230c" }
      expectResult: true
    # 8: the record was and is absent
    - submitChangeRequest:
        author: 2
        transaction: 8
        operations:
          - { verb: set, type: Flow, entry: "@Flow:8", path: "card.bio", value: "'b'", base: "absent" }
      expectResult: true
    # 9: the record was created without the value
    - submitChangeRequest:
        author: 2
        transaction: 9
        operations:
          - { verb: set, type: Flow, entry: "@Flow:9", path: "card.bio", value: "'b'", base: "absent" }
      expectResult: true
    # 10: the record was created with the proposed value
    - submitChangeRequest:
        author: 2
        transaction: 10
        operations:
          - { verb: set, type: Flow, entry: "@Flow:10", path: "card.bio", value: "'b'", base: "absent" }
      expectResult: true
    # 11: the entry was created without the record
    - submitChangeRequest:
        author: 2
        transaction: 11
        operations:
          - { verb: set, type: Flow, entry: "@Flow:11", path: "card.bio", value: "'b'", base: "absent" }
      expectResult: true
    # 12: another element changed
    - submitChangeRequest:
        author: 2
        transaction: 12
        operations:
          - { verb: set, type: Flow, entry: "@Flow:12", path: "steps[3].name", value: "'Z'", base: "bytes:2105" }
      expectResult: true
    # 13: another field of the element changed
    - submitChangeRequest:
        author: 2
        transaction: 13
        operations:
          - { verb: set, type: Flow, entry: "@Flow:13", path: "steps[3].name", value: "'Z'", base: "bytes:2105" }
      expectResult: true
    # 14: an element appended
    - submitChangeRequest:
        author: 2
        transaction: 14
        operations:
          - { verb: set, type: Flow, entry: "@Flow:14", path: "steps[3].name", value: "'Z'", base: "bytes:2105" }
      expectResult: true
    # 15: an element inserted before it, with the same value there
    - submitChangeRequest:
        author: 2
        transaction: 15
        operations:
          - { verb: set, type: Flow, entry: "@Flow:15", path: "steps[3].locked", value: "true", base: "bytes:2105" }
      expectResult: true
    # 16: an element removed before it
    - submitChangeRequest:
        author: 2
        transaction: 16
        operations:
          - { verb: set, type: Flow, entry: "@Flow:16", path: "steps[3].locked", value: "true", base: "bytes:2105" }
      expectResult: true
    # 17: the List shortened below the index
    - submitChangeRequest:
        author: 2
        transaction: 17
        operations:
          - { verb: set, type: Flow, entry: "@Flow:17", path: "steps[3].name", value: "'Z'", base: "bytes:2105" }
      expectResult: true
    # 18: the same value below another element is no success
    - submitChangeRequest:
        author: 2
        transaction: 18
        operations:
          - { verb: set, type: Flow, entry: "@Flow:18", path: "steps[3].name", value: "'Z'", base: "bytes:2105" }
      expectResult: true
    # 19: the whole List against an element
    - submitChangeRequest:
        author: 2
        transaction: 19
        operations:
          - { verb: set, type: Flow, entry: "@Flow:19", path: "steps", value: "[]", base: "bytes:0a28882800" }
      expectResult: true
    # 20: a whole element against a field in it
    - submitChangeRequest:
        author: 2
        transaction: 20
        operations:
          - { verb: set, type: Flow, entry: "@Flow:20", path: "steps[2]", value: ":Record(\"Step\", [badges: [], locked: false, name: \"X\"])", base: "bytes:1105" }
      expectResult: true
    # 21: a whole element, already the same
    - submitChangeRequest:
        author: 2
        transaction: 21
        operations:
          - { verb: set, type: Flow, entry: "@Flow:21", path: "steps[2]", value: ":Record(\"Step\", [badges: [], locked: false, name: \"X\"])", base: "bytes:1105" }
      expectResult: true
    # 22: append below an element that changed
    - submitChangeRequest:
        author: 2
        transaction: 22
        operations:
          - { verb: append, type: Flow, entry: "@Flow:22", path: "steps[3].badges", value: "'r'", base: "bytes:2105" }
      expectResult: true
    # 23: add below a record needs no base
    - submitChangeRequest:
        author: 2
        transaction: 23
        operations:
          - { verb: add, type: Flow, entry: "@Flow:23", path: "card.points", value: "1" }
      expectResult: true
    # 24: an element at the end of a path
    - submitChangeRequest:
        author: 2
        transaction: 24
        operations:
          - { verb: set, type: Flow, entry: "@Flow:24", path: "card.tags[2]", value: "'w'", base: "bytes:c903" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, card: flow.card as :Text, steps: flow.steps as :Text, wins: flow.wins) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }, { type: ":Handle", value: "@Flow:6" }, { type: ":Handle", value: "@Flow:7" }, { type: ":Handle", value: "@Flow:8" }, { type: ":Handle", value: "@Flow:9" }, { type: ":Handle", value: "@Flow:10" }, { type: ":Handle", value: "@Flow:11" }, { type: ":Handle", value: "@Flow:12" }, { type: ":Handle", value: "@Flow:13" }, { type: ":Handle", value: "@Flow:14" }, { type: ":Handle", value: "@Flow:15" }, { type: ":Handle", value: "@Flow:16" }, { type: ":Handle", value: "@Flow:17" }, { type: ":Handle", value: "@Flow:18" }, { type: ":Handle", value: "@Flow:19" }, { type: ":Handle", value: "@Flow:20" }, { type: ":Handle", value: "@Flow:21" }, { type: ":Handle", value: "@Flow:22" }, { type: ":Handle", value: "@Flow:23" }, { type: ":Handle", value: "@Flow:24" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 9, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"c\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 9, tags: [\"x\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"c\", points: 9, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:6" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"c\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:7" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:8" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:9" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:10" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 9, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:11" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "4" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:12" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: true, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Z\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:13" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: true, name: \"R\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:14" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Z\"]), :Record(\"Step\", [badges: [], locked: false, name: \"S\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:15" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"X\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"R\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:16" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"R\"]), :Record(\"Step\", [badges: [], locked: false, name: \"S\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:17" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:18" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [\"r\"], locked: false, name: \"Z\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:19" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: true, name: \"Q\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:20" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: true, name: \"Q\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:21" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"X\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:22" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Q\"]), :Record(\"Step\", [badges: [], locked: false, name: \"Z\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:23" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 21, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:24" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 5, tags: [\"z\", \"w\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 3, author: 2, transaction: 3, status: applied }
      - { id: 4, author: 2, transaction: 4, status: applied }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 7, author: 2, transaction: 7, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 8, author: 2, transaction: 8, status: applied }
      - { id: 9, author: 2, transaction: 9, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 10, author: 2, transaction: 10, status: applied }
      - { id: 11, author: 2, transaction: 11, status: applied }
      - { id: 12, author: 2, transaction: 12, status: applied }
      - { id: 13, author: 2, transaction: 13, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 14, author: 2, transaction: 14, status: applied }
      - { id: 15, author: 2, transaction: 15, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 16, author: 2, transaction: 16, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 17, author: 2, transaction: 17, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 18, author: 2, transaction: 18, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 19, author: 2, transaction: 19, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 20, author: 2, transaction: 20, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 21, author: 2, transaction: 21, status: applied }
      - { id: 22, author: 2, transaction: 22, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 23, author: 2, transaction: 23, status: applied }
      - { id: 24, author: 2, transaction: 24, status: applied }
```

---

## Test: one request writes a place and what lies in it

On a type declared `without overwrite` every operation that replaces a value needs a base, and so does every verb below an
element of a List. It needs none, and none is compared, when an earlier operation of the request already replaced its
place: a `set` or `removeFirst` at or above its base path, or the removal of the entry. Indices count in the List as the request has
changed it so far.

### Case description

```yaml
gesBlock: case
id: nested-places-in-one-request
sources:
  - name: nested-places-in-one-request.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 without overwrite\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 9, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:6", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:7", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:8", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:9", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:10", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:11", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:12", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:13", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:14", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], card: :Record(\"Card\", [points: 5, tags: []]), locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:15", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:16", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 9, tags: []])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:17", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 9, tags: []])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:18", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
stepActions:
  write:
    # 1: the record, then a field of it
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card", value: ":Record(\"Card\", [bio: \"b\", points: 1, tags: []])", base: "bytes:475802" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'c'" }
      expectResult: true
    # 2: a field, then the record
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "card.bio", value: "'c'", base: "bytes:230c" }
          - { verb: set, type: Flow, entry: "@Flow:2", path: "card", value: ":Record(\"Card\", [bio: \"b\", points: 1, tags: []])", base: "bytes:475801" }
      expectResult: true
    # 3: a field, then the record without base
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Flow, entry: "@Flow:3", path: "card.bio", value: "'c'", base: "bytes:230c" }
          - { verb: set, type: Flow, entry: "@Flow:3", path: "card", value: ":Record(\"Card\", [bio: \"b\", points: 1, tags: []])" }
      expectResult: true
    # 4: the same place twice
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "card.bio", value: "'b'", base: "bytes:230c" }
          - { verb: set, type: Flow, entry: "@Flow:4", path: "card.bio", value: "'c'" }
      expectResult: true
    # 5: two places, one without base
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Flow, entry: "@Flow:5", path: "card.bio", value: "'b'", base: "bytes:230c" }
          - { verb: set, type: Flow, entry: "@Flow:5", path: "card.points", value: "1" }
      expectResult: true
    # 6: two fields of one element, each with its base
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Flow, entry: "@Flow:6", path: "steps[2].name", value: "'C'", base: "bytes:2104" }
          - { verb: set, type: Flow, entry: "@Flow:6", path: "steps[2].locked", value: "true", base: "bytes:2104" }
      expectResult: true
    # 7: two fields of one element, one without base
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations:
          - { verb: set, type: Flow, entry: "@Flow:7", path: "steps[2].name", value: "'C'", base: "bytes:2104" }
          - { verb: set, type: Flow, entry: "@Flow:7", path: "steps[2].locked", value: "true" }
      expectResult: true
    # 8: the same place below an element twice
    - submitChangeRequest:
        author: 2
        transaction: 8
        operations:
          - { verb: set, type: Flow, entry: "@Flow:8", path: "steps[2].name", value: "'C'", base: "bytes:2104" }
          - { verb: set, type: Flow, entry: "@Flow:8", path: "steps[2].name", value: "'D'" }
      expectResult: true
    # 9: the element, then a field of it
    - submitChangeRequest:
        author: 2
        transaction: 9
        operations:
          - { verb: set, type: Flow, entry: "@Flow:9", path: "steps[2]", value: ":Record(\"Step\", [badges: [], locked: false, name: \"X\"])", base: "bytes:2104" }
          - { verb: set, type: Flow, entry: "@Flow:9", path: "steps[2].locked", value: "true" }
      expectResult: true
    # 10: the List, then a field of an element
    - submitChangeRequest:
        author: 2
        transaction: 10
        operations:
          - { verb: set, type: Flow, entry: "@Flow:10", path: "steps", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]", base: "bytes:892000" }
          - { verb: append, type: Flow, entry: "@Flow:10", path: "steps[2].badges", value: "'r'" }
      expectResult: true
    # 11: removeFirst, then the new first element
    - submitChangeRequest:
        author: 2
        transaction: 11
        operations:
          - { verb: removeFirst, type: Flow, entry: "@Flow:11", path: "steps", base: "bytes:8a20082100" }
          - { verb: set, type: Flow, entry: "@Flow:11", path: "steps[1].locked", value: "true" }
      expectResult: true
    # 12: append replaces nothing
    - submitChangeRequest:
        author: 2
        transaction: 12
        operations:
          - { verb: append, type: Flow, entry: "@Flow:12", path: "steps", value: ":Record(\"Step\", [badges: [], locked: false, name: \"B\"])" }
          - { verb: set, type: Flow, entry: "@Flow:12", path: "steps", value: "[]" }
      expectResult: true
    # 13: append needs no base on a field
    - submitChangeRequest:
        author: 2
        transaction: 13
        operations:
          - { verb: append, type: Flow, entry: "@Flow:13", path: "card.tags", value: "'x'" }
          - { verb: add, type: Flow, entry: "@Flow:13", path: "card.points", value: "1" }
      expectResult: true
    # 14: append and add need one below an element
    - submitChangeRequest:
        author: 2
        transaction: 14
        operations:
          - { verb: append, type: Flow, entry: "@Flow:14", path: "steps[1].badges", value: "'x'" }
          - { verb: add, type: Flow, entry: "@Flow:14", path: "steps[1].card.points", value: "1" }
      expectResult: true
    # 15: append below an element with its base
    - submitChangeRequest:
        author: 2
        transaction: 15
        operations:
          - { verb: append, type: Flow, entry: "@Flow:15", path: "steps[1].badges", value: "'x'", base: "bytes:1104" }
      expectResult: true
    # 16: the entry removed and written again
    - submitChangeRequest:
        author: 2
        transaction: 16
        operations:
          - { verb: remove, type: Flow, entry: "@Flow:16", base: "bytes:47588244100000" }
          - { verb: set, type: Flow, entry: "@Flow:16", path: "card.bio", value: "'b'" }
      expectResult: true
    # 17: the whole entry, then a place in it
    - submitChangeRequest:
        author: 2
        transaction: 17
        operations:
          - { verb: set, type: Flow, entry: "@Flow:17", value: ":Record(\"Flow\", [steps: [:Record(\"Step\", [badges: [], locked: false, name: \"B\"])]])", base: "bytes:47588244100000" }
          - { verb: set, type: Flow, entry: "@Flow:17", path: "steps[1].locked", value: "true" }
      expectResult: true
    # 18: a base of the changed state does not match
    - submitChangeRequest:
        author: 2
        transaction: 18
        operations:
          - { verb: set, type: Flow, entry: "@Flow:18", path: "steps[2].name", value: "'C'" }
          - { verb: set, type: Flow, entry: "@Flow:18", path: "steps[2].locked", value: "true", base: "bytes:3104" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, card: flow.card as :Text, steps: flow.steps as :Text, wins: flow.wins) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }, { type: ":Handle", value: "@Flow:6" }, { type: ":Handle", value: "@Flow:7" }, { type: ":Handle", value: "@Flow:8" }, { type: ":Handle", value: "@Flow:9" }, { type: ":Handle", value: "@Flow:10" }, { type: ":Handle", value: "@Flow:11" }, { type: ":Handle", value: "@Flow:12" }, { type: ":Handle", value: "@Flow:13" }, { type: ":Handle", value: "@Flow:14" }, { type: ":Handle", value: "@Flow:15" }, { type: ":Handle", value: "@Flow:16" }, { type: ":Handle", value: "@Flow:17" }, { type: ":Handle", value: "@Flow:18" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"c\", points: 1, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 1, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"c\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:6" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: true, name: \"C\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:7" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:8" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:9" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: true, name: \"X\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:10" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [\"r\"], locked: false, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:11" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: true, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:12" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:13" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [points: 6, tags: [\"x\"]])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:14" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], card: :Record(\"Card\", [points: 5, tags: []]), locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:15" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [\"x\"], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:16" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"b\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:17" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: true, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:18" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: overwriteForbidden, issues: [{ operation: 1, detail: overwriteForbidden }] }
      - { id: 4, author: 2, transaction: 4, status: applied }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: overwriteForbidden, issues: [{ operation: 1, detail: overwriteForbidden }] }
      - { id: 6, author: 2, transaction: 6, status: applied }
      - { id: 7, author: 2, transaction: 7, status: rejected, reason: overwriteForbidden, issues: [{ operation: 1, detail: overwriteForbidden }] }
      - { id: 8, author: 2, transaction: 8, status: rejected, reason: overwriteForbidden, issues: [{ operation: 1, detail: overwriteForbidden }] }
      - { id: 9, author: 2, transaction: 9, status: applied }
      - { id: 10, author: 2, transaction: 10, status: applied }
      - { id: 11, author: 2, transaction: 11, status: applied }
      - { id: 12, author: 2, transaction: 12, status: rejected, reason: overwriteForbidden, issues: [{ operation: 1, detail: overwriteForbidden }] }
      - { id: 13, author: 2, transaction: 13, status: applied }
      - { id: 14, author: 2, transaction: 14, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }, { operation: 1, detail: overwriteForbidden }] }
      - { id: 15, author: 2, transaction: 15, status: applied }
      - { id: 16, author: 2, transaction: 16, status: applied }
      - { id: 17, author: 2, transaction: 17, status: applied }
      - { id: 18, author: 2, transaction: 18, status: rejected, reason: overwriteForbidden, issues: [{ operation: 0, detail: overwriteForbidden }] }
```

---

## Test: a broken rule names the nearest operation

One issue names the first rule the resulting state breaks, at the operation whose path shares the most leading names and
indices with the failing place, the first of several equal ones, and the first on the entry when none shares any.

### Case description

```yaml
gesBlock: case
id: nearest-operation-of-a-broken-rule
sources:
  - name: nearest-operation-of-a-broken-rule.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]\nwins: 0\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: []\nwins: 0\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
stepActions:
  write:
    # 1: the second of three
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "wins", value: "1" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.points", value: "101" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'b'" }
      expectResult: true
    # 2: the element that fails
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "steps[1].name", value: "'C'" }
          - { verb: set, type: Flow, entry: "@Flow:2", path: "steps[2].name", value: "'123456789'" }
      expectResult: true
    # 3: the first of two equally near
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Flow, entry: "@Flow:3", path: "wins", value: "1" }
          - { verb: add, type: Flow, entry: "@Flow:3", path: "card.points", value: "90" }
          - { verb: add, type: Flow, entry: "@Flow:3", path: "card.points", value: "90" }
      expectResult: true
    # 4: a whole record that fails inside
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "wins", value: "1" }
          - { verb: set, type: Flow, entry: "@Flow:4", path: "card", value: ":Record(\"Card\", [bio: \"b\", points: 101, tags: []])" }
      expectResult: true
    # 5: an element without its required field
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Flow, entry: "@Flow:5", path: "wins", value: "1" }
          - { verb: set, type: Flow, entry: "@Flow:5", path: "steps[1].locked", value: "true" }
          - { verb: append, type: Flow, entry: "@Flow:5", path: "steps", value: ":Record(\"Step\", [locked: true])" }
          - { verb: set, type: Flow, entry: "@Flow:5", path: "steps[2].locked", value: "false" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, card: flow.card as :Text, steps: flow.steps as :Text, wins: flow.wins) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"]), :Record(\"Step\", [badges: [], locked: false, name: \"B\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: card, value: { type: ":Text", value: "nothing" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: wins, value: { type: ":Number.int64", value: "0" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: fieldRule, issues: [{ operation: 1, detail: fieldRule }] }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: fieldRule, issues: [{ operation: 1, detail: fieldRule }] }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: fieldRule, issues: [{ operation: 1, detail: fieldRule }] }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: fieldRule, issues: [{ operation: 1, detail: fieldRule }] }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: fieldRule, issues: [{ operation: 3, detail: fieldRule }] }
```

---

## Test: several operations fill a record with required fields

Only the final state must satisfy the schema: a created record without all its required fields is `#fieldRule` at the
operation nearest to the missing one, and several operations may give them one after the other.

### Case description

```yaml
gesBlock: case
id: created-record-with-required-fields
sources:
  - name: created-record-with-required-fields.ges
    program: main
handles:
  schemas: ["schema :Look as { icon: :Text max 8, tone: :Text max 8, size: :Number integer between 1 and 9 default 3 }\nschema :Flow as { look: :Look optional }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\nlook: :Record(\"Look\", [icon: \"leaf\", size: 3, tone: \"red\"])\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\nlook: :Record(\"Look\", [icon: \"leaf\", size: 3, tone: \"red\"])\n" }
stepActions:
  write:
    # 1: one required field is missing
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "look.icon", value: "'leaf'" }
      expectResult: true
    # 2: both are given
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "look.icon", value: "'leaf'" }
          - { verb: set, type: Flow, entry: "@Flow:2", path: "look.tone", value: "'red'" }
      expectResult: true
    # 3: a required field set to nothing
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Flow, entry: "@Flow:3", path: "look.size", value: "4" }
          - { verb: set, type: Flow, entry: "@Flow:3", path: "look.tone", value: "nothing" }
      expectResult: true
    # 4: nothing first, then a value
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "look.tone", value: "nothing" }
          - { verb: set, type: Flow, entry: "@Flow:4", path: "look.tone", value: "'blue'" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, look: flow.look as :Text) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: look, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: look, value: { type: ":Text", value: ":Record(\"Look\", [icon: \"leaf\", size: 3, tone: \"red\"])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: look, value: { type: ":Text", value: ":Record(\"Look\", [icon: \"leaf\", size: 3, tone: \"red\"])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: look, value: { type: ":Text", value: ":Record(\"Look\", [icon: \"leaf\", size: 3, tone: \"blue\"])" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: fieldRule, issues: [{ operation: 1, detail: fieldRule }] }
      - { id: 4, author: 2, transaction: 4, status: applied }
```

---

## Test: defaults and computed fields below a record

A field whose default is a field beside it reads and resets as that field. A computed field follows the fields it reads and
is itself no place, and neither are the parts of a Point.

### Case description

```yaml
gesBlock: case
id: defaults-and-computed-fields-below-a-record
sources:
  - name: defaults-and-computed-fields-below-a-record.ges
    program: main
handles:
  schemas: ["schema :Span as { low: :Number integer between 0 and 99 default 1, high: :Number integer between 0 and 99 default low, width: :Number computed by high - low }\nschema :Flow as { span: :Span optional, place: :Point optional }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\nspan: :Record(\"Span\", [low: 2, high: 9])\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\nspan: :Record(\"Span\", [low: 2, high: 9])\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\nspan: :Record(\"Span\", [low: 2, high: 9])\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\nplace: :Point(x: 1, y: 2, z: 3)\n" }
stepActions:
  write:
    # 1: a default taken from a sibling
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "span.low", value: "7" }
      expectResult: true
    # 2: the sibling default after a reset
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "span.high", value: "nothing" }
      expectResult: true
    # 3: a computed field follows
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: add, type: Flow, entry: "@Flow:3", path: "span.high", value: "5" }
      expectResult: true
    # 4: a computed field is no place
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "span.width", value: "5" }
      expectResult: true
    # 5: a part of a Point is no place
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Flow, entry: "@Flow:5", path: "place.x", value: "5" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, span: flow.span as :Text, place: flow.place as :Text) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: span, value: { type: ":Text", value: ":Record(\"Span\", [high: 7, low: 7, width: 0])" } }, { name: place, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: span, value: { type: ":Text", value: ":Record(\"Span\", [high: 2, low: 2, width: 0])" } }, { name: place, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: span, value: { type: ":Text", value: ":Record(\"Span\", [high: 14, low: 2, width: 12])" } }, { name: place, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: span, value: { type: ":Text", value: ":Record(\"Span\", [high: 9, low: 2, width: 7])" } }, { name: place, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: span, value: { type: ":Text", value: "nothing" } }, { name: place, value: { type: ":Text", value: ":Point(x: 1, y: 2, z: 3)" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: applied }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
```

---

## Test: a path ends at a union, a Map, a List inside a List and a handle

Which places lie below these values depends on the value that stands there, so a path writes them whole. The rest of the
record takes nested paths as any other.

### Case description

```yaml
gesBlock: case
id: fields-a-path-only-ends-at
sources:
  - name: fields-a-path-only-ends-at.ges
    program: main
handles:
  schemas: ["schema :Circle as { radius: :Number integer between 0 and 99 }\nschema :Square as { side: :Number integer between 0 and 99 }\nhandle @Peer of :Circle with id :Number integer between 0 and 99\nschema :Grid as { shape: :Circle | :Square, seen: :Map(@Peer → :Circle) max 4 optional, rows: :List(:List(:Number integer between 0 and 9) max 3) max 3 default [], peer: @Peer optional, size: :Number integer between 0 and 9 default 1 }\nschema :Flow as { grid: :Grid }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ngrid: :Record(\"Grid\", [shape: :Record(\"Circle\", [radius: 4]), rows: [[1, 2], [3]], peer: @Peer:1])\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\ngrid: :Record(\"Grid\", [shape: :Record(\"Circle\", [radius: 4]), rows: [[1, 2], [3]], peer: @Peer:1])\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\ngrid: :Record(\"Grid\", [shape: :Record(\"Circle\", [radius: 4]), rows: [[1, 2], [3]], peer: @Peer:1])\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\ngrid: :Record(\"Grid\", [shape: :Record(\"Circle\", [radius: 4]), rows: [[1, 2], [3]], peer: @Peer:1])\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\ngrid: :Record(\"Grid\", [shape: :Record(\"Circle\", [radius: 4]), rows: [[1, 2], [3]], peer: @Peer:1])\n" }
    - { handle: "@Flow:6", document: ":Schema(:Flow)\ngrid: :Record(\"Grid\", [shape: :Record(\"Circle\", [radius: 4]), rows: [[1, 2], [3]], peer: @Peer:1])\n" }
    - { handle: "@Flow:7", document: ":Schema(:Flow)\ngrid: :Record(\"Grid\", [shape: :Record(\"Circle\", [radius: 4]), rows: [[1, 2], [3]], peer: @Peer:1])\n" }
stepActions:
  write:
    # 1: below a union
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "grid.shape.radius", value: "5" }
      expectResult: true
    # 2: a whole union
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "grid.shape", value: ":Record(\"Square\", [side: 2])" }
      expectResult: true
    # 3: below a Map
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: set, type: Flow, entry: "@Flow:3", path: "grid.seen.radius", value: "5" }
      expectResult: true
    # 4: an inner List whole
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "grid.rows[2]", value: "[4, 5]" }
      expectResult: true
    # 5: below an inner List
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Flow, entry: "@Flow:5", path: "grid.rows[2].size", value: "4" }
      expectResult: true
    # 6: below a handle
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Flow, entry: "@Flow:6", path: "grid.peer.radius", value: "4" }
      expectResult: true
    # 7: a number beside them
    - submitChangeRequest:
        author: 2
        transaction: 7
        operations:
          - { verb: raise, type: Flow, entry: "@Flow:7", path: "grid.size", value: "3" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, grid: flow.grid as :Text) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }, { type: ":Handle", value: "@Flow:6" }, { type: ":Handle", value: "@Flow:7" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: grid, value: { type: ":Text", value: ":Record(\"Grid\", [peer: @Peer:1, rows: [[1, 2], [3]], shape: :Record(\"Circle\", [radius: 4]), size: 1])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: grid, value: { type: ":Text", value: ":Record(\"Grid\", [peer: @Peer:1, rows: [[1, 2], [3]], shape: :Record(\"Square\", [side: 2]), size: 1])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: grid, value: { type: ":Text", value: ":Record(\"Grid\", [peer: @Peer:1, rows: [[1, 2], [3]], shape: :Record(\"Circle\", [radius: 4]), size: 1])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: grid, value: { type: ":Text", value: ":Record(\"Grid\", [peer: @Peer:1, rows: [[1, 2], [4, 5]], shape: :Record(\"Circle\", [radius: 4]), size: 1])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: grid, value: { type: ":Text", value: ":Record(\"Grid\", [peer: @Peer:1, rows: [[1, 2], [3]], shape: :Record(\"Circle\", [radius: 4]), size: 1])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:6" } }, { name: grid, value: { type: ":Text", value: ":Record(\"Grid\", [peer: @Peer:1, rows: [[1, 2], [3]], shape: :Record(\"Circle\", [radius: 4]), size: 1])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:7" } }, { name: grid, value: { type: ":Text", value: ":Record(\"Grid\", [peer: @Peer:1, rows: [[1, 2], [3]], shape: :Record(\"Circle\", [radius: 4]), size: 3])" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 4, author: 2, transaction: 4, status: applied }
      - { id: 5, author: 2, transaction: 5, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 6, author: 2, transaction: 6, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 7, author: 2, transaction: 7, status: applied }
```

---

## Test: a path follows a recursive List and has up to 16 parts

Every level of a [recursive List](../../../specs/Schemas.md#recursion) is a List of records, so a path goes on through it,
until the depth, where the List stays empty. The longest path here has 15 names and creates all 14 records on its way.

### Case description

```yaml
gesBlock: case
id: recursive-lists-and-long-paths
sources:
  - name: recursive-lists-and-long-paths.ges
    program: main
handles:
  schemas: ["schema :Node as { label: :Text max 4, kids: :List(:Node) max 3 depth 4 default [] }\nschema :LA as { n: :LB optional }\nschema :LB as { n: :LC optional }\nschema :LC as { n: :LD optional }\nschema :LD as { n: :LE optional }\nschema :LE as { n: :LF optional }\nschema :LF as { n: :LG optional }\nschema :LG as { n: :LH optional }\nschema :LH as { n: :LI optional }\nschema :LI as { n: :LJ optional }\nschema :LJ as { n: :LK optional }\nschema :LK as { n: :LL optional }\nschema :LL as { n: :LM optional }\nschema :LM as { n: :LN optional }\nschema :LN as { n: :Number integer between 0 and 9 default 1, m: :Text max 4 optional }\nschema :Flow as { root: :Node, n: :LA optional }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\nroot: :Record(\"Node\", [kids: [:Record(\"Node\", [kids: [], label: \"b\"]), :Record(\"Node\", [kids: [:Record(\"Node\", [kids: [], label: \"d\"])], label: \"c\"])], label: \"a\"])\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\nroot: :Record(\"Node\", [kids: [:Record(\"Node\", [kids: [], label: \"b\"])], label: \"a\"])\n" }
    - { handle: "@Flow:3", document: ":Schema(:Flow)\nroot: :Record(\"Node\", [kids: [:Record(\"Node\", [kids: [:Record(\"Node\", [kids: [:Record(\"Node\", [kids: [], label: \"d\"])], label: \"c\"])], label: \"b\"])], label: \"a\"])\n" }
    - { handle: "@Flow:4", document: ":Schema(:Flow)\nroot: :Record(\"Node\", [kids: [], label: \"a\"])\n" }
    - { handle: "@Flow:5", document: ":Schema(:Flow)\nroot: :Record(\"Node\", [kids: [], label: \"a\"])\nn: :Record(\"LA\", [n: :Record(\"LB\", [n: :Record(\"LC\", [n: :Record(\"LD\", [n: :Record(\"LE\", [n: :Record(\"LF\", [n: :Record(\"LG\", [n: :Record(\"LH\", [n: :Record(\"LI\", [n: :Record(\"LJ\", [n: :Record(\"LK\", [n: :Record(\"LL\", [n: :Record(\"LM\", [n: :Record(\"LN\", [n: 1])])])])])])])])])])])])])])\n" }
    - { handle: "@Flow:6", document: ":Schema(:Flow)\nroot: :Record(\"Node\", [kids: [], label: \"a\"])\n" }
stepActions:
  write:
    # 1: the second level
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "root.kids[2].kids[1].label", value: "'z'" }
      expectResult: true
    # 2: a node appended below
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: append, type: Flow, entry: "@Flow:2", path: "root.kids[1].kids", value: ":Record(\"Node\", [kids: [], label: \"c\"])" }
      expectResult: true
    # 3: a node appended at the depth
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: append, type: Flow, entry: "@Flow:3", path: "root.kids[1].kids[1].kids[1].kids", value: ":Record(\"Node\", [kids: [], label: \"e\"])" }
      expectResult: true
    # 4: beyond the last level that exists
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:4", path: "root.kids[1].kids[1].label", value: "'y'" }
      expectResult: true
    # 5: a long path
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Flow, entry: "@Flow:5", path: "n.n.n.n.n.n.n.n.n.n.n.n.n.n.n", value: "7" }
      expectResult: true
    # 6: a long path below an absent record
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: add, type: Flow, entry: "@Flow:6", path: "n.n.n.n.n.n.n.n.n.n.n.n.n.n.n", value: "1" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(flows) {
  for flow in flows { emit State(flow: flow, root: flow.root as :Text, n: flow.n as :Text) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: flows, value: { type: ":List", items: [{ type: ":Handle", value: "@Flow:1" }, { type: ":Handle", value: "@Flow:2" }, { type: ":Handle", value: "@Flow:3" }, { type: ":Handle", value: "@Flow:4" }, { type: ":Handle", value: "@Flow:5" }, { type: ":Handle", value: "@Flow:6" }] } }]
    local:
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:1" } }, { name: root, value: { type: ":Text", value: ":Record(\"Node\", [kids: [:Record(\"Node\", [kids: [], label: \"b\"]), :Record(\"Node\", [kids: [:Record(\"Node\", [kids: [], label: \"z\"])], label: \"c\"])], label: \"a\"])" } }, { name: n, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:2" } }, { name: root, value: { type: ":Text", value: ":Record(\"Node\", [kids: [:Record(\"Node\", [kids: [:Record(\"Node\", [kids: [], label: \"c\"])], label: \"b\"])], label: \"a\"])" } }, { name: n, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:3" } }, { name: root, value: { type: ":Text", value: ":Record(\"Node\", [kids: [:Record(\"Node\", [kids: [:Record(\"Node\", [kids: [:Record(\"Node\", [kids: [], label: \"d\"])], label: \"c\"])], label: \"b\"])], label: \"a\"])" } }, { name: n, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:4" } }, { name: root, value: { type: ":Text", value: ":Record(\"Node\", [kids: [], label: \"a\"])" } }, { name: n, value: { type: ":Text", value: "nothing" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:5" } }, { name: root, value: { type: ":Text", value: ":Record(\"Node\", [kids: [], label: \"a\"])" } }, { name: n, value: { type: ":Text", value: ":Record(\"LA\", [n: :Record(\"LB\", [n: :Record(\"LC\", [n: :Record(\"LD\", [n: :Record(\"LE\", [n: :Record(\"LF\", [n: :Record(\"LG\", [n: :Record(\"LH\", [n: :Record(\"LI\", [n: :Record(\"LJ\", [n: :Record(\"LK\", [n: :Record(\"LL\", [n: :Record(\"LM\", [n: :Record(\"LN\", [n: 7])])])])])])])])])])])])])])" } }] }
      - { name: State, args: [{ name: flow, value: { type: ":Handle", value: "@Flow:6" } }, { name: root, value: { type: ":Text", value: ":Record(\"Node\", [kids: [], label: \"a\"])" } }, { name: n, value: { type: ":Text", value: ":Record(\"LA\", [n: :Record(\"LB\", [n: :Record(\"LC\", [n: :Record(\"LD\", [n: :Record(\"LE\", [n: :Record(\"LF\", [n: :Record(\"LG\", [n: :Record(\"LH\", [n: :Record(\"LI\", [n: :Record(\"LJ\", [n: :Record(\"LK\", [n: :Record(\"LL\", [n: :Record(\"LM\", [n: :Record(\"LN\", [n: 2])])])])])])])])])])])])])])" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: applied }
      - { id: 3, author: 2, transaction: 3, status: rejected, reason: fieldRule, issues: [{ operation: 0, detail: fieldRule }] }
      - { id: 4, author: 2, transaction: 4, status: rejected, reason: indexOutOfBounds, issues: [{ operation: 0, detail: indexOutOfBounds }] }
      - { id: 5, author: 2, transaction: 5, status: applied }
      - { id: 6, author: 2, transaction: 6, status: applied }
```

---

## Test: a parked conflict names the base path

On a `conflicts keep` type each conflicting place parks one entry. Below an element of a List the entry names the element,
whose whole value the base covers, so several operations below one element park one entry with all their changes as the
proposal.

### Case description

```yaml
gesBlock: case
id: nested-conflicts-park-their-base-path
sources:
  - name: nested-conflicts-park-their-base-path.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [] }\nhandle @Flow of :Flow with id :Number integer between 0 and 999 conflicts keep\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"c\", points: 9, tags: []])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"P\"]), :Record(\"Step\", [badges: [], locked: true, name: \"Q\"])]\n" }
stepActions:
  park:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'b'", base: "bytes:230c" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[2].name", value: "'Z'", base: "bytes:1105" }
          - { verb: append, type: Flow, entry: "@Flow:1", path: "steps[2].badges", value: "'r'", base: "bytes:1105" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[1].name", value: "'Y'", base: "bytes:0105" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read {
  for c in @Conflict[:keys] { emit Parked(entry: c.entry, path: c.path, base: c.base, current: c.current, proposed: c.proposed) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| park | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  park:
    local:
      - { name: Parked, args: [{ name: entry, value: { type: ":Text", value: "@Flow:1" } }, { name: path, value: { type: ":Text", value: "card.bio" } }, { name: base, value: { type: ":Text", value: "\"a\"" } }, { name: current, value: { type: ":Text", value: "\"c\"" } }, { name: proposed, value: { type: ":Text", value: "\"b\"" } }] }
      - { name: Parked, args: [{ name: entry, value: { type: ":Text", value: "@Flow:1" } }, { name: path, value: { type: ":Text", value: "steps[2]" } }, { name: base, value: { type: ":Text", value: ":Record(\"Step\", [badges: [], card: nothing, locked: false, name: \"Q\"])" } }, { name: current, value: { type: ":Text", value: ":Record(\"Step\", [badges: [], locked: true, name: \"Q\"])" } }, { name: proposed, value: { type: ":Text", value: ":Record(\"Step\", [badges: [\"r\"], locked: true, name: \"Z\"])" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: rejected, reason: conflict, conflicts: 2, issues: [{ operation: 0, detail: conflict }, { operation: 1, detail: conflict }, { operation: 2, detail: conflict }] }
```

---

## Test: a compensation undoes nested changes

An `add` at a nested place has no inverse of its own: like every other nested change it is undone by the before-image of its
entry, and conflicts when the entry changed afterwards. A repeat of a keyed request receives the first answer and
applies nothing, and shares the first one's compensation.

### Case description

```yaml
gesBlock: case
id: nested-changes-are-compensated
sources:
  - name: nested-changes-are-compensated.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  compensationWindowMicroseconds: "1000000"
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: []])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
    - { handle: "@Flow:2", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 7, tags: []])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
stepActions:
  apply:
    - submitChangeRequest:
        author: 2
        transaction: 1
        key: "'k'"
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[1].name", value: "'Z'" }
          - { verb: add, type: Flow, entry: "@Flow:1", path: "card.points", value: "2" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        key: "'k'"
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[1].name", value: "'Z'" }
          - { verb: add, type: Flow, entry: "@Flow:1", path: "card.points", value: "2" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: add, type: Flow, entry: "@Flow:2", path: "card.points", value: "2" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: set, type: Flow, entry: "@Flow:2", path: "card.bio", value: "'x'" }
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 2, type: Flow }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 3, type: Flow }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(one as @Flow, two as @Flow) { emit State(one: one.card as :Text, steps: one.steps as :Text, two: two.card as :Text) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Read | completion | |
| undo | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{ name: one, value: { type: ":Handle", value: "@Flow:1" } }, { name: two, value: { type: ":Handle", value: "@Flow:2" } }]
    local:
      - { name: State, args: [{ name: one, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 9, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"Z\"])]" } }, { name: two, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"x\", points: 9, tags: []])" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 1, author: 2, transaction: 2, status: applied }
      - { id: 2, author: 2, transaction: 3, status: applied }
      - { id: 3, author: 2, transaction: 4, status: applied }
  undo:
    input:
      args: [{ name: one, value: { type: ":Handle", value: "@Flow:1" } }, { name: two, value: { type: ":Handle", value: "@Flow:2" } }]
    local:
      - { name: State, args: [{ name: one, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 7, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]" } }, { name: two, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"x\", points: 9, tags: []])" } }] }
    compensations:
      - { event: answered, author: 2, transaction: 2 }
      - { event: answered, author: 2, transaction: 3, reason: conflict }
```

---

## Test: a handler reads the nested paths of a request

`fields` names each whole path once, in source spelling, and the proposal holds the nested change.

### Case description

```yaml
gesBlock: case
id: handler-reads-nested-fields
sources:
  - name: handler-reads-nested-fields.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Flow]
  access: { Flow: writable }
  answers:
    - { handle: "@Flow:1", document: ":Schema(:Flow)\ncard: :Record(\"Card\", [bio: \"a\", points: 5, tags: []])\nsteps: [:Record(\"Step\", [badges: [], locked: false, name: \"A\"])]\nwins: 0\n" }
stepActions:
  write:
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'b'" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[1].name", value: "'Z'" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'c'" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "steps[1].name", value: "'bad'" }
      expectResult: true
```

### Source code under test

```ges
module main
on changeRequest(request) for @Flow {
  for change in request.changes {
    if change.proposed.steps[1].name = 'bad' { reject #refusedName }
    if change.fields <> ['card.bio', 'steps[1].name'] { reject #wrongFields }
    if change.current.steps[1].name <> 'A' { reject #wrongCurrent }
    if change.proposed.card.bio <> 'c' { reject #wrongProposal }
  }
  accept
}
on Read(one as @Flow) { emit State(card: one.card as :Text, steps: one.steps as :Text) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{ name: one, value: { type: ":Handle", value: "@Flow:1" } }]
    local:
      - { name: State, args: [{ name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"c\", points: 5, tags: []])" } }, { name: steps, value: { type: ":Text", value: "[:Record(\"Step\", [badges: [], locked: false, name: \"Z\"])]" } }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: applied }
      - { id: 2, author: 2, transaction: 2, status: rejected, reason: refused, detail: refusedName }
    changeProposals: []
```

---

## Test: a lease decides before the place and its base

A lease covers the whole entry. A request of another session is `#leased` at every operation, also one whose place the
schema lacks and one whose base does not match; the holder's request then meets the ordinary checks.

### Case description

```yaml
gesBlock: case
id: a-lease-comes-before-nested-bases
sources:
  - name: a-lease-comes-before-nested-bases.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, tags: :List(:Text max 4) max 3 default [] }\nschema :Step as { name: :Text max 8, locked: :Boolean default false, badges: :List(:Text max 4) max 2 default [], card: :Card optional }\nschema :Flow as { card: :Card optional, steps: :List(:Step) max 4 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\nschema :Editor as { who: :Text max 8 }\nhandle @FlowLease of :Editor leases @Flow idle 10s grace 5s\n"]
  storage: ["Flow"]
  leases: {"type": "FlowLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  make:
    - {"lease": {"open": true}}
    - {"lease": {"open": true}}
  write:
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "FlowLease", "entry": "@FlowLease:1"}]}}}
    - submitChangeRequest:
        author: 2
        transaction: 1
        session: 2
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'z'", base: "bytes:00" }
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.nick", value: "'z'" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        session: 1
        operations:
          - { verb: set, type: Flow, entry: "@Flow:1", path: "card.bio", value: "'z'", base: "bytes:00" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        session: 1
        operations:
          - { verb: add, type: Flow, entry: "@Flow:1", path: "card.points", value: "1" }
      expectResult: true
```

### Source code under test

```ges
module main
on Make(one as @Flow) {
  let t be transaction { set one.card to [bio: 'a'] }
  emit Made(status: t.status as :Text)
}
on Read(one as @Flow) { emit State(card: one.card as :Text) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| make | Make | completion | |
| write | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  make:
    input:
      args: [{ name: one, value: { type: ":Handle", value: "@Flow:1" } }]
    local:
      - { name: Made, args: [{ name: status, value: { type: ":Text", value: "#applied" } }] }
  write:
    input:
      args: [{ name: one, value: { type: ":Handle", value: "@Flow:1" } }]
    local:
      - { name: State, args: [{ name: card, value: { type: ":Text", value: ":Record(\"Card\", [bio: \"a\", points: 6, tags: []])" } }] }
    changeAnswers:
      - { id: 2, author: 2, transaction: 1, status: rejected, reason: leased, issues: [{ operation: 0, detail: leased }, { operation: 1, detail: leased }] }
      - { id: 3, author: 2, transaction: 2, status: rejected, reason: conflict, issues: [{ operation: 0, detail: conflict }] }
      - { id: 4, author: 2, transaction: 3, status: applied }
```
