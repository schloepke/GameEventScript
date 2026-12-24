---
formatVersion: 1
suiteId: runtime.commit-writer
title: The commit writer of a host's own storage
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership]
---

# The commit writer of a host's own storage

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the [commit writer](../../../specs/HostRuntime.md#commit-writer): the host calls it once for every
transaction that changes entries of its own storage, after every check and before anything changes, and a writer that throws
rejects the whole transaction. What it gets is what the commit then does, and what it prints is what the host prints
afterwards.

---

## Test: one call holds a block that changes two types

A block that writes several types calls the writer once, with the types in the order it first changes them and the changes
in application order. A state holds the stored fields, those equal to their default included, but no computed and no absent
optional field; an entry of a type without a revision has the revision 0. The writer hears nothing of the internal store the
block also writes. Its print is the one the host gives afterwards, also of a type the block leaves unchanged.

### Case description

```yaml
gesBlock: case
id: commit-writer-block
requires:
  optional: [commit-writer]
sources:
  - name: commit-writer-block.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 16 default 'new', total: :Number integer between 0 and 100 default 0, note: :Text max 8 optional, twice: :Number computed by total * 2 }\nschema :Line as { count: :Number integer between 0 and 99 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\nhandle @Line of :Line attached to @Order with part :Number integer between 1 and 9\nhandle @Stock of :Line with id :Text max 8\n"]
  resolvers: []
  storage: [Order, Line, Stock]
  access: { Order: writable, Line: writable, Stock: writable }
  listeners: { Order: record, Line: record, Stock: record }
  commitWriter: [write]
stepActions:
  change:
    - {"printStores": {"committed": true}, "expectResult": true}
  same:
    - {"printStores": {"committed": true}, "expectResult": true}
```

### Source code under test

```ges
module main
record :Tally as { count: :Number default 0 }
handle @Tally of :Tally with id :Number integer between 1 and 9
on Fill(twoLine3 as @Line, stockB as @Stock, two as @Order, stockA as @Stock, one as @Order) {
  transaction {
    add 1 to @Tally(1).count
    set stockB.count to 4
    set two.name to 'two'
    set stockA.count to 1
    set two.note to 'x'
    set one.total to 0
    set twoLine3.count to 7
  }
}
on Change(twoLine3 as @Line, one as @Order, two as @Order) {
  transaction {
    set one.total to 9
    set two.note to nothing
    remove twoLine3
  }
}
on Check { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| change | Change | completion | |
| same | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: [{"name": "twoLine3", "value": {"type": ":Handle", "value": "@Line:2/3"}}, {"name": "stockB", "value": {"type": ":Handle", "value": "@Stock:b"}}, {"name": "two", "value": {"type": ":Handle", "value": "@Order:2"}}, {"name": "stockA", "value": {"type": ":Handle", "value": "@Stock:a"}}, {"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local: []
    storeChanges:
      - {"type": "Stock", "created": ["@Stock:b", "@Stock:a"], "changed": [], "removed": []}
      - {"type": "Order", "created": ["@Order:2", "@Order:1"], "changed": [], "removed": []}
      - {"type": "Line", "created": ["@Line:2/3"], "changed": [], "removed": []}
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Stock", "Order", "Line"], "changes": [{"kind": "created", "entry": "@Stock:b", "state": {"type": ":Line", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "4"}}]}, "revision": 0}, {"kind": "created", "entry": "@Order:2", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "two"}}, {"key": "note", "value": {"type": ":Text", "value": "x"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "0"}}]}, "revision": 1}, {"kind": "created", "entry": "@Stock:a", "state": {"type": ":Line", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "1"}}]}, "revision": 0}, {"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "0"}}]}, "revision": 2}, {"kind": "created", "entry": "@Line:2/3", "state": {"type": ":Line", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "7"}}]}, "revision": 1}]}
  change:
    input:
      args: [{"name": "twoLine3", "value": {"type": ":Handle", "value": "@Line:2/3"}}, {"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "two", "value": {"type": ":Handle", "value": "@Order:2"}}]
    local: []
    commits:
      - {"kind": "block", "id": 2, "author": 0, "types": ["Order", "Line"], "changes": [{"kind": "changed", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "9"}}]}, "revision": 3}, {"kind": "changed", "entry": "@Order:2", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "two"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "0"}}]}, "revision": 4}, {"kind": "removed", "entry": "@Line:2/3", "state": {"type": ":Nothing"}, "revision": 2}]}
  same:
    local: []
    commits: []
```

---

## Test: a throwing writer rejects the whole block

A writer that throws rejects the block with `#sourceFailed`, the internal store it also writes included. Nothing moves: the
entries, their bytes and the counters of the types stay, no listener and no deferred send hears of the block, and the host
reports no error. The block takes the next id and a log entry, and the next block takes the revisions the rejected one was
offered.

### Case description

```yaml
gesBlock: case
id: commit-writer-fails-block
requires:
  optional: [commit-writer]
sources:
  - name: commit-writer-fails-block.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 16 default 'new', total: :Number integer between 0 and 100 default 0, note: :Text max 8 optional, twice: :Number computed by total * 2 }\nschema :Line as { count: :Number integer between 0 and 99 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\nhandle @Line of :Line attached to @Order with part :Number integer between 1 and 9\nhandle @Stock of :Line with id :Text max 8\n"]
  resolvers: []
  storage: [Order, Line, Stock]
  access: { Order: writable, Line: writable, Stock: writable }
  listeners: { Order: record }
  commitWriter: [write, fail, write]
stepActions:
  again:
    - {"printStores": {"committed": true}, "expectResult": false}
```

### Source code under test

```ges
module main
record :Tally as { count: :Number default 0 }
handle @Tally of :Tally with id :Number integer between 1 and 9
on Arm(one as @Order) {
  emit on change of one Fired()
}
on Fired { }
on Write(by as :Number, one as @Order) {
  let bytes be @Tally[:bytes]
  let t be transaction {
    add by to one.total
    add 1 to @Tally(1).count
  }
  emit Out(id: t.@id, reason: t.reason, total: one.total, tally: @Tally(1).count, same: bytes = @Tally[:bytes])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Write | completion | |
| arm | Arm | completion | |
| refused | Write | completion | |
| again | Write | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args: [{"name": "by", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "total", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "tally", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "same", "value": {"type": ":Boolean", "value": false}}]}
    storeChanges:
      - {"type": "Order", "created": ["@Order:1"], "changed": [], "removed": []}
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "1"}}]}, "revision": 1}]}
  arm:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local: []
    commits: []
  refused:
    input:
      args: [{"name": "by", "value": {"type": ":Number.int64", "value": "5"}}, {"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "reason", "value": {"type": ":Tag", "value": "sourceFailed"}}, {"name": "total", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "tally", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "same", "value": {"type": ":Boolean", "value": true}}]}
    storeChanges: []
    commits:
      - {"kind": "block", "id": 2, "author": 0, "types": ["Order"], "changes": [{"kind": "changed", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "6"}}]}, "revision": 2}]}
  again:
    input:
      args: [{"name": "by", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local:
      - {"name": "Fired", "args": []}
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "total", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "tally", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "same", "value": {"type": ":Boolean", "value": true}}]}
    storeChanges:
      - {"type": "Order", "created": [], "changed": ["@Order:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 3, "author": 0, "types": ["Order"], "changes": [{"kind": "changed", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "3"}}]}, "revision": 2}]}
```

---

## Test: a throwing writer rejects change requests, compensations and loads

The writer hears each kind of transaction with its author, 0 for the host's own load. A request it rejects answers
`#sourceFailed` and leaves its key free, so a repeat of the key runs and is applied; a further repeat gets that result
without a call. A compensation it rejects answers `#conflict`, the first answer a repeat gets again, and a rejected load
changes nothing.

### Case description

```yaml
gesBlock: case
id: commit-writer-fails-others
requires:
  optional: [commit-writer]
sources:
  - name: commit-writer-fails-others.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 16 default 'new', total: :Number integer between 0 and 100 default 0, note: :Text max 8 optional, twice: :Number computed by total * 2 }\nschema :Line as { count: :Number integer between 0 and 99 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\nhandle @Line of :Line attached to @Order with part :Number integer between 1 and 9\nhandle @Stock of :Line with id :Text max 8\n"]
  resolvers: []
  storage: [Order, Line, Stock]
  access: { Order: writable, Line: writable, Stock: writable }
  listeners: { Order: record }
  compensationWindowMicroseconds: "1000000"
  commitWriter: [fail, write, fail, fail, write]
stepActions:
  request:
    - {"submitChangeRequest": {"author": 4, "transaction": 1, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "name", "value": "'one'"}], "key": "'k'"}, "expectResult": true}
    - {"submitChangeRequest": {"author": 4, "transaction": 2, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "name", "value": "'one'"}], "key": "'k'"}, "expectResult": true}
    - {"submitChangeRequest": {"author": 4, "transaction": 3, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "name", "value": "'one'"}], "key": "'k'"}, "expectResult": true}
  undo:
    - {"printStores": {"committed": true}, "expectResult": true}
    - {"compensateChangeRequest": {"author": 4, "transaction": 2, "type": "Order"}, "expectResult": true}
    - {"compensateChangeRequest": {"author": 4, "transaction": 2, "type": "Order"}, "expectResult": true}
  load:
    - {"loadStores": {"document": ":Store(@Order)\n2: [name: 'two']\n"}, "expectResult": false}
  loaded:
    - {"loadStores": {"document": ":Store(@Order)\n2: [name: 'two']\n"}, "expectResult": true}
    - {"printStores": {"committed": true}, "expectResult": true}
  undone:
    - {"submitChangeRequest": {"author": 7, "transaction": 1, "operations": [{"verb": "set", "type": "Stock", "entry": "@Stock:a", "path": "count", "value": "3"}]}, "expectResult": true}
    - {"compensateChangeRequest": {"author": 7, "transaction": 1, "type": "Stock"}, "expectResult": true}
  same:
    - {"printStores": {"committed": true}, "expectResult": true}
```

### Source code under test

```ges
module main
on Check(id as :Number) {
  let t be @Transaction(id)
  emit Out(status: t.status, reason: t.reason)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| request | Check | completion | |
| undo | Check | completion | |
| load | Check | completion | |
| loaded | Check | completion | |
| undone | Check | completion | |
| same | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  request:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "1"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "sourceFailed"}}]}
    storeChanges:
      - {"type": "Order", "created": ["@Order:1"], "changed": [], "removed": []}
    changeAnswers:
      - {"id": 1, "author": 4, "transaction": 1, "status": "rejected", "reason": "sourceFailed"}
      - {"id": 2, "author": 4, "transaction": 2, "status": "applied"}
      - {"id": 2, "author": 4, "transaction": 3, "status": "applied"}
    commits:
      - {"kind": "changeRequest", "id": 1, "author": 4, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "one"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "0"}}]}, "revision": 1}]}
      - {"kind": "changeRequest", "id": 2, "author": 4, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "one"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "0"}}]}, "revision": 1}]}
  undo:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "3"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "sourceFailed"}}]}
    storeChanges: []
    compensations:
      - {"event": "answered", "author": 4, "transaction": 2, "reason": "conflict"}
      - {"event": "answered", "author": 4, "transaction": 2, "reason": "conflict"}
    commits:
      - {"kind": "compensation", "id": 3, "author": 4, "types": ["Order"], "changes": [{"kind": "removed", "entry": "@Order:1", "state": {"type": ":Nothing"}, "revision": 2}]}
  load:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "4"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "sourceFailed"}}]}
    storeChanges: []
    commits:
      - {"kind": "load", "id": 4, "author": 0, "types": ["Order"], "changes": [{"kind": "removed", "entry": "@Order:1", "state": {"type": ":Nothing"}, "revision": 2}, {"kind": "created", "entry": "@Order:2", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "two"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "0"}}]}, "revision": 3}]}
  loaded:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "5"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Order", "created": ["@Order:2"], "changed": [], "removed": ["@Order:1"]}
    commits:
      - {"kind": "load", "id": 5, "author": 0, "types": ["Order"], "changes": [{"kind": "removed", "entry": "@Order:1", "state": {"type": ":Nothing"}, "revision": 2}, {"kind": "created", "entry": "@Order:2", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "two"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "0"}}]}, "revision": 3}]}
  undone:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "7"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
    storeChanges: []
    changeAnswers:
      - {"id": 6, "author": 7, "transaction": 1, "status": "applied"}
    compensations:
      - {"event": "answered", "author": 7, "transaction": 1}
    commits:
      - {"kind": "changeRequest", "id": 6, "author": 7, "types": ["Stock"], "changes": [{"kind": "created", "entry": "@Stock:a", "state": {"type": ":Line", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "revision": 0}]}
      - {"kind": "compensation", "id": 7, "author": 7, "types": ["Stock"], "changes": [{"kind": "removed", "entry": "@Stock:a", "state": {"type": ":Nothing"}, "revision": 0}]}
  same:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "7"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
    commits: []
```

---

## Test: a keyed block the writer rejects runs again

`#sourceFailed` leaves the key of a keyed block free: the next block with the key runs and commits, and only then a repeat
finds the first result.

### Case description

```yaml
gesBlock: case
id: commit-writer-frees-block-key
requires:
  optional: [commit-writer]
sources:
  - name: commit-writer-frees-block-key.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 16 default 'new', total: :Number integer between 0 and 100 default 0, note: :Text max 8 optional, twice: :Number computed by total * 2 }\nschema :Line as { count: :Number integer between 0 and 99 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\nhandle @Line of :Line attached to @Order with part :Number integer between 1 and 9\nhandle @Stock of :Line with id :Text max 8\n"]
  resolvers: []
  storage: [Order, Line, Stock]
  access: { Order: writable, Line: writable, Stock: writable }
  commitWriter: [fail, write]
```

### Source code under test

```ges
module main
on Write(one as @Order) {
  let t be transaction keyed by 'k' { add 1 to one.total }
  emit Out(id: t.@id, reason: t.reason, total: one.total)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| refused | Write | completion | |
| again | Write | completion | |
| repeat | Write | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  refused:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "reason", "value": {"type": ":Tag", "value": "sourceFailed"}}, {"name": "total", "value": {"type": ":Nothing"}}]}
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "1"}}]}, "revision": 1}]}
  again:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "total", "value": {"type": ":Number.int64", "value": "1"}}]}
    commits:
      - {"kind": "block", "id": 2, "author": 0, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "1"}}]}, "revision": 1}]}
  repeat:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "total", "value": {"type": ":Number.int64", "value": "1"}}]}
    commits: []
```

---

## Test: entries removed with their root come last

The entries a block removes with their root follow its own changes, in key order, and each takes its type's next revision.

### Case description

```yaml
gesBlock: case
id: commit-writer-cascade
requires:
  optional: [commit-writer]
sources:
  - name: commit-writer-cascade.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 16 default 'new', total: :Number integer between 0 and 100 default 0, note: :Text max 8 optional, twice: :Number computed by total * 2 }\nschema :Line as { count: :Number integer between 0 and 99 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\nhandle @Line of :Line attached to @Order with part :Number integer between 1 and 9\nhandle @Stock of :Line with id :Text max 8\n"]
  resolvers: []
  storage: [Order, Line, Stock]
  access: { Order: writable, Line: writable, Stock: writable }
  commitWriter: [write]
stepActions:
  drop:
    - {"printStores": {"committed": true}, "expectResult": true}
  same:
    - {"printStores": {"committed": true}, "expectResult": true}
```

### Source code under test

```ges
module main
on Fill(oneLine2 as @Line, oneLine1 as @Line, twoLine1 as @Line, one as @Order, two as @Order) {
  transaction {
    set one.total to 1
    set two.total to 2
    set oneLine2.count to 2
    set oneLine1.count to 1
    set twoLine1.count to 3
  }
}
on Drop(twoLine1 as @Line, one as @Order, two as @Order) {
  transaction {
    remove one
    set two.total to 5
    set twoLine1.count to 4
  }
}
on Check { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| drop | Drop | completion | |
| same | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: [{"name": "oneLine2", "value": {"type": ":Handle", "value": "@Line:1/2"}}, {"name": "oneLine1", "value": {"type": ":Handle", "value": "@Line:1/1"}}, {"name": "twoLine1", "value": {"type": ":Handle", "value": "@Line:2/1"}}, {"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "two", "value": {"type": ":Handle", "value": "@Order:2"}}]
    local: []
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Order", "Line"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "1"}}]}, "revision": 1}, {"kind": "created", "entry": "@Order:2", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "2"}}]}, "revision": 2}, {"kind": "created", "entry": "@Line:1/2", "state": {"type": ":Line", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "2"}}]}, "revision": 1}, {"kind": "created", "entry": "@Line:1/1", "state": {"type": ":Line", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "1"}}]}, "revision": 2}, {"kind": "created", "entry": "@Line:2/1", "state": {"type": ":Line", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "3"}}]}, "revision": 3}]}
  drop:
    input:
      args: [{"name": "twoLine1", "value": {"type": ":Handle", "value": "@Line:2/1"}}, {"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "two", "value": {"type": ":Handle", "value": "@Order:2"}}]
    local: []
    commits:
      - {"kind": "block", "id": 2, "author": 0, "types": ["Order", "Line"], "changes": [{"kind": "removed", "entry": "@Order:1", "state": {"type": ":Nothing"}, "revision": 3}, {"kind": "changed", "entry": "@Order:2", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "5"}}]}, "revision": 4}, {"kind": "changed", "entry": "@Line:2/1", "state": {"type": ":Line", "entries": [{"key": "count", "value": {"type": ":Number.int64", "value": "4"}}]}, "revision": 4}, {"kind": "removed", "entry": "@Line:1/1", "state": {"type": ":Nothing"}, "revision": 5}, {"kind": "removed", "entry": "@Line:1/2", "state": {"type": ":Nothing"}, "revision": 6}]}
  same:
    local: []
    commits: []
```

---

## Test: no call for a block that changes nothing in the storage

A rejected block, one that leaves its entries as they are and one that writes only an internal store call no writer; neither
does a reset without the storage.

### Case description

```yaml
gesBlock: case
id: commit-writer-no-block-call
requires:
  optional: [commit-writer]
sources:
  - name: commit-writer-no-block-call.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 16 default 'new', total: :Number integer between 0 and 100 default 0, note: :Text max 8 optional, twice: :Number computed by total * 2 }\nschema :Line as { count: :Number integer between 0 and 99 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\nhandle @Line of :Line attached to @Order with part :Number integer between 1 and 9\nhandle @Stock of :Line with id :Text max 8\nhandle @Unit of :Line with id :Number integer between 1 and 9\n"]
  resolvers: []
  storage: [Order, Line, Stock]
  sources: [Unit]
  access: { Order: writable, Line: writable, Stock: writable, Unit: writable }
  answers:
    - { handle: "@Unit:1", missing: true }
  commitWriter: [write]
stepActions:
  large:
    - {"setStorageLimit": "1"}
  reset:
    - {"resetHost": "host", "expectResult": true}
    - {"startHost": "host", "expectResult": true}
```

### Source code under test

```ges
module main
record :Tally as { count: :Number default 0 }
handle @Tally of :Tally with id :Number integer between 1 and 9
on Seed(one as @Order) {
  transaction { set one.total to 5 }
}
on Same(one as @Order) {
  let t be transaction { set one.total to 5 }
  emit Out(reason: t.reason)
}
on Internal {
  let t be transaction { add 1 to @Tally(1).count }
  emit Out(reason: t.reason)
}
on Root(missingLine1 as @Line) {
  let t be transaction { set missingLine1.count to 1 }
  emit Out(reason: t.reason)
}
on Large(one as @Order) {
  let t be transaction { set one.note to 'abcdefgh' }
  emit Out(reason: t.reason)
}
on Sources(one as @Order, unit as @Unit) {
  let t be transaction {
    set one.total to 6
    set unit.count to 1
  }
  emit Out(reason: t.reason)
}
on Native(unit as @Unit) {
  let t be transaction { set unit.count to 1 }
  emit Out(reason: t.reason)
}
on Check { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seed | Seed | completion | |
| unchanged | Same | completion | |
| internal | Internal | completion | |
| root | Root | completion | |
| sources | Sources | completion | |
| native | Native | completion | |
| large | Large | completion | |
| reset | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seed:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local: []
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "5"}}]}, "revision": 1}]}
  unchanged:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "reason", "value": {"type": ":Nothing"}}]}
    commits: []
  internal:
    local:
      - {"name": "Out", "args": [{"name": "reason", "value": {"type": ":Nothing"}}]}
    commits: []
  root:
    input:
      args: [{"name": "missingLine1", "value": {"type": ":Handle", "value": "@Line:9/1"}}]
    local:
      - {"name": "Out", "args": [{"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}]}
    commits: []
  sources:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "unit", "value": {"type": ":Handle", "value": "@Unit:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "reason", "value": {"type": ":Tag", "value": "severalSources"}}]}
    commits: []
  native:
    input:
      args: [{"name": "unit", "value": {"type": ":Handle", "value": "@Unit:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "reason", "value": {"type": ":Nothing"}}]}
    commits: []
  large:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "reason", "value": {"type": ":Tag", "value": "storageLimit"}}]}
    commits: []
  reset:
    local: []
    commits: []
```

---

## Test: no call for a request a check rejects

The writer comes after every check: it hears nothing of a request that breaks a field rule, is based on another value, is
rejected by a validator or a script, changes an entry somebody else leases or is parked for a decision. A parked request
writes only the store `@Conflict` of the host; the print the next commit makes holds the parked conflict.

### Case description

```yaml
gesBlock: case
id: commit-writer-no-request-call
requires:
  optional: [commit-writer]
sources:
  - name: commit-writer-no-request-call.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 16 default 'new', total: :Number integer between 0 and 100 default 0, note: :Text max 8 optional, twice: :Number computed by total * 2 }\nschema :Line as { count: :Number integer between 0 and 99 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision conflicts keep\nhandle @Line of :Line attached to @Order with part :Number integer between 1 and 9\nhandle @Stock of :Line with id :Text max 8\nschema :Editor as { who: :Text max 8 }\nhandle @OrderLease of :Editor leases @Order idle 10s grace 5s\n"]
  resolvers: []
  storage: [Order, Line, Stock]
  access: { Order: writable, Line: writable, Stock: writable }
  validators: { Stock: { reject: refused } }
  leases: {"type": "OrderLease", "policy": [{"grant": ":Record('Editor', [who: 'ada'])"}]}
  commitWriter: [write]
stepActions:
  rejected:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "OrderLease", "entry": "@OrderLease:9"}]}}}
    - {"submitChangeRequest": {"author": 4, "transaction": 1, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "total", "value": "101"}]}, "expectResult": true}
    - {"submitChangeRequest": {"author": 4, "transaction": 2, "operations": [{"verb": "set", "type": "Stock", "entry": "@Stock:a", "path": "count", "value": "1"}]}, "expectResult": true}
    - {"submitChangeRequest": {"author": 4, "transaction": 3, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "total", "value": "1"}, {"verb": "set", "type": "Line", "entry": "@Line:1/1", "path": "count", "value": "1"}]}, "expectResult": true}
    - {"submitChangeRequest": {"author": 4, "transaction": 4, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:9", "path": "total", "value": "1"}]}, "expectResult": true}
    - {"submitChangeRequest": {"author": 4, "transaction": 5, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "total", "value": "1", "base": "bytes:07"}]}, "expectResult": true}
  applied:
    - {"submitChangeRequest": {"author": 4, "transaction": 6, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "total", "value": "1"}]}, "expectResult": true}
  same:
    - {"printStores": {"committed": true}, "expectResult": true}
```

### Source code under test

```ges
module main
on changeRequest(request) for @Line { reject #script }
on Check { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| rejected | Check | completion | |
| applied | Check | completion | |
| same | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  rejected:
    local: []
    changeAnswers:
      - {"id": 1, "author": 4, "transaction": 1, "status": "rejected", "reason": "fieldRule", "issues": [{"operation": 0, "detail": "fieldRule"}]}
      - {"id": 2, "author": 4, "transaction": 2, "status": "rejected", "reason": "refused"}
      - {"id": 3, "author": 4, "transaction": 3, "status": "rejected", "reason": "refused", "detail": "script"}
      - {"id": 4, "author": 4, "transaction": 4, "status": "rejected", "reason": "leased", "issues": [{"operation": 0, "detail": "leased"}]}
      - {"id": 5, "author": 4, "transaction": 5, "status": "rejected", "reason": "conflict", "conflicts": 1, "issues": [{"operation": 0, "detail": "conflict"}]}
    commits: []
  applied:
    local: []
    changeAnswers:
      - {"id": 6, "author": 4, "transaction": 6, "status": "applied"}
    commits:
      - {"kind": "changeRequest", "id": 6, "author": 4, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "1"}}]}, "revision": 1}]}
  same:
    local: []
    commits: []
```
