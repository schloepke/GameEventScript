---
formatVersion: 1
suiteId: network.lease-visibility
title: GES network lease visibility
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network lease visibility

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies [who sees a lease](../../../specs/Network.md#who-sees-a-lease): a lease shows only to a side that sees the
entry it stands for. Steps and trace lines follow the [lease suite](leases.md); session 2 stands for another client.

---

## Test: The lease of a hidden entry looks like no lease

Another session leases entry 1, which the client sees, and entry 2, which it does not. The listing, a resolve, entry subscriptions and a store subscription show the lease of entry 1 only: entry 2 answers like entry 3, which is hidden and free, and entry 4, which does not exist. A request for any of these three is `#noRight`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-hidden-entry
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Archived of :Workflow as { name } where archived\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party admin: :Boolean\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client where owner = party.user visible where owner = party.user or party.admin\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"setParty": {"side": "server", "values": "user: 7, admin: false"}}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}, {"id": 3, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 1, team: 0])"}, {"grant": ":Record(\"WorkflowLease\", [user: 2, team: 0])"}]}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"advance": 1000}
    - {"fetch": {"side": "client", "type": "WorkflowLease", "module": ""}}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"advance": 5000}
    - {"resolve": {"side": "client", "handles": [{"type": "WorkflowLease", "id": 1}, {"type": "WorkflowLease", "id": 2}, {"type": "WorkflowLease", "id": 3}, {"type": "WorkflowLease", "id": 4}]}}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"advance": 9000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease", "handle": {"id": 2}}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease", "handle": {"id": 3}}}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"advance": 13000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"advance": 17000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 3}}]}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 4}}]}}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"advance": 21000}
    - {"read": {"side": "client", "type": "WorkflowLease"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server setParty"
    - "server leases"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "client fetch queued"
    - "client store 1"
    - "client cacheAdded 1"
    - "client resolve queued"
    - "client store 1"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 1"
    - "client store 1"
    - "client storeSubscribe true"
    - "client change sent"
    - "client change sent"
    - "client change sent"
    - "client changeAnswered 1 1 noRight - issues 0:noRight"
    - "client changeAnswered 1 2 noRight - issues 0:noRight"
    - "client changeAnswered 1 3 noRight - issues 0:noRight"
    - "client cache WorkflowLease 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"0\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A lease appears and disappears with its entry

The leased entry 1 becomes visible, changes, is hidden and shown again, and is removed; entry 2 is free. Every time the client hears of the entry first and of its lease second, as two pushed frames. A change that leaves the entry visible sends no lease, and a lease that ends and begins while the entry is hidden sends nothing. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-follow-entry
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Archived of :Workflow as { name } where archived\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party admin: :Boolean\n  server sends :Tick reliable\n  server owns @WorkflowLease accepting changes from client\n  server owns @Workflow accepting changes from client where owner = party.user visible where owner = party.user or party.admin\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"setParty": {"side": "server", "values": "user: 7, admin: false"}}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 1, team: 0])"}, {"grant": ":Record(\"WorkflowLease\", [user: 2, team: 0])"}]}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"storeSubscribe": {"side": "client", "type": "Workflow"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"renamed\", owner: 7, archived: false])"}]}}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 2, "state": ":Record(\"Workflow\", [name: \"free\", owner: 7, archived: false])"}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}]}}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"lease": {"release": "@Workflow:1"}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}]}}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "remove": [{"id": 1}]}}
    - {"advance": 19000}
    - {"advance": 20000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server setParty"
    - "server leases"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 0"
    - "client cacheAdded 2"
    - "server storeChanged"
    - "client store 0"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "server storeChanged"
    - "client store 0"
    - "client storeChange changed 1"
    - "client cacheChanged 1"
    - "server storeChanged"
    - "client store 0"
    - "client storeChange changed 2"
    - "client cacheChanged 2"
    - "server storeChanged"
    - "client store 0"
    - "client storeChange removed 1"
    - "client storeChange removed 2"
    - "client cacheRemoved 1 notVisible"
    - "client cacheRemoved 2 notVisible"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "server storeChanged"
    - "client store 0"
    - "client storeChange created 1"
    - "client storeChange created 2"
    - "client cacheAdded 1"
    - "client cacheAdded 2"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "server storeChanged"
    - "lease removed @WorkflowLease:1"
    - "client store 0"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
```

---

## Test: Other party values show and hide leases

Without party values the client sees no entry and no lease. Each new user, an administrator and the logout show and hide the leases with their entries, after them; an administrator who becomes another one hears nothing. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-sight-party
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Archived of :Workflow as { name } where archived\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party admin: :Boolean\n  server sends :Tick reliable\n  server owns @WorkflowLease accepting changes from client\n  server owns @Workflow accepting changes from client where owner = party.user visible where owner = party.user or party.admin\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 1, team: 0])"}, {"grant": ":Record(\"WorkflowLease\", [user: 2, team: 0])"}]}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease", "handle": {"id": 2}}}
    - {"storeSubscribe": {"side": "client", "type": "Workflow"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"setParty": {"side": "server", "values": "user: 7, admin: false"}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"setParty": {"side": "server", "values": "user: 8, admin: false"}}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"setParty": {"side": "server", "values": "user: 8, admin: true"}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"setParty": {"side": "server", "values": "user: 9, admin: true"}}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"setParty": {"side": "server"}}
    - {"advance": 13000}
    - {"advance": 14000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server leases"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 1"
    - "server setParty"
    - "client store 0"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "server setParty"
    - "client store 0"
    - "client storeChange removed 1"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client cacheRemoved 1 notVisible"
    - "client store 1"
    - "client storeChange removed 1"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client cacheRemoved 1 missing"
    - "server setParty"
    - "client store 0"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "server setParty"
    - "server setParty"
    - "client store 0"
    - "client storeChange removed 1"
    - "client storeChange removed 2"
    - "client cacheRemoved 1 notVisible"
    - "client cacheRemoved 2 notVisible"
    - "client store 1"
    - "client storeChange removed 1"
    - "client storeChange removed 2"
    - "client cacheRemoved 1 missing"
    - "client cacheRemoved 2 missing"
```

---

## Test: Any view of the entry shows its lease

The client sees its own entries in full and archived ones through a filtered projection, and the lease of an entry that either view shows. Two entries that swap their places in the projection swap their leases too, and an entry that leaves the full view takes its lease with it, although the client subscribes only to the projection. Seeing an entry through the projection gives no right to lease it. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-sight-any-view
requires:
  optional: [network-leases, network-store-views]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Archived of :Workflow as { name } where archived\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party admin: :Boolean\n  server sends :Tick reliable\n  server owns @Workflow {\n    as @Workflow accepting changes from client where owner = party.user visible where owner = party.user\n    as :Archived\n  }\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"setParty": {"side": "server", "values": "user: 7, admin: false"}}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: true])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}, {"id": 3, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 1, team: 0])"}, {"grant": ":Record(\"WorkflowLease\", [user: 2, team: 0])"}, {"grant": ":Record(\"WorkflowLease\", [user: 3, team: 0])"}]}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:3"}]}}}
    - {"storeSubscribe": {"side": "client", "type": "Workflow", "projection": "Archived"}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: true])"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 3, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}]}}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server setParty"
    - "server leases"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "lease asked @Workflow:3 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:3"
    - "lease accepted"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded 1"
    - "client store 2"
    - "client cacheAdded 1"
    - "client cacheAdded 3"
    - "server storeChanged"
    - "client store 1"
    - "client storeChange removed 1"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client cacheRemoved 1 notVisible"
    - "client store 2"
    - "client storeChange removed 1"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client cacheRemoved 1 missing"
    - "server storeChanged"
    - "client store 2"
    - "client storeChange removed 3"
    - "client cacheRemoved 3 missing"
    - "client change sent"
    - "client changeAnswered 2 1 noRight - issues 0:noRight"
```

---

## Test: A lease line adds its own rule and view

The full record shows only the leases of team 2, or every one to an administrator, and a projection without the user shows those of the teams below. Both views need the entry as well: a lease whose own rule holds stays hidden with its entry, and a lease whose entry shows stays hidden by its rule, as missing and never as not visible. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-sight-own-rule
requires:
  optional: [network-leases, network-store-views]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Archived of :Workflow as { name } where archived\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party admin: :Boolean\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client where owner = party.user visible where owner = party.user or party.admin\n  server owns @WorkflowLease {\n    as @WorkflowLease accepting changes from client visible where team = 2 or party.admin\n    as :Busy visible where team < 2\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"setParty": {"side": "server", "values": "user: 7, admin: false"}}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}, {"id": 3, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 1, team: 1])"}, {"grant": ":Record(\"WorkflowLease\", [user: 2, team: 2])"}, {"grant": ":Record(\"WorkflowLease\", [user: 3, team: 1])"}]}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:3"}]}}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease", "projection": "Busy"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"read": {"side": "client", "type": "WorkflowLease"}}
    - {"read": {"side": "client", "type": "WorkflowLease", "projection": "Busy"}}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}, {"id": 3, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"setParty": {"side": "server", "values": "user: 8, admin: true"}}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"read": {"side": "client", "type": "WorkflowLease"}}
    - {"read": {"side": "client", "type": "WorkflowLease", "projection": "Busy"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server setParty"
    - "server leases"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "lease asked @Workflow:3 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:3"
    - "lease accepted"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client store 1"
    - "client cacheAdded 2"
    - "client store 2"
    - "client cacheAdded 1"
    - "client cache WorkflowLease 1"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client cache WorkflowLease(:Busy) 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"Busy\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "client store 2"
    - "client storeChange removed 1"
    - "client storeChange created 3"
    - "client cacheAdded 3"
    - "client cacheRemoved 1 missing"
    - "server setParty"
    - "client store 1"
    - "client storeChange created 1"
    - "client storeChange created 3"
    - "client cacheAdded 1"
    - "client cacheAdded 3"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client cache WorkflowLease 3"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"2\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 3 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"3\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client cache WorkflowLease(:Busy) 2"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"Busy\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 3 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"name\":\"Busy\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Without a source of the entries no lease is visible

The client subscribes to the leases before the owner registers a source of the leased type, and sees none. Once the owner registers it, the lease of the visible entry arrives. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-sight-no-source
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Archived of :Workflow as { name } where archived\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party admin: :Boolean\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client where owner = party.user visible where owner = party.user or party.admin\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"setParty": {"side": "server", "values": "user: 7, admin: false"}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 1, team: 0])"}, {"grant": ":Record(\"WorkflowLease\", [user: 2, team: 0])"}]}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}]}}
    - {"advance": 5000}
    - {"advance": 6000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "server setParty"
    - "server leases"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "client storeSubscribe true"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
```

---

## Test: The packets of a lease that follows its entry

One commit shows a leased entry and a second hides it. Each sends the frame of the entry's store and then that of the lease's, although the lease's store comes first in the network; the hidden entry is `notVisible` and its lease `missing`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-follow-entry-packets
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, archived: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Archived of :Workflow as { name } where archived\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party admin: :Boolean\n  server sends :Tick reliable\n  server owns @WorkflowLease accepting changes from client\n  server owns @Workflow accepting changes from client where owner = party.user visible where owner = party.user or party.admin\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"advance": 0}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"setParty": {"side": "server", "values": "user: 7, admin: false"}}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 1, team: 0])"}, {"grant": ":Record(\"WorkflowLease\", [user: 2, team: 0])"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"storeSubscribe": {"side": "client", "type": "Workflow"}}
    - {"advance": 1000}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, archived: false])"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, archived: false])"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01f1644511a34504c0019141911f5c7142938080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server setParty"
    - "server leases"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client storeSubscribe true"
    - "client storeSubscribe true"
    - "client packet 05020000030000000303090100020100000303090200"
    - "server packet 050300000000000000000300000003030b0100020100002e2e0301010402008f398c334becc3a35049fa3b99a5e9353d3801fbaf7867563f1dfc9dfa325d6b0006c48cededee000202000003030b0200"
    - "client store 0"
    - "client cacheAdded 2"
    - "server storeChanged"
    - "server packet 05030100000000000000020300002f2f0c0101010202008f398c334becc3a35049fa3b99a5e9353d3801fbaf7867563f1dfc9dfa325d6b0006c48cededee00030400002b2b0c01010102020047dc540c94ceb704a23875c11273e16bb0b8a87aed84de911f2133568115f25400020100"
    - "client store 0"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "server storeChanged"
    - "server packet 050302000000000000000205000007070c0101010202050306000007070c010101020204"
    - "client store 0"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 notVisible"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
```
