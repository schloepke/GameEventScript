---
formatVersion: 1
suiteId: runtime.id-values
title: Handles with ids of several values in scripts
kind: scriptApi
level: scenario
categories: [conformance]
tags: [handles, schemas, host]
---

# Handles with ids of several values in scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify what a host does with handles whose id is a List or a record
([Ids of several values](../../../specs/Schemas.md#ids-of-several-values)): such an id is a Text that names an entry only
in its canonical spelling.

---

## Test: a handle in another spelling reads as missing

The resolver answers the canonical handle. It is not asked for the other spelling, although the setup has an answer for
it: that handle is missing. `@id` of both is their Text.

### Case description

```yaml
gesBlock: case
id: id-values-read
sources:
  - name: id-values-read.ges
    program: main
handles:
  schemas: ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @List of :State with id :List(:Text max 8) max 3\nhandle @Note of :State attached to @List with part :Number integer between 0 and 9\n"]
  resolvers: ["List", "Note"]
  answers:
    - { handle: "@List:'[\"a\",\"b\"]'", document: ":Schema(:State)\nn: 4\n" }
    - { handle: "@List:'[\"b\",\"a\"]'", document: ":Schema(:State)\nn: 5\n" }
    - { handle: "@Note:'[\"b\",\"a\"]'/1", document: ":Schema(:State)\nn: 6\n" }
```

### Source code under test

```ges
module main
on Seen(list as @List, other as @List, note as @Note) {
  emit Out(id: list.@id, n: list.n, missing: list.@missing, otherId: other.@id, otherN: other.n, otherMissing: other.@missing, noteN: note.n, noteMissing: note.@missing)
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
        - name: list
          value: { type: ":Handle", value: "@List:'[\"a\",\"b\"]'" }
        - name: other
          value: { type: ":Handle", value: "@List:'[\"b\",\"a\"]'" }
        - name: note
          value: { type: ":Handle", value: "@Note:'[\"b\",\"a\"]'/1" }
    local:
      - name: Out
        args:
          - name: id
            value: { type: ":Text", value: "[\"a\",\"b\"]" }
          - name: n
            value: { type: ":Number.int64", value: "4" }
          - name: missing
            value: { type: ":Boolean", value: false }
          - name: otherId
            value: { type: ":Text", value: "[\"b\",\"a\"]" }
          - name: otherN
            value: { type: ":Nothing" }
          - name: otherMissing
            value: { type: ":Boolean", value: true }
          - name: noteN
            value: { type: ":Nothing" }
          - name: noteMissing
            value: { type: ":Boolean", value: true }
```

---

## Test: a listing with another spelling stops the handler

A resolver that lists a handle whose id is not canonical, or that is not canonical in its root, ends the read with
`runtime.handleResolveFailed`. A root in another spelling has no parts, and the resolver is not asked for them.

### Case description

```yaml
gesBlock: case
id: id-values-listing
sources:
  - name: id-values-listing.ges
    program: main
handles:
  schemas: ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @List of :State with id :List(:Text max 8) max 3\nhandle @Note of :State attached to @List with part :Number integer between 0 and 9\n"]
  lists:
    - type: "List"
      handles: ["@List:'[\"a\"]'", "@List:'[\"b\",\"a\"]'"]
    - type: "Note"
      root: "@List:'[\"b\",\"a\"]'"
      handles: ["@Note:'[\"b\",\"a\"]'/1"]
```

### Source code under test

```ges
module main
on Parts(list as @List) {
  emit Out(count: @Note(list)[:count])
}
on Lists {
  emit Out(count: @List[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| parts | Parts | completion | |
| lists | Lists | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  parts:
    input:
      args:
        - name: list
          value: { type: ":Handle", value: "@List:'[\"b\",\"a\"]'" }
    local:
      - name: Out
        args:
          - name: count
            value: { type: ":Number.int64", value: "0" }
  lists:
    input:
      args: []
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@List"
        programName: "main"
        handlerName: "Lists()"
```

---

## Test: a transaction stores entries under canonical ids only

A verb whose entry has another spelling is `#typeMismatch`, so a host's own storage never holds two entries of one value.

### Case description

```yaml
gesBlock: case
id: id-values-storage
sources:
  - name: id-values-storage.ges
    program: main
handles:
  schemas: ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @List of :State with id :List(:Text max 8) max 3\nhandle @Note of :State attached to @List with part :Number integer between 0 and 9\n"]
  storage: ["List", "Note"]
```

### Source code under test

```ges
module main
on Go(list as @List, other as @List, note as @Note, otherNote as @Note) {
  let first be transaction {
    set list.n to 1
    set note.n to 2
  }
  let second be transaction { set other.n to 3 }
  let third be transaction { set otherNote.n to 4 }
  let fourth be transaction { remove @Note(other) }
  emit Out(first: first.status, second: second.reason, third: third.reason, fourth: fourth.reason, count: @List[:count], n: list.n)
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
      args:
        - name: list
          value: { type: ":Handle", value: "@List:'[\"a\",\"b\"]'" }
        - name: other
          value: { type: ":Handle", value: "@List:'[\"b\",\"a\"]'" }
        - name: note
          value: { type: ":Handle", value: "@Note:'[\"a\",\"b\"]'/2" }
        - name: otherNote
          value: { type: ":Handle", value: "@Note:'[\"b\",\"a\"]'/2" }
    local:
      - name: Out
        args:
          - name: first
            value: { type: ":Tag", value: "applied" }
          - name: second
            value: { type: ":Tag", value: "typeMismatch" }
          - name: third
            value: { type: ":Tag", value: "typeMismatch" }
          - name: fourth
            value: { type: ":Tag", value: "typeMismatch" }
          - name: count
            value: { type: ":Number.int64", value: "1" }
          - name: n
            value: { type: ":Number.int64", value: "1" }
```
