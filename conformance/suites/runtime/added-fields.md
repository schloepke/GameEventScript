---
formatVersion: 1
suiteId: runtime.added-fields
title: Added fields in Programs and hosts
kind: scriptApi
level: scenario
categories: [conformance]
tags: [schemas, handles, stores, transactions, linking]
---

# Added fields in Programs and hosts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the [added fields](../../../specs/Schemas.md#added-fields) of `extend schema` blocks at run time: a Program and
a host link whether or not both know the block, and stores keep, change, check, print and version added fields like declared ones.

---

## Test: an extended Program in an extended host

A script reads an added field like any other, also through an entry without it, which reads nothing.

### Case description

```yaml
gesBlock: case
id: added-both
sources:
  - name: added-both.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2, kit: [charges: 3]], more: [[slots: 4], [tags: ['x']]]]\n}\n@Part {\n  a: [slots: 3, armor: 2, kit: [charges: 7]]\n}\n"}, "expectResult": true}
  again:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2]]\n}\n@Part {\n  a: [slots: 3]\n}\n"}, "expectResult": true}
```

### Source code under test

```ges
module main
on Look(one as @Composition, a as @Part) {
  emit Out(name: one.name, slots: one.parts.slots, kit: one.parts.kit)
  emit Part(slots: a.slots, charges: a.kit.charges, present: a.kit has value, tags: a.tags)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |
| again | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "name", "value": {"type": ":Text", "value": "One"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "3"}}]}}]}
      - {"name": "Part", "args": [{"name": "slots", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "charges", "value": {"type": ":Number.int64", "value": "7"}}, {"name": "present", "value": {"type": ":Boolean", "value": "true"}}, {"name": "tags", "value": {"type": ":Nothing"}}]}
  again:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "name", "value": {"type": ":Text", "value": "One"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "kit", "value": {"type": ":Nothing"}}]}
      - {"name": "Part", "args": [{"name": "slots", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "charges", "value": {"type": ":Nothing"}}, {"name": "present", "value": {"type": ":Boolean", "value": "false"}}, {"name": "tags", "value": {"type": ":Nothing"}}]}
```

---

## Test: an extended Program in a host with the plain contract

The hashes agree, so the Program loads; an added field reads as nothing there.

### Case description

```yaml
gesBlock: case
id: added-program-plain-host
sources:
  - name: added-program-plain-host.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  hostSchemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2]]\n}\n@Part {\n  a: [slots: 3]\n}\n"}, "expectResult": true}
```

### Source code under test

```ges
module main
on Look(one as @Composition, a as @Part) {
  emit Out(name: one.name, slots: one.parts.slots, kit: one.parts.kit)
  emit Part(slots: a.slots, charges: a.kit.charges, present: a.kit has value, tags: a.tags)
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
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "name", "value": {"type": ":Text", "value": "One"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "kit", "value": {"type": ":Nothing"}}]}
      - {"name": "Part", "args": [{"name": "slots", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "charges", "value": {"type": ":Nothing"}}, {"name": "present", "value": {"type": ":Boolean", "value": "false"}}, {"name": "tags", "value": {"type": ":Nothing"}}]}
```

---

## Test: a plain Program in an extended host

The Program loads and reads; the version covers the added field that the entry has.

### Case description

```yaml
gesBlock: case
id: added-plain-program-host
sources:
  - name: added-plain-program-host.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n"]
  hostSchemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2, kit: [charges: 3]], more: [[slots: 4], [tags: ['x']]]]\n}\n@Part {\n  a: [slots: 3, armor: 2, kit: [charges: 7]]\n}\n"}, "expectResult": true}
  again:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2]]\n}\n@Part {\n  a: [slots: 3]\n}\n"}, "expectResult": true}
```

### Source code under test

```ges
module main
on Look(one as @Composition, a as @Part) {
  emit Out(name: one.name, slots: one.parts.slots)
  emit Part(slots: a.slots)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |
| again | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "name", "value": {"type": ":Text", "value": "One"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}
      - {"name": "Part", "args": [{"name": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}
  again:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "name", "value": {"type": ":Text", "value": "One"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}
      - {"name": "Part", "args": [{"name": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}
```

---

## Test: a plain Program changes an entry with added fields

The host keeps the added fields through the change, in what the commit writer hears and in what it prints.

### Case description

```yaml
gesBlock: case
id: added-plain-program-changes
requires:
  optional: [commit-writer]
sources:
  - name: added-plain-program-changes.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n"]
  hostSchemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
  access: {"Composition": "writable", "Part": "writable"}
  commitWriter: ["write"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2, kit: [charges: 3]], more: [[slots: 4], [tags: ['x']]]]\n}\n@Part {\n  a: [slots: 3, armor: 2, kit: [charges: 7]]\n}\n"}, "expectResult": true}
  after:
    - {"printStores": {"committed": true}, "expectResult": true}
```

### Source code under test

```ges
module main
on After { }
on Look(one as @Composition, a as @Part) {
  let first be transaction {
    set one.parts.slots to 5
    set a.slots to 6
    add 1 to a.slots
  }
  emit Out(status: first.status, reason: first.reason, slots: a.slots, nested: one.parts.slots)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |
| after | After | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "7"}}, {"name": "nested", "value": {"type": ":Number.int64", "value": "5"}}]}
    commits:
      - {"kind": "load", "id": 1, "author": 0, "types": ["Composition", "Part"], "changes": [{"kind": "created", "entry": "@Composition:one", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "4"}}]}, {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "x"}]}}]}]}}, {"key": "name", "value": {"type": ":Text", "value": "One"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}}]}, "revision": 0}, {"kind": "created", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "armor", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "7"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}, "revision": 1}]}
      - {"kind": "block", "id": 2, "author": 0, "types": ["Composition", "Part"], "changes": [{"kind": "changed", "entry": "@Composition:one", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "4"}}]}, {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "x"}]}}]}]}}, {"key": "name", "value": {"type": ":Text", "value": "One"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "5"}}]}}]}, "revision": 0}, {"kind": "changed", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "armor", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "7"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "7"}}]}, "revision": 2}]}
  after:
    input:
      args: []
    local: []
```

---

## Test: an extended Program changes added fields

Added fields are written, checked and removed like declared ones; an entry that loses its last one has the version it had without it.

### Case description

```yaml
gesBlock: case
id: added-change
requires:
  optional: [commit-writer]
sources:
  - name: added-change.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
  access: {"Composition": "writable", "Part": "writable"}
  commitWriter: ["write"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2]]\n}\n@Part {\n  a: [slots: 3]\n}\n"}, "expectResult": true}
  after:
    - {"printStores": {"committed": true}, "expectResult": true}
```

### Source code under test

```ges
module main
on After { }
on Look(one as @Composition, a as @Part) {
  let first be transaction {
    set a.kit to [charges: 1]
    set one.parts.kit to [charges: 2]
    set a.tags to ['n', 'm']
    set a.armor to 1
  }
  emit Out(status: first.status, reason: first.reason, kit: a.kit, tags: a.tags, armor: a.armor)
  let second be transaction {
    add 3 to a.kit.charges
    remove first from a.tags
    append 'o' to a.tags
    set a.tags[1] to 'p'
    add 2 to a.armor
    set one.parts.kit to nothing
  }
  emit Out(status: second.status, reason: second.reason, kit: a.kit, tags: a.tags, armor: a.armor)
  let third be transaction { set a.kit.charges to 99 }
  emit Out(status: third.status, reason: third.reason, kit: a.kit, tags: a.tags, armor: a.armor)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |
| after | After | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "n"}, {"type": ":Text", "value": "m"}]}}, {"name": "armor", "value": {"type": ":Number.int64", "value": "1"}}]}
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "4"}}]}}, {"name": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "p"}, {"type": ":Text", "value": "o"}]}}, {"name": "armor", "value": {"type": ":Number.int64", "value": "3"}}]}
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "fieldRule"}}, {"name": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "4"}}]}}, {"name": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "p"}, {"type": ":Text", "value": "o"}]}}, {"name": "armor", "value": {"type": ":Number.int64", "value": "3"}}]}
    commits:
      - {"kind": "load", "id": 1, "author": 0, "types": ["Composition", "Part"], "changes": [{"kind": "created", "entry": "@Composition:one", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": []}}, {"key": "name", "value": {"type": ":Text", "value": "One"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}}]}, "revision": 0}, {"kind": "created", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}, "revision": 1}]}
      - {"kind": "block", "id": 2, "author": 0, "types": ["Part", "Composition"], "changes": [{"kind": "changed", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "armor", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "n"}, {"type": ":Text", "value": "m"}]}}]}, "revision": 2}, {"kind": "changed", "entry": "@Composition:one", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": []}}, {"key": "name", "value": {"type": ":Text", "value": "One"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "2"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}}]}, "revision": 0}]}
      - {"kind": "block", "id": 3, "author": 0, "types": ["Part", "Composition"], "changes": [{"kind": "changed", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "armor", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "4"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "p"}, {"type": ":Text", "value": "o"}]}}]}, "revision": 3}, {"kind": "changed", "entry": "@Composition:one", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": []}}, {"key": "name", "value": {"type": ":Text", "value": "One"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}}]}, "revision": 0}]}
  after:
    input:
      args: []
    local: []
```

---

## Test: writing an added field into a plain host

The host does not know the place, so it rejects the block.

### Case description

```yaml
gesBlock: case
id: added-write-plain-host
requires:
  optional: [commit-writer]
sources:
  - name: added-write-plain-host.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  hostSchemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
  access: {"Composition": "writable", "Part": "writable"}
  commitWriter: ["write"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2]]\n}\n@Part {\n  a: [slots: 3]\n}\n"}, "expectResult": true}
```

### Source code under test

```ges
module main
on Look(one as @Composition, a as @Part) {
  let first be transaction {
    set a.slots to 7
    set a.kit to [charges: 1]
  }
  emit Out(status: first.status, reason: first.reason, slots: a.slots)
  let second be transaction { set one.parts.kit to [charges: 1] }
  emit Out(status: second.status, reason: second.reason, slots: one.parts.slots)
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
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "fieldRule"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "fieldRule"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}
    commits:
      - {"kind": "load", "id": 1, "author": 0, "types": ["Composition", "Part"], "changes": [{"kind": "created", "entry": "@Composition:one", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": []}}, {"key": "name", "value": {"type": ":Text", "value": "One"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}}]}, "revision": 0}, {"kind": "created", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}, "revision": 1}]}
```

---

## Test: a created entry with added fields

A whole state holds added fields; a default inside an added record applies where the record stands.

### Case description

```yaml
gesBlock: case
id: added-create
requires:
  optional: [commit-writer]
sources:
  - name: added-create.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
  access: {"Composition": "writable", "Part": "writable"}
  commitWriter: ["write"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2]]\n}\n@Part {\n  a: [slots: 3]\n}\n"}, "expectResult": true}
  after:
    - {"printStores": {"committed": true}, "expectResult": true}
```

### Source code under test

```ges
module main
on After { }
on Look(b as @Part, two as @Composition) {
  let first be transaction {
    set b to :Record('Components', [slots: 1, kit: [charges: 9]])
    set two to :Record('Composition', [name: 'Two', parts: [kit: [:]], more: [[tags: []]]])
  }
  emit Out(status: first.status, reason: first.reason, part: b.kit, parts: two.parts, more: two.more)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| look | Look | completion | |
| after | After | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  look:
    input:
      args: [{"name": "b", "value": {"type": ":Handle", "value": "@Part:b"}}, {"name": "two", "value": {"type": ":Handle", "value": "@Composition:two"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "part", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "9"}}]}}, {"name": "parts", "value": {"type": ":Components", "entries": [{"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "more", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "tags", "value": {"type": ":List", "items": []}}]}]}}]}
    commits:
      - {"kind": "load", "id": 1, "author": 0, "types": ["Composition", "Part"], "changes": [{"kind": "created", "entry": "@Composition:one", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": []}}, {"key": "name", "value": {"type": ":Text", "value": "One"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}}]}, "revision": 0}, {"kind": "created", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}, "revision": 1}]}
      - {"kind": "block", "id": 2, "author": 0, "types": ["Part", "Composition"], "changes": [{"kind": "created", "entry": "@Part:b", "state": {"type": ":Components", "entries": [{"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "9"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "1"}}]}, "revision": 2}, {"kind": "created", "entry": "@Composition:two", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "tags", "value": {"type": ":List", "items": []}}]}]}}, {"key": "name", "value": {"type": ":Text", "value": "Two"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "1"}}]}}]}, "revision": 0}]}
  after:
    input:
      args: []
    local: []
```

---

## Test: a projection of an extended state

It shows declared fields only.

### Case description

```yaml
gesBlock: case
id: added-projection-read
sources:
  - name: added-projection-read.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  hostSchemas: ["schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n", "schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2, kit: [charges: 3]], more: [[slots: 4], [tags: ['x']]]]\n}\n@Part {\n  a: [slots: 3, armor: 2, kit: [charges: 7]]\n}\n"}, "expectResult": true}
```

### Source code under test

```ges
module main
on Look(one as @Composition, a as @Part(:Slots)) {
  emit Out(slots: a.slots, all: a as :Slots)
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
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "slots", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "all", "value": {"type": ":Slots", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}}]}
```

---

## Test: an extended state as a value

The record of the state holds the added fields and has the type of the schema.

### Case description

```yaml
gesBlock: case
id: added-cast
sources:
  - name: added-cast.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2, kit: [charges: 3]], more: [[slots: 4], [tags: ['x']]]]\n}\n@Part {\n  a: [slots: 3, armor: 2, kit: [charges: 7]]\n}\n"}, "expectResult": true}
```

### Source code under test

```ges
module main
on Look(one as @Composition, a as @Part) {
  let state be a as :Components
  emit Out(state: state, kit: state.kit.charges, isIt: state is :Components)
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
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "state", "value": {"type": ":Components", "entries": [{"key": "armor", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "7"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"name": "kit", "value": {"type": ":Number.int64", "value": "7"}}, {"name": "isIt", "value": {"type": ":Boolean", "value": "true"}}]}
```

---

## Test: a Program and a host that know different added fields

What both know works; a field only the Program knows reads as nothing and cannot be written.

### Case description

```yaml
gesBlock: case
id: added-different-blocks
requires:
  optional: [commit-writer]
sources:
  - name: added-different-blocks.ges
    program: main
handles:
  schemas: ["schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { early: :Number integer between 0 and 8 optional }\nextend schema :Components with { kit: :Kit optional }\n", "schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n"]
  hostSchemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  resolvers: []
  storage: ["Composition", "Part"]
  access: {"Composition": "writable", "Part": "writable"}
  commitWriter: ["write"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition, @Part)\n@Composition {\n  one: [name: 'One', parts: [slots: 2, kit: [charges: 3]], more: [[slots: 4], [tags: ['x']]]]\n}\n@Part {\n  a: [slots: 3, armor: 2, kit: [charges: 7]]\n}\n"}, "expectResult": true}
```

### Source code under test

```ges
module main
on Look(one as @Composition, a as @Part) {
  let first be transaction {
    set a.slots to 6
    set a.kit.charges to 8
  }
  let second be transaction { set a.early to 3 }
  emit Out(first: first.status, second: second.status, reason: second.reason, slots: a.slots, kit: a.kit, early: a.early)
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
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "first", "value": {"type": ":Tag", "value": "applied"}}, {"name": "second", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "fieldRule"}}, {"name": "slots", "value": {"type": ":Number.int64", "value": "6"}}, {"name": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "8"}}]}}, {"name": "early", "value": {"type": ":Nothing"}}]}
    commits:
      - {"kind": "load", "id": 1, "author": 0, "types": ["Composition", "Part"], "changes": [{"kind": "created", "entry": "@Composition:one", "state": {"type": ":Composition", "entries": [{"key": "more", "value": {"type": ":List", "items": [{"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "4"}}]}, {"type": ":Components", "entries": [{"key": "slots", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "tags", "value": {"type": ":List", "items": [{"type": ":Text", "value": "x"}]}}]}]}}, {"key": "name", "value": {"type": ":Text", "value": "One"}}, {"key": "parts", "value": {"type": ":Components", "entries": [{"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "2"}}]}}]}, "revision": 0}, {"kind": "created", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "armor", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "7"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "3"}}]}, "revision": 1}]}
      - {"kind": "block", "id": 2, "author": 0, "types": ["Part"], "changes": [{"kind": "changed", "entry": "@Part:a", "state": {"type": ":Components", "entries": [{"key": "armor", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "kit", "value": {"type": ":Kit", "entries": [{"key": "charges", "value": {"type": ":Number.int64", "value": "8"}}]}}, {"key": "slots", "value": {"type": ":Number.int64", "value": "6"}}]}, "revision": 2}]}
```

---

## Test: a change request that writes added fields

A request names every place, so an added field travels like a declared one.

### Case description

```yaml
gesBlock: case
id: added-routed
sources:
  - name: added-routed.ges
    program: main
handles:
  schemas: ["schema :Heat as { limit: :Number integer between 0 and 100 }\nopen schema :Components as { heat: :Heat optional, slots: :Number integer between 0 and 8 default 1 }\nschema :Composition as { name: :Text max 16, parts: :Components, more: :List(:Components) max 4 default [] }\nhandle @Composition of :Composition with id :Text max 16 versioned by hash(#ges)\nhandle @Part of :Components with id :Text max 16 versioned by revision\nprojection :Slots of :Components as { slots }\n", "schema :Kit as { charges: :Number integer between 0 and 9 default 5 }\nextend schema :Components with { armor: :Number integer between 0 and 8 optional, kit: :Kit optional, tags: :List(:Text max 8) max 2 optional }\n"]
  resolvers: []
  access: {"Part": "writable", "Composition": "writable"}
  routes: {"Part": "owner"}
  storage: ["Composition"]
stepActions:
  look:
    - {"loadStores": {"document": ":Store(@Composition)\none: [name: 'One', parts: [slots: 2]]\n"}, "expectResult": true}
```

### Source code under test

```ges
module main
on Look(one as @Composition, a as @Part) {
  let first be transaction {
    set a.slots to 6
    set a.armor to 4
    append 'n' to a.tags
    set a.kit.charges to 8
  }
  emit Out(status: first.status, reason: first.reason)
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
      args: [{"name": "one", "value": {"type": ":Handle", "value": "@Composition:one"}}, {"name": "a", "value": {"type": ":Handle", "value": "@Part:a"}}]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "pending"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
    changeSends:
      - {"id": 2, "route": "owner", "operations": [{"verb": "set", "type": "Part", "entry": "@Part:a", "path": "slots", "value": {"type": ":Number.int64", "value": "6"}}, {"verb": "set", "type": "Part", "entry": "@Part:a", "path": "armor", "value": {"type": ":Number.int64", "value": "4"}}, {"verb": "append", "type": "Part", "entry": "@Part:a", "path": "tags", "value": {"type": ":Text", "value": "n"}}, {"verb": "set", "type": "Part", "entry": "@Part:a", "path": "kit.charges", "value": {"type": ":Number.int64", "value": "8"}}]}
```
