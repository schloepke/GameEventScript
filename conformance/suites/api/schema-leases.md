---
formatVersion: 1
suiteId: api.schema-leases
title: GES lease types
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas, handles]
---

# GES lease types

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies handle types declared `leases @Root idle <time> [grace <time>]`: their clauses and times, what may be
leased, and that they are keyed types everywhere else ([Handles](../../../specs/Schemas.md#handles)).

---

## Test: a lease type

A lease type is the keyed type of its root without part and version; its canonical form does not name its times. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-canonical
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowLease keyed Workflow\nversion none\nhandle Workflow\nid Text max 16\nversion revision Number integer\n", "hash": "96c11f1626304b96", "lease": {"idle": 900000000, "grace": 60000000}}}
```

---

## Test: other times keep the hash

The times are owner policy outside every hash; without `grace` a lease ends with the suspended session at once. Compare `lease-canonical`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-other-times
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 30s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowLease keyed Workflow\nversion none\nhandle Workflow\nid Text max 16\nversion revision Number integer\n", "hash": "96c11f1626304b96", "lease": {"idle": 30000000, "grace": 0}}}
```

---

## Test: a keyed type has the same form

The same type declared `keyed by` has the canonical form and hash of `lease-canonical`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-as-keyed
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease keyed by @Workflow\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowLease keyed Workflow\nversion none\nhandle Workflow\nid Text max 16\nversion revision Number integer\n", "hash": "96c11f1626304b96"}}
```

---

## Test: the leased type keeps its form

A lease type changes nothing of the type it leases. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-root
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s\n"]
  handle: "Workflow"
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle Workflow\nid Text max 16\nversion revision Number integer\n", "hash": "71d27a3a9be015de", "changes": {"conflicts": "reject", "maxConflicts": 0, "forbidsOverwrite": true}}}
```

---

## Test: clauses of a lease type on their own lines

A line break or a comment may precede `leases`, `idle` and `grace`; the times may be constants. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-clause-lines
schemaApi:
  sources: ["constant $idle be 900s\nconstant $grace be 1500ms\nschema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease // who edits\n  leases @Workflow\n  // without a sign of life\n  idle $idle\n\n  grace $grace\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowLease keyed Workflow\nversion none\nhandle Workflow\nid Text max 16\nversion revision Number integer\n", "hash": "96c11f1626304b96", "lease": {"idle": 900000000, "grace": 1500000}}}
```

---

## Test: the shortest times

`idle` takes 10 seconds and `grace` none. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-shortest
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s grace 0s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowLease keyed Workflow\nversion none\nhandle Workflow\nid Text max 16\nversion revision Number integer\n", "hash": "96c11f1626304b96", "lease": {"idle": 10000000, "grace": 0}}}
```

---

## Test: the longest times

`idle` takes 24 hours and `grace` one hour. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-longest
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 86400s grace 3600s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowLease keyed Workflow\nversion none\nhandle Workflow\nid Text max 16\nversion revision Number integer\n", "hash": "96c11f1626304b96", "lease": {"idle": 86400000000, "grace": 3600000000}}}
```

---

## Test: times round up to microseconds

A part of a microsecond rounds up, as in a [rate](../../../specs/Network.md#declaration). *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-fraction
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10.0000001s grace 0.1ms\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"handle": {"canonical": "gess1\nhandle WorkflowLease keyed Workflow\nversion none\nhandle Workflow\nid Text max 16\nversion revision Number integer\n", "hash": "96c11f1626304b96", "lease": {"idle": 10000001, "grace": 100}}}
```

---

## Test: an idle time just below 10 seconds

The bounds hold for the time as written, before it rounds. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-idle-too-short
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 9.9999999s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 63}}
```

---

## Test: an idle time just above 24 hours

The bounds hold for the time as written. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-idle-too-long
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 86400.0000001s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 63}}
```

---

## Test: a grace time just above one hour

The bounds hold for the time as written. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-grace-too-long
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 3600.0000001s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 74}}
```

---

## Test: a negative grace time

No time is negative, however small. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-grace-negative
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace -0.0000001s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 74}}
```

---

## Test: an idle time without a unit

A time is a time quantity. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-idle-without-unit
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 63}}
```

---

## Test: a grace time of another unit

A time is a time quantity. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-grace-other-unit
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60m\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 74}}
```

---

## Test: a percentage as grace time

A time is a time quantity. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-grace-percentage
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 10%\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 74}}
```

---

## Test: an undeclared constant as idle time

A constant is declared or shared. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-unknown-constant
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle $idle\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 8, "column": 63}}
```

---

## Test: a parameter as idle time

A time is a literal or a constant, since a handle type is no schema. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-idle-parameter
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle size\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 63}}
```

---

## Test: a lease type without idle time

`idle` is required. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-without-idle
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 57}}
```

---

## Test: the grace time before the idle time

`idle` stands first. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-grace-first
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow grace 60s idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 58}}
```

---

## Test: a part of a lease type

A lease type has one entry per entry of its root. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-with-part
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow with part :Number integer between 0 and 9 idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 58}}
```

---

## Test: a version of a lease type

A lease has no version. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-versioned
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s versioned by revision\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 68}}
```

---

## Test: a conflict policy of a lease type

A lease type has no change policy. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-conflicts
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\n  conflicts keep\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 9, "column": 3}}
```

---

## Test: overwrites of a lease type

A lease type has no change policy. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-without-overwrite
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s without overwrite\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 68}}
```

---

## Test: a removal policy of a lease type

A lease type has no removal policy. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-on-remove
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s on remove cascade\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 68}}
```

---

## Test: a lease type with an id

The identity of a lease is its root's id. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-with-id
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease with id :Text max 8 leases @Workflow idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 61}}
```

---

## Test: a lease type with a second form

A handle type has one form. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-keyed
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease keyed by @Workflow leases @Workflow idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 8, "column": 60}}
```

---

## Test: a lease type without a state

The state of a lease type is the record of its holder. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-stateless
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease leases @Workflow idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 30}}
```

---

## Test: a lease type of a stateless type

A type without state has no entries to lease. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-stateless-root
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow with id :Text max 8\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 8, "column": 48}}
```

---

## Test: a lease type with an abstract state

The record of the holder follows the rules of every state. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-abstract-state
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nabstract schema :Base as { holder: :Text max 8 }\nhandle @WorkflowLease of :Base leases @Workflow idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 9, "column": 26}}
```

---

## Test: a lease type of an attached type

An attached entry belongs to its root, which is what a lease covers. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-of-attached
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @Draft of :Workflow attached to @Workflow\nhandle @WorkflowLease of :WorkflowLease leases @Draft idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 9, "column": 48}}
```

---

## Test: a lease type of a keyed type

A type with a root cannot be leased. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-of-keyed
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @Draft of :Workflow keyed by @Workflow versioned by revision\nhandle @WorkflowLease of :WorkflowLease leases @Draft idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 9, "column": 48}}
```

---

## Test: a lease type of a lease type

A lease type has a root itself. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-of-lease
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @Draft of :WorkflowLease leases @Workflow idle 900s\nhandle @WorkflowLease of :WorkflowLease leases @Draft idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 9, "column": 48}}
```

---

## Test: a type keyed by a lease type

A lease type has a root itself, so it is none. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-as-root
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s\nhandle @Note of :Workflow keyed by @WorkflowLease\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 9, "column": 36}}
```

---

## Test: two lease types of one type

A type has at most one lease type, also across files; the second one is reported. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-second
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s\n", "handle @Other of :WorkflowLease leases @Workflow idle 900s\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 1, "column": 40, "source": "schema1.gess"}}
```

---

## Test: a pinned lease handle

A lease has no version to pin. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-pinned
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s\nwire schema :Seen as { lease: @WorkflowLease~ }\n"]
  handle: "WorkflowLease"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidHandle", "line": 9, "column": 31}}
```

---

## Test: the words of a lease type as names

`leases`, `idle` and `grace` stay names of fields, parameters and constants. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-words-as-names
schemaApi:
  sources: ["constant $leases be 255\nparameter idle: :Number\nwire schema :Grace as {\n  leases: :Number integer between 0 and $leases\n  idle: :Number integer between 0 and idle\n  grace: :Number integer between 0 and 255\n  sum: :Number computed by leases + idle - grace\n}\n"]
  root: "Grace"
  parameters: {"idle": "255"}
  encode: {"type": ":Grace", "entries": [{"key": "leases", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "idle", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "grace", "value": {"type": ":Number.int64", "value": "3"}}]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "010203"}}
```

---

## Test: a lease handle on the wire

A lease handle is written as that of its root: the root's id without a version. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-encode
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\nwire schema :Seen as { lease: @WorkflowLease, held: :List(@WorkflowLease) max 4 }\nmodel schema :Memory as { mine: @WorkflowLease optional, seen: :Map(@WorkflowLease → :Number) max 4 }\n"]
  root: "Seen"
  encode: {"type": ":Seen", "entries": [{"key": "lease", "value": {"type": ":Handle", "value": "@WorkflowLease:intro"}}, {"key": "held", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@WorkflowLease:intro"}, {"type": ":Handle", "value": "@WorkflowLease:outro"}]}}]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "25cd8d4eee4d25cd8d4eeeadbcd5d1c9bd01"}}
```

---

## Test: a network with a lease store

A lease type has an `owns` route of its own with every clause of a keyed type. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-network
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\nwire schema :World as { tick: :Number integer between 0 and 99 }\nnetwork :App as {\n  party account: :Boolean\n  server publishes :World latest\n  server owns @Workflow {\n    as @Workflow accepting changes from client where party.account visible where archived = false\n    as :WorkflowCard\n  }\n  server owns @WorkflowLease {\n    as @WorkflowLease sending state accepting changes from client where party.account visible where party.account\n    as :WorkflowBusy\n  }\n  client subscribes @WorkflowLease(:WorkflowBusy)\n}\n"]
  network: "App"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork App\nroute server publishes World latest 0 fb0509de7e52c38e\nparty account Boolean\nowns server Workflow 71d27a3a9be015de 5970c9ea7c9604fa accepting where (party account) visible (equal (field archived) (false))\nowns server Workflow 71d27a3a9be015de 5970c9ea7c9604fa as WorkflowCard e4a59c448943eef3\nowns server WorkflowLease 96c11f1626304b96 d1c4bbb14db2f41a sending accepting where (party account) visible (party account)\nowns server WorkflowLease 96c11f1626304b96 d1c4bbb14db2f41a as WorkflowBusy 77fbca7db8d8a7f4\nstore Workflow server Workflow a48c27f4d9ba2558 accepting\nstore Workflow server WorkflowCard fe176e908f43f839\nstore WorkflowLease server WorkflowLease 9fa3e3b8c35be43a sending accepting\nstore WorkflowLease server WorkflowBusy d1155528af59a966 subscribed\n", "hash": "f2da6503c4d254f9"}}
```

---

## Test: other times keep the network hash

Compare `lease-network`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-network-other-times
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 10s\nwire schema :World as { tick: :Number integer between 0 and 99 }\nnetwork :App as {\n  party account: :Boolean\n  server publishes :World latest\n  server owns @Workflow {\n    as @Workflow accepting changes from client where party.account visible where archived = false\n    as :WorkflowCard\n  }\n  server owns @WorkflowLease {\n    as @WorkflowLease sending state accepting changes from client where party.account visible where party.account\n    as :WorkflowBusy\n  }\n  client subscribes @WorkflowLease(:WorkflowBusy)\n}\n"]
  network: "App"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork App\nroute server publishes World latest 0 fb0509de7e52c38e\nparty account Boolean\nowns server Workflow 71d27a3a9be015de 5970c9ea7c9604fa accepting where (party account) visible (equal (field archived) (false))\nowns server Workflow 71d27a3a9be015de 5970c9ea7c9604fa as WorkflowCard e4a59c448943eef3\nowns server WorkflowLease 96c11f1626304b96 d1c4bbb14db2f41a sending accepting where (party account) visible (party account)\nowns server WorkflowLease 96c11f1626304b96 d1c4bbb14db2f41a as WorkflowBusy 77fbca7db8d8a7f4\nstore Workflow server Workflow a48c27f4d9ba2558 accepting\nstore Workflow server WorkflowCard fe176e908f43f839\nstore WorkflowLease server WorkflowLease 9fa3e3b8c35be43a sending accepting\nstore WorkflowLease server WorkflowBusy d1155528af59a966 subscribed\n", "hash": "f2da6503c4d254f9"}}
```

---

## Test: a keyed type gives the same network

A peer whose declaration says `keyed by` agrees on the network. Compare `lease-network`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-network-as-keyed
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease keyed by @Workflow\nwire schema :World as { tick: :Number integer between 0 and 99 }\nnetwork :App as {\n  party account: :Boolean\n  server publishes :World latest\n  server owns @Workflow {\n    as @Workflow accepting changes from client where party.account visible where archived = false\n    as :WorkflowCard\n  }\n  server owns @WorkflowLease {\n    as @WorkflowLease sending state accepting changes from client where party.account visible where party.account\n    as :WorkflowBusy\n  }\n  client subscribes @WorkflowLease(:WorkflowBusy)\n}\n"]
  network: "App"
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork App\nroute server publishes World latest 0 fb0509de7e52c38e\nparty account Boolean\nowns server Workflow 71d27a3a9be015de 5970c9ea7c9604fa accepting where (party account) visible (equal (field archived) (false))\nowns server Workflow 71d27a3a9be015de 5970c9ea7c9604fa as WorkflowCard e4a59c448943eef3\nowns server WorkflowLease 96c11f1626304b96 d1c4bbb14db2f41a sending accepting where (party account) visible (party account)\nowns server WorkflowLease 96c11f1626304b96 d1c4bbb14db2f41a as WorkflowBusy 77fbca7db8d8a7f4\nstore Workflow server Workflow a48c27f4d9ba2558 accepting\nstore Workflow server WorkflowCard fe176e908f43f839\nstore WorkflowLease server WorkflowLease 9fa3e3b8c35be43a sending accepting\nstore WorkflowLease server WorkflowBusy d1155528af59a966 subscribed\n", "hash": "f2da6503c4d254f9"}}
```

---

## Test: a lease type in the block of its root

A lease type is not attached to its root, so a block has no line for it. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-not-attached
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\nwire schema :World as { tick: :Number integer between 0 and 99 }\nnetwork :App as {\n  server publishes :World latest\n  server owns @Workflow {\n    as @Workflow\n    attached @WorkflowLease\n  }\n}\n"]
  network: "App"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 14, "column": 14}}
```

---

## Test: a network with a lease store alone

The owner of the leases needs the store of the leased type, whose rights a request for a lease needs. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-without-owned-root
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\nwire schema :World as { tick: :Number integer between 0 and 99 }\nnetwork :App as {\n  server publishes :World latest\n  server owns @WorkflowLease accepting changes from client\n}\n"]
  network: "App"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 12, "column": 15}}
```

---

## Test: a lease store of another owner

One side owns the workflows and their leases. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-of-another-owner
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\nwire schema :World as { tick: :Number integer between 0 and 99 }\nnetwork :App as {\n  server publishes :World latest\n  server owns @WorkflowLease accepting changes from client\n  client owns @Workflow accepting changes from server\n}\n"]
  network: "App"
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRoute", "line": 12, "column": 15}}
```

---

## Test: a lease entry in a store file

A store file holds the entries of a lease type under the ids of their roots, as those of a keyed type. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-store
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\n"]
  store: {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Workflow, @WorkflowLease)\n@Workflow { intro: [name: 'Intro', archived: false, steps: []] }\n@WorkflowLease { intro: [holder: 'Ann', since: 7] }\n"}], "stores": [{"types": ["Workflow", "WorkflowLease"], "roots": [{"name": "content", "path": "all.gesd"}]}]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"entries": [{"id": "intro", "handle": "@Workflow:intro", "origin": {"root": "content", "path": "all.gesd", "line": 2, "column": 13}, "value": {"type": ":Workflow", "entries": [{"key": "archived", "value": {"type": ":Boolean", "value": "false"}}, {"key": "name", "value": {"type": ":Text", "value": "Intro"}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}}, {"id": "intro", "handle": "@WorkflowLease:intro", "origin": {"root": "content", "path": "all.gesd", "line": 3, "column": 18}, "value": {"type": ":WorkflowLease", "entries": [{"key": "holder", "value": {"type": ":Text", "value": "Ann"}}, {"key": "since", "value": {"type": ":Number.int64", "value": "7"}}]}}]}}
```

---

## Test: a lease entry without its root

The entry's root names an entry. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: lease-store-without-root
schemaApi:
  sources: ["schema :Step as { title: :Text max 16 }\nschema :Workflow as { name: :Text max 16, archived: :Boolean, steps: :List(:Step) max 4 }\nprojection :WorkflowCard of :Workflow as { name }\nschema :WorkflowLease as { holder: :Text max 8, since: :Number integer between 0 and 9999 }\nprojection :WorkflowBusy of :WorkflowLease as { since }\ntype :WorkflowId as :Text max 16\nhandle @Workflow of :Workflow with id :WorkflowId versioned by revision without overwrite\nhandle @WorkflowLease of :WorkflowLease leases @Workflow idle 900s grace 60s\n"]
  store: {"files": [{"root": "content", "path": "all.gesd", "text": ":Store(@Workflow, @WorkflowLease)\n@Workflow { intro: [name: 'Intro', archived: false, steps: []] }\n@WorkflowLease { outro: [holder: 'Ann', since: 7] }\n"}], "stores": [{"types": ["Workflow", "WorkflowLease"], "roots": [{"name": "content", "path": "all.gesd"}]}]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "store.unknownReference", "location": {"root": "content", "path": "all.gesd", "line": 3, "column": 18}}]}}
```
