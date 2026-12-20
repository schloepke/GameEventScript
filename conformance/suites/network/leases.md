---
formatVersion: 1
suiteId: network.leases
title: GES network leases
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network leases

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies [leases across a connection](../../../specs/Network.md#leases): requests for a lease and their rights, the
check of every other change request, the pushed changes and the life of a client's session. A `leases` step creates the
server's leases with the answers of their policy in order, and a `lease` step acts on them directly, mostly for a session 2
that stands for another client. Lines after `lease` come from the policy and a listener of the leases; the other lines
follow the [subscription suite](subscriptions.md).

---

## Test: The packets of a lease

The client takes a lease, acts, loses it to another session and saves too late. Taking it sends the entry to the subscribed client before the answer, acting sends only the answer, and the takeover sends the removal and the new entry as two pushed frames. The late save is `#leased`, and giving back what it no longer holds is applied without effect. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-packets
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  link: "none"
  steps:
    - {"advance": 0}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"accept": true}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 2000}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 3000}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}, "operand": "#acted"}]}}
    - {"advance": 4000}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "overwrite": true, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 5000}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"late\""}]}}
    - {"advance": 6000}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 7000}
    - {"transmit": "client"}
    - {"deliver": {"side": "server", "packets": [0]}}
    - {"transmit": "server"}
    - {"deliver": {"side": "client", "packets": [0]}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "client packet 014745534e01e0a25125833c370f019141911f5c7142938080018080048080802001000000"
    - "server connecting -"
    - "server connected"
    - "server leases"
    - "server packet 03018080018080048080802001"
    - "client connected"
    - "client storeSubscribe true"
    - "client packet 05020000040000000303090100"
    - "server packet 050300000000000000000400000003030b0100"
    - "client change sent"
    - "client packet 05030100000000000000040100003636050100010200010102020000287b2276616c7565223a7b2274797065223a224e6f7468696e67227d2c2276657273696f6e223a317d00"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "server packet 05030100010001000000040100002b2b0c0101010202000a6361b3a802f55cd5ae06101c88a1e216320fe11cc0cfe1d791eed08a1200fd00020700040200000606060100000000"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client change sent"
    - "client packet 05030200010001000000040200004242050200010200010102020000347b2276616c7565223a7b2274797065223a22546167222c2276616c7565223a226163746564227d2c2276657273696f6e223a317d00"
    - "server packet 05030200020003000000040300000606060200000000"
    - "client changeAnswered 2 2 applied -"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "lease removed @WorkflowLease:1"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "server packet 050303000200030000000404000007070c010101020204040500002b2b0c010101020200e545d395bb3fd971f91bf9a2b6722831df704efae6c1aa9da0989ed0970b77bb00020800"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client change sent"
    - "client packet 0503030003000700000003030000464605030001010001010202046e616d6500347b2276616c7565223a7b2274797065223a2254657874222c2276616c7565223a226c617465227d2c2276657273696f6e223a317d00"
    - "server packet 050304000300070000000306000014140603066c656173656400000100066c6561736564"
    - "client changeAnswered 1 3 leased - issues 0:leased"
    - "client change sent"
    - "client packet 0503040004000f000000040400003636050400010208010102020000287b2276616c7565223a7b2274797065223a224e6f7468696e67227d2c2276657273696f6e223a317d00"
    - "server packet 0503050004000f000000040700000606060400000000"
    - "client changeAnswered 2 4 applied -"
```

---

## Test: A save passes with the lease and not against one

The client leases entry 1 and saves it; entry 2 belongs to another session, so its save is `#leased` with an issue and the owner reports no request. The policy leaves the lease there when the client asks and gives it up when the client takes over, after which the save passes. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-acquire-and-save
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"leased": true}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 1, "key": "\"k1\"", "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"lease": {"holder": "@Workflow:1"}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"mine\""}]}}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 2}, "field": "name", "operand": "\"theirs\""}]}}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"advance": 21000}
    - {"advance": 22000}
    - {"change": {"side": "client", "transaction": 5, "overwrite": true, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"advance": 23000}
    - {"advance": 24000}
    - {"advance": 25000}
    - {"advance": 26000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 2}, "field": "name", "operand": "\"now mine\""}]}}
    - {"advance": 27000}
    - {"advance": 28000}
    - {"advance": 29000}
    - {"advance": 30000}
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
    - "server leases"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "lease holder @Workflow:1 session 1 :Record(\"WorkflowLease\", [team: 0, user: 7])"
    - "lease session 2"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "client store 2"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client change sent"
    - "server changeRequested 1 2 2 1"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"mine\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"mine\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "client changeAnswered 1 2 applied -"
    - "client change sent"
    - "client changeAnswered 1 3 leased - issues 0:leased"
    - "client change sent"
    - "lease asked @Workflow:2 session 1 party 2 idle 10000000 held by 2"
    - "client changeAnswered 2 4 leased - issues 0:leased"
    - "client change sent"
    - "lease asked @Workflow:2 session 1 party 2 idle 10000000 overwrite held by 2"
    - "lease removed @WorkflowLease:2"
    - "lease created @WorkflowLease:2"
    - "client store 2"
    - "client storeChange removed 2"
    - "client cacheRemoved 2 missing"
    - "client store 2"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client changeAnswered 2 5 applied -"
    - "client change sent"
    - "server changeRequested 1 2 6 1"
    - "server operation set Workflow 2 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"now mine\"},\"version\":1}"
    - "server proposal 2 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"now mine\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "client changeAnswered 1 6 applied -"
    - "client cache WorkflowLease 2"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"0\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client entry 2 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"0\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A takeover with an equal record is two changes

The other session is granted the same record the client's lease had. The client still receives the removal and then the entry as two pushed frames, each with its own event. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-takeover-equal-record
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "overwrite": true, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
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
    - "server leases"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "lease removed @WorkflowLease:1"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client cache WorkflowLease 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"0\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A save and the release after it keep their order

The client sends a save, gives the lease back and saves again without waiting. All three are applied in their order, the last on an entry nobody leases. While another session holds the lease, a save is `#leased`, and once the owner released it, it passes again. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-save-and-release
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"lease": {"open": true}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"saved\""}]}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"after\""}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"blocked\""}]}}
    - {"advance": 16000}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"lease": {"release": "@Workflow:1"}}
    - {"advance": 20000}
    - {"advance": 21000}
    - {"advance": 22000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"free\""}]}}
    - {"advance": 23000}
    - {"advance": 24000}
    - {"advance": 25000}
    - {"advance": 26000}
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
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "lease session 2"
    - "client change sent"
    - "client change sent"
    - "client change sent"
    - "lease removed @WorkflowLease:1"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 2 3 applied -"
    - "server changeRequested 1 2 2 1"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"saved\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"saved\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "server changeRequested 1 2 4 1"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"after\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"after\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "client changeAnswered 1 2 applied -"
    - "client changeAnswered 1 4 applied -"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client change sent"
    - "client changeAnswered 1 5 leased - issues 0:leased"
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client change sent"
    - "server changeRequested 1 2 6 1"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"free\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"free\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "client changeAnswered 1 6 applied -"
```

---

## Test: A lease covers the entry and the entries attached to it

Entry 1 is leased by another session and entry 2 by the client. A request with held and free entries passes, one that also names entry 1 is refused as a whole with an issue for that operation, and so are operations on the attached entries of entry 1 and removing all entries. A type keyed by the leased one has a life of its own. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-covered-entries
requires:
  optional: [network-leases, network-store-views]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow {\n    as @Workflow accepting changes from client\n    attached @Step accepting changes from client\n  }\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 3, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"own": {"side": "server", "type": "Step", "party": 2, "objects": []}}
    - {"own": {"side": "server", "type": "Note", "party": 2, "objects": []}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 2}, "field": "name", "operand": "\"two\""}, {"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 3}, "field": "name", "operand": "\"three\""}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 3}, "field": "name", "operand": "\"three\""}, {"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"one\""}, {"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 2}, "field": "name", "operand": "\"two\""}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "Step", "entry": {"type": "Step", "id": 1, "part": 1}, "operand": ":Record(\"Step\", [title: \"s\"])"}, {"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"one\""}]}}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "removeAll", "type": "Step", "entry": {"type": "Workflow", "id": 1}}]}}
    - {"advance": 21000}
    - {"advance": 22000}
    - {"advance": 23000}
    - {"advance": 24000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "removeAll", "type": "Workflow"}]}}
    - {"advance": 25000}
    - {"advance": 26000}
    - {"advance": 27000}
    - {"advance": 28000}
    - {"change": {"side": "client", "transaction": 7, "operations": [{"verb": "set", "type": "Note", "entry": {"type": "Note", "id": 1}, "operand": ":Record(\"Note\", [text: \"n\"])"}]}}
    - {"advance": 29000}
    - {"advance": 30000}
    - {"advance": 31000}
    - {"advance": 32000}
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
    - "client storeSubscribe true"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client change sent"
    - "lease asked @Workflow:2 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client store 2"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client changeAnswered 2 1 applied -"
    - "client change sent"
    - "server changeRequested 1 2 2 2"
    - "server operation set Workflow 2 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"two\"},\"version\":1}"
    - "server operation set Workflow 3 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"three\"},\"version\":1}"
    - "client change sent"
    - "client changeAnswered 1 3 leased - issues 1:leased"
    - "client change sent"
    - "client changeAnswered 3 4 leased - issues 0:leased,1:leased"
    - "client change sent"
    - "client changeAnswered 3 5 leased - issues 0:leased"
    - "client change sent"
    - "client changeAnswered 1 6 leased - issues 0:leased"
    - "client change sent"
    - "server changeRequested 0 2 7 1"
    - "server operation set Note 1 - 0 {\"value\":{\"entries\":[{\"key\":\"text\",\"value\":{\"type\":\"Text\",\"value\":\"n\"}}],\"name\":\"Note\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: Every answer to a request for a lease

The policy refuses with a detail and fails, which is `#refused`, and grants with a shorter time. A third lease is beyond the session's limit. `#acted` keeps the client's own lease and is `#indexOutOfBounds` for a free entry and `#leased` for that of another session. Two operations, a field, another operand and another verb are `#refused`. The owner reports no request for any of them. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-answers
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 3, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 4, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "maxPerSession": 2, "policy": [{"refuse": "busy"}, {"fail": true}, {"grant": ":Record(\"WorkflowLease\", [user: 7])", "idle": 3000000}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}, "operand": "4s"}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"lease": {"next": true}}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 3}}]}}
    - {"advance": 21000}
    - {"advance": 22000}
    - {"advance": 23000}
    - {"advance": 24000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}, "operand": "#acted"}]}}
    - {"advance": 25000}
    - {"advance": 26000}
    - {"advance": 27000}
    - {"advance": 28000}
    - {"change": {"side": "client", "transaction": 7, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 4}, "operand": "#acted"}]}}
    - {"advance": 29000}
    - {"advance": 30000}
    - {"advance": 31000}
    - {"advance": 32000}
    - {"lease": {"release": "@Workflow:2"}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"advance": 33000}
    - {"advance": 34000}
    - {"change": {"side": "client", "transaction": 8, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}, "operand": "#acted"}]}}
    - {"advance": 35000}
    - {"advance": 36000}
    - {"advance": 37000}
    - {"advance": 38000}
    - {"change": {"side": "client", "transaction": 9, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}, {"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"advance": 39000}
    - {"advance": 40000}
    - {"advance": 41000}
    - {"advance": 42000}
    - {"change": {"side": "client", "transaction": 10, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}, "operand": "9", "field": "user"}]}}
    - {"advance": 43000}
    - {"advance": 44000}
    - {"advance": 45000}
    - {"advance": 46000}
    - {"change": {"side": "client", "transaction": 11, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}, "operand": "3"}]}}
    - {"advance": 47000}
    - {"advance": 48000}
    - {"advance": 49000}
    - {"advance": 50000}
    - {"change": {"side": "client", "transaction": 12, "operations": [{"verb": "removeAll", "type": "WorkflowLease"}]}}
    - {"advance": 51000}
    - {"advance": 52000}
    - {"advance": 53000}
    - {"advance": 54000}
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
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "client changeAnswered 2 1 refused busy"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease failed"
    - "client changeAnswered 2 2 refused -"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 4000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 3 applied -"
    - "lease next 3013000"
    - "client change sent"
    - "lease asked @Workflow:2 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "client store 2"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client changeAnswered 2 4 applied -"
    - "client change sent"
    - "client changeAnswered 2 5 ownerLimit -"
    - "client change sent"
    - "client changeAnswered 2 6 applied -"
    - "client change sent"
    - "client changeAnswered 2 7 indexOutOfBounds - issues 0:indexOutOfBounds"
    - "lease removed @WorkflowLease:2"
    - "lease released 1"
    - "lease session 2"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "client store 2"
    - "client storeChange removed 2"
    - "client cacheRemoved 2 missing"
    - "client store 2"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client change sent"
    - "client changeAnswered 2 8 leased - issues 0:leased"
    - "client change sent"
    - "client changeAnswered 2 9 refused -"
    - "client change sent"
    - "client changeAnswered 2 10 refused -"
    - "client change sent"
    - "client changeAnswered 2 11 refused -"
    - "client change sent"
    - "client changeAnswered 2 12 refused -"
```

---

## Test: Removing the entry ends its lease

The owner reports both leased entries as removed, and the client learns that their leases ended. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-removed-entry
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "remove": [{"id": 1}, {"id": 2}]}}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"lease": {"entries": true}}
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
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "lease session 2"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "client store 2"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "server storeChanged"
    - "lease removed @WorkflowLease:1 @WorkflowLease:2"
    - "client store 2"
    - "client storeChange removed 1"
    - "client storeChange removed 2"
    - "client cacheRemoved 1 missing"
    - "client cacheRemoved 2 missing"
    - "lease entries none"
```

---

## Test: Other party values end the session's leases

The client's lease stays when its party values are set to equal ones, ends when another user takes the connection over, and ends again at the logout. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-party-change
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"setParty": {"side": "server", "values": "user: 7"}}
    - {"lease": {"entries": true}}
    - {"setParty": {"side": "server", "values": "user: 8"}}
    - {"lease": {"entries": true}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"setParty": {"side": "server"}}
    - {"lease": {"entries": true}}
    - {"advance": 15000}
    - {"advance": 16000}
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
    - "client storeSubscribe true"
    - "server setParty"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "server setParty"
    - "lease entries @WorkflowLease:1"
    - "server setParty"
    - "lease removed @WorkflowLease:1"
    - "lease entries none"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 2 applied -"
    - "server setParty"
    - "lease removed @WorkflowLease:1"
    - "lease entries none"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
```

---

## Test: A subscription to a free entry hears its leases

The client subscribes to the lease of one entry while nobody holds it. The owner accepts the subscription with the missing entry as its state, and every later lease of that entry arrives, unlike that of another entry. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-subscribe-free-entry
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease", "handle": {"id": 1}}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 8000}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 12000}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 16000}
    - {"advance": 17000}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "overwrite": true, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 20000}
    - {"advance": 21000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"advance": 22000}
    - {"advance": 23000}
    - {"advance": 24000}
    - {"advance": 25000}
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
    - "client storeSubscribe true"
    - "client store 2"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client change sent"
    - "lease removed @WorkflowLease:1"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 2 2 applied -"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 3 applied -"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "lease removed @WorkflowLease:1"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client change sent"
    - "lease asked @Workflow:2 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "client changeAnswered 2 4 applied -"
```

---

## Test: Rights come before leases

Entry 2 is locked and leased, entries 3 and 4 belong to others and entry 99 does not exist: every request for them is `#noRight`, whether or not somebody holds a lease, and a save with one such operation names only those. A line with a projection grants no lease. The policy's first record for entry 1 is of another team, which the lease line refuses. The next one passes, and so does entry 5, which the client may change through the projection alone. Giving back needs no right to the entry. The lease on entry 1 whose record the lease line hides cannot be taken over, but a save by whoever may change the entry is `#leased`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-rights
requires:
  optional: [network-leases, network-store-views]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  party team: :Number integer between 0 and 9\n  server sends :Tick reliable\n  server owns @Workflow {\n    as @Workflow accepting changes from client where not locked visible where owner = party.user\n    as :Summary accepting changes from client where owner = 5 visible where owner < 50\n  }\n  server owns @WorkflowLease {\n    as @WorkflowLease accepting changes from client where team = party.team visible where team < 8\n    as :Busy accepting changes from client\n  }\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: true])"}, {"id": 3, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 8, locked: false])"}, {"id": 4, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 60, locked: false])"}, {"id": 5, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 5, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 9, team: 3])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7, team: 4])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7, team: 3])"}, {"grant": ":Record(\"WorkflowLease\", [user: 5, team: 3])"}, {"grant": ":Record(\"WorkflowLease\", [user: 9, team: 8])"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"setParty": {"side": "server", "values": "user: 7\nteam: 3"}}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:2"}]}}}
    - {"advance": 5000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 2}}]}}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"advance": 9000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 2}, "field": "name", "operand": "\"x\""}]}}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"advance": 13000}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 4}, "field": "name", "operand": "\"x\""}, {"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"x\""}]}}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"advance": 17000}
    - {"change": {"side": "client", "transaction": 4, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 3}}]}}
    - {"advance": 18000}
    - {"advance": 19000}
    - {"advance": 20000}
    - {"advance": 21000}
    - {"change": {"side": "client", "transaction": 5, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 4}}]}}
    - {"advance": 22000}
    - {"advance": 23000}
    - {"advance": 24000}
    - {"advance": 25000}
    - {"change": {"side": "client", "transaction": 6, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 99}}]}}
    - {"advance": 26000}
    - {"advance": 27000}
    - {"advance": 28000}
    - {"advance": 29000}
    - {"change": {"side": "client", "transaction": 7, "operations": [{"verb": "set", "type": "WorkflowLease", "projection": "Busy", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 30000}
    - {"advance": 31000}
    - {"advance": 32000}
    - {"advance": 33000}
    - {"change": {"side": "client", "transaction": 8, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 34000}
    - {"advance": 35000}
    - {"advance": 36000}
    - {"advance": 37000}
    - {"change": {"side": "client", "transaction": 9, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 38000}
    - {"advance": 39000}
    - {"advance": 40000}
    - {"advance": 41000}
    - {"change": {"side": "client", "transaction": 10, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 5}}]}}
    - {"advance": 42000}
    - {"advance": 43000}
    - {"advance": 44000}
    - {"advance": 45000}
    - {"change": {"side": "client", "transaction": 11, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 3}}]}}
    - {"advance": 46000}
    - {"advance": 47000}
    - {"advance": 48000}
    - {"advance": 49000}
    - {"lease": {"release": "@Workflow:1"}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 50000}
    - {"change": {"side": "client", "transaction": 12, "overwrite": true, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 51000}
    - {"advance": 52000}
    - {"advance": 53000}
    - {"advance": 54000}
    - {"change": {"side": "client", "transaction": 13, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"x\""}]}}
    - {"advance": 55000}
    - {"advance": 56000}
    - {"advance": 57000}
    - {"advance": 58000}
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
    - "server setParty"
    - "lease session 2"
    - "lease asked @Workflow:2 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:2"
    - "lease accepted"
    - "client change sent"
    - "client changeAnswered 2 1 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 0 2 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 0 3 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 2 4 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 2 5 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 2 6 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 3 7 noRight - issues 0:noRight"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "client changeAnswered 2 8 noRight - issues 0:noRight"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client changeAnswered 2 9 applied -"
    - "client change sent"
    - "lease asked @Workflow:5 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:5"
    - "client changeAnswered 2 10 applied -"
    - "client change sent"
    - "client changeAnswered 2 11 applied -"
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client change sent"
    - "client changeAnswered 2 12 noRight - issues 0:noRight"
    - "client change sent"
    - "client changeAnswered 0 13 leased - issues 0:leased"
```

---

## Test: A network without the lease store enforces leases

The network lists no store for the lease type, so the client can neither ask for a lease nor see one; a save against one is `#leased` all the same. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-without-a-store
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"x\""}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"lease": {"release": "@Workflow:1"}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"x\""}]}}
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
    - "server leases"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client change sent"
    - "client changeAnswered 0 1 leased - issues 0:leased"
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "client change sent"
    - "server changeRequested 0 2 2 1"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"x\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"x\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "client changeAnswered 0 2 applied -"
```

---

## Test: An entry nobody may change cannot be leased

The store of the leased type accepts no changes, so a request for a lease is `#noRight`. Giving back is applied and leaves the lease of the other session. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-read-only-entry
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"lease": {"open": true}}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"lease": {"entries": true}}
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
    - "client change sent"
    - "client changeAnswered 1 1 noRight - issues 0:noRight"
    - "lease session 2"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client change sent"
    - "client changeAnswered 1 2 applied -"
    - "lease entries @WorkflowLease:1"
```

---

## Test: Without a source of the leased type nothing is decided

Until the owner names the source of the workflows, a request for a lease is `#notOwned`; afterwards the missing entry is `#noRight`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-not-owned
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"leases": {"type": "WorkflowLease", "policy": []}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": []}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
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
    - "client change sent"
    - "client changeAnswered 2 1 notOwned -"
    - "client change sent"
    - "client changeAnswered 2 2 notOwned -"
    - "client change sent"
    - "client changeAnswered 2 3 noRight - issues 0:noRight"
```

---

## Test: The store of the leases has no second source

While leases serve the store, the owner registers no resolver for it. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-other-source
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": []}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"own": {"side": "server", "type": "WorkflowLease", "party": 2, "objects": []}}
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
    - "server error invalidArgument"
```

---

## Test: A store with a source takes no leases

The lease type has a resolver already. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-owned-store
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"own": {"side": "server", "type": "WorkflowLease", "party": 2, "objects": []}}
    - {"leases": {"type": "WorkflowLease", "policy": []}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server error invalidArgument"
```

---

## Test: A known key gets its first answer

The client repeats an applied save whose key the owner's host knows, after another session leased the entry: it receives the first answer. A new key is `#leased`, and since that leaves the key free, the same request passes once the lease ended. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-known-key
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"lease": {"open": true}}
    - {"change": {"side": "client", "transaction": 1, "key": "\"save\"", "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"first\""}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"change": {"side": "client", "transaction": 2, "key": "\"save\"", "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"first\""}]}}
    - {"advance": 9000}
    - {"advance": 10000}
    - {"advance": 11000}
    - {"advance": 12000}
    - {"change": {"side": "client", "transaction": 3, "key": "\"new\"", "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"other\""}]}}
    - {"advance": 13000}
    - {"advance": 14000}
    - {"advance": 15000}
    - {"advance": 16000}
    - {"lease": {"release": "@Workflow:1"}}
    - {"change": {"side": "client", "transaction": 4, "key": "\"new\"", "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"other\""}]}}
    - {"advance": 17000}
    - {"advance": 18000}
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
    - "server leases"
    - "lease session 2"
    - "client change sent"
    - "server changeRequested 1 2 1 1 key save"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"first\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"first\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "client changeAnswered 1 1 applied -"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client change sent"
    - "server changeRequested 1 2 2 1 key save"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"first\"},\"version\":1}"
    - "client changeAnswered 1 2 applied -"
    - "client change sent"
    - "client changeAnswered 1 3 leased - issues 0:leased"
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "client change sent"
    - "server changeRequested 1 2 4 1 key new"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"other\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"other\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "client changeAnswered 1 4 applied -"
```

---

## Test: A lease is not compensated

The compensation of a request for a lease is `#notFound`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-compensation
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 1000}
    - {"advance": 2000}
    - {"advance": 3000}
    - {"advance": 4000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 5000}
    - {"advance": 6000}
    - {"advance": 7000}
    - {"advance": 8000}
    - {"compensate": {"side": "client", "transaction": 1, "type": "WorkflowLease"}}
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
    - "server leases"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client compensation sent"
    - "client compensationAnswered 2 1 notFound"
```

---

## Test: A resumed session still holds its lease

The client's transport ends and it resumes within the `grace` time: the lease stands all the time, and the save passes. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-resume-within-grace
requires:
  optional: [network-leases, network-resume, network-server-end]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  options: {"transport": "message", "resumeWindowMicroseconds": 20000000, "keepaliveMicroseconds": 1000000}
  link: {"seed": 1, "latencyMicroseconds": 1000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000000, "factorPercent": 100, "maxDelayMicroseconds": 1000000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"advance": 10000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 15000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 25000}
    - {"advance": 30000}
    - {"dropTransport": true}
    - {"lease": {"holder": "@Workflow:1"}}
    - {"advance": 1030000}
    - {"advance": 1040000}
    - {"advance": 1050000}
    - {"lease": {"holder": "@Workflow:1"}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"back\""}]}}
    - {"advance": 1055000}
    - {"advance": 1060000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "server leases"
    - "client connected"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client reconnecting 1 1000000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "lease holder @Workflow:1 session 1 suspended :Record(\"WorkflowLease\", [team: 0, user: 7])"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "server resumed none"
    - "lease holder @Workflow:1 session 1 :Record(\"WorkflowLease\", [team: 0, user: 7])"
    - "client change sent"
    - "server changeRequested 1 2 2 1"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"back\"},\"version\":1}"
    - "server proposal 1 {\"value\":{\"entries\":[{\"key\":\"locked\",\"value\":{\"type\":\"Boolean\",\"value\":false}},{\"key\":\"name\",\"value\":{\"type\":\"Text\",\"value\":\"back\"}},{\"key\":\"owner\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Workflow\",\"type\":\"Record\"},\"version\":1} name"
    - "client changeAnswered 1 2 applied -"
```

---

## Test: Both changes wait in a suspended session

The client comes back after its lease ended with the `grace` time and another session was granted an equal record. The resumed session delivers the removal and the new entry as two events, and the client's save is `#leased`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-resume-after-grace
requires:
  optional: [network-leases, network-resume, network-server-end]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  options: {"transport": "message", "resumeWindowMicroseconds": 20000000, "keepaliveMicroseconds": 1000000}
  link: {"seed": 1, "latencyMicroseconds": 1000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 6000000, "factorPercent": 100, "maxDelayMicroseconds": 6000000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"advance": 10000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 15000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 25000}
    - {"advance": 30000}
    - {"dropTransport": true}
    - {"lease": {"open": true}}
    - {"advance": 2000000}
    - {"advance": 4000000}
    - {"advance": 5100000}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 6000000}
    - {"advance": 6030000}
    - {"advance": 6040000}
    - {"advance": 6050000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"late\""}]}}
    - {"advance": 6055000}
    - {"advance": 6060000}
    - {"read": {"side": "client", "type": "WorkflowLease"}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "server leases"
    - "client connected"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client reconnecting 1 6000000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "lease session 2"
    - "lease removed @WorkflowLease:1"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "server resumed none"
    - "client change sent"
    - "client changeAnswered 1 2 leased - issues 0:leased"
    - "client cache WorkflowLease 1"
    - "client entry 1 - {\"value\":{\"entries\":[{\"key\":\"team\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"0\"}},{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: The end of the resume window ends the lease

The resume window of two seconds is shorter than the `grace` time, so the lease ends with the client. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-window-ends
requires:
  optional: [network-leases, network-resume, network-server-end]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  options: {"transport": "message", "resumeWindowMicroseconds": 2000000, "keepaliveMicroseconds": 1000000}
  link: {"seed": 1, "latencyMicroseconds": 1000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 8000000, "factorPercent": 100, "maxDelayMicroseconds": 8000000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])", "grace": 1000000000}]}}
    - {"advance": 10000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 15000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 25000}
    - {"advance": 30000}
    - {"dropTransport": true}
    - {"advance": 1000000}
    - {"advance": 2100000}
    - {"lease": {"entries": true}}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "server leases"
    - "client connected"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client reconnecting 1 8000000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "server closed network.notResumed local \"\""
    - "lease removed @WorkflowLease:1"
    - "lease entries none"
```

---

## Test: A new session of the same client holds nothing

The server does not resume the client, so its new session replaces the previous one, whose lease ends before the client's first request. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-new-session
requires:
  optional: [network-leases, network-resume, network-server-end]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  options: {"transport": "message", "resumeWindowMicroseconds": 20000000, "keepaliveMicroseconds": 1000000}
  link: {"seed": 1, "latencyMicroseconds": 1000}
  serverEnd: {"subscribeAll": true, "resume": false}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000000, "factorPercent": 100, "maxDelayMicroseconds": 1000000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"advance": 10000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 15000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 25000}
    - {"advance": 30000}
    - {"dropTransport": true}
    - {"advance": 1030000}
    - {"advance": 1040000}
    - {"advance": 1050000}
    - {"lease": {"entries": true}}
    - {"lease": {"suspend": 1}}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 1055000}
    - {"advance": 1060000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "server leases"
    - "client connected"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client reconnecting 1 1000000 network.transportClosed local \"\""
    - "server suspended network.transportClosed local \"\""
    - "server connecting - previous 0"
    - "server connected"
    - "server closed network.notResumed local \"\""
    - "lease removed @WorkflowLease:1"
    - "client reconnected new none"
    - "client store 2"
    - "client cacheRemoved 1 reset"
    - "lease entries none"
    - "client change sent"
    - "lease asked @Workflow:1 session 2 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 2 applied -"
```

---

## Test: The end notices the idle time

The client acts once after five seconds. Ten seconds later the server end's poll ends the lease and tells the client; acting then finds no lease. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-idle-in-poll
requires:
  optional: [network-leases, network-resume, network-server-end]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  options: {"transport": "message", "resumeWindowMicroseconds": 20000000, "keepaliveMicroseconds": 1000000}
  link: {"seed": 1, "latencyMicroseconds": 1000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000000, "factorPercent": 100, "maxDelayMicroseconds": 1000000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}]}}
    - {"advance": 10000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 15000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 25000}
    - {"advance": 30000}
    - {"advance": 5000000}
    - {"change": {"side": "client", "transaction": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}, "operand": "#acted"}]}}
    - {"advance": 5005000}
    - {"advance": 5010000}
    - {"advance": 9000000}
    - {"lease": {"next": true}}
    - {"lease": {"entries": true}}
    - {"advance": 14000000}
    - {"advance": 15100000}
    - {"advance": 15110000}
    - {"lease": {"entries": true}}
    - {"change": {"side": "client", "transaction": 3, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}, "operand": "#acted"}]}}
    - {"advance": 15115000}
    - {"advance": 15120000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "server leases"
    - "client connected"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client change sent"
    - "client changeAnswered 2 2 applied -"
    - "lease next 15005000"
    - "lease entries @WorkflowLease:1"
    - "lease removed @WorkflowLease:1"
    - "client store 2"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "lease entries none"
    - "client change sent"
    - "client changeAnswered 2 3 indexOutOfBounds - issues 0:indexOutOfBounds"
```

---

## Test: Closing the connection ends the lease

The client closes properly, so its session ends at once, whatever the `grace` time. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: leases-close
requires:
  optional: [network-leases, network-resume, network-server-end]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, owner: :Number integer between 0 and 99, locked: :Boolean }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { user: :Number integer between 0 and 99, team: :Number integer between 0 and 9 default 0 }\nprojection :Summary of :Workflow as { name }\nprojection :Busy of :WorkflowLease as { team }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  party user: :Number integer between 0 and 99\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client\n  server owns @Note accepting changes from client\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  options: {"transport": "message", "resumeWindowMicroseconds": 20000000, "keepaliveMicroseconds": 1000000}
  link: {"seed": 1, "latencyMicroseconds": 1000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000000, "factorPercent": 100, "maxDelayMicroseconds": 1000000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 5000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "decide": "host", "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", owner: 7, locked: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"advance": 10000}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 15000}
    - {"advance": 20000}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": {"type": "WorkflowLease", "id": 1}}]}}
    - {"advance": 25000}
    - {"advance": 30000}
    - {"close": {"side": "client", "detail": "bye"}}
    - {"advance": 35000}
    - {"lease": {"entries": true}}
    - {"advance": 40000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "server leases"
    - "client connected"
    - "client storeSubscribe true"
    - "client change sent"
    - "lease asked @Workflow:1 session 1 party 2 idle 10000000"
    - "lease created @WorkflowLease:1"
    - "client store 2"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 2 1 applied -"
    - "client closed network.closed local \"bye\""
    - "lease removed @WorkflowLease:1"
    - "server closed network.closed peer \"bye\""
    - "lease entries none"
```
