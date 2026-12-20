---
formatVersion: 1
suiteId: api.leases
title: GES leases
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, handles]
---

# GES leases

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the leases an owner keeps for one lease type, without a script host and without a network
([Leases](../../../specs/HostRuntime.md#leases)): how they begin and end, what their policy decides, what readers hear and what a
change request of another session meets.

---

## Test: a free entry is leased

A set without operand asks the policy and begins the lease with the granted record, whose defaults are applied; the entry of the lease type is created. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-acquire
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"next": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"holder": "@Workflow:w1"}
      - {"entries": true}
      - {"next": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "next none"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "entries @WorkflowLease:w1"
    - "next 10000000"
```

---

## Test: the holder acquires again

Acquiring again is an action like any other: it restarts the idle time without asking the policy and changes no entry. Its operand is ignored, so a lease keeps its idle time. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-acquire-again
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"advance": 4000000}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "1s"}]}}
      - {"next": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"next": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "accepted"
    - "next 14000000"
    - "accepted"
    - "next 14000000"
```

---

## Test: another session is rejected

The policy hears of the holder and decides; the rejection names the operation. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-held
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"leased": true}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"holder": "@Workflow:w1"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 held by 1"
    - "rejected leased, 0 leased"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
```

---

## Test: a policy may give a held entry away without a takeover

The policy owns the rule; without the writer asking to overwrite it may grant the entry as well. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-granted-over-holder
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"bob\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"holder": "@Workflow:w1"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 held by 1"
    - "removed @WorkflowLease:w1"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "holder @Workflow:w1 session 2 :Record(\"WorkflowLease\", [holder: \"bob\", since: 0])"
```

---

## Test: a takeover is a removed and a created entry, also with an equal record

Two sessions of one user have equal records. The entry is still removed and created in two changes, never changed, so that every reader learns that the session changed. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-takeover-equal-record
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"holder": "@Workflow:w1"}
      - {"mayChange": {"entry": "@Workflow:w1", "session": 1}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "removed @WorkflowLease:w1"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "holder @Workflow:w1 session 2 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "may not change"
```

---

## Test: a refused takeover leaves the holder

A refusal may say why; the lease and its time stay. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-takeover-refused
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"refuse": "admins"}
      - {"refuse": true}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"holder": "@Workflow:w1"}
      - {"next": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "rejected refused admins"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "rejected refused"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "next 10000000"
```

---

## Test: acting restarts the idle time

The operand `#acted` of the holder restarts the idle time. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-acted
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"advance": 9999999}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "#acted"}]}}
      - {"next": true}
      - {"advance": 9999999}
      - {"holder": "@Workflow:w1"}
      - {"advance": 1}
      - {"holder": "@Workflow:w1"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "accepted"
    - "next 19999999"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "removed @WorkflowLease:w1"
    - "holder none"
```

---

## Test: acting never begins a lease

A late `#acted` after the lease ended finds no lease, and after another session took the entry it finds that session; neither asks the policy, also in an overwriting request. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-acted-never-begins
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"bob\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"advance": 10000000}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "#acted"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "#acted"}], "overwrite": true}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "#acted"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "#acted"}], "overwrite": true}}
      - {"holder": "@Workflow:w1"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "rejected indexOutOfBounds, 0 indexOutOfBounds"
    - "rejected indexOutOfBounds, 0 indexOutOfBounds"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "rejected leased, 0 leased"
    - "rejected leased, 0 leased"
    - "holder @Workflow:w1 session 2 :Record(\"WorkflowLease\", [holder: \"bob\", since: 0])"
```

---

## Test: a lease ends at its deadline

One microsecond before its deadline a lease holds; at the deadline it has ended. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-idle-at-deadline
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"advance": 9999999}
      - {"mayChange": {"entry": "@Workflow:w1", "session": 0}}
      - {"advance": 1}
      - {"mayChange": {"entry": "@Workflow:w1", "session": 0}}
      - {"next": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "may not change"
    - "removed @WorkflowLease:w1"
    - "may change"
    - "next none"
```

---

## Test: a due deadline applies before every question

Nobody calls advance: the questions and requests after the deadline still find no lease. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-deadline-without-advance
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"bob\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"cid\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"clock": 10000000}
      - {"check": {"session": 2, "operations": [{"verb": "remove", "type": "Workflow", "entry": "@Workflow:w1"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"clock": 10000000}
      - {"entries": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"clock": 10000000}
      - {"release": "@Workflow:w1"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "passes"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "entries none"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "released 0"
```

---

## Test: a wish shortens the idle time and never extends it

The operand is a time in seconds, rounded up to whole microseconds; the policy sees the time the lease would have. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-shorter-idle
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "2s"}]}}
      - {"next": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2", "value": "2000s"}]}}
      - {"next": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w3", "value": "0.0000015s"}]}}
      - {"next": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w4", "value": "9223372036854775807s"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w5", "value": "10s"}]}}
      - {"release": "@Workflow:w1"}
      - {"release": "@Workflow:w3"}
      - {"next": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 2000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "next 2000000"
    - "asked @Workflow:w2 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w2"
    - "accepted"
    - "next 2000000"
    - "asked @Workflow:w3 session 1 party 1 idle 2"
    - "created @WorkflowLease:w3"
    - "accepted"
    - "next 2"
    - "asked @Workflow:w4 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w4"
    - "accepted"
    - "asked @Workflow:w5 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w5"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "released 1"
    - "removed @WorkflowLease:w3"
    - "released 1"
    - "next 10000000"
```

---

## Test: the policy shortens both times and never extends them

A grant below one microsecond of idle time counts as one, a negative grace time as none. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-granted-times
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])", "idle": 3000000, "grace": 1000000}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])", "idle": 99000000, "grace": 99000000}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])", "idle": 0, "grace": -1}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"next": true}
      - {"suspend": 1}
      - {"next": true}
      - {"resume": 1}
      - {"release": "@Workflow:w1"}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "4s"}]}}
      - {"next": true}
      - {"suspend": 1}
      - {"advance": 4000000}
      - {"resume": 1}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"next": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "next 3000000"
    - "next 1000000"
    - "removed @WorkflowLease:w1"
    - "released 1"
    - "asked @Workflow:w1 session 1 party 1 idle 4000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "next 4000000"
    - "removed @WorkflowLease:w1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "next 4000001"
```

---

## Test: only the holder releases

A remove of the holder ends the lease; one of another session, also of an entry without a lease, is accepted and does nothing. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-release
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w2"}]}}
      - {"holder": "@Workflow:w1"}
      - {"request": {"session": 1, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"holder": "@Workflow:w1"}
      - {"request": {"session": 1, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "accepted"
    - "accepted"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "removed @WorkflowLease:w1"
    - "accepted"
    - "holder none"
    - "accepted"
```

---

## Test: the application ends leases

By entry, whoever holds it and however its handle names it, and all of a session, which stays open. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-application-releases
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2"}]}}
      - {"release": "@Step:w1/3"}
      - {"release": "@WorkflowLease:w2"}
      - {"release": "@Workflow:w1"}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2"}]}}
      - {"releaseSession": 1}
      - {"releaseSession": 1}
      - {"releaseSession": 7}
      - {"entries": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w2 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w2"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "released 1"
    - "removed @WorkflowLease:w2"
    - "released 1"
    - "released 0"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w2 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w2"
    - "accepted"
    - "removed @WorkflowLease:w1 @WorkflowLease:w2"
    - "released 2"
    - "released 0"
    - "released 0"
    - "entries none"
```

---

## Test: a removed entry ends its lease

A new entry of the same id starts without a lease. Entries without a lease, of an attached type and of other types are ignored. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-removed-entry
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"bob\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"removed": ["@Step:w1/3", "@Note:w1", "@Workflow:w2"]}
      - {"holder": "@Workflow:w1"}
      - {"removed": ["@Workflow:w1", "@Workflow:w1"]}
      - {"holder": "@Workflow:w1"}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "removed @WorkflowLease:w1"
    - "holder none"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
```

---

## Test: closing a session ends its leases

All of them in the order they began and as one change; its number is never used again, and it holds nothing. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-close
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w3"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"close": 1}
      - {"close": 1}
      - {"close": 9}
      - {"entries": true}
      - {"open": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w2 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w2"
    - "accepted"
    - "asked @Workflow:w3 session 2 party 2 idle 10000000"
    - "created @WorkflowLease:w3"
    - "accepted"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "removed @WorkflowLease:w2 @WorkflowLease:w1"
    - "entries @WorkflowLease:w3"
    - "session 3"
```

---

## Test: a suspended session keeps its leases for the grace time

They hold against others until it ends. A session that resumes before keeps them with its record, one that resumes later has none. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-grace
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"advance": 1000000}
      - {"suspend": 1}
      - {"suspend": 1}
      - {"holder": "@Workflow:w1"}
      - {"next": true}
      - {"mayChange": {"entry": "@Workflow:w1", "session": 2}}
      - {"advance": 4999999}
      - {"resume": 1}
      - {"holder": "@Workflow:w1"}
      - {"next": true}
      - {"suspend": 1}
      - {"next": true}
      - {"advance": 4000001}
      - {"resume": 1}
      - {"resume": 1}
      - {"holder": "@Workflow:w1"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "holder @Workflow:w1 session 1 suspended :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "next 6000000"
    - "may not change"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "next 10000000"
    - "next 10000000"
    - "removed @WorkflowLease:w1"
    - "holder none"
```

---

## Test: the grace time ends at its deadline

At the deadline the lease has ended, also when the session resumes at that moment and nobody called advance. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-grace-at-deadline
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"suspend": 1}
      - {"clock": 5000000}
      - {"resume": 1}
      - {"holder": "@Workflow:w1"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "holder none"
```

---

## Test: without a grace time a suspended session loses its leases at once

The session itself stays and may lease again after it resumed. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-without-grace
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"suspend": 1}
      - {"holder": "@Workflow:w1"}
      - {"resume": 1}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "holder none"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
```

---

## Test: a suspended session begins no lease

It neither acquires nor acts, but may release. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-suspended-requests
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"suspend": 1}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "#acted"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2", "value": "#acted"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected indexOutOfBounds, 0 indexOutOfBounds"
    - "removed @WorkflowLease:w1"
    - "accepted"
```

---

## Test: leases end in the order of their deadlines

Several due leases end as one change: the earliest deadline first, equal ones in the order they began. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-order-of-deadlines
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "4s"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2", "value": "2s"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w3", "value": "4s"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w4"}]}}
      - {"advance": 5000000}
      - {"next": true}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 4000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w2 session 1 party 1 idle 2000000"
    - "created @WorkflowLease:w2"
    - "accepted"
    - "asked @Workflow:w3 session 1 party 1 idle 4000000"
    - "created @WorkflowLease:w3"
    - "accepted"
    - "asked @Workflow:w4 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w4"
    - "accepted"
    - "removed @WorkflowLease:w2 @WorkflowLease:w1 @WorkflowLease:w3"
    - "next 10000000"
```

---

## Test: a session holds at most its limit

A further lease is rejected before the policy is asked, also by a takeover; acting and releasing go on, and another session has its own count. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-limit
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    maxPerSession: 2
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w3"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w4"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w3"}], "overwrite": true}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "#acted"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w4"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w2 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w2"
    - "accepted"
    - "asked @Workflow:w3 session 2 party 2 idle 10000000"
    - "created @WorkflowLease:w3"
    - "accepted"
    - "rejected ownerLimit"
    - "rejected ownerLimit"
    - "accepted"
    - "removed @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w4 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w4"
    - "accepted"
```

---

## Test: a session holds 16 leases by default

The seventeenth is rejected. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-default-limit
schemaApi:
  sources: ["schema :Seat as { name: :Text max 8 }\nschema :SeatLease as { holder: :Text max 8 }\nhandle @Seat of :Seat with id :Number integer between 1 and 20\nhandle @SeatLease of :SeatLease leases @Seat idle 10s\n"]
  handle: "SeatLease"
  leases:
    policy:
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"SeatLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:2"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:3"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:4"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:5"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:6"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:7"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:8"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:9"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:10"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:11"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:12"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:13"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:14"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:15"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:16"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:17"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Seat:1 session 1 party 1 idle 10000000"
    - "created @SeatLease:1"
    - "accepted"
    - "asked @Seat:2 session 1 party 1 idle 10000000"
    - "created @SeatLease:2"
    - "accepted"
    - "asked @Seat:3 session 1 party 1 idle 10000000"
    - "created @SeatLease:3"
    - "accepted"
    - "asked @Seat:4 session 1 party 1 idle 10000000"
    - "created @SeatLease:4"
    - "accepted"
    - "asked @Seat:5 session 1 party 1 idle 10000000"
    - "created @SeatLease:5"
    - "accepted"
    - "asked @Seat:6 session 1 party 1 idle 10000000"
    - "created @SeatLease:6"
    - "accepted"
    - "asked @Seat:7 session 1 party 1 idle 10000000"
    - "created @SeatLease:7"
    - "accepted"
    - "asked @Seat:8 session 1 party 1 idle 10000000"
    - "created @SeatLease:8"
    - "accepted"
    - "asked @Seat:9 session 1 party 1 idle 10000000"
    - "created @SeatLease:9"
    - "accepted"
    - "asked @Seat:10 session 1 party 1 idle 10000000"
    - "created @SeatLease:10"
    - "accepted"
    - "asked @Seat:11 session 1 party 1 idle 10000000"
    - "created @SeatLease:11"
    - "accepted"
    - "asked @Seat:12 session 1 party 1 idle 10000000"
    - "created @SeatLease:12"
    - "accepted"
    - "asked @Seat:13 session 1 party 1 idle 10000000"
    - "created @SeatLease:13"
    - "accepted"
    - "asked @Seat:14 session 1 party 1 idle 10000000"
    - "created @SeatLease:14"
    - "accepted"
    - "asked @Seat:15 session 1 party 1 idle 10000000"
    - "created @SeatLease:15"
    - "accepted"
    - "asked @Seat:16 session 1 party 1 idle 10000000"
    - "created @SeatLease:16"
    - "accepted"
    - "rejected ownerLimit"
```

---

## Test: a failing policy begins no lease

It throws, or it grants a record that does not fit the state of the lease type: another type, a missing field, a value outside its range or no Record. The request is refused, the application hears the failure and a holder stays. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-policy-fails
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"fail": true}
      - {"grant": ":Record(\"Workflow\", [name: \"a\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [since: 1])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\", since: 10000])"}
      - {"grant": "7"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"bob\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
      - {"holder": "@Workflow:w1"}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}], "overwrite": true}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "failed"
    - "rejected refused"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "failed runtime.invalidHandleState"
    - "rejected refused"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "failed runtime.invalidHandleState"
    - "rejected refused"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "failed runtime.invalidHandleState"
    - "rejected refused"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "failed runtime.invalidHandleState"
    - "rejected refused"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "asked @Workflow:w1 session 2 party 2 idle 10000000 overwrite held by 1"
    - "removed @WorkflowLease:w1"
    - "created @WorkflowLease:w1"
    - "accepted"
```

---

## Test: any other request is refused

One operation on the whole entry, a set without base or a remove, is all a lease type takes; the operand is Nothing, a time greater than zero or `#acted`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-other-requests
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}, {"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}, {"verb": "remove", "type": "Workflow", "entry": "@Workflow:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "remove", "type": "Workflow", "entry": "@Workflow:w1"}, {"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "field": "holder", "value": "\"x\""}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "base": "absent"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "base": "absent"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "removeAll", "type": "WorkflowLease"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "removeAll", "type": "WorkflowLease", "entry": "@Workflow:w1"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "0s"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "-1s"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "0.0s"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "5"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "5m"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "5%"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "true"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "\"acted\""}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": "#act"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1", "value": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
    - "rejected refused"
```

---

## Test: an entry the type cannot name

An id outside the leased type has no entry. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-entry-form
schemaApi:
  sources: ["schema :Seat as { name: :Text max 8 }\nschema :SeatLease as { holder: :Text max 8 }\nhandle @Seat of :Seat with id :Number integer between 1 and 20\nhandle @SeatLease of :SeatLease leases @Seat idle 10s\n"]
  handle: "SeatLease"
  leases:
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:21"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "SeatLease", "entry": "@SeatLease:a"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "remove", "type": "SeatLease", "entry": "@SeatLease:21"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "rejected indexOutOfBounds, 0 indexOutOfBounds"
    - "rejected indexOutOfBounds, 0 indexOutOfBounds"
    - "accepted"
```

---

## Test: a check names every operation against a lease of another session

It covers the leased type and the types attached to it, but neither a type keyed by it nor the lease type. The holder passes; a request without a session, 0, holds no lease. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-check
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"check": {"session": 1, "operations": [{"verb": "set", "type": "Workflow", "entry": "@Workflow:w1", "field": "name", "value": "\"x\""}, {"verb": "set", "type": "Workflow", "entry": "@Workflow:w2", "field": "name", "value": "\"x\""}, {"verb": "remove", "type": "Step", "entry": "@Step:w1/3"}, {"verb": "remove", "type": "Step", "entry": "@Step:w2/3"}, {"verb": "set", "type": "Note", "entry": "@Note:w1", "field": "text", "value": "\"x\""}, {"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"check": {"session": 2, "operations": [{"verb": "set", "type": "Workflow", "entry": "@Workflow:w1", "field": "name", "value": "\"x\""}, {"verb": "set", "type": "Workflow", "entry": "@Workflow:w2", "field": "name", "value": "\"x\""}, {"verb": "remove", "type": "Step", "entry": "@Step:w1/3"}, {"verb": "remove", "type": "Step", "entry": "@Step:w2/3"}, {"verb": "set", "type": "Note", "entry": "@Note:w1", "field": "text", "value": "\"x\""}, {"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"check": {"session": 0, "operations": [{"verb": "set", "type": "Workflow", "entry": "@Workflow:w1", "field": "name", "value": "\"x\""}, {"verb": "set", "type": "Workflow", "entry": "@Workflow:w2", "field": "name", "value": "\"x\""}, {"verb": "remove", "type": "Step", "entry": "@Step:w1/3"}, {"verb": "remove", "type": "Step", "entry": "@Step:w2/3"}, {"verb": "set", "type": "Note", "entry": "@Note:w1", "field": "text", "value": "\"x\""}, {"verb": "remove", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "passes"
    - "fails, 0 leased, 2 leased"
    - "fails, 0 leased, 2 leased"
```

---

## Test: removing all entries meets every lease of another session

Of a type as a whole any lease of another session stands in the way, of an attached type with a root only that of the root. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-check-remove-all
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"open": true}
      - {"check": {"session": 2, "operations": [{"verb": "removeAll", "type": "Workflow"}]}}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"check": {"session": 2, "operations": [{"verb": "removeAll", "type": "Workflow"}, {"verb": "removeAll", "type": "Step"}, {"verb": "removeAll", "type": "Step", "entry": "@Workflow:w1"}, {"verb": "removeAll", "type": "Step", "entry": "@Workflow:w2"}, {"verb": "removeAll", "type": "Note"}]}}
      - {"check": {"session": 1, "operations": [{"verb": "removeAll", "type": "Workflow"}]}}
      - {"request": {"session": 2, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w2"}]}}
      - {"check": {"session": 1, "operations": [{"verb": "removeAll", "type": "Workflow"}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "session 2"
    - "passes"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "fails, 0 leased, 1 leased, 2 leased"
    - "passes"
    - "asked @Workflow:w2 session 2 party 2 idle 10000000"
    - "created @WorkflowLease:w2"
    - "accepted"
    - "fails, 0 leased"
```

---

## Test: which handles name an entry

The leased type, its attached types and the lease type itself; a handle of another type names no lease. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-names-of-an-entry
schemaApi:
  sources: ["schema :Workflow as { name: :Text max 16 }\nschema :Step as { title: :Text max 16 }\nschema :Note as { text: :Text max 16 }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 default 0 }\nhandle @Workflow of :Workflow with id :Text max 8 versioned by revision\nhandle @Step of :Step attached to @Workflow with part :Number integer between 1 and 99\nhandle @Note of :Note keyed by @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 5s\n"]
  handle: "WorkflowLease"
  leases:
    policy:
      - {"grant": ":Record(\"WorkflowLease\", [holder: \"ada\"])"}
    steps:
      - {"open": true}
      - {"request": {"session": 1, "operations": [{"verb": "set", "type": "WorkflowLease", "entry": "@WorkflowLease:w1"}]}}
      - {"holder": "@Step:w1/3"}
      - {"holder": "@WorkflowLease:w1"}
      - {"holder": "@Note:w1"}
      - {"mayChange": {"entry": "@Step:w1/3", "session": 2}}
      - {"mayChange": {"entry": "@Step:w1/3", "session": 1}}
      - {"mayChange": {"entry": "@Note:w1", "session": 2}}
      - {"mayChange": {"entry": "@Workflow:w2", "session": 0}}
      - {"release": "@Note:w1"}
```

### Expectation

```yaml
gesBlock: expect
schema:
  leases:
    - "session 1"
    - "asked @Workflow:w1 session 1 party 1 idle 10000000"
    - "created @WorkflowLease:w1"
    - "accepted"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "holder @Workflow:w1 session 1 :Record(\"WorkflowLease\", [holder: \"ada\", since: 0])"
    - "holder none"
    - "may not change"
    - "may change"
    - "may change"
    - "may change"
    - "released 0"
```
