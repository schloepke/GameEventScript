---
formatVersion: 1
suiteId: runtime.store-document-limits
title: The limits of the store documents a host loads and prints
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, host, limits]
---

# The limits of the store documents a host loads and prints

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the [store document limits](../../../specs/HostRuntime.md#store-document-limits) of a host with limits
small enough for a few entries: the limits count Unicode scalars and items, a load stops at the first that a document
exceeds, and a print that the host could not load is refused instead of returned.

---

## Test: a load takes a document at each limit and none beyond

The document has 45 scalars, which its two rockets make fewer than its UTF-16 code units, and four items, one per Map entry. It loads at
exactly these limits; one scalar or one item less refuses it at its start or at the item beyond, and changes nothing. A limit of 0
or less is none.

### Case description

```yaml
gesBlock: case
id: store-limits-load
sources:
  - name: store-limits-load.ges
    program: main
handles:
  schemas: ["schema :Unused as { a: :Boolean }\n"]
  resolvers: []
  storeDocumentLimits: { scalars: 45, items: 4 }
stepActions:
  exact:
    - loadStores: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n" }
      expectResult: true
    - loadStores: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n " }
      expectError: { phase: store, code: document.limitExceeded, line: 1, column: 1 }
    - setStoreDocumentLimits: { scalars: 46, items: 3 }
      expectResult: true
    - loadStores: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n" }
      expectError: { phase: store, code: document.limitExceeded, line: 3, column: 5 }
  open:
    - setStoreDocumentLimits: { scalars: 0, items: -1 }
      expectResult: true
    - loadStores: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n " }
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { name: :Text default '' }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Look {
  emit Out(count: @Unit[:count], logged: @Transaction[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| exact | Look | completion | |
| open | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  exact:
    local:
      - {"name": "Out", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "logged", "value": {"type": ":Number.int64", "value": "1"}}]}
  open:
    local:
      - {"name": "Out", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "logged", "value": {"type": ":Number.int64", "value": "2"}}]}
```

---

## Test: a print the host could not load is refused

The document of both types is longer than the host loads, so its print is refused like the load would be, while each type alone
still prints. A raised limit applies to the next print, and what it prints loads back. A section, an
entry and a field are one item each, so six items refuse the print in the same way at five.

### Case description

```yaml
gesBlock: case
id: store-limits-print
sources:
  - name: store-limits-print.ges
    program: main
handles:
  schemas: ["schema :Unused as { a: :Boolean }\n"]
  resolvers: []
  storeDocumentLimits: { scalars: 48 }
stepActions:
  print:
    - printStores: {}
      expectError: { phase: store, code: document.limitExceeded, line: 1, column: 1 }
    - printStores: { types: [Part] }
      expectResult: true
    - printStores: { types: [Unit] }
      expectResult: true
    - setStoreDocumentLimits: { items: 5 }
      expectResult: true
    - printStores: {}
      expectError: { phase: store, code: document.limitExceeded, line: 6, column: 7 }
    - setStoreDocumentLimits: { items: 6 }
      expectResult: true
    - printStores: {}
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
record :Unit as { name: :Text default '' }
handle @Unit of :Unit with id :Number integer between 1 and 99
record :Part as { name: :Text default '' }
handle @Part of :Part with id :Number integer between 1 and 99
on Fill {
  transaction { set @Unit(1).name to 'unit'; set @Part(1).name to 'part' }
}
on Look {
  emit Out(units: @Unit[:count], parts: @Part[:count], logged: @Transaction[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| print | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    local: []
  print:
    local:
      - {"name": "Out", "args": [{"name": "units", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "parts", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "logged", "value": {"type": ":Number.int64", "value": "2"}}]}
```

---

## Test: a commit writer whose print is refused rejects the transaction

The commit writer prints the stores as the transaction would leave them. A name that makes this document too long to load rejects
the transaction with `#documentLimit`: the entry and its revision stay and no listener hears of it. A shorter name
commits, and the refused one does once the limit is raised.

### Case description

```yaml
gesBlock: case
id: store-limits-commit
requires:
  optional: [commit-writer]
sources:
  - name: store-limits-commit.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 64 default '' }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\n"]
  resolvers: []
  storage: [Order]
  access: { Order: writable }
  listeners: { Order: record }
  commitWriter: [write]
  storeDocumentLimits: { scalars: 60 }
stepActions:
  raised:
    - setStoreDocumentLimits: { scalars: 80 }
      expectResult: true
    - printStores: {}
      expectResult: true
```

### Source code under test

```ges
module main
on Write(one as @Order, text as :Text) {
  let t be transaction { set one.name to text }
  emit Out(id: t.@id, reason: t.reason, name: one.name)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Write | completion | |
| refused | Write | completion | |
| shorter | Write | completion | |
| raised | Write | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "text", "value": {"type": ":Text", "value": "ab"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "name", "value": {"type": ":Text", "value": "ab"}}]}
    storeChanges:
      - {"type": "Order", "created": ["@Order:1"], "changed": [], "removed": []}
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "ab"}}]}, "revision": 1}]}
  refused:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "text", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "reason", "value": {"type": ":Tag", "value": "documentLimit"}}, {"name": "name", "value": {"type": ":Text", "value": "ab"}}]}
    storeChanges: []
    commits: []
  shorter:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "text", "value": {"type": ":Text", "value": "cd"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "name", "value": {"type": ":Text", "value": "cd"}}]}
    storeChanges:
      - {"type": "Order", "created": [], "changed": ["@Order:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 3, "author": 0, "types": ["Order"], "changes": [{"kind": "changed", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "cd"}}]}, "revision": 2}]}
  raised:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "text", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "4"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "name", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]}
    storeChanges:
      - {"type": "Order", "created": [], "changed": ["@Order:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 4, "author": 0, "types": ["Order"], "changes": [{"kind": "changed", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]}, "revision": 3}]}
```

---

## Test: a refused print frees the key of requests and blocks and rejects compensations and loads

Every kind of transaction whose document would be too long is rejected with `#documentLimit`, which the transaction log keeps. A
change request answers it and leaves its key free, so a repeat runs anew and commits once the limit is raised; the next repeat gets
that result. A keyed block does the same. A compensation that would bring back the long name answers `#conflict`, and a load
whose own document is within the limit, but not its print, changes nothing.

### Case description

```yaml
gesBlock: case
id: store-limits-commit-kinds
requires:
  optional: [commit-writer]
sources:
  - name: store-limits-commit-kinds.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 64 default '' }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\n"]
  resolvers: []
  storage: [Order]
  access: { Order: writable }
  listeners: { Order: record }
  compensationWindowMicroseconds: "1000000"
  commitWriter: [write]
  storeDocumentLimits: { scalars: 60 }
stepActions:
  request:
    - {"submitChangeRequest": {"author": 4, "transaction": 1, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "name", "value": "'xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx'"}], "key": "'k'"}, "expectResult": true}
    - {"submitChangeRequest": {"author": 4, "transaction": 2, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "name", "value": "'xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx'"}], "key": "'k'"}, "expectResult": true}
  raised:
    - setStoreDocumentLimits: { scalars: 80 }
      expectResult: true
    - {"submitChangeRequest": {"author": 4, "transaction": 3, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "name", "value": "'xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx'"}], "key": "'k'"}, "expectResult": true}
    - {"submitChangeRequest": {"author": 4, "transaction": 4, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "name", "value": "'xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx'"}], "key": "'k'"}, "expectResult": true}
  shorter:
    - {"submitChangeRequest": {"author": 4, "transaction": 5, "operations": [{"verb": "set", "type": "Order", "entry": "@Order:1", "path": "name", "value": "'ab'"}]}, "expectResult": true}
  undo:
    - setStoreDocumentLimits: { scalars: 60 }
      expectResult: true
    - {"compensateChangeRequest": {"author": 4, "transaction": 5, "type": "Order"}, "expectResult": true}
  load:
    - loadStores: { document: ":Store(@Order)\n1:[name:'xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx']" }
      expectResult: false
  again:
    - setStoreDocumentLimits: { scalars: 80 }
      expectResult: true
```

### Source code under test

```ges
module main
on Check(id as :Number) {
  let t be @Transaction(id)
  emit Out(status: t.status, reason: t.reason)
}
on Keep(one as @Order, text as :Text) {
  let t be transaction keyed by 'b' { set one.name to text }
  emit Out(id: t.@id, reason: t.reason, name: one.name)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| request | Check | completion | |
| raised | Check | completion | |
| shorter | Check | completion | |
| undo | Check | completion | |
| load | Check | completion | |
| block | Keep | completion | |
| again | Keep | completion | |
| repeat | Keep | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  request:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "2"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "documentLimit"}}]}
    storeChanges: []
    changeAnswers:
      - {"id": 1, "author": 4, "transaction": 1, "status": "rejected", "reason": "documentLimit"}
      - {"id": 2, "author": 4, "transaction": 2, "status": "rejected", "reason": "documentLimit"}
    commits: []
  raised:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "3"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Order", "created": ["@Order:1"], "changed": [], "removed": []}
    changeAnswers:
      - {"id": 3, "author": 4, "transaction": 3, "status": "applied"}
      - {"id": 3, "author": 4, "transaction": 4, "status": "applied"}
    commits:
      - {"kind": "changeRequest", "id": 3, "author": 4, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]}, "revision": 1}]}
  shorter:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "4"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Order", "created": [], "changed": ["@Order:1"], "removed": []}
    changeAnswers:
      - {"id": 4, "author": 4, "transaction": 5, "status": "applied"}
    commits:
      - {"kind": "changeRequest", "id": 4, "author": 4, "types": ["Order"], "changes": [{"kind": "changed", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "ab"}}]}, "revision": 2}]}
  undo:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "5"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "documentLimit"}}]}
    storeChanges: []
    compensations:
      - {"event": "answered", "author": 4, "transaction": 5, "reason": "conflict"}
    commits: []
  load:
    input:
      args: [{"name": "id", "value": {"type": ":Number.int64", "value": "6"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "documentLimit"}}]}
    storeChanges: []
    commits: []
  block:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "text", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "7"}}, {"name": "reason", "value": {"type": ":Tag", "value": "documentLimit"}}, {"name": "name", "value": {"type": ":Text", "value": "ab"}}]}
    storeChanges: []
    commits: []
  again:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "text", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "8"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "name", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]}
    storeChanges:
      - {"type": "Order", "created": [], "changed": ["@Order:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 8, "author": 0, "types": ["Order"], "changes": [{"kind": "changed", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]}, "revision": 3}]}
  repeat:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Order:1"}}, {"name": "text", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]
    local:
      - {"name": "Out", "args": [{"name": "id", "value": {"type": ":Number.int64", "value": "8"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "name", "value": {"type": ":Text", "value": "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"}}]}
    storeChanges: []
    commits: []
```

---

## Test: a value nested deeper than a document may be is not printed

The storage keeps a List that nests as deep as a document allows with the Map of its entry around it: 63 Lists of 64 levels.
One more List is still a valid state, but no document could hold it, so the print is refused, whatever the other limits are.

### Case description

```yaml
gesBlock: case
id: store-limits-nesting
sources:
  - name: store-limits-nesting.ges
    program: main
handles:
  schemas: ["schema :Bag as { value: :List }\nhandle @Bag of :Bag with id :Number integer between 1 and 9\n"]
  resolvers: []
  storage: [Bag]
  access: { Bag: writable }
  storeDocumentLimits: { scalars: 0, items: 0 }
stepActions:
  deep:
    - printStores: {}
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
  deeper:
    - printStores: {}
      expectError: { phase: store, code: document.limitExceeded }
```

### Source code under test

```ges
module main
on Fill(levels as :Number, bag as @Bag) {
  let value be :Range(2, levels)[:fold inner be [], level => [inner]]
  let t be transaction { set bag.value to value }
  emit Out(reason: t.reason)
}
on Look {
  emit Out(count: @Bag[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| deep | Look | completion | |
| more | Fill | completion | |
| deeper | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: [{"name": "levels", "value": {"type": ":Number.int64", "value": "63"}}, {"name": "bag", "value": {"type": ":Handle", "value": "@Bag:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "reason", "value": {"type": ":Nothing"}}]}
  deep:
    local:
      - {"name": "Out", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "1"}}]}
  more:
    input:
      args: [{"name": "levels", "value": {"type": ":Number.int64", "value": "64"}}, {"name": "bag", "value": {"type": ":Handle", "value": "@Bag:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "reason", "value": {"type": ":Nothing"}}]}
  deeper:
    local:
      - {"name": "Out", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "1"}}]}
```

---

## Test: a loaded document whose hashes make it too long to print

A document may pin an entry with `~` alone, while a print writes the content hash of 64 digits. So a host can load a document whose
print it could not load again, and refuses that print; the type without the pin still prints.

### Case description

```yaml
gesBlock: case
id: store-limits-hashes
sources:
  - name: store-limits-hashes.ges
    program: main
handles:
  schemas: ["schema :View as { title: :Text max 16 }\nhandle @View of :View with id :Text max 16 versioned by hash(#ges)\nschema :Pin as { view: @View~ }\nhandle @Pin of :Pin with id :Number integer between 0 and 99\n"]
  resolvers: []
  storage: [Pin, View]
  storeDocumentLimits: { scalars: 74 }
stepActions:
  look:
    - loadStores: { document: ":Store(@Pin, @View)\n@Pin {\n1: [view: @a~]\n}\n@View {\na: [title: 'Alpha']\n}\n" }
      expectResult: true
    - printStores: {}
      expectError: { phase: store, code: document.limitExceeded, line: 1, column: 1 }
    - printStores: { types: [View] }
      expectResult: true
    - setStoreDocumentLimits: { scalars: 148 }
      expectResult: true
    - printStores: {}
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
on Look(pin as @Pin) {
  emit Out(count: @View[:count], pinned: pin.view has value)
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
      args: [{"name": "pin", "value": {"type": ":Handle", "value": "@Pin:1"}}]
    local:
      - {"name": "Out", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "pinned", "value": {"type": ":Boolean", "value": true}}]}
```

---

## Test: a text is measured as the limits count it

A measurement gives the exact scalars and items every read of the text counts, a block its head, its parts and its body included, and
how much of the closer limit of the host they use, in percent and rounded up. So a load refuses the text exactly above 100. An empty
text uses nothing, and a limit of 0 or less is none. The text may be any document; one that cannot be read, or that nests too
deeply, has no count and reports its error. Measuring what the host printed never does.

### Case description

```yaml
gesBlock: case
id: store-limits-measure
sources:
  - name: store-limits-measure.ges
    program: main
handles:
  schemas: ["schema :Unused as { a: :Boolean }\n"]
  resolvers: []
  storeDocumentLimits: { scalars: 45, items: 4 }
stepActions:
  exact:
    - measureDocument: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n" }
      expectResult: { scalars: 45, items: 4, percent: 100 }
    - loadStores: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n" }
      expectResult: true
    - measureDocument: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n " }
      expectResult: { scalars: 46, items: 4, percent: 103 }
    - printStores: {}
      expectResult: true
    - measureDocument: { printed: true }
    - measureDocument: { document: "" }
      expectResult: { scalars: 0, items: 0, percent: 0 }
  closer:
    - setStoreDocumentLimits: { scalars: 1000, items: 3 }
      expectResult: true
    - measureDocument: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n" }
      expectResult: { scalars: 45, items: 4, percent: 134 }
    - setStoreDocumentLimits: { scalars: 100, items: -1 }
      expectResult: true
    - measureDocument: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n" }
      expectResult: { scalars: 45, items: 4, percent: 45 }
    - setStoreDocumentLimits: { scalars: 0, items: 0 }
      expectResult: true
    - measureDocument: { document: ":Store(@Unit)\n1: [name: '🚀🚀']\n2: [name: 'b']\n" }
      expectResult: { scalars: 45, items: 4, percent: 0 }
  kinds:
    - setStoreDocumentLimits: { scalars: 0, items: 20 }
      expectResult: true
    - measureDocument: { document: ":Store(@View)\na: [body: row { text \"a, [b\", text \"b\" {} }] // two, [three\n" }
      expectResult: { scalars: 74, items: 11, percent: 55 }
    - measureDocument: { document: ":Schema(:View)\nat: :Vector(x: 1, y: 2)\nrolls: :Dice[1, 2, 3]\n" }
      expectResult: { scalars: 61, items: 7, percent: 35 }
    - measureDocument: { document: "a: 1\nb" }
      expectError: { phase: store, code: document.missingColon, line: 2, column: 2 }
    - measureDocument: { document: ":Store(@Unit)\n1: [[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[[]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]]\n" }
      expectError: { phase: store, code: document.limitExceeded, line: 2, column: 68 }
```

### Source code under test

```ges
module main
record :Unit as { name: :Text default '' }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Look {
  emit Out(count: @Unit[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| exact | Look | completion | |
| closer | Look | completion | |
| kinds | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  exact:
    local:
      - {"name": "Out", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "2"}}]}
  closer:
    local:
      - {"name": "Out", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "2"}}]}
  kinds:
    local:
      - {"name": "Out", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "2"}}]}
```
