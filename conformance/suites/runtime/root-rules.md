---
formatVersion: 1
suiteId: runtime.root-rules
title: Keyed entries and their removed root
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, host, ownership, subscriptions, projections]
---

# Keyed entries and their removed root

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the `on remove` rule of [keyed handle types](../../../specs/Schemas.md#handles) in the host's own storage:
what happens to the entries of a root when a block, a change request, a compensation or a load removes it
([Entries and their root](../../../specs/HostRuntime.md#entries-and-their-root)).

---

## Test: Removing a root removes the entries declared to go with it

`on remove cascade` takes every entry of the removed root along in the same commit, parts included, and no entry of another
root; the log names no type. Each is a removal of its own type: its listener and its watch hear it. `@Audit` with
`on remove keep` keeps its entry, which can still be read. `remove` of the whole root type does the same for every root. The
host hears no inactive rule.

### Case description

```yaml
gesBlock: case
id: keyed-cascade
sources:
  - name: keyed-cascade.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Account, Inventory, Bag, Invoice, Audit]
  access: { Account: writable, Inventory: writable, Bag: writable, Invoice: writable, Audit: writable }
  listeners: { Account: record, Inventory: record, Bag: record, Invoice: record, Audit: record }
```

### Source code under test

```ges
module main
on Seed(a as @Account, i as @Inventory, b as @Bag, c as @Bag, u as @Audit) {
  transaction {
    set i.label to 'sword'
    set b.label to 'left'
    set c.label to 'right'
    set u.label to 'seen'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], inventories: @Inventory[:keys], bags: @Bag[:keys], invoices: @Invoice[:keys], audits: @Audit[:keys])
}
on Leave(a as @Account) {
  let t be transaction { remove a }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on Watch(i as @Inventory) { emit on removal of i Gone(i: i) }
on Gone(i) { emit Heard(i: i) }
on Read(u as @Audit) { emit Label(label: u.label) }
on Clear {
  let t be transaction { remove @Account }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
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
| audit | Read | completion | |
| clear | Clear | completion | |
| end | Look | completion | |

### Expectation

```yaml
gesBlock: expect
initialization:
  rootRules: []
steps:
  one:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:1/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local: []
  two:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:2"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:2"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:2/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:2/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:2"}}]
    local: []
  watch:
    input:
      args: [{"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}]
    local: []
    storeChanges: []
  leave:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}]
    local:
      - {"name": "Gone", "args": [{"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}]}
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
      - {"name": "Heard", "args": [{"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
      - {"type": "Bag", "created": [], "changed": [], "removed": ["@Bag:1/0", "@Bag:1/7"]}
      - {"type": "Inventory", "created": [], "changed": [], "removed": ["@Inventory:1"]}
  look:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:2"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:2"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:2/0"}, {"type": ":Handle", "value": "@Bag:2/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:2"}]}}]}
  audit:
    input:
      args: [{"name": "u", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local:
      - {"name": "Label", "args": [{"name": "label", "value": {"type": ":Text", "value": "seen"}}]}
  clear:
    input:
      args: []
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:2"]}
      - {"type": "Bag", "created": [], "changed": [], "removed": ["@Bag:2/0", "@Bag:2/7"]}
      - {"type": "Inventory", "created": [], "changed": [], "removed": ["@Inventory:2"]}
  end:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:2"}]}}]}
```

---

## Test: A root with a restricting entry stays

With an invoice under `on remove restrict` the commit that removes its root is refused as a whole, so the cascade removes
nothing either, and the log names the type. One invoice left is enough. Removing every invoice together with the account
works in either order, and so does removing the account and creating it again. After that the root goes with its
inventory.

### Case description

```yaml
gesBlock: case
id: keyed-restrict
sources:
  - name: keyed-restrict.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Account, Inventory, Bag, Invoice, Audit]
  access: { Account: writable, Inventory: writable, Bag: writable, Invoice: writable, Audit: writable }
  listeners: { Account: record, Inventory: record, Bag: record, Invoice: record, Audit: record }
```

### Source code under test

```ges
module main
on Seed(a as @Account, i as @Inventory, b as @Bag, c as @Bag, u as @Audit) {
  transaction {
    set i.label to 'sword'
    set b.label to 'left'
    set c.label to 'right'
    set u.label to 'seen'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], inventories: @Inventory[:keys], bags: @Bag[:keys], invoices: @Invoice[:keys], audits: @Audit[:keys])
}
on Leave(a as @Account) {
  let t be transaction { remove a }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on Bill(v as @Invoice, w as @Invoice) { transaction { set v.label to 'first'; set w.label to 'second' } }
on Partly(a as @Account, v as @Invoice) {
  let t be transaction { remove v; remove a }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on Every {
  let t be transaction { remove @Account }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on Again(a as @Account) {
  let t be transaction { remove a; set a.name to 'new' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on Paid(a as @Account) {
  let t be transaction { remove a; remove @Invoice(a) }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| two | Seed | completion | |
| bill | Bill | completion | |
| leave | Leave | completion | |
| partly | Partly | completion | |
| every | Every | completion | |
| again | Again | completion | |
| look | Look | completion | |
| free | Leave | completion | |
| paid | Paid | completion | |
| end | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:1/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local: []
  two:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:2"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:2"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:2/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:2/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:2"}}]
    local: []
  bill:
    input:
      args: [{"name": "v", "value": {"type": ":Handle", "value": "@Invoice:1/0"}}, {"name": "w", "value": {"type": ":Handle", "value": "@Invoice:1/3"}}]
    local: []
  leave:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Invoice"}}]}
    storeChanges: []
  partly:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "v", "value": {"type": ":Handle", "value": "@Invoice:1/0"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Invoice"}}]}
    storeChanges: []
  every:
    input:
      args: []
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Invoice"}}]}
    storeChanges: []
  again:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": ["@Account:1"], "removed": []}
  look:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}, {"type": ":Handle", "value": "@Account:2"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:1"}, {"type": ":Handle", "value": "@Inventory:2"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:1/0"}, {"type": ":Handle", "value": "@Bag:1/7"}, {"type": ":Handle", "value": "@Bag:2/0"}, {"type": ":Handle", "value": "@Bag:2/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Invoice:1/0"}, {"type": ":Handle", "value": "@Invoice:1/3"}]}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:2"}]}}]}
  free:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:2"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
  paid:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
      - {"type": "Invoice", "created": [], "changed": [], "removed": ["@Invoice:1/0", "@Invoice:1/3"]}
      - {"type": "Bag", "created": [], "changed": [], "removed": ["@Bag:1/0", "@Bag:1/7"]}
      - {"type": "Inventory", "created": [], "changed": [], "removed": ["@Inventory:1"]}
  end:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:2"}]}}]}
```

---

## Test: An entry with a removal rule needs its root

Writing an entry without its root is refused under `cascade` and `restrict`, whether the root never existed or the same
commit removes it; `keep` refuses neither. Of several entries without a root the log names the type of the first one in
handle order.

### Case description

```yaml
gesBlock: case
id: keyed-root-needed
sources:
  - name: keyed-root-needed.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Account, Inventory, Bag, Invoice, Audit]
  access: { Account: writable, Inventory: writable, Bag: writable, Invoice: writable, Audit: writable }
```

### Source code under test

```ges
module main
on Seed(a as @Account, i as @Inventory, b as @Bag, c as @Bag, u as @Audit) {
  transaction {
    set i.label to 'sword'
    set b.label to 'left'
    set c.label to 'right'
    set u.label to 'seen'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], inventories: @Inventory[:keys], bags: @Bag[:keys], invoices: @Invoice[:keys], audits: @Audit[:keys])
}
on PutInventory(h as @Inventory) {
  let t be transaction { set h.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on BothInventory(a as @Account, h as @Inventory) {
  let t be transaction { remove a; set h.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on PutBag(h as @Bag) {
  let t be transaction { set h.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on BothBag(a as @Account, h as @Bag) {
  let t be transaction { remove a; set h.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on PutInvoice(h as @Invoice) {
  let t be transaction { set h.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on BothInvoice(a as @Account, h as @Invoice) {
  let t be transaction { remove a; set h.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on PutAudit(h as @Audit) {
  let t be transaction { set h.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on BothAudit(a as @Account, h as @Audit) {
  let t be transaction { remove a; set h.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on First(a as @Account, v as @Invoice, b as @Bag) {
  let t be transaction { remove a; set v.label to 'x'; set b.label to 'x' }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| inventory | PutInventory | completion | |
| invoice | PutInvoice | completion | |
| audit | PutAudit | completion | |
| both-bag | BothBag | completion | |
| both-invoice | BothInvoice | completion | |
| first | First | completion | |
| look | Look | completion | |
| both-audit | BothAudit | completion | |
| end | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:1/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local: []
  inventory:
    input:
      args: [{"name": "h", "value": {"type": ":Handle", "value": "@Inventory:9"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Inventory"}}]}
  invoice:
    input:
      args: [{"name": "h", "value": {"type": ":Handle", "value": "@Invoice:9/1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Invoice"}}]}
  audit:
    input:
      args: [{"name": "h", "value": {"type": ":Handle", "value": "@Audit:9"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
  both-bag:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "h", "value": {"type": ":Handle", "value": "@Bag:1/0"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Bag"}}]}
  both-invoice:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "h", "value": {"type": ":Handle", "value": "@Invoice:1/1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Invoice"}}]}
  first:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "v", "value": {"type": ":Handle", "value": "@Invoice:1/1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/7"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Bag"}}]}
  look:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:1"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:1/0"}, {"type": ":Handle", "value": "@Bag:1/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:9"}]}}]}
  both-audit:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "h", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
  end:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:9"}]}}]}
```

---

## Test: A change request hears of a restricted root

The issue of a refused request lies on the operation that removed the root, also `remove` of the whole type, or that wrote
the entry without its root. The answer names no type, which the client may not see; the owner's log does. The refusal
leaves the idempotency key free: the same request is applied once the invoice is gone. The validator of `@Bag`, which
leaves every request undecided, hears only the operations of the request and so nothing of the removed bags.

### Case description

```yaml
gesBlock: case
id: keyed-request
sources:
  - name: keyed-request.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Account, Inventory, Bag, Invoice, Audit]
  access: { Account: writable, Inventory: writable, Bag: writable, Invoice: writable, Audit: writable }
  listeners: { Account: record, Inventory: record, Bag: record, Invoice: record, Audit: record }
  validators: { Bag: undecided }
stepActions:
  remove:
    - submitChangeRequest: { author: 2, transaction: 11, key: "'k'", operations: [{ verb: set, type: Audit, entry: "@Audit:1", field: label, value: "'bye'" }, { verb: remove, type: Account, entry: "@Account:1" }] }
      expectResult: true
  every:
    - submitChangeRequest: { author: 2, transaction: 12, operations: [{ verb: removeAll, type: Account }] }
      expectResult: true
  orphan:
    - submitChangeRequest: { author: 2, transaction: 13, operations: [{ verb: set, type: Audit, entry: "@Audit:7", field: label, value: "'x'" }, { verb: set, type: Inventory, entry: "@Inventory:7", field: label, value: "'x'" }] }
      expectResult: true
  retry:
    - submitChangeRequest: { author: 2, transaction: 14, operations: [{ verb: removeAll, type: Invoice, entry: "@Account:1" }] }
      expectResult: true
    - submitChangeRequest: { author: 2, transaction: 15, key: "'k'", operations: [{ verb: set, type: Audit, entry: "@Audit:1", field: label, value: "'bye'" }, { verb: remove, type: Account, entry: "@Account:1" }] }
      expectResult: true
```

### Source code under test

```ges
module main
on Seed(a as @Account, i as @Inventory, b as @Bag, c as @Bag, u as @Audit) {
  transaction {
    set i.label to 'sword'
    set b.label to 'left'
    set c.label to 'right'
    set u.label to 'seen'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], inventories: @Inventory[:keys], bags: @Bag[:keys], invoices: @Invoice[:keys], audits: @Audit[:keys])
}
on Bill(v as @Invoice, w as @Invoice) { transaction { set v.label to 'first'; set w.label to 'second' } }
on Reason(t) { emit Done(status: t.status, reason: t.reason, orphan: t.orphanType) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| bill | Bill | completion | |
| remove | Reason | completion | |
| every | Reason | completion | |
| orphan | Reason | completion | |
| retry | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:1/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local: []
    changeAnswers: []
  bill:
    input:
      args: [{"name": "v", "value": {"type": ":Handle", "value": "@Invoice:1/0"}}, {"name": "w", "value": {"type": ":Handle", "value": "@Invoice:1/3"}}]
    local: []
    changeAnswers: []
  remove:
    input:
      args: [{"name": "t", "value": {"type": ":Handle", "value": "@Transaction:3"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Invoice"}}]}
    storeChanges: []
    changeAnswers:
      - {"id": 3, "author": 2, "transaction": 11, "status": "rejected", "reason": "missingRoot", "issues": [{"operation": 1, "detail": "missingRoot"}]}
  every:
    input:
      args: [{"name": "t", "value": {"type": ":Handle", "value": "@Transaction:4"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Invoice"}}]}
    changeAnswers:
      - {"id": 4, "author": 2, "transaction": 12, "status": "rejected", "reason": "missingRoot", "issues": [{"operation": 0, "detail": "missingRoot"}]}
  orphan:
    input:
      args: [{"name": "t", "value": {"type": ":Handle", "value": "@Transaction:5"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Inventory"}}]}
    changeAnswers:
      - {"id": 5, "author": 2, "transaction": 13, "status": "rejected", "reason": "missingRoot", "issues": [{"operation": 1, "detail": "missingRoot"}]}
  retry:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}]}}]}
    changeAnswers:
      - {"id": 6, "author": 2, "transaction": 14, "status": "applied"}
      - {"id": 7, "author": 2, "transaction": 15, "status": "applied"}
    storeChanges:
      - {"type": "Invoice", "created": [], "changed": [], "removed": ["@Invoice:1/0", "@Invoice:1/3"]}
      - {"type": "Audit", "created": [], "changed": ["@Audit:1"], "removed": []}
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
      - {"type": "Bag", "created": [], "changed": [], "removed": ["@Bag:1/0", "@Bag:1/7"]}
      - {"type": "Inventory", "created": [], "changed": [], "removed": ["@Inventory:1"]}
```

---

## Test: A compensation restores the entries of a removed root

Undoing the removal of a root within the window restores the entries the cascade removed; after the window it answers
`#expired`. Undoing the creation of root `5` answers `#conflict` while its invoice exists, and applies to root `6`, whose
entry is kept.

### Case description

```yaml
gesBlock: case
id: keyed-compensation
sources:
  - name: keyed-compensation.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Account, Inventory, Bag, Invoice, Audit]
  access: { Account: writable, Inventory: writable, Bag: writable, Invoice: writable, Audit: writable }
  listeners: { Account: record, Inventory: record, Bag: record, Invoice: record, Audit: record }
  compensationWindowMicroseconds: "1000000"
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
    - submitChangeRequest: { author: 2, transaction: 14, operations: [{ verb: set, type: Invoice, entry: "@Invoice:5/0", field: label, value: "'x'" }] }
      expectResult: true
    - submitChangeRequest: { author: 2, transaction: 15, operations: [{ verb: set, type: Audit, entry: "@Audit:6", field: label, value: "'x'" }] }
      expectResult: true
  undo:
    - compensateChangeRequest: { author: 2, transaction: 12, type: Account }
      expectResult: true
    - compensateChangeRequest: { author: 2, transaction: 13, type: Account }
      expectResult: true
  gone:
    - submitChangeRequest: { author: 2, transaction: 16, operations: [{ verb: remove, type: Account, entry: "@Account:1" }] }
      expectResult: true
  late:
    - advanceMicroseconds: "1000001"
    - compensateChangeRequest: { author: 2, transaction: 16, type: Account }
      expectResult: true
```

### Source code under test

```ges
module main
on Seed(a as @Account, i as @Inventory, b as @Bag, c as @Bag, u as @Audit) {
  transaction {
    set i.label to 'sword'
    set b.label to 'left'
    set c.label to 'right'
    set u.label to 'seen'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], inventories: @Inventory[:keys], bags: @Bag[:keys], invoices: @Invoice[:keys], audits: @Audit[:keys])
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
| gone | Look | completion | |
| late | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:1/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local: []
  remove:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}]}}]}
  restore:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:1"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:1/0"}, {"type": ":Handle", "value": "@Bag:1/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}]}}]}
    compensations:
      - {"event": "answered", "author": 2, "transaction": 11}
    storeChanges:
      - {"type": "Account", "created": ["@Account:1"], "changed": [], "removed": []}
      - {"type": "Bag", "created": ["@Bag:1/0", "@Bag:1/7"], "changed": [], "removed": []}
      - {"type": "Inventory", "created": ["@Inventory:1"], "changed": [], "removed": []}
  create:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}, {"type": ":Handle", "value": "@Account:5"}, {"type": ":Handle", "value": "@Account:6"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:1"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:1/0"}, {"type": ":Handle", "value": "@Bag:1/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Invoice:5/0"}]}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:6"}]}}]}
  undo:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}, {"type": ":Handle", "value": "@Account:5"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:1"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:1/0"}, {"type": ":Handle", "value": "@Bag:1/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Invoice:5/0"}]}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:6"}]}}]}
    compensations:
      - {"event": "answered", "author": 2, "transaction": 12, "reason": "conflict"}
      - {"event": "answered", "author": 2, "transaction": 13}
  gone:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:5"}]}}, {"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Invoice:5/0"}]}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:6"}]}}]}
  late:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:5"}]}}, {"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Invoice:5/0"}]}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}, {"type": ":Handle", "value": "@Audit:6"}]}}]}
    compensations:
      - {"event": "answered", "author": 2, "transaction": 16, "reason": "expired"}
```

---

## Test: A load lists every entry without its root

A load never cascades. One that would leave entries with a removal rule without their root is refused and lists all of them in
handle order, with the position of those the document holds; entries under `keep` do not count. The log names the type of the
first one. A document that replaces every type concerned loads as it stands, also one that empties the root type.

### Case description

```yaml
gesBlock: case
id: keyed-load
sources:
  - name: keyed-load.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Account, Inventory, Bag, Invoice, Audit]
  access: { Account: writable, Inventory: writable, Bag: writable, Invoice: writable, Audit: writable }
  listeners: { Account: record, Inventory: record, Bag: record, Invoice: record, Audit: record }
stepActions:
  drop:
    - loadStores: { document: ":Store(@Account)\n2: [name: 'two']\n" }
      expectResult: false
  empty:
    - loadStores: { document: ":Store(@Account)\n" }
      expectResult: false
  several:
    - loadStores: { document: ":Store(@Account, @Inventory, @Invoice)\n@Account {\n  2: [name: 'two']\n}\n@Inventory {\n  2: [label: 'a']\n  3: [label: 'b']\n  4: [label: 'c']\n}\n@Invoice {\n  8/2: [label: 'd']\n}\n" }
      expectResult: false
  audit:
    - loadStores: { document: ":Store(@Audit)\n7: [label: 'x']\n" }
      expectResult: true
  whole:
    - loadStores: { document: ":Store(@Account, @Inventory, @Bag, @Invoice)\n@Account {\n  2: [name: 'two']\n}\n@Inventory {\n  2: [label: 'a']\n}\n@Bag {}\n@Invoice {\n  2/1: [label: 'd']\n}\n" }
      expectResult: true
  none:
    - loadStores: { document: ":Store(@Account, @Inventory, @Bag, @Invoice)\n@Account {}\n@Inventory {}\n@Bag {}\n@Invoice {}\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Seed(a as @Account, i as @Inventory, b as @Bag, c as @Bag, u as @Audit) {
  transaction {
    set i.label to 'sword'
    set b.label to 'left'
    set c.label to 'right'
    set u.label to 'seen'
    set a.name to 'one'
  }
}
on Look {
  emit Out(accounts: @Account[:keys], inventories: @Inventory[:keys], bags: @Bag[:keys], invoices: @Invoice[:keys], audits: @Audit[:keys])
}
on Reason(t) { emit Done(status: t.status, reason: t.reason, orphan: t.orphanType) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| drop | Reason | completion | |
| empty | Reason | completion | |
| several | Reason | completion | |
| keep | Look | completion | |
| audit | Look | completion | |
| whole | Look | completion | |
| none | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  one:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:1/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local: []
  drop:
    input:
      args: [{"name": "t", "value": {"type": ":Handle", "value": "@Transaction:2"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Bag"}}]}
    storeChanges: []
    loadOrphans:
      - {"entry": "@Bag:1/0"}
      - {"entry": "@Bag:1/7"}
      - {"entry": "@Inventory:1"}
  empty:
    input:
      args: [{"name": "t", "value": {"type": ":Handle", "value": "@Transaction:3"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Bag"}}]}
    loadOrphans:
      - {"entry": "@Bag:1/0"}
      - {"entry": "@Bag:1/7"}
      - {"entry": "@Inventory:1"}
  several:
    input:
      args: [{"name": "t", "value": {"type": ":Handle", "value": "@Transaction:4"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "missingRoot"}}, {"name": "orphan", "value": {"type": ":Text", "value": "Bag"}}]}
    loadOrphans:
      - {"entry": "@Bag:1/0"}
      - {"entry": "@Bag:1/7"}
      - {"entry": "@Inventory:3", "line": 7, "column": 3}
      - {"entry": "@Inventory:4", "line": 8, "column": 3}
      - {"entry": "@Invoice:8/2", "line": 11, "column": 3}
  keep:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:1"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:1/0"}, {"type": ":Handle", "value": "@Bag:1/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}]}}]}
    loadOrphans: []
  audit:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:1"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:1"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:1/0"}, {"type": ":Handle", "value": "@Bag:1/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:7"}]}}]}
    loadOrphans: []
  whole:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Account:2"}]}}, {"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:2"}]}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Invoice:2/1"}]}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:7"}]}}]}
    loadOrphans: []
  none:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "accounts", "value": {"type": ":List", "items": []}}, {"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:7"}]}}]}
    loadOrphans: []
```

---

## Test: A verb alone names the keyed type

The program names `@Invoice` and `@Bag` only in `remove`, for the parts of one root and for the whole type.

### Case description

```yaml
gesBlock: case
id: keyed-verb-names-type
sources:
  - name: keyed-verb-names-type.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Account, Inventory, Bag, Invoice, Audit]
  access: { Account: writable, Inventory: writable, Bag: writable, Invoice: writable, Audit: writable }
  listeners: { Account: record, Inventory: record, Bag: record, Invoice: record, Audit: record }
stepActions:
  settle:
    - loadStores: { document: ":Store(@Account, @Bag, @Invoice)\n@Account {\n  1: [name: 'one']\n  2: [name: 'two']\n}\n@Bag {\n  2/0: [label: 'a']\n}\n@Invoice {\n  1/0: [label: 'b']\n  2/0: [label: 'a']\n}\n" }
      expectResult: true
```

### Source code under test

```ges
module main
on Settle(a as @Account) {
  let t be transaction { remove @Invoice(a); remove @Bag; remove a }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| settle | Settle | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  settle:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Account", "created": ["@Account:1", "@Account:2"], "changed": [], "removed": []}
      - {"type": "Bag", "created": ["@Bag:2/0"], "changed": [], "removed": []}
      - {"type": "Invoice", "created": ["@Invoice:1/0", "@Invoice:2/0"], "changed": [], "removed": []}
      - {"type": "Invoice", "created": [], "changed": [], "removed": ["@Invoice:1/0"]}
      - {"type": "Bag", "created": [], "changed": [], "removed": ["@Bag:2/0"]}
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
```

---

## Test: A removal rule needs both types in the storage

A native source keeps `@Account`. The rules act as `keep`: entries are created without a root, and a removed root leaves them.
The observer hears each rule without effect when the host starts, in type order, and `@Audit` without one does not count. A
reset host tells it again at its start.

### Case description

```yaml
gesBlock: case
id: keyed-root-elsewhere
sources:
  - name: keyed-root-elsewhere.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Inventory, Bag, Invoice, Audit]
  access: { Account: writable, Inventory: writable, Bag: writable, Invoice: writable, Audit: writable }
  sources: [Account]
  answers:
    - { handle: "@Account:1", record: ":Record('Account', [name: 'one'])" }
  listeners: { Account: record, Inventory: record, Bag: record, Invoice: record, Audit: record }
stepActions:
  restart:
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
```

### Source code under test

```ges
module main
on Seed(a as @Account, i as @Inventory, b as @Bag, c as @Bag, u as @Audit) {
  transaction {
    set i.label to 'sword'
    set b.label to 'left'
    set c.label to 'right'
    set u.label to 'seen'
  }
}
on Keys {
  emit Out(inventories: @Inventory[:keys], bags: @Bag[:keys], invoices: @Invoice[:keys], audits: @Audit[:keys])
}
on Leave(a as @Account) {
  let t be transaction { remove a }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
on Bill(v as @Invoice, w as @Invoice) { transaction { set v.label to 'first'; set w.label to 'second' } }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Seed | completion | |
| bill | Bill | completion | |
| leave | Leave | completion | |
| look | Keys | completion | |
| restart | Keys | completion | |

### Expectation

```yaml
gesBlock: expect
initialization:
  rootRules: [{"type": "Bag", "root": "Account"}, {"type": "Inventory", "root": "Account"}, {"type": "Invoice", "root": "Account"}]
steps:
  one:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "i", "value": {"type": ":Handle", "value": "@Inventory:1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/0"}}, {"name": "c", "value": {"type": ":Handle", "value": "@Bag:1/7"}}, {"name": "u", "value": {"type": ":Handle", "value": "@Audit:1"}}]
    local: []
    rootRules: []
  bill:
    input:
      args: [{"name": "v", "value": {"type": ":Handle", "value": "@Invoice:1/0"}}, {"name": "w", "value": {"type": ":Handle", "value": "@Invoice:8/3"}}]
    local: []
  leave:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
  look:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "inventories", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Inventory:1"}]}}, {"name": "bags", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Bag:1/0"}, {"type": ":Handle", "value": "@Bag:1/7"}]}}, {"name": "invoices", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Invoice:1/0"}, {"type": ":Handle", "value": "@Invoice:8/3"}]}}, {"name": "audits", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Audit:1"}]}}]}
  restart:
    input:
      args: []
    local:
      - {"name": "Out", "args": [{"name": "inventories", "value": {"type": ":List", "items": []}}, {"name": "bags", "value": {"type": ":List", "items": []}}, {"name": "invoices", "value": {"type": ":List", "items": []}}, {"name": "audits", "value": {"type": ":List", "items": []}}]}
    rootRules:
      - {"type": "Bag", "root": "Account"}
      - {"type": "Inventory", "root": "Account"}
      - {"type": "Invoice", "root": "Account"}
```

---

## Test: The owner of a root hears of entries stored elsewhere

This host stores `@Account` and `@Bag`. Another host owns `@Inventory` and `@Invoice`, which this one reaches through a route, so
only the rule of `@Bag` acts here.

### Case description

```yaml
gesBlock: case
id: keyed-entries-elsewhere
sources:
  - name: keyed-entries-elsewhere.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  storage: [Account, Bag]
  access: { Account: writable, Bag: writable }
  routes: { Inventory: owner, Invoice: owner }
  caches: [Inventory, Invoice]
  listeners: { Account: record, Bag: record }
```

### Source code under test

```ges
module main
on Put(a as @Account, b as @Bag) { transaction { set a.name to 'one'; set b.label to 'left' } }
on Leave(a as @Account) {
  let t be transaction { remove a }
  emit Done(status: t.status, reason: t.reason, orphan: t.orphanType)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Put | completion | |
| leave | Leave | completion | |

### Expectation

```yaml
gesBlock: expect
initialization:
  rootRules: [{"type": "Inventory", "root": "Account"}, {"type": "Invoice", "root": "Account"}]
steps:
  one:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}, {"name": "b", "value": {"type": ":Handle", "value": "@Bag:1/0"}}]
    local: []
  leave:
    input:
      args: [{"name": "a", "value": {"type": ":Handle", "value": "@Account:1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "orphan", "value": {"type": ":Nothing"}}]}
    storeChanges:
      - {"type": "Account", "created": [], "changed": [], "removed": ["@Account:1"]}
      - {"type": "Bag", "created": [], "changed": [], "removed": ["@Bag:1/0"]}
```

---

## Test: A host that only caches both types hears no rule

Another host owns every type. Its rules are no concern of this one.

### Case description

```yaml
gesBlock: case
id: keyed-rules-cached
sources:
  - name: keyed-rules-cached.ges
    program: main
handles:
  schemas: ["schema :Account as { name: :Text max 16 default '' }\nschema :Item as { label: :Text max 16 default '' }\nhandle @Account of :Account with id :Number integer between 0 and 999\nhandle @Inventory of :Item keyed by @Account versioned by revision on remove cascade\nhandle @Bag of :Item keyed by @Account with part :Number integer between 0 and 9 on remove cascade\nhandle @Invoice of :Item keyed by @Account with part :Number integer between 0 and 9 on remove restrict\nhandle @Audit of :Item keyed by @Account on remove keep\n"]
  resolvers: []
  routes: { Account: owner, Inventory: owner, Bag: owner, Invoice: owner, Audit: owner }
  caches: [Account, Inventory, Bag, Invoice, Audit]
```

### Source code under test

```ges
module main
on Look { emit Seen }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| one | Look | completion | |

### Expectation

```yaml
gesBlock: expect
initialization:
  rootRules: []
steps:
  one:
    input:
      args: []
    local:
      - {"name": "Seen", "args": []}
    rootRules: []
```
