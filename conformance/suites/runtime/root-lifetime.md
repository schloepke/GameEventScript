---
formatVersion: 1
suiteId: runtime.root-lifetime
title: Entries and their root
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, host, ownership, subscriptions, projections]
---

# Entries and their root

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the lifetime of [attached entries](../../../specs/HostRuntime.md#entries-and-their-root) in the host's own
storage: they end with their root and do not exist without it, in blocks, change requests, compensations and loads alike.

---

## Test: Removing a root removes its attached entries

The first block creates the attached entries before their root, which counts as it stands at the end of the commit. `remove`
of the root takes every entry attached to it along in the same commit, parts included. The listener of each type and the
watch of the attached entry hear it. `@Badge`, which is `keyed by @Account`, keeps its entry.

### Case description

```yaml
gesBlock: case
id: root-removal-cascades
sources:
  - name: root-removal-cascades.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Personal as { mail: :Text max 16 default '' }\nschema :Seat as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 9\nhandle @Badge of :Seat keyed by @Account\n"]
  resolvers: []
  storage: [Account, Personal, Seat, Badge]
  access: { Account: writable, Personal: writable, Seat: writable, Badge: writable }
  listeners: { Account: record, Personal: record, Seat: record, Badge: record }
```

### Source code under test

```ges
module main
on Seed(a as @Account, p as @Personal, s as @Seat, t as @Seat, b as @Badge) {
  transaction {
    set p.mail to 'a'
    set s.label to 'left'
    set t.label to 'right'
    set b.label to 'gold'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], personals: @Personal[:keys], seats: @Seat[:keys], badges: @Badge[:keys])
}
on Watch(p as @Personal) { emit on removal of p Gone(personal: p) }
on Gone(personal) { emit Heard(personal: personal) }
on Leave(a as @Account) {
  let t be transaction { remove a }
  emit Left(status: t.status, reason: t.reason)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| two | Seed | completion | |
| watch | Watch | completion | |
| leave | Leave | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }, { name: s, value: { type: ":Handle", value: "@Seat:1/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:1/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:1" } }]
    local: []
    storeChanges:
      - {"type": "Personal", "created": ["@Personal:1"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:1/0", "@Seat:1/7"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:1"], "changed": [], "removed": []}
      - {"type": "Account", "created": ["@Account:1"], "changed": [], "removed": []}
  two:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:2" } }, { name: p, value: { type: ":Handle", value: "@Personal:2" } }, { name: s, value: { type: ":Handle", value: "@Seat:2/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:2/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:2" } }]
    local: []
    storeChanges:
      - {"type": "Personal", "created": ["@Personal:2"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:2/0", "@Seat:2/7"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:2"], "changed": [], "removed": []}
      - {"type": "Account", "created": ["@Account:2"], "changed": [], "removed": []}
  watch:
    input:
      args: [{ name: p, value: { type: ":Handle", value: "@Personal:1" } }]
    local: []
    storeChanges: []
  leave:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }]
    local:
      - {"name": "Gone", "args": [{"name": "personal", "value": {"type": ":Handle", "value": "@Personal:1"}}]}
      - {"name": "Left", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
      - {"name": "Heard", "args": [{"name": "personal", "value": {"type": ":Handle", "value": "@Personal:1"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
      - {"type": "Personal", "created": [], "changed": [], "removed": ["@Personal:1"]}
      - {"type": "Seat", "created": [], "changed": [], "removed": ["@Seat:1/0", "@Seat:1/7"]}
  look:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:2"}]}}, {"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:2"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:2/0"}, {"type": ":Handle", "value": "@Seat:2/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}, {"type": ":Handle", "value": "@Badge:2"}]}}]}
    storeChanges: []
```

---

## Test: Removing every root removes every attached entry

`remove` of the whole root type cascades for each entry it removes.

### Case description

```yaml
gesBlock: case
id: root-removal-all
sources:
  - name: root-removal-all.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Personal as { mail: :Text max 16 default '' }\nschema :Seat as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 9\nhandle @Badge of :Seat keyed by @Account\n"]
  resolvers: []
  storage: [Account, Personal, Seat, Badge]
  access: { Account: writable, Personal: writable, Seat: writable, Badge: writable }
  listeners: { Account: record, Personal: record, Seat: record, Badge: record }
```

### Source code under test

```ges
module main
on Seed(a as @Account, p as @Personal, s as @Seat, t as @Seat, b as @Badge) {
  transaction {
    set p.mail to 'a'
    set s.label to 'left'
    set t.label to 'right'
    set b.label to 'gold'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], personals: @Personal[:keys], seats: @Seat[:keys], badges: @Badge[:keys])
}
on Clear {
  transaction { remove @Account }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| two | Seed | completion | |
| clear | Clear | completion | |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }, { name: s, value: { type: ":Handle", value: "@Seat:1/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:1/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:1" } }]
    local: []
    storeChanges:
      - {"type": "Personal", "created": ["@Personal:1"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:1/0", "@Seat:1/7"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:1"], "changed": [], "removed": []}
      - {"type": "Account", "created": ["@Account:1"], "changed": [], "removed": []}
  two:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:2" } }, { name: p, value: { type: ":Handle", value: "@Personal:2" } }, { name: s, value: { type: ":Handle", value: "@Seat:2/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:2/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:2" } }]
    local: []
    storeChanges:
      - {"type": "Personal", "created": ["@Personal:2"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:2/0", "@Seat:2/7"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:2"], "changed": [], "removed": []}
      - {"type": "Account", "created": ["@Account:2"], "changed": [], "removed": []}
  clear:
    input:
      args: []
    local: []
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1", "@Account:2"]}
      - {"type": "Personal", "created": [], "changed": [], "removed": ["@Personal:1", "@Personal:2"]}
      - {"type": "Seat", "created": [], "changed": [], "removed": ["@Seat:1/0", "@Seat:1/7", "@Seat:2/0", "@Seat:2/7"]}
  look:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "personals", "value": {"type": ":List", "items": []}}, {"name": "seats", "value": {"type": ":List", "items": []}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}, {"type": ":Handle", "value": "@Badge:2"}]}}]}
    storeChanges: []
```

---

## Test: An attached entry needs its root

A block that leaves an attached entry it writes without its root is rejected with `#missingRoot` and changes nothing:
creating one without a root, and removing the root while writing an entry of it, in either order. An entry keyed by a missing root
is created. A block may remove the root with its attached entry, and it may remove the root and create it again, which keeps the
attached entries.

### Case description

```yaml
gesBlock: case
id: root-missing
sources:
  - name: root-missing.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Personal as { mail: :Text max 16 default '' }\nschema :Seat as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 9\nhandle @Badge of :Seat keyed by @Account\n"]
  resolvers: []
  storage: [Account, Personal, Seat, Badge]
  access: { Account: writable, Personal: writable, Seat: writable, Badge: writable }
```

### Source code under test

```ges
module main
on Seed(a as @Account, p as @Personal, s as @Seat, t as @Seat, b as @Badge) {
  transaction {
    set p.mail to 'a'
    set s.label to 'left'
    set t.label to 'right'
    set b.label to 'gold'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], personals: @Personal[:keys], seats: @Seat[:keys], badges: @Badge[:keys])
}
on Orphan(p as @Personal) {
  let t be transaction { set p.mail to 'x' }
  emit Done(status: t.status, reason: t.reason)
}
on Keyed(b as @Badge) {
  let t be transaction { set b.label to 'x' }
  emit Done(status: t.status, reason: t.reason)
}
on Both(a as @Account, p as @Personal) {
  let first be transaction { remove a; set p.mail to 'x' }
  let second be transaction { set p.mail to 'x'; remove a }
  emit Done(status: first.status, reason: first.reason, second: second.reason)
}
on Again(a as @Account) {
  let t be transaction { remove a; set a.name to 'new' }
  emit Done(status: t.status, reason: t.reason, name: a.name)
}
on Together(a as @Account, p as @Personal) {
  let t be transaction { remove p; remove a }
  emit Done(status: t.status, reason: t.reason)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| orphan | Orphan | completion | |
| keyed | Keyed | completion | |
| both | Both | completion | |
| again | Again | completion | |
| look | Look | completion | |
| together | Together | completion | |
| end | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }, { name: s, value: { type: ":Handle", value: "@Seat:1/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:1/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:1" } }]
    local: []
  orphan:
    input:
      args: [{ name: p, value: { type: ":Handle", value: "@Personal:9" } }]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}]}
  keyed:
    input:
      args: [{ name: b, value: { type: ":Handle", value: "@Badge:9" } }]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
  both:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "second", "value": {"type": ":Tag", "value": "missingRoot"}}]}
  again:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "name", "value": {"type": ":Text", "value": "new"}}]}
  look:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}]}}, {"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:1"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:1/0"}, {"type": ":Handle", "value": "@Seat:1/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}, {"type": ":Handle", "value": "@Badge:9"}]}}]}
  together:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}]}
  end:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "personals", "value": {"type": ":List", "items": []}}, {"name": "seats", "value": {"type": ":List", "items": []}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}, {"type": ":Handle", "value": "@Badge:9"}]}}]}
```

---

## Test: A root outside the storage has no say

A native source keeps `@Account`. The storage does not know whether a root exists: it creates attached entries without
asking, and removing the root leaves them. A script removes them with a watch of the root, in a commit of its own.

### Case description

```yaml
gesBlock: case
id: root-outside
sources:
  - name: root-outside.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Personal as { mail: :Text max 16 default '' }\nschema :Seat as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 9\nhandle @Badge of :Seat keyed by @Account\n"]
  resolvers: []
  sources: [Account]
  storage: [Personal, Seat, Badge]
  access: { Account: writable, Personal: writable, Seat: writable, Badge: writable }
  answers:
    - { handle: "@Account:1", record: ":Record('Account', [name: 'one'])" }
    - { handle: "@Account:2", record: ":Record('Account', [name: 'two'])" }
  listeners: { Account: record, Personal: record, Seat: record, Badge: record }
```

### Source code under test

```ges
module main
on Seed(a as @Account, p as @Personal, s as @Seat, t as @Seat, b as @Badge) {
  transaction {
    set p.mail to 'a'
    set s.label to 'left'
    set t.label to 'right'
    set b.label to 'gold'
  }
}
on Look {
  emit Out(personals: @Personal[:keys], seats: @Seat[:keys], badges: @Badge[:keys])
}
on Leave(a as @Account) {
  let t be transaction { remove a }
  emit Left(status: t.status)
}
on Follow(a as @Account, p as @Personal) { emit on removal of a Erase(p: p) }
on Erase(p as @Personal) { transaction { remove p } }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| two | Seed | completion | |
| leave | Leave | completion | |
| look | Look | completion | |
| follow | Follow | completion | |
| gone | Leave | completion | |
| end | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }, { name: s, value: { type: ":Handle", value: "@Seat:1/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:1/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:1" } }]
    local: []
    storeChanges:
      - {"type": "Personal", "created": ["@Personal:1"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:1/0", "@Seat:1/7"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:1"], "changed": [], "removed": []}
  two:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:2" } }, { name: p, value: { type: ":Handle", value: "@Personal:2" } }, { name: s, value: { type: ":Handle", value: "@Seat:2/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:2/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:2" } }]
    local: []
    storeChanges:
      - {"type": "Personal", "created": ["@Personal:2"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:2/0", "@Seat:2/7"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:2"], "changed": [], "removed": []}
  leave:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }]
    local:
      - {"name": "Left", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
  look:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:1"}, {"type": ":Handle", "value": "@Personal:2"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:1/0"}, {"type": ":Handle", "value": "@Seat:1/7"}, {"type": ":Handle", "value": "@Seat:2/0"}, {"type": ":Handle", "value": "@Seat:2/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}, {"type": ":Handle", "value": "@Badge:2"}]}}]}
    storeChanges: []
  follow:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:2" } }, { name: p, value: { type: ":Handle", value: "@Personal:2" } }]
    local: []
    storeChanges: []
  gone:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:2" } }]
    local:
      - {"name": "Erase", "args": [{"name": "p", "value": {"type": ":Handle", "value": "@Personal:2"}}]}
      - {"name": "Left", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:2"]}
      - {"type": "Personal", "created": [], "changed": [], "removed": ["@Personal:2"]}
  end:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:1"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:1/0"}, {"type": ":Handle", "value": "@Seat:1/7"}, {"type": ":Handle", "value": "@Seat:2/0"}, {"type": ":Handle", "value": "@Seat:2/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}, {"type": ":Handle", "value": "@Badge:2"}]}}]}
    storeChanges: []
```

---

## Test: A change request follows the root

A request that removes a root removes its attached entries too. The validator of `@Personal`, which leaves every request
undecided, hears only the operations of the request and so nothing of this one. One that creates an attached entry without
its root is rejected with `#missingRoot` and an issue on the first operation on that entry. The rejection leaves the
idempotency key free: the same request is applied once the root exists.

### Case description

```yaml
gesBlock: case
id: root-request
sources:
  - name: root-request.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Personal as { mail: :Text max 16 default '' }\nschema :Seat as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 9\nhandle @Badge of :Seat keyed by @Account\n"]
  resolvers: []
  storage: [Account, Personal, Seat, Badge]
  access: { Account: writable, Personal: writable, Seat: writable, Badge: writable }
  validators:
    Personal: undecided
  listeners: { Account: record, Personal: record, Seat: record, Badge: record }
stepActions:
  remove:
    - submitChangeRequest: { author: 2, transaction: 11, operations: [{ verb: remove, type: Account, entry: "@Account:1" }] }
      expectResult: true
  orphan:
    - submitChangeRequest: { author: 2, transaction: 12, key: "'k'", operations: [{ verb: set, type: Badge, entry: "@Badge:5", field: label, value: "'x'" }, { verb: set, type: Seat, entry: "@Seat:5/1", field: label, value: "'x'" }, { verb: set, type: Seat, entry: "@Seat:5/1", field: label, value: "'y'" }] }
      expectResult: true
  retry:
    - submitChangeRequest: { author: 2, transaction: 13, operations: [{ verb: set, type: Account, entry: "@Account:5", field: name, value: "'five'" }] }
      expectResult: true
    - submitChangeRequest: { author: 2, transaction: 14, key: "'k'", operations: [{ verb: set, type: Badge, entry: "@Badge:5", field: label, value: "'x'" }, { verb: set, type: Seat, entry: "@Seat:5/1", field: label, value: "'x'" }, { verb: set, type: Seat, entry: "@Seat:5/1", field: label, value: "'y'" }] }
      expectResult: true
```

### Source code under test

```ges
module main
on Seed(a as @Account, p as @Personal, s as @Seat, t as @Seat, b as @Badge) {
  transaction {
    set p.mail to 'a'
    set s.label to 'left'
    set t.label to 'right'
    set b.label to 'gold'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], personals: @Personal[:keys], seats: @Seat[:keys], badges: @Badge[:keys])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| remove | Look | completion | |
| orphan | Look | completion | |
| retry | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }, { name: s, value: { type: ":Handle", value: "@Seat:1/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:1/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:1" } }]
    local: []
    storeChanges:
      - {"type": "Personal", "created": ["@Personal:1"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:1/0", "@Seat:1/7"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:1"], "changed": [], "removed": []}
      - {"type": "Account", "created": ["@Account:1"], "changed": [], "removed": []}
    changeAnswers: []
  remove:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "personals", "value": {"type": ":List", "items": []}}, {"name": "seats", "value": {"type": ":List", "items": []}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
      - {"type": "Personal", "created": [], "changed": [], "removed": ["@Personal:1"]}
      - {"type": "Seat", "created": [], "changed": [], "removed": ["@Seat:1/0", "@Seat:1/7"]}
    changeAnswers:
      - {"id": 2, "author": 2, "transaction": 11, "status": "applied"}
  orphan:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "personals", "value": {"type": ":List", "items": []}}, {"name": "seats", "value": {"type": ":List", "items": []}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
    storeChanges: []
    changeAnswers:
      - {"id": 3, "author": 2, "transaction": 12, "status": "rejected", "reason": "missingRoot", "issues": [{"operation": 1, "detail": "missingRoot"}]}
  retry:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:5"}]}}, {"name": "personals", "value": {"type": ":List", "items": []}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:5/1"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}, {"type": ":Handle", "value": "@Badge:5"}]}}]}
    storeChanges:
      - {"type": "Account", "created": ["@Account:5"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:5"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:5/1"], "changed": [], "removed": []}
    changeAnswers:
      - {"id": 4, "author": 2, "transaction": 13, "status": "applied"}
      - {"id": 5, "author": 2, "transaction": 14, "status": "applied"}
```

---

## Test: A compensation restores cascaded entries

Undoing the request that removed the root restores the entries the cascade removed. Undoing the request that created root
`5` answers `#conflict` and keeps it, because an attached entry came to depend on it; without one the root goes. Undoing the
removal of an attached entry whose root is gone by then conflicts as well.

### Case description

```yaml
gesBlock: case
id: root-compensation
sources:
  - name: root-compensation.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Personal as { mail: :Text max 16 default '' }\nschema :Seat as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 9\nhandle @Badge of :Seat keyed by @Account\n"]
  resolvers: []
  storage: [Account, Personal, Seat, Badge]
  access: { Account: writable, Personal: writable, Seat: writable, Badge: writable }
  compensationWindowMicroseconds: "1000000"
  listeners: { Account: record, Personal: record, Seat: record, Badge: record }
stepActions:
  remove:
    - submitChangeRequest: { author: 2, transaction: 11, operations: [{ verb: remove, type: Account, entry: "@Account:1" }] }
      expectResult: true
  restore:
    - compensateChangeRequest: { author: 2, transaction: 11, type: Account }
      expectResult: true
  create:
    - submitChangeRequest: { author: 2, transaction: 12, operations: [{ verb: set, type: Account, entry: "@Account:5", field: name, value: "'five'" }] }
      expectResult: true
    - submitChangeRequest: { author: 2, transaction: 13, operations: [{ verb: set, type: Account, entry: "@Account:6", field: name, value: "'six'" }] }
      expectResult: true
    - submitChangeRequest: { author: 2, transaction: 14, operations: [{ verb: set, type: Personal, entry: "@Personal:5", field: mail, value: "'x'" }] }
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 12, type: Account }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 13, type: Account }
      expectResult: true
  part:
    - submitChangeRequest: { author: 2, transaction: 15, operations: [{ verb: remove, type: Personal, entry: "@Personal:5" }] }
      expectResult: true
    - submitChangeRequest: { author: 2, transaction: 16, operations: [{ verb: remove, type: Account, entry: "@Account:5" }] }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 15, type: Personal }
      expectResult: true
```

### Source code under test

```ges
module main
on Seed(a as @Account, p as @Personal, s as @Seat, t as @Seat, b as @Badge) {
  transaction {
    set p.mail to 'a'
    set s.label to 'left'
    set t.label to 'right'
    set b.label to 'gold'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], personals: @Personal[:keys], seats: @Seat[:keys], badges: @Badge[:keys])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| remove | Look | completion | |
| restore | Look | completion | |
| create | Look | completion | |
| undo | Look | completion | |
| part | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }, { name: s, value: { type: ":Handle", value: "@Seat:1/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:1/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:1" } }]
    local: []
    storeChanges:
      - {"type": "Personal", "created": ["@Personal:1"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:1/0", "@Seat:1/7"], "changed": [], "removed": []}
      - {"type": "Badge", "created": ["@Badge:1"], "changed": [], "removed": []}
      - {"type": "Account", "created": ["@Account:1"], "changed": [], "removed": []}
    changeAnswers: []
    compensations: []
  remove:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "personals", "value": {"type": ":List", "items": []}}, {"name": "seats", "value": {"type": ":List", "items": []}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
      - {"type": "Personal", "created": [], "changed": [], "removed": ["@Personal:1"]}
      - {"type": "Seat", "created": [], "changed": [], "removed": ["@Seat:1/0", "@Seat:1/7"]}
    changeAnswers:
      - {"id": 2, "author": 2, "transaction": 11, "status": "applied"}
    compensations: []
  restore:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}]}}, {"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:1"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:1/0"}, {"type": ":Handle", "value": "@Seat:1/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
    storeChanges:
      - {"type": "Account", "created": ["@Account:1"], "changed": [], "removed": []}
      - {"type": "Personal", "created": ["@Personal:1"], "changed": [], "removed": []}
      - {"type": "Seat", "created": ["@Seat:1/0", "@Seat:1/7"], "changed": [], "removed": []}
    changeAnswers: []
    compensations:
      - {"event": "answered", "author": 2, "transaction": 11}
  create:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}, {"type": ":Handle", "value": "@Account:5"}, {"type": ":Handle", "value": "@Account:6"}]}}, {"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:1"}, {"type": ":Handle", "value": "@Personal:5"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:1/0"}, {"type": ":Handle", "value": "@Seat:1/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
    storeChanges:
      - {"type": "Account", "created": ["@Account:5"], "changed": [], "removed": []}
      - {"type": "Account", "created": ["@Account:6"], "changed": [], "removed": []}
      - {"type": "Personal", "created": ["@Personal:5"], "changed": [], "removed": []}
    changeAnswers:
      - {"id": 4, "author": 2, "transaction": 12, "status": "applied"}
      - {"id": 5, "author": 2, "transaction": 13, "status": "applied"}
      - {"id": 6, "author": 2, "transaction": 14, "status": "applied"}
    compensations: []
  undo:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}, {"type": ":Handle", "value": "@Account:5"}]}}, {"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:1"}, {"type": ":Handle", "value": "@Personal:5"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:1/0"}, {"type": ":Handle", "value": "@Seat:1/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:6"]}
    changeAnswers: []
    compensations:
      - {"event": "answered", "author": 2, "transaction": 12, "reason": "conflict"}
      - {"event": "answered", "author": 2, "transaction": 13}
  part:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}]}}, {"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:1"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:1/0"}, {"type": ":Handle", "value": "@Seat:1/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
    storeChanges:
      - {"type": "Personal", "created": [], "changed": [], "removed": ["@Personal:5"]}
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:5"]}
    changeAnswers:
      - {"id": 9, "author": 2, "transaction": 15, "status": "applied"}
      - {"id": 10, "author": 2, "transaction": 16, "status": "applied"}
    compensations:
      - {"event": "answered", "author": 2, "transaction": 15, "reason": "conflict"}
```

---

## Test: A load never cascades

A load is rejected with `#missingRoot` when it leaves an attached entry without its root: a document of `@Account` that drops
root `1`, whose attached entries stay, and one of `@Personal` with an entry of a missing root. The result lists each such
entry, with its position when the document holds it. A document that replaces all types loads as it stands.

### Case description

```yaml
gesBlock: case
id: root-load
sources:
  - name: root-load.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Personal as { mail: :Text max 16 default '' }\nschema :Seat as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Personal of :Personal attached to @Account\nhandle @Seat of :Seat attached to @Account with part :Number integer between 0 and 9\nhandle @Badge of :Seat keyed by @Account\n"]
  resolvers: []
  storage: [Account, Personal, Seat, Badge]
  access: { Account: writable, Personal: writable, Seat: writable, Badge: writable }
stepActions:
  drop:
    - loadStores: { document: ":Store(@Account)\n2: [name: 'two']\n" }
      expectResult: false
  orphan:
    - loadStores: { document: ":Store(@Personal)\n1: [mail: 'x']\n7: [mail: 'y']\n" }
      expectResult: false
  whole:
    - loadStores: { document: ":Store(@Account, @Personal, @Seat)\n@Account {\n  2: [name: 'two']\n}\n@Personal {\n  2: [mail: 'b']\n}\n@Seat {}\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Seed(a as @Account, p as @Personal, s as @Seat, t as @Seat, b as @Badge) {
  transaction {
    set p.mail to 'a'
    set s.label to 'left'
    set t.label to 'right'
    set b.label to 'gold'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], personals: @Personal[:keys], seats: @Seat[:keys], badges: @Badge[:keys])
}
on Reason(t) { emit Out(status: t.status, reason: t.reason) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| drop | Reason | completion | |
| orphan | Reason | completion | |
| keep | Look | completion | |
| whole | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{ name: a, value: { type: ":Handle", value: "@Account:1" } }, { name: p, value: { type: ":Handle", value: "@Personal:1" } }, { name: s, value: { type: ":Handle", value: "@Seat:1/0" } }, { name: t, value: { type: ":Handle", value: "@Seat:1/7" } }, { name: b, value: { type: ":Handle", value: "@Badge:1" } }]
    local: []
  drop:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:2" } }]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}]}
    loadOrphans: [{ entry: "@Personal:1" }, { entry: "@Seat:1/0" }, { entry: "@Seat:1/7" }]
  orphan:
    input:
      args: [{ name: t, value: { type: ":Handle", value: "@Transaction:3" } }]
    local:
      - {"name": "Out", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}]}
    loadOrphans: [{ entry: "@Personal:7", line: 3, column: 1 }]
  keep:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}]}}, {"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:1"}]}}, {"name": "seats", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Seat:1/0"}, {"type": ":Handle", "value": "@Seat:1/7"}]}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
  whole:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:2"}]}}, {"name": "personals", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Personal:2"}]}}, {"name": "seats", "value": {"type": ":List", "items": []}}, {"name": "badges", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Badge:1"}]}}]}
```
