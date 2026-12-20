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
in its canonical spelling, and which scripts read as its value.

---

## Test: a handle in another spelling reads as missing

The resolver answers the canonical handle. It is not asked for the other spelling, although the setup has an answer for
it: that handle is missing. `@id` of the canonical handle is its List; the other spelling names no value, so its `@id` is
`nothing`.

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
            value: { type: ":List", items: [{ type: ":Text", value: "a" }, { type: ":Text", value: "b" }] }
          - name: n
            value: { type: ":Number.int64", value: "4" }
          - name: missing
            value: { type: ":Boolean", value: false }
          - name: otherId
            value: { type: ":Nothing" }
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

---

## Test: a script reads the id as its value

`@id` gives the Record of the fields with their units and kinds, an absent optional field as `nothing`; types with that
root give it in `root`, also without a static type and through `@root`. `as :Text` gives the handle's text form.

### Case description

```yaml
gesBlock: case
id: id-values-script
sources:
  - name: id-values-script.ges
    program: main
handles:
  schemas: ["schema :State as { n: :Number integer between 0 and 9 }\nschema :Query as { tags: :List(:Tag(#a, #b, #c)) max 3, within: :Quantity(m) between 0m and 5km step 0.5m optional, share: :Percentage between 0% and 100% step 1% optional, page: :Number integer between 1 and 99 default 1, open: :Boolean optional }\nhandle @Page of :State with id :Query\nhandle @Line of :State attached to @Page with part :Number integer between 0 and 9\nhandle @Extra of :State keyed by @Page\n"]
  resolvers: ["Page", "Line", "Extra"]
```

### Source code under test

```ges
module main
on Seen(page as @Page, line as @Line, extra as @Extra, any) {
  let id be page.@id
  emit Out(id: id, tags: id.tags, within: id.within, open: id.open, line: line.@id, extra: extra.@id, root: line.@root.@id, untyped: any.@id, text: page as :Text)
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
        - name: page
          value: { type: ":Handle", value: "@Page:'{\"tags\":[\"a\",\"c\"],\"within\":1500,\"share\":0.25,\"page\":2}'" }
        - name: line
          value: { type: ":Handle", value: "@Line:'{\"tags\":[],\"page\":1}'/3" }
        - name: extra
          value: { type: ":Handle", value: "@Extra:'{\"tags\":[\"b\"],\"page\":1,\"open\":true}'" }
        - name: any
          value: { type: ":Handle", value: "@Page:'{\"tags\":[],\"page\":9}'" }
    local:
      - name: Out
        args:
          - name: id
            value:
              type: ":Query"
              entries:
                - { key: "tags", value: { type: ":List", items: [{ type: ":Tag", value: "a" }, { type: ":Tag", value: "c" }] } }
                - { key: "within", value: { type: ":Quantity.int64", value: "1500", unit: "m" } }
                - { key: "share", value: { type: ":Percentage", value: "0.25" } }
                - { key: "page", value: { type: ":Number.int64", value: "2" } }
                - { key: "open", value: { type: ":Nothing" } }
          - name: tags
            value: { type: ":List", items: [{ type: ":Tag", value: "a" }, { type: ":Tag", value: "c" }] }
          - name: within
            value: { type: ":Quantity.int64", value: "1500", unit: "m" }
          - name: open
            value: { type: ":Nothing" }
          - name: line
            value:
              type: ":Map"
              entries:
                - key: "part"
                  value: { type: ":Number.int64", value: "3" }
                - key: "root"
                  value:
                    type: ":Query"
                    entries:
                      - { key: "tags", value: { type: ":List", items: [] } }
                      - { key: "within", value: { type: ":Nothing" } }
                      - { key: "share", value: { type: ":Nothing" } }
                      - { key: "page", value: { type: ":Number.int64", value: "1" } }
                      - { key: "open", value: { type: ":Nothing" } }
          - name: extra
            value:
              type: ":Map"
              entries:
                - key: "root"
                  value:
                    type: ":Query"
                    entries:
                      - { key: "tags", value: { type: ":List", items: [{ type: ":Tag", value: "b" }] } }
                      - { key: "within", value: { type: ":Nothing" } }
                      - { key: "share", value: { type: ":Nothing" } }
                      - { key: "page", value: { type: ":Number.int64", value: "1" } }
                      - { key: "open", value: { type: ":Boolean", value: true } }
          - name: root
            value:
              type: ":Query"
              entries:
                - { key: "tags", value: { type: ":List", items: [] } }
                - { key: "within", value: { type: ":Nothing" } }
                - { key: "share", value: { type: ":Nothing" } }
                - { key: "page", value: { type: ":Number.int64", value: "1" } }
                - { key: "open", value: { type: ":Nothing" } }
          - name: untyped
            value:
              type: ":Query"
              entries:
                - { key: "tags", value: { type: ":List", items: [] } }
                - { key: "within", value: { type: ":Nothing" } }
                - { key: "share", value: { type: ":Nothing" } }
                - { key: "page", value: { type: ":Number.int64", value: "9" } }
                - { key: "open", value: { type: ":Nothing" } }
          - name: text
            value: { type: ":Text", value: "@Page:'{\"tags\":[\"a\",\"c\"],\"within\":1500,\"share\":0.25,\"page\":2}'" }
```
