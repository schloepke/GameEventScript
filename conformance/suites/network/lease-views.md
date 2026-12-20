---
formatVersion: 1
suiteId: network.lease-views
title: GES network lease views
kind: networkApi
level: atomic
categories: [conformance]
tags: [portable-api, network]
---

# GES network lease views

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies [lease views](../../../specs/Network.md#lease-views), the client's side of a lease. A `leaseView` step creates
a view or calls it; the changes it reports follow the client's events of the same step. Other steps and trace lines follow the
[lease suite](leases.md); session 2 stands for another client.

---

## Test: A view takes, keeps and returns a lease

Two views of entry 1 share what the client knows. Nothing is sent without a lease, the time to the next action runs from the request for the lease and covers both views, and a detached view reports nothing more. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-acquire-act-release
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"lease": {"open": true}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"advance": 6000}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 8000}
    - {"advance": 10000}
    - {"advance": 12000}
    - {"leaseView": {"view": "b", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}}
    - {"leaseView": {"view": "b", "call": "acted"}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"new\""}]}}
    - {"advance": 14000}
    - {"advance": 16000}
    - {"advance": 18000}
    - {"advance": 29018000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"advance": 30018000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"leaseView": {"view": "b", "call": "acted"}}
    - {"advance": 30020000}
    - {"advance": 30022000}
    - {"advance": 30024000}
    - {"lease": {"next": true}}
    - {"leaseView": {"view": "a", "call": "detach"}}
    - {"leaseView": {"view": "b", "call": "release"}}
    - {"leaseView": {"view": "b", "call": "release"}}
    - {"advance": 30026000}
    - {"advance": 30028000}
    - {"advance": 30030000}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"leaseView": {"view": "b", "call": "acted"}}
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
    - "client storeSubscribe true"
    - "client view a free"
    - "client view a acted false"
    - "client view a release false"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387904 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view b mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view b acted false"
    - "client change sent"
    - "server changeRequested 0 2 1 1"
    - "server operation set Workflow 1 name 0 {\"value\":{\"type\":\"Text\",\"value\":\"new\"},\"version\":1}"
    - "client view a acted false"
    - "client view a acted true"
    - "client view b acted false"
    - "client changeAnswered 1 4611686018427387905 applied -"
    - "lease next 130020000"
    - "client view a detach"
    - "client view b release true"
    - "client view b release false"
    - "lease removed @WorkflowLease:1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 1 4611686018427387906 applied -"
    - "client view b free"
    - "client view a release false"
    - "client view b acted false"
```

---

## Test: A view tells of takeovers and refusals

Another session holds the lease, keeps it when the client asks and loses it when the client takes over. Then it takes the lease back while the client saves: the view is told before the save is `#leased`. The lease ends and begins again, and the client takes it, which clears the reason and the refusal. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-takeover
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"leased": true}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 9])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"lease": {"open": true}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"advance": 6000}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 8000}
    - {"advance": 10000}
    - {"advance": 12000}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 14000}
    - {"advance": 16000}
    - {"advance": 18000}
    - {"leaseView": {"view": "a", "call": "takeOver"}}
    - {"advance": 20000}
    - {"advance": 22000}
    - {"advance": 24000}
    - {"lease": {"request": {"session": 2, "overwrite": true, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"change": {"side": "client", "transaction": 1, "operations": [{"verb": "set", "type": "Workflow", "entry": {"type": "Workflow", "id": 1}, "field": "name", "operand": "\"new\""}]}}
    - {"advance": 26000}
    - {"advance": 28000}
    - {"advance": 30000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"lease": {"release": "@Workflow:1"}}
    - {"advance": 32000}
    - {"advance": 34000}
    - {"advance": 36000}
    - {"lease": {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"advance": 38000}
    - {"advance": 40000}
    - {"advance": 42000}
    - {"lease": {"release": "@Workflow:1"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 44000}
    - {"advance": 46000}
    - {"advance": 48000}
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
    - "client storeSubscribe true"
    - "lease asked @Workflow:1 session 2 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client view a other {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"8\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000 held by 2"
    - "client changeAnswered 1 4611686018427387904 leased - issues 0:leased"
    - "client view a other {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"8\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1} refused leased"
    - "client view a takeOver true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000 overwrite held by 2"
    - "lease removed @WorkflowLease:1"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387905 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "lease asked @Workflow:1 session 2 party 2 idle 100000000 overwrite held by 1"
    - "lease removed @WorkflowLease:1"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client change sent"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 0 1 leased - issues 0:leased"
    - "client view a other {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"9\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1} lost takenOver"
    - "client view a acted false"
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client view a free lost takenOver"
    - "lease asked @Workflow:1 session 2 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client view a other {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"8\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1} lost takenOver"
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387906 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
```

---

## Test: A lease ends without the client

The client asks for 12 seconds of idle time, so an action passes after 4 seconds, and the lease ends 12 seconds after the last one. The next lease is released by the owner, and the third one is out of sight once its entry is hidden. Each time the view says `ended`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-ended
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])", "idle": 15000000}]}}
    - {"lease": {"open": true}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"advance": 6000}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "a", "call": "acquire", "idle": 12000000}}
    - {"advance": 8000}
    - {"advance": 10000}
    - {"advance": 12000}
    - {"advance": 3012000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"advance": 4012000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"advance": 15012000}
    - {"advance": 17012000}
    - {"leaseView": {"view": "a", "call": "acquire", "idle": 1500000}}
    - {"advance": 17014000}
    - {"advance": 17016000}
    - {"advance": 17018000}
    - {"lease": {"release": "@Workflow:1"}}
    - {"advance": 17020000}
    - {"advance": 17022000}
    - {"advance": 17024000}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 17026000}
    - {"advance": 17028000}
    - {"advance": 17030000}
    - {"storeChanged": {"side": "server", "type": "Workflow", "set": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: true])"}]}}
    - {"advance": 17032000}
    - {"advance": 17034000}
    - {"advance": 17036000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"storeChanged": {"side": "server", "type": "Workflow", "remove": [{"id": 1}]}}
    - {"advance": 17038000}
    - {"advance": 17040000}
    - {"advance": 17042000}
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
    - "client storeSubscribe true"
    - "client view a free"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 12000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387904 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view a acted false"
    - "client view a acted true"
    - "lease removed @WorkflowLease:1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 1 4611686018427387905 indexOutOfBounds - issues 0:indexOutOfBounds"
    - "client view a free lost ended"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 1500000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387906 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client view a free lost ended"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387907 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "server storeChanged"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client view a free lost ended"
    - "client view a acted false"
    - "server storeChanged"
    - "lease removed @WorkflowLease:1"
```

---

## Test: Requests cross their answers

A view keeps its state while a request to take or return the lease is unanswered: a lease that is returned before its answer is never shown, and one returned and taken again only with its new record. Another session takes over while the client returns the lease, which is no loss. The last request is refused with a detail, and one for an entry that does not exist without. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-crossing
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"refuse": "archived"}]}}
    - {"lease": {"open": true}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"advance": 6000}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"advance": 8000}
    - {"advance": 10000}
    - {"advance": 12000}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 14000}
    - {"advance": 16000}
    - {"advance": 18000}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"advance": 20000}
    - {"advance": 22000}
    - {"advance": 24000}
    - {"lease": {"request": {"session": 2, "overwrite": true, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:1"}]}}}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"advance": 26000}
    - {"advance": 28000}
    - {"advance": 30000}
    - {"leaseView": {"view": "a", "call": "takeOver"}}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"advance": 32000}
    - {"advance": 34000}
    - {"advance": 36000}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 38000}
    - {"advance": 40000}
    - {"advance": 42000}
    - {"leaseView": {"view": "z", "type": "WorkflowLease", "entry": "@Workflow:9"}}
    - {"leaseView": {"view": "z", "call": "acquire"}}
    - {"advance": 44000}
    - {"advance": 46000}
    - {"advance": 48000}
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
    - "client storeSubscribe true"
    - "client view a free"
    - "client view a acquire true"
    - "client view a release true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "lease removed @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387904 applied -"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 1 4611686018427387905 applied -"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387906 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view a release true"
    - "client view a acquire true"
    - "client view a acted false"
    - "lease removed @WorkflowLease:1"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 1 4611686018427387907 applied -"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387908 applied -"
    - "lease asked @Workflow:1 session 2 party 2 idle 100000000 overwrite held by 1"
    - "lease removed @WorkflowLease:1"
    - "lease created @WorkflowLease:1"
    - "lease accepted"
    - "client view a release true"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387909 applied -"
    - "client view a other {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"8\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view a takeOver true"
    - "client view a release true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000 overwrite held by 2"
    - "lease removed @WorkflowLease:1"
    - "lease created @WorkflowLease:1"
    - "lease removed @WorkflowLease:1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387910 applied -"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 1 4611686018427387911 applied -"
    - "client view a free"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "client changeAnswered 1 4611686018427387912 refused archived"
    - "client view a free refused refused archived"
    - "client view z free"
    - "client view z acquire true"
    - "client changeAnswered 1 4611686018427387913 noRight - issues 0:noRight"
    - "client view z free refused noRight"
```

---

## Test: Without a subscription or a session the state is unknown

The view sends nothing before the session and without a subscription; a request right after the subscription passes. Without the subscription the client cannot tell how the lease stands, and when it subscribes again it finds its lease again. A closed connection loses the lease with its session. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-unknown
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"accept": true}
    - {"advance": 0}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease", "handle": {"id": 1}}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"advance": 6000}
    - {"storeUnsubscribe": {"side": "client", "type": "WorkflowLease", "handle": {"id": 1}}}
    - {"advance": 8000}
    - {"advance": 10000}
    - {"advance": 12000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 14000}
    - {"advance": 16000}
    - {"advance": 18000}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"advance": 20000}
    - {"advance": 22000}
    - {"advance": 24000}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"advance": 26000}
    - {"advance": 28000}
    - {"advance": 30000}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 32000}
    - {"advance": 34000}
    - {"advance": 36000}
    - {"close": {"side": "client", "detail": "bye"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"advance": 38000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "client view a unknown"
    - "client view a acquire false"
    - "server connected"
    - "client connected"
    - "client view a acquire false"
    - "server leases"
    - "client storeSubscribe true"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387904 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client storeUnsubscribe"
    - "client view a unknown"
    - "client view a acted false"
    - "client view a acquire false"
    - "client storeSubscribe true"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view a release true"
    - "lease removed @WorkflowLease:1"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 1 4611686018427387905 applied -"
    - "client view a free"
    - "client view a release false"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387906 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client closed network.closed local \"bye\""
    - "client view a unknown lost session"
    - "client view a acquire false"
    - "client view a release false"
    - "client view a acted false"
    - "lease removed @WorkflowLease:1"
    - "server closed network.closed peer \"bye\""
```

---

## Test: A view names a lease type and an entry of its root

Another type, an entry of another type and an idle time of 0 are errors of the caller. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-errors
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": []}}
    - {"lease": {"open": true}}
    - {"leaseView": {"view": "x", "type": "Workflow", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "x", "type": "WorkflowLease", "entry": "@Other:1"}}
    - {"leaseView": {"view": "x", "type": "Missing", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"advance": 6000}
    - {"leaseView": {"view": "a", "call": "acquire", "idle": 0}}
    - {"leaseView": {"view": "a", "call": "takeOver", "idle": 0}}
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
    - "client error invalidArgument"
    - "client error invalidArgument"
    - "client error invalidArgument"
    - "client view a unknown"
    - "client storeSubscribe true"
    - "client view a free"
    - "client error invalidArgument"
    - "client error invalidArgument"
```

---

## Test: The owner refuses an action of the holder

An owner without `GesLeases` decides the requests itself. It applies the request for the lease but shows no entry, and then answers `#acted` with `#leased` or `#indexOutOfBounds`: the client no longer holds what it thought it held. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-refused
requires:
  optional: [network-leases]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  steps:
    - {"advance": 0}
    - {"accept": true}
    - {"advance": 0}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"own": {"side": "server", "type": "WorkflowLease", "party": 2, "objects": []}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"advance": 6000}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 8000}
    - {"advance": 10000}
    - {"advance": 12000}
    - {"answer": {"side": "server", "reason": "applied"}}
    - {"advance": 14000}
    - {"advance": 16000}
    - {"advance": 18000}
    - {"advance": 30018000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"advance": 30020000}
    - {"advance": 30022000}
    - {"advance": 30024000}
    - {"answer": {"side": "server", "reason": "leased"}}
    - {"advance": 30026000}
    - {"advance": 30028000}
    - {"advance": 30030000}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 30032000}
    - {"advance": 30034000}
    - {"advance": 30036000}
    - {"answer": {"side": "server", "reason": "applied"}}
    - {"advance": 30038000}
    - {"advance": 30040000}
    - {"advance": 30042000}
    - {"advance": 60042000}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"advance": 60044000}
    - {"advance": 60046000}
    - {"advance": 60048000}
    - {"answer": {"side": "server", "reason": "indexOutOfBounds"}}
    - {"advance": 60050000}
    - {"advance": 60052000}
    - {"advance": 60054000}
```

### Expectation

```yaml
gesBlock: expect
network:
  trace:
    - "server connecting -"
    - "server connected"
    - "client connected"
    - "client storeSubscribe true"
    - "client view a unknown"
    - "client view a free"
    - "client view a acquire true"
    - "server changeRequested 1 2 4611686018427387904 1"
    - "server operation set WorkflowLease 1 - 0 {\"value\":{\"type\":\"Nothing\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 4611686018427387904 applied -"
    - "client view a mine"
    - "client view a acted true"
    - "server changeRequested 1 2 4611686018427387905 1"
    - "server operation set WorkflowLease 1 - 0 {\"value\":{\"type\":\"Tag\",\"value\":\"acted\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 4611686018427387905 leased -"
    - "client view a free lost refused"
    - "client view a acquire true"
    - "server changeRequested 1 2 4611686018427387906 1"
    - "server operation set WorkflowLease 1 - 0 {\"value\":{\"type\":\"Nothing\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 4611686018427387906 applied -"
    - "client view a mine"
    - "client view a acted true"
    - "server changeRequested 1 2 4611686018427387907 1"
    - "server operation set WorkflowLease 1 - 0 {\"value\":{\"type\":\"Tag\",\"value\":\"acted\"},\"version\":1}"
    - "server answer queued"
    - "client changeAnswered 1 4611686018427387907 indexOutOfBounds -"
    - "client view a free lost refused"
```

---

## Test: A view follows a resumed session

While the transport is gone the state is unknown, and the resumed session shows the same lease again. Requests sent before and during the gap are delivered after it, and a lease that ended in the gap is lost. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-resume
requires:
  optional: [network-leases, network-resume, network-server-end]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  link: {"seed": 1, "latencyMicroseconds": 1000}
  serverEnd: {"subscribeAll": true, "resume": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000000, "factorPercent": 100, "maxDelayMicroseconds": 1000000, "jitterPercent": 0}}
  options: {"transport": "message", "resumeWindowMicroseconds": 20000000, "keepaliveMicroseconds": 1000000}
  steps:
    - {"advance": 0}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"storeSubscribe": {"side": "client", "type": "WorkflowLease"}}
    - {"advance": 6000}
    - {"advance": 8000}
    - {"advance": 10000}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "b", "type": "WorkflowLease", "entry": "@Workflow:2"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 12000}
    - {"advance": 14000}
    - {"advance": 16000}
    - {"dropTransport": true}
    - {"leaseView": {"view": "a", "call": "acted"}}
    - {"advance": 1016000}
    - {"advance": 1018000}
    - {"advance": 1020000}
    - {"advance": 1022000}
    - {"advance": 1024000}
    - {"leaseView": {"view": "a", "call": "release"}}
    - {"dropTransport": true}
    - {"leaseView": {"view": "b", "call": "acquire"}}
    - {"advance": 2024000}
    - {"advance": 2026000}
    - {"advance": 2028000}
    - {"advance": 2030000}
    - {"advance": 2032000}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 2034000}
    - {"advance": 2036000}
    - {"advance": 2038000}
    - {"dropTransport": true}
    - {"lease": {"release": "@Workflow:1"}}
    - {"advance": 3038000}
    - {"advance": 3040000}
    - {"advance": 3042000}
    - {"advance": 3044000}
    - {"advance": 3046000}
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
    - "client view a free"
    - "client view b free"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387904 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client reconnecting 1 1000000 network.transportClosed local \"\""
    - "client view a unknown"
    - "client view b unknown"
    - "server suspended network.transportClosed local \"\""
    - "client view a acted false"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view b free"
    - "server resumed none"
    - "client view a release true"
    - "client reconnecting 1 1000000 network.transportClosed local \"\""
    - "client view a unknown"
    - "client view b unknown"
    - "server suspended network.transportClosed local \"\""
    - "client view b acquire true"
    - "server connecting - previous 0"
    - "lease removed @WorkflowLease:1"
    - "lease asked @Workflow:2 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:2"
    - "client reconnected resumed none"
    - "server resumed none"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client changeAnswered 1 4611686018427387905 applied -"
    - "client store 1"
    - "client storeChange created 2"
    - "client cacheAdded 2"
    - "client changeAnswered 1 4611686018427387906 applied -"
    - "client view a free"
    - "client view b mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387907 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client reconnecting 1 1000000 network.transportClosed local \"\""
    - "client view a unknown"
    - "client view b unknown"
    - "server suspended network.transportClosed local \"\""
    - "lease removed @WorkflowLease:1"
    - "lease released 1"
    - "server connecting - previous 0"
    - "client reconnected resumed none"
    - "client store 1"
    - "client storeChange removed 1"
    - "client cacheRemoved 1 missing"
    - "client view a free lost ended"
    - "client view b mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "server resumed none"
```

---

## Test: A view never takes a lease back by itself

The client reconnects without resuming, so its lease ended with the session and the open request is `#unreachable`. The application takes the lease again. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: views-new-session
requires:
  optional: [network-leases, network-server-end]
networkApi:
  sources: ["schema :Workflow as { name: :Text max 16, hidden: :Boolean }\nschema :WorkflowLease as { user: :Number integer between 0 and 99 }\nhandle @Workflow of :Workflow with id :Number integer between 0 and 999\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 100s grace 5s\nwire schema :Tick as { value: :Number integer between 0 and 9 }\nnetwork :Desk as {\n  client subscribes @WorkflowLease\n  server sends :Tick reliable\n  server owns @Workflow accepting changes from client visible where not hidden\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "Desk"
  token: ""
  link: {"seed": 1, "latencyMicroseconds": 1000}
  serverEnd: {"subscribeAll": true}
  clientEnd: {"reconnect": {"firstDelayMicroseconds": 1000000, "factorPercent": 100, "maxDelayMicroseconds": 1000000, "jitterPercent": 0}}
  steps:
    - {"advance": 0}
    - {"advance": 2000}
    - {"advance": 4000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leases": {"type": "WorkflowLease", "policy": [{"grant": ":Record(\"WorkflowLease\", [user: 7])"}, {"grant": ":Record(\"WorkflowLease\", [user: 8])"}, {"grant": ":Record(\"WorkflowLease\", [user: 7])"}]}}
    - {"advance": 6000}
    - {"advance": 8000}
    - {"advance": 10000}
    - {"leaseView": {"view": "a", "type": "WorkflowLease", "entry": "@Workflow:1"}}
    - {"leaseView": {"view": "b", "type": "WorkflowLease", "entry": "@Workflow:2"}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 12000}
    - {"advance": 14000}
    - {"advance": 16000}
    - {"leaseView": {"view": "b", "call": "acquire"}}
    - {"dropTransport": true}
    - {"advance": 1016000}
    - {"advance": 1018000}
    - {"advance": 1020000}
    - {"advance": 1022000}
    - {"advance": 1024000}
    - {"own": {"side": "server", "type": "Workflow", "party": 2, "objects": [{"id": 1, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}, {"id": 2, "state": ":Record(\"Workflow\", [name: \"flow\", hidden: false])"}]}}
    - {"leaseView": {"view": "a", "call": "acquire"}}
    - {"advance": 1026000}
    - {"advance": 1028000}
    - {"advance": 1030000}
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
    - "client view a free"
    - "client view b free"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 1 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387904 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
    - "client view b acquire true"
    - "lease removed @WorkflowLease:1"
    - "client reconnecting 1 1000000 network.transportClosed local \"\""
    - "client view a unknown"
    - "client view b unknown"
    - "server closed network.transportClosed local \"\""
    - "server connecting -"
    - "server connected"
    - "client reconnected new none"
    - "client changeAnswered 1 4611686018427387905 unreachable -"
    - "client store 1"
    - "client cacheRemoved 1 reset"
    - "client view a free lost session"
    - "client view b free refused unreachable"
    - "client view a acquire true"
    - "lease asked @Workflow:1 session 2 party 2 idle 100000000"
    - "lease created @WorkflowLease:1"
    - "client store 1"
    - "client storeChange created 1"
    - "client cacheAdded 1"
    - "client changeAnswered 1 4611686018427387906 applied -"
    - "client view a mine {\"value\":{\"entries\":[{\"key\":\"user\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"8\"}}],\"name\":\"WorkflowLease\",\"type\":\"Record\"},\"version\":1}"
```
