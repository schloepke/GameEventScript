---
formatVersion: 1
suiteId: runtime.host-leases
title: Leases in a host
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, ownership, change-requests, handles]
---

# Leases in a host

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify a host that owns a leased type and [has its leases](../../../specs/HostRuntime.md#leases-in-a-host): scripts
read and watch them as a read-only store, the host checks them once more when it decides a change request and before it
compensates one, the owner's own writes pass, and an entry that goes takes its lease with it.

---

## Test: a script reads the leases

The lease type is an ordinary store to a script: a handle of it reads the holder's record, a store read lists the leased entries, and the lease of an entry is the one with that root. An entry nobody leases has no entry there.

### Case description

```yaml
gesBlock: case
id: host-reads-leases
sources:
  - name: host-reads-leases.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}, {"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  free:
    - {"lease": {"open": true}}
  held:
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:2"}]}}}
  released:
    - {"lease": {"release": "@Doc:1"}}
```

### Source code under test

```ges
module main
on Look(lease as @DocLease, doc as @Doc) {
  let held be @DocLease[:keys][:first entry where entry.@root = doc]
  emit Seen(who: lease.who, missing: lease.@missing, count: @DocLease[:count], held: held.who)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| free | Look | completion | |
| held | Look | completion | |
| released | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  free:
    input:
      args: [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}, {"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "who", "value": {"type": ":Nothing"}}, {"name": "missing", "value": {"type": ":Boolean", "value": true}}, {"name": "count", "value": {"type": ":Number.int64", "value": "0"}}, {"name": "held", "value": {"type": ":Nothing"}}]}
    leases:
      - "session 1"
  held:
    input:
      args: [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}, {"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "who", "value": {"type": ":Text", "value": "ada"}}, {"name": "missing", "value": {"type": ":Boolean", "value": false}}, {"name": "count", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "held", "value": {"type": ":Text", "value": "ada"}}]}
    leases:
      - "asked @Doc:1 session 1 party 1 idle 10000000"
      - "created @DocLease:1"
      - "accepted"
      - "asked @Doc:2 session 1 party 1 idle 10000000"
      - "created @DocLease:2"
      - "accepted"
  released:
    input:
      args: [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}, {"name": "doc", "value": {"type": ":Handle", "value": "@Doc:2"}}]
    local:
      - {"name": "Seen", "args": [{"name": "who", "value": {"type": ":Nothing"}}, {"name": "missing", "value": {"type": ":Boolean", "value": true}}, {"name": "count", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "held", "value": {"type": ":Text", "value": "ada"}}]}
    leases:
      - "removed @DocLease:1"
      - "released 1"
```

---

## Test: deferred sends watch leases

Each change of the leases is one batch between messages, so a takeover fires a removal and then a creation, also when both records are equal.

### Case description

```yaml
gesBlock: case
id: host-watches-leases
sources:
  - name: host-watches-leases.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}, {"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  watch:
    - {"lease": {"open": true}}
    - {"lease": {"open": true}}
  acquire:
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
  takeover:
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}], "overwrite": true}}}
  close:
    - {"lease": {"close": 2}}
```

### Source code under test

```ges
module main
on Watch {
  emit on every removal of @DocLease as lease named 'free' Freed(lease: lease)
  emit on every creation of @DocLease as lease named 'taken' Taken(lease: lease)
}
on Freed(lease) { emit Out(text: 'freed', id: lease.@root.@id, who: lease.who) }
on Taken(lease) { emit Out(text: 'taken', id: lease.@root.@id, who: lease.who) }
on Idle { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| watch | Watch | completion | |
| acquire | Idle | completion | |
| takeover | Idle | completion | |
| close | Idle | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  watch:
    local: []
  acquire:
    local:
      - {"name": "Taken", "args": [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}]}
      - {"name": "Out", "args": [{"name": "text", "value": {"type": ":Text", "value": "taken"}}, {"name": "id", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "who", "value": {"type": ":Text", "value": "ada"}}]}
  takeover:
    local:
      - {"name": "Freed", "args": [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}]}
      - {"name": "Taken", "args": [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}]}
      - {"name": "Out", "args": [{"name": "text", "value": {"type": ":Text", "value": "freed"}}, {"name": "id", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "who", "value": {"type": ":Text", "value": "ada"}}]}
      - {"name": "Out", "args": [{"name": "text", "value": {"type": ":Text", "value": "taken"}}, {"name": "id", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "who", "value": {"type": ":Text", "value": "ada"}}]}
    leases:
      - "asked @Doc:1 session 2 party 2 idle 10000000 overwrite held by 1"
      - "removed @DocLease:1"
      - "created @DocLease:1"
      - "accepted"
  close:
    local:
      - {"name": "Freed", "args": [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}]}
      - {"name": "Out", "args": [{"name": "text", "value": {"type": ":Text", "value": "freed"}}, {"name": "id", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "who", "value": {"type": ":Nothing"}}]}
```

---

## Test: the host ends due leases before a message

No step calls the leases: the frame ends what is due before it dispatches, so the handler reads the lease as gone and the send that watches it fires. A lease does not keep the host from being idle.

### Case description

```yaml
gesBlock: case
id: host-ends-due-leases
sources:
  - name: host-ends-due-leases.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  start:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
  before:
    - {"advanceMicroseconds": "9000000"}
  after:
    - {"advanceMicroseconds": "1000000"}
```

### Source code under test

```ges
module main
on Start(lease as @DocLease) {
  emit on removal of lease Freed()
  emit Seen(who: lease.who)
}
on Look(lease as @DocLease) { emit Seen(who: lease.who) }
on Freed { emit Out() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| start | Start | completion | |
| before | Look | completion | |
| after | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  start:
    input:
      args: [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "who", "value": {"type": ":Text", "value": "ada"}}]}
  before:
    input:
      args: [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "who", "value": {"type": ":Text", "value": "ada"}}]}
    leases: []
  after:
    input:
      args: [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}]
    local:
      - {"name": "Freed"}
      - {"name": "Seen", "args": [{"name": "who", "value": {"type": ":Nothing"}}]}
      - {"name": "Out"}
    leases:
      - "removed @DocLease:1"
```

---

## Test: a paused handler meets the leases of its next frame

The lease ends while the handler pauses. What the handler read before stays for it, as with every native source, and a lease it reads for the first time afterwards is gone. The watching send fires once the handler is done.

### Case description

```yaml
gesBlock: case
id: host-frame-sees-one-state
sources:
  - name: host-frame-sees-one-state.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}, {"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  pause:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:2"}]}}}
  resume:
    - {"advanceMicroseconds": "10000000"}
```

### Source code under test

```ges
module main
on Work(first as @DocLease, second as @DocLease) {
  emit on removal of first Freed()
  let before be first.who
  let total be (from 1 to 200)[:sum n => n]
  emit Seen(before: before, again: first.who, second: second.who, total: total)
}
on Freed { emit Out() }
on Idle { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| pause | Work | frame | 20 |
| resume | Idle | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  pause:
    input:
      args: [{"name": "first", "value": {"type": ":Handle", "value": "@DocLease:1"}}, {"name": "second", "value": {"type": ":Handle", "value": "@DocLease:2"}}]
    local: []
    paused: true
    leases:
      - "session 1"
      - "asked @Doc:1 session 1 party 1 idle 10000000"
      - "created @DocLease:1"
      - "accepted"
      - "asked @Doc:2 session 1 party 1 idle 10000000"
      - "created @DocLease:2"
      - "accepted"
  resume:
    local:
      - {"name": "Seen", "args": [{"name": "before", "value": {"type": ":Text", "value": "ada"}}, {"name": "again", "value": {"type": ":Text", "value": "ada"}}, {"name": "second", "value": {"type": ":Nothing"}}, {"name": "total", "value": {"type": ":Number.int64", "value": "20100"}}]}
      - {"name": "Freed"}
      - {"name": "Out"}
    leases:
      - "removed @DocLease:1 @DocLease:2"
```

---

## Test: a change request meets the lease of another session

The host decides after the route and before the type's validator, which rejects everything here: the holder, and a request for an entry nobody leases, get as far as the validator, every other session and a request without one are `#leased` with an issue per operation.

### Case description

```yaml
gesBlock: case
id: host-checks-leases
sources:
  - name: host-checks-leases.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
  validators: {"Doc": {"reject": "noRight"}}
stepActions:
  requests:
    - {"lease": {"open": true}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"submitChangeRequest": {"author": 2, "transaction": 1, "operations": [{"verb": "add", "type": "Doc", "entry": "@Doc:1", "field": "hits", "value": "1"}], "session": 1}}
    - {"submitChangeRequest": {"author": 2, "transaction": 2, "operations": [{"verb": "add", "type": "Doc", "entry": "@Doc:2", "field": "hits", "value": "1"}], "session": 2}}
    - {"submitChangeRequest": {"author": 2, "transaction": 3, "operations": [{"verb": "add", "type": "Doc", "entry": "@Doc:2", "field": "hits", "value": "1"}, {"verb": "add", "type": "Doc", "entry": "@Doc:1", "field": "hits", "value": "1"}, {"verb": "set", "type": "Page", "entry": "@Page:1/2", "field": "text", "value": "'x'"}, {"verb": "set", "type": "Note", "entry": "@Note:1", "field": "text", "value": "'x'"}], "session": 2}}
    - {"submitChangeRequest": {"author": 2, "transaction": 4, "operations": [{"verb": "remove", "type": "Doc", "entry": "@Doc:1"}]}}
    - {"submitChangeRequest": {"author": 2, "transaction": 5, "operations": [{"verb": "removeAll", "type": "Doc"}], "session": 2}}
    - {"submitChangeRequest": {"author": 2, "transaction": 6, "operations": [{"verb": "removeAll", "type": "Doc"}], "session": 1}}
```

### Source code under test

```ges
module main
on Look(doc as @Doc) { emit Seen(name: doc.name, hits: doc.hits) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| requests | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  requests:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Nothing"}}, {"name": "hits", "value": {"type": ":Nothing"}}]}
    changeAnswers:
      - {"id": 1, "author": 2, "transaction": 1, "status": "rejected", "reason": "noRight"}
      - {"id": 2, "author": 2, "transaction": 2, "status": "rejected", "reason": "noRight"}
      - {"id": 3, "author": 2, "transaction": 3, "status": "rejected", "reason": "leased", "issues": [{"operation": 1, "detail": "leased"}, {"operation": 2, "detail": "leased"}]}
      - {"id": 4, "author": 2, "transaction": 4, "status": "rejected", "reason": "leased", "issues": [{"operation": 0, "detail": "leased"}]}
      - {"id": 5, "author": 2, "transaction": 5, "status": "rejected", "reason": "leased", "issues": [{"operation": 0, "detail": "leased"}]}
      - {"id": 6, "author": 2, "transaction": 6, "status": "rejected", "reason": "noRight"}
```

---

## Test: the lease counts when the host decides

A request waits in the queue: one submitted while another session held the lease passes when it is free by then, and one submitted before a lease began is `#leased`. A closed session holds nothing.

### Case description

```yaml
gesBlock: case
id: host-checks-leases-late
sources:
  - name: host-checks-leases-late.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}, {"grant": ":Record(\"Editor\", [who: \"bob\"])"}, {"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  freed:
    - {"lease": {"open": true}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"submitChangeRequest": {"author": 2, "transaction": 1, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:1", "value": ":Record(\"Doc\", [name: \"d1\", hits: 0])"}]}}
    - {"lease": {"release": "@Doc:1"}}
  taken:
    - {"submitChangeRequest": {"author": 2, "transaction": 2, "operations": [{"verb": "add", "type": "Doc", "entry": "@Doc:1", "field": "hits", "value": "1"}], "session": 1}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
  closed:
    - {"submitChangeRequest": {"author": 2, "transaction": 3, "operations": [{"verb": "add", "type": "Doc", "entry": "@Doc:1", "field": "hits", "value": "1"}], "session": 2}}
    - {"lease": {"close": 2}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
```

### Source code under test

```ges
module main
on Look(doc as @Doc) { emit Seen(name: doc.name, hits: doc.hits) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| freed | Look | completion | |
| taken | Look | completion | |
| closed | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  freed:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Text", "value": "d1"}}, {"name": "hits", "value": {"type": ":Number.int64", "value": "0"}}]}
    changeAnswers:
      - {"id": 1, "author": 2, "transaction": 1, "status": "applied"}
  taken:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Text", "value": "d1"}}, {"name": "hits", "value": {"type": ":Number.int64", "value": "0"}}]}
    changeAnswers:
      - {"id": 2, "author": 2, "transaction": 2, "status": "rejected", "reason": "leased", "issues": [{"operation": 0, "detail": "leased"}]}
  closed:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Text", "value": "d1"}}, {"name": "hits", "value": {"type": ":Number.int64", "value": "0"}}]}
    changeAnswers:
      - {"id": 3, "author": 2, "transaction": 3, "status": "rejected", "reason": "leased", "issues": [{"operation": 0, "detail": "leased"}]}
```

---

## Test: a leased answer keeps no key

The key of a request that met a lease is free again, so its repeat runs anew and applies once the lease ended.

### Case description

```yaml
gesBlock: case
id: host-leased-frees-key
sources:
  - name: host-leased-frees-key.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  leased:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"submitChangeRequest": {"author": 2, "transaction": 1, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:1", "field": "name", "value": "'x'"}], "key": "'k'"}}
  repeat:
    - {"lease": {"release": "@Doc:1"}}
    - {"submitChangeRequest": {"author": 2, "transaction": 2, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:1", "field": "name", "value": "'x'"}], "key": "'k'"}}
```

### Source code under test

```ges
module main
on Look(doc as @Doc) { emit Seen(name: doc.name, hits: doc.hits) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| leased | Look | completion | |
| repeat | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  leased:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Nothing"}}, {"name": "hits", "value": {"type": ":Nothing"}}]}
    changeAnswers:
      - {"id": 1, "author": 2, "transaction": 1, "status": "rejected", "reason": "leased", "issues": [{"operation": 0, "detail": "leased"}]}
  repeat:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Text", "value": "x"}}, {"name": "hits", "value": {"type": ":Number.int64", "value": "0"}}]}
    changeAnswers:
      - {"id": 2, "author": 2, "transaction": 2, "status": "applied"}
```

---

## Test: the owner's own writes pass every lease

A transaction of the owner changes a leased entry without ending its lease. One that removes the entry ends the lease, for whoever reads it next, and an entry of the same id starts without one. An entry that one transaction removes and creates again has only changed, so it keeps its lease.

### Case description

```yaml
gesBlock: case
id: host-owner-writes-freely
sources:
  - name: host-owner-writes-freely.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  write:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
  again:
    - {"lease": {"holder": "@Doc:1"}}
```

### Source code under test

```ges
module main
on Write(doc as @Doc) { transaction { add 1 to doc.hits } }
on Replace(doc as @Doc) {
  transaction {
    remove doc
    set doc.hits to 7
  }
}
on Drop(doc as @Doc) {
  transaction { remove doc }
  emit Left(count: @DocLease[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| replace | Replace | completion | |
| drop | Drop | completion | |
| again | Write | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local: []
    leases:
      - "session 1"
      - "asked @Doc:1 session 1 party 1 idle 10000000"
      - "created @DocLease:1"
      - "accepted"
  replace:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local: []
    leases: []
  drop:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Left", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "0"}}]}
    leases:
      - "removed @DocLease:1"
  again:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local: []
    leases:
      - "holder none"
```

---

## Test: every removal ends the lease

A change request of the holder that removes the leased entry ends its lease like a transaction of the owner, and so does a load that leaves the entry out. An entry that is there again starts without one, and an entry the load only replaces keeps its lease.

### Case description

```yaml
gesBlock: case
id: host-removals-end-leases
sources:
  - name: host-removals-end-leases.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}, {"grant": ":Record(\"Editor\", [who: \"ada\"])"}, {"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  create:
    - {"lease": {"open": true}}
    - {"submitChangeRequest": {"author": 2, "transaction": 1, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:1", "value": ":Record(\"Doc\", [name: \"d1\", hits: 0])"}]}}
  request:
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"submitChangeRequest": {"author": 2, "transaction": 2, "operations": [{"verb": "remove", "type": "Doc", "entry": "@Doc:1"}], "session": 1}}
  back:
    - {"submitChangeRequest": {"author": 2, "transaction": 3, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:1", "value": ":Record(\"Doc\", [name: \"d1\", hits: 0])"}]}}
    - {"submitChangeRequest": {"author": 2, "transaction": 4, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:2", "value": ":Record(\"Doc\", [name: \"d2\", hits: 0])"}]}}
  load:
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:2"}]}}}
    - {"loadStores": {"document": ":Store(@Doc)\n2: [hits: 5]\n"}, "expectResult": true}
  again:
    - {"submitChangeRequest": {"author": 2, "transaction": 5, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:1", "value": ":Record(\"Doc\", [name: \"d1\", hits: 0])"}]}}
    - {"lease": {"holder": "@Doc:1"}}
    - {"lease": {"holder": "@Doc:2"}}
```

### Source code under test

```ges
module main
on Look(doc as @Doc) { emit Seen(name: doc.name, hits: doc.hits) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| create | Look | completion | |
| request | Look | completion | |
| back | Look | completion | |
| load | Look | completion | |
| again | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  create:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Text", "value": "d1"}}, {"name": "hits", "value": {"type": ":Number.int64", "value": "0"}}]}
    changeAnswers:
      - {"id": 1, "author": 2, "transaction": 1, "status": "applied"}
  request:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Nothing"}}, {"name": "hits", "value": {"type": ":Nothing"}}]}
    changeAnswers:
      - {"id": 2, "author": 2, "transaction": 2, "status": "applied"}
    leases:
      - "asked @Doc:1 session 1 party 1 idle 10000000"
      - "created @DocLease:1"
      - "accepted"
      - "removed @DocLease:1"
  back:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Text", "value": "d1"}}, {"name": "hits", "value": {"type": ":Number.int64", "value": "0"}}]}
    changeAnswers:
      - {"id": 3, "author": 2, "transaction": 3, "status": "applied"}
      - {"id": 4, "author": 2, "transaction": 4, "status": "applied"}
    leases: []
  load:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Nothing"}}, {"name": "hits", "value": {"type": ":Nothing"}}]}
    leases:
      - "asked @Doc:1 session 1 party 1 idle 10000000"
      - "created @DocLease:1"
      - "accepted"
      - "asked @Doc:2 session 1 party 1 idle 10000000"
      - "created @DocLease:2"
      - "accepted"
      - "removed @DocLease:1"
  again:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "name", "value": {"type": ":Text", "value": "d1"}}, {"name": "hits", "value": {"type": ":Number.int64", "value": "0"}}]}
    changeAnswers:
      - {"id": 6, "author": 2, "transaction": 5, "status": "applied"}
    leases:
      - "holder none"
      - "holder @Doc:2 session 1 :Record(\"Editor\", [who: \"ada\"])"
```

---

## Test: a removal a native source reports ends the lease

The leased type lives in a native source here. Its report of a removal ends the lease at the boundary that applies it, after the store's own watchers were queued; the report of a change leaves it.

### Case description

```yaml
gesBlock: case
id: host-reports-end-leases
sources:
  - name: host-reports-end-leases.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
  sources: ["Doc"]
  answers: [{"handle": "@Doc:3", "record": ":Record('Doc', [name: 'a', hits: 0])"}]
stepActions:
  watch:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:3"}]}}}
  change:
    - {"reportChanges": [{"handle": "@Doc:3", "kind": "changed", "record": ":Record('Doc', [name: 'a', hits: 1])"}]}
  remove:
    - {"reportChanges": [{"handle": "@Doc:3", "kind": "removed"}]}
```

### Source code under test

```ges
module main
on Watch {
  emit on removal of @Doc Gone(text: 'doc')
  emit on removal of @DocLease Gone(text: 'lease')
}
on Gone(text) { emit Out() }
on Idle { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| watch | Watch | completion | |
| change | Idle | completion | |
| remove | Idle | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  watch:
    local: []
  change:
    local: []
    leases: []
  remove:
    local:
      - {"name": "Gone", "args": [{"name": "text", "value": {"type": ":Text", "value": "doc"}}]}
      - {"name": "Gone", "args": [{"name": "text", "value": {"type": ":Text", "value": "lease"}}]}
      - {"name": "Out"}
      - {"name": "Out"}
    leases:
      - "removed @DocLease:3"
```

---

## Test: nobody writes the lease type at the host

The leases are a read-only source: a transaction, a change request given to the host and a store load are `#readOnly`, also by the holder, and nothing ends. Requests for a lease go to the leases themselves.

### Case description

```yaml
gesBlock: case
id: host-lease-type-read-only
sources:
  - name: host-lease-type-read-only.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  write:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"submitChangeRequest": {"author": 2, "transaction": 1, "operations": [{"verb": "remove", "type": "DocLease", "entry": "@DocLease:1"}], "session": 1}}
    - {"loadStores": {"document": ":Store(@DocLease)\n2: [who: 'eve']\n"}, "expectResult": false}
```

### Source code under test

```ges
module main
on Write(lease as @DocLease) {
  let t be transaction { remove lease }
  emit Done(status: t.status, reason: t.reason)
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
      args: [{"name": "lease", "value": {"type": ":Handle", "value": "@DocLease:1"}}]
    local:
      - {"name": "Done", "args": [{"name": "status", "value": {"type": ":Tag", "value": "rejected"}}, {"name": "reason", "value": {"type": ":Tag", "value": "readOnly"}}]}
    changeAnswers:
      - {"id": 2, "author": 2, "transaction": 1, "status": "rejected", "reason": "readOnly"}
    leases:
      - "session 1"
      - "asked @Doc:1 session 1 party 1 idle 10000000"
      - "created @DocLease:1"
      - "accepted"
```

---

## Test: a compensation leaves a leased entry alone

The owner undoes the entries nobody leases. The one under a lease stays as it is, with its attached entries, and the answer is `#conflict`, which a repeat receives again after the lease ended.

### Case description

```yaml
gesBlock: case
id: host-compensation-conflict
sources:
  - name: host-compensation-conflict.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
  compensationWindowMicroseconds: "1000000"
stepActions:
  apply:
    - {"submitChangeRequest": {"author": 2, "transaction": 1, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:1", "value": ":Record(\"Doc\", [name: \"d1\", hits: 0])"}]}}
    - {"submitChangeRequest": {"author": 2, "transaction": 2, "operations": [{"verb": "set", "type": "Doc", "entry": "@Doc:2", "value": ":Record(\"Doc\", [name: \"d2\", hits: 0])"}]}}
    - {"submitChangeRequest": {"author": 2, "transaction": 3, "operations": [{"verb": "add", "type": "Doc", "entry": "@Doc:1", "field": "hits", "value": "3"}, {"verb": "add", "type": "Doc", "entry": "@Doc:2", "field": "hits", "value": "4"}, {"verb": "set", "type": "Page", "entry": "@Page:1/1", "field": "text", "value": "'x'"}]}}
  undo:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
    - {"compensateChangeRequest": {"author": 2, "transaction": 3, "type": "Doc"}}
  repeat:
    - {"lease": {"release": "@Doc:1"}}
    - {"compensateChangeRequest": {"author": 2, "transaction": 3, "type": "Doc"}}
```

### Source code under test

```ges
module main
on Look(doc as @Doc, other as @Doc, page as @Page) { emit Seen(one: doc.hits, two: other.hits, page: page.text) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| apply | Look | completion | |
| undo | Look | completion | |
| repeat | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  apply:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}, {"name": "other", "value": {"type": ":Handle", "value": "@Doc:2"}}, {"name": "page", "value": {"type": ":Handle", "value": "@Page:1/1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "one", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "two", "value": {"type": ":Number.int64", "value": "4"}}, {"name": "page", "value": {"type": ":Text", "value": "x"}}]}
  undo:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}, {"name": "other", "value": {"type": ":Handle", "value": "@Doc:2"}}, {"name": "page", "value": {"type": ":Handle", "value": "@Page:1/1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "one", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "two", "value": {"type": ":Number.int64", "value": "0"}}, {"name": "page", "value": {"type": ":Text", "value": "x"}}]}
    compensations:
      - {"event": "answered", "author": 2, "transaction": 3, "reason": "conflict"}
  repeat:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}, {"name": "other", "value": {"type": ":Handle", "value": "@Doc:2"}}, {"name": "page", "value": {"type": ":Handle", "value": "@Page:1/1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "one", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "two", "value": {"type": ":Number.int64", "value": "0"}}, {"name": "page", "value": {"type": ":Text", "value": "x"}}]}
    compensations:
      - {"event": "answered", "author": 2, "transaction": 3, "reason": "conflict"}
```

---

## Test: a reset of the storage ends its leases

The host's storage forgets every entry with the reset, so the leases on them end, and nothing of that reaches the fresh host. The session stays open.

### Case description

```yaml
gesBlock: case
id: host-reset-ends-leases
sources:
  - name: host-reset-ends-leases.ges
    program: main
handles:
  schemas: ["schema :Doc as { name: :Text max 16 default 'new', hits: :Number integer between 0 and 100 default 0 }\nschema :Page as { text: :Text max 16 default 'blank' }\nschema :Note as { text: :Text max 16 default 'blank' }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @Page of :Page attached to @Doc with part :Number integer between 1 and 9\nhandle @Note of :Note keyed by @Doc\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: ["Doc", "Page", "Note"]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}, {"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  hold:
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}}
  reset:
    - {"resetHost": "host"}
    - {"startHost": "host"}
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:2"}]}}}
```

### Source code under test

```ges
module main
on initialization { emit on removal of @DocLease Freed() }
on Freed { emit Out() }
on Look(doc as @Doc) { emit Seen(count: @DocLease[:count]) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| hold | Look | completion | |
| reset | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  hold:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "1"}}]}
  reset:
    input:
      args: [{"name": "doc", "value": {"type": ":Handle", "value": "@Doc:1"}}]
    local:
      - {"name": "Seen", "args": [{"name": "count", "value": {"type": ":Number.int64", "value": "1"}}]}
    leases:
      - "removed @DocLease:1"
      - "asked @Doc:2 session 1 party 1 idle 10000000"
      - "created @DocLease:2"
      - "accepted"
```
