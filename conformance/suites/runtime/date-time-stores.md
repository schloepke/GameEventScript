---
formatVersion: 1
suiteId: runtime.date-time-stores
title: Date and time in stores
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, transactions, host, change-requests, time]
requires:
  optional: [temporal]
---

# Date and time in stores

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the verbs of a [transaction block](../../../specs/Language.md#transactions) on fields of the
[date and time types](../../../specs/Semantics/Time.md): in internal stores, on entries the host owns, as operations a block
sends and as operations of a change request the [change check](../../../specs/HostRuntime.md#change-checks) replays; then
store documents with these fields and `:host.now()` of the
[standard host library](../../../specs/Language.md#standard-host-library), which reads the
[wall clock](../../../specs/HostRuntime.md#wall-clock). The wall clock of every corpus host starts at 2026-12-16T09:00Z and
goes one second on at each reading.

---

## Test: verbs change date and time fields of an internal store

`set` casts Text in a form of the field's type, `add` and `subtract` take a Duration or a seconds Quantity as `+` and `-` do,
with months clamped to the month's end and a Time wrapping around midnight, `raise` and `lower` keep the later or earlier value,
and an arithmetic verb on a List field changes every element.

### Case description

```yaml
gesBlock: case
id: internal-verbs
sources:
  - name: internal-verbs.ges
    program: main
```

### Source code under test

```ges
module main
record :Task as { due: :Date default :Date('2026-01-31'), start: :DateTime, clock: :Time, stamp: :Instant, month: :YearMonth, week: :YearWeek, span: :Duration, dates: :List(:Date) max 3 default [] }
handle @Task of :Task with id :Number integer between 1 and 99
on Go {
  let t be transaction {
    add :Duration('P1M') to @Task(1).due
    set @Task(1).start to '2026-03-31T22:00'
    add :Duration('PT3H') to @Task(1).start
    set @Task(1).clock to '23:30'
    add 3600s to @Task(1).clock
    set @Task(1).stamp to '2026-12-16T09:00+01:00'
    subtract :Duration('PT30M') from @Task(1).stamp
    set @Task(1).month to '2026-11'
    add :Duration('P2M') to @Task(1).month
    set @Task(1).week to '2026-W52'
    add :Duration('P2W') to @Task(1).week
    set @Task(1).span to 90s
    add :Duration('PT30S') to @Task(1).span
    append '2026-05-01' to @Task(1).dates
    append :Date('2026-06-30') to @Task(1).dates
    add :Duration('P1D') to @Task(1).dates
    raise @Task(1).due to at least :Date('2026-03-01')
    lower @Task(1).due to at most :Date('2026-12-31')
    lower @Task(1).dates[2] to at most :Date('2026-06-15')
  }
  let task be @Task(1)
  emit Out(status: t.status, due: task.due, start: task.start, clock: task.clock, stamp: task.stamp, month: task.month, week: task.week, span: task.span, dates: task.dates)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args: []
    local:
      - { name: "Out", args: [{ name: "status", value: { type: ":Tag", value: "applied" } }, { name: "due", value: { type: ":Date", value: "2026-03-01" } }, { name: "start", value: { type: ":DateTime", value: "2026-04-01T01:00" } }, { name: "clock", value: { type: ":Time", value: "00:30" } }, { name: "stamp", value: { type: ":Instant", value: "2026-12-16T07:30Z" } }, { name: "month", value: { type: ":YearMonth", value: "2027-01" } }, { name: "week", value: { type: ":YearWeek", value: "2027-W01" } }, { name: "span", value: { type: ":Duration", value: "PT2M" } }, { name: "dates", value: { type: ":List", items: [{ type: ":Date", value: "2026-05-02" }, { type: ":Date", value: "2026-06-15" }] } }] }
```

---

## Test: a verb that makes no value of the type rejects the block

A Duration the type does not take, an operand of another kind, values that do not compare, Text in no form of the type and
a result outside the years 0001 to 9999 are `#typeMismatch`, and the block's other verb changes nothing.

### Case description

```yaml
gesBlock: case
id: internal-rejections
sources:
  - name: internal-rejections.ges
    program: main
```

### Source code under test

```ges
module main
record :Task as { due: :Date default :Date('2026-01-31'), start: :DateTime, clock: :Time, stamp: :Instant, month: :YearMonth, week: :YearWeek, span: :Duration, dates: :List(:Date) max 3 default [] }
handle @Task of :Task with id :Number integer between 1 and 99
on Fill {
  transaction { set @Task(1).span to :Duration('P1M'); set @Task(1).clock to '10:00' }
}
on Go {
  let t1 be transaction { set @Task(1).clock to '11:00'; add :Duration('PT1H') to @Task(1).due }
  let t2 be transaction { set @Task(1).clock to '11:00'; add 5 to @Task(1).due }
  let t3 be transaction { set @Task(1).clock to '11:00'; raise @Task(1).due to at least :DateTime('2026-03-01T10:00') }
  let t4 be transaction { set @Task(1).clock to '11:00'; raise @Task(1).span to at least :Duration('P30D') }
  let t5 be transaction { set @Task(1).clock to '11:00'; set @Task(1).due to '2026-13-01' }
  let t6 be transaction { set @Task(1).clock to '11:00'; set @Task(1).due to 20260101 }
  let t7 be transaction { set @Task(1).clock to '11:00'; add :Duration('P9000Y') to @Task(1).due }
  let t8 be transaction { set @Task(1).clock to '11:00'; subtract :Duration('P1D') from @Task(1).clock }
  let t9 be transaction { set @Task(1).clock to '11:00'; add '2026-01-01' to @Task(1).due }
  emit Out(reasons: [t1.reason, t2.reason, t3.reason, t4.reason, t5.reason, t6.reason, t7.reason, t8.reason, t9.reason], due: @Task(1).due, clock: @Task(1).clock)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args: []
    local: []
  go:
    input:
      args: []
    local:
      - { name: "Out", args: [{ name: "reasons", value: { type: ":List", items: [{ type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }] } }, { name: "due", value: { type: ":Date", value: "2026-01-31" } }, { name: "clock", value: { type: ":Time", value: "10:00" } }] }
```

---

## Test: verbs change date and time places of an owned entry

On an entry of an external type the host owns, `set` and `append` cast what they write to the type of the place, at a field,
at a List element and below a record; the arithmetic verbs work as in an internal store.

### Case description

```yaml
gesBlock: case
id: owned-verbs
sources:
  - name: owned-verbs.ges
    program: main
handles:
  schemas: ["schema :Stop as { clock: :Time, day: :Date optional }\nschema :Plan as { due: :Date between '2026-01-01' and '2030-12-31' optional, start: :DateTime optional, span: :Duration exact optional, period: :Duration calendar optional, stops: :List(:Stop) max 3 default [], days: :List(:Date) max 3 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Plan of :Plan with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Plan]
  access: { Plan: writable }
  answers:
    - { handle: "@Plan:1", document: ":Schema(:Plan)\ndue: '2026-01-31'\nstops: [:Record('Stop', [clock: :Time('10:00')])]\nwins: 0\n" }
```

### Source code under test

```ges
module main
on Write(plan as @Plan) {
  let t be transaction {
    set plan.due to '2026-02-10'
    add :Duration('P1M') to plan.due
    set plan.start to :DateTime('2026-03-01T10:00')
    add 5400s to plan.start
    set plan.span to 90s
    set plan.period to 'P1Y2M'
    append '2026-05-01' to plan.days
    set plan.days[1] to :DateTime('2026-05-02T08:00')
    add :Duration('P1D') to plan.days[1]
    set plan.stops[1].clock to '11:15'
    add :Duration('PT45M') to plan.stops[1].clock
    set plan.stops[1].day to '2026-W20-1'
  }
  emit Out(status: t.status, due: plan.due, start: plan.start, span: plan.span, period: plan.period, days: plan.days, stops: plan.stops as :Text)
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
      args:
        - { name: plan, value: { type: ":Handle", value: "@Plan:1" } }
    local:
      - { name: "Out", args: [{ name: "status", value: { type: ":Tag", value: "applied" } }, { name: "due", value: { type: ":Date", value: "2026-03-10" } }, { name: "start", value: { type: ":DateTime", value: "2026-03-01T11:30" } }, { name: "span", value: { type: ":Duration", value: "PT1M30S" } }, { name: "period", value: { type: ":Duration", value: "P1Y2M" } }, { name: "days", value: { type: ":List", items: [{ type: ":Date", value: "2026-05-03" }] } }, { name: "stops", value: { type: ":Text", value: "[:Record(\"Stop\", [clock: :Time(\"12:00\"), day: :Date(\"2026-05-11\")])]" } }] }
```

---

## Test: a verb on an owned entry that makes no value of the place rejects the block

Text in no form of the place's type and a value of another kind are `#typeMismatch` at the verb, also below a record and for
an appended element; a value outside the field's `between` and a calendar Duration in an `exact` field break the field's rule.

### Case description

```yaml
gesBlock: case
id: owned-rejections
sources:
  - name: owned-rejections.ges
    program: main
handles:
  schemas: ["schema :Stop as { clock: :Time, day: :Date optional }\nschema :Plan as { due: :Date between '2026-01-01' and '2030-12-31' optional, start: :DateTime optional, span: :Duration exact optional, period: :Duration calendar optional, stops: :List(:Stop) max 3 default [], days: :List(:Date) max 3 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Plan of :Plan with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Plan]
  access: { Plan: writable }
  answers:
    - { handle: "@Plan:1", document: ":Schema(:Plan)\ndue: '2026-01-31'\nstops: [:Record('Stop', [clock: :Time('10:00')])]\nwins: 0\n" }
```

### Source code under test

```ges
module main
on Reject(plan as @Plan) {
  let t1 be transaction { set plan.wins to 9; set plan.due to 'x' }
  let t2 be transaction { set plan.wins to 9; set plan.due to 5 }
  let t3 be transaction { set plan.wins to 9; set plan.due to :Date('2040-01-01') }
  let t4 be transaction { set plan.wins to 9; add :Duration('P10Y') to plan.due }
  let t5 be transaction { set plan.wins to 9; set plan.span to :Duration('P1D') }
  let t6 be transaction { set plan.wins to 9; add :Duration('PT1H') to plan.due }
  let t7 be transaction { set plan.wins to 9; raise plan.due to at least :Time('10:00') }
  let t8 be transaction { set plan.wins to 9; set plan.stops[1].clock to 'noon' }
  let t9 be transaction { set plan.wins to 9; append 7 to plan.days }
  let t10 be transaction { set plan.wins to 9; set plan.period to 90s }
  emit Out(reasons: [t1.reason, t2.reason, t3.reason, t4.reason, t5.reason, t6.reason, t7.reason, t8.reason, t9.reason, t10.reason], wins: plan.wins, due: plan.due)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| reject | Reject | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  reject:
    input:
      args:
        - { name: plan, value: { type: ":Handle", value: "@Plan:1" } }
    local:
      - { name: "Out", args: [{ name: "reasons", value: { type: ":List", items: [{ type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "fieldRule" }, { type: ":Tag", value: "fieldRule" }, { type: ":Tag", value: "fieldRule" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "typeMismatch" }, { type: ":Tag", value: "fieldRule" }] } }, { name: "wins", value: { type: ":Number.int64", value: "0" } }, { name: "due", value: { type: ":Date", value: "2026-01-31" } }] }
```

---

## Test: a routed verb sends its date and time operand and base

A block on a type another host owns sends the operand as the script made it, Text included, since the owner casts it; on a
type `without overwrite` a `set` carries the base of the field, which encodes the date's count in the field's range.

### Case description

```yaml
gesBlock: case
id: routed-verbs
sources:
  - name: routed-verbs.ges
    program: main
handles:
  schemas: ["schema :Stop as { clock: :Time, day: :Date optional }\nschema :Plan as { due: :Date between '2026-01-01' and '2030-12-31' optional, start: :DateTime optional, span: :Duration exact optional, period: :Duration calendar optional, stops: :List(:Stop) max 3 default [], days: :List(:Date) max 3 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Plan of :Plan with id :Number integer between 0 and 999 without overwrite\n"]
  resolvers: [Plan]
  caches: [Plan]
  access: { Plan: acceptsChanges }
  routes: { Plan: owner }
  answers:
    - { handle: "@Plan:1", document: ":Schema(:Plan)\ndue: '2026-01-31'\nstops: [:Record('Stop', [clock: :Time('10:00')])]\nwins: 0\n" }
```

### Source code under test

```ges
module main
on Write(plan as @Plan) {
  let seen be plan.due
  transaction {
    set plan.due to '2026-02-10'
    add :Duration('P1M') to plan.start
    raise plan.span to at least 90s
    set plan.stops[1].clock to :Time('11:15')
  }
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
      args:
        - { name: plan, value: { type: ":Handle", value: "@Plan:1" } }
    local: []
    changeSends:
      - { id: 1, route: "owner", operations: [{ verb: "set", type: "Plan", entry: "@Plan:1", path: "due", value: { type: ":Text", value: "2026-02-10" }, base: "bytes:3d00" }, { verb: "add", type: "Plan", entry: "@Plan:1", path: "start", value: { type: ":Duration", value: "P1M" } }, { verb: "raise", type: "Plan", entry: "@Plan:1", path: "span", value: { type: ":Quantity.int64", value: "90", unit: ":second" } }, { verb: "set", type: "Plan", entry: "@Plan:1", path: "stops[1].clock", value: { type: ":Time", value: "11:15" }, base: "bytes:00512502" }] }
```

---

## Test: the change check casts and computes date and time operands

The check replays each operation as the owner does: `set` casts Text to the field's type, `add` adds a Duration, and `raise`
keeps the later date. Text in no form of the type and a Duration the type does not take name their operation with
`#typeMismatch`, a date outside `between` breaks the field's rule, and a whole List of Text is no List of dates. The host
answers the same requests with the same reasons.

### Case description

```yaml
gesBlock: case
id: change-check
sources:
  - name: change-check.ges
    program: main
handles:
  schemas: ["schema :Stop as { clock: :Time, day: :Date optional }\nschema :Plan as { due: :Date between '2026-01-01' and '2030-12-31' optional, start: :DateTime optional, span: :Duration exact optional, period: :Duration calendar optional, stops: :List(:Stop) max 3 default [], days: :List(:Date) max 3 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Plan of :Plan with id :Number integer between 0 and 999\n"]
  resolvers: [Plan]
  access: { Plan: readOnly }
  participants:
    Plan: { reject: refused }
  answers:
    - { handle: "@Plan:1", document: ":Schema(:Plan)\ndue: '2026-01-31'\nstops: [:Record('Stop', [clock: :Time('10:00')])]\nwins: 0\n" }
stepActions:
  read:
    - checkChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Plan, entry: "@Plan:1", path: due, value: "'2026-02-10'" }
          - { verb: add, type: Plan, entry: "@Plan:1", path: due, value: ":Duration('P1M')" }
          - { verb: set, type: Plan, entry: "@Plan:1", path: span, value: "90s" }
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Plan, entry: "@Plan:1", path: wins, value: "1" }
          - { verb: set, type: Plan, entry: "@Plan:1", path: due, value: "'2026-13-01'" }
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: add, type: Plan, entry: "@Plan:1", path: due, value: ":Duration('PT1H')" }
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: raise, type: Plan, entry: "@Plan:1", path: due, value: ":Date('2027-01-01')" }
          - { verb: set, type: Plan, entry: "@Plan:1", path: "stops[1].day", value: "'2026-05-11'" }
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Plan, entry: "@Plan:1", path: due, value: ":Date('2040-01-01')" }
      expectResult: true
    - checkChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Plan, entry: "@Plan:1", path: "days", value: "['2026-05-01']" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 1
        operations:
          - { verb: set, type: Plan, entry: "@Plan:1", path: due, value: "'2026-02-10'" }
          - { verb: add, type: Plan, entry: "@Plan:1", path: due, value: ":Duration('P1M')" }
          - { verb: set, type: Plan, entry: "@Plan:1", path: span, value: "90s" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 2
        operations:
          - { verb: set, type: Plan, entry: "@Plan:1", path: wins, value: "1" }
          - { verb: set, type: Plan, entry: "@Plan:1", path: due, value: "'2026-13-01'" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 3
        operations:
          - { verb: add, type: Plan, entry: "@Plan:1", path: due, value: ":Duration('PT1H')" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 4
        operations:
          - { verb: raise, type: Plan, entry: "@Plan:1", path: due, value: ":Date('2027-01-01')" }
          - { verb: set, type: Plan, entry: "@Plan:1", path: "stops[1].day", value: "'2026-05-11'" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 5
        operations:
          - { verb: set, type: Plan, entry: "@Plan:1", path: due, value: ":Date('2040-01-01')" }
      expectResult: true
    - submitChangeRequest:
        author: 2
        transaction: 6
        operations:
          - { verb: set, type: Plan, entry: "@Plan:1", path: "days", value: "['2026-05-01']" }
      expectResult: true
```

### Source code under test

```ges
module main
on Read(plan as @Plan) { emit Out(due: plan.due) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| read | Read | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  read:
    input:
      args:
        - { name: plan, value: { type: ":Handle", value: "@Plan:1" } }
    local:
      - { name: Out, args: [{ name: due, value: { type: ":Date", value: "2026-01-31" } }] }
    changeChecks:
      - { status: "accepted", entries: [{ entry: "@Plan:1", current: { type: ":Plan", entries: [{ key: "days", value: { type: ":List", items: [] } }, { key: "due", value: { type: ":Date", value: "2026-01-31" } }, { key: "stops", value: { type: ":List", items: [{ type: ":Stop", entries: [{ key: "clock", value: { type: ":Time", value: "10:00" } }] }] } }, { key: "wins", value: { type: ":Number.int64", value: "0" } }] }, proposed: { type: ":Plan", entries: [{ key: "days", value: { type: ":List", items: [] } }, { key: "due", value: { type: ":Date", value: "2026-03-10" } }, { key: "span", value: { type: ":Duration", value: "PT1M30S" } }, { key: "stops", value: { type: ":List", items: [{ type: ":Stop", entries: [{ key: "clock", value: { type: ":Time", value: "10:00" } }] }] } }, { key: "wins", value: { type: ":Number.int64", value: "0" } }] }, fields: ["due", "span"] }] }
      - { status: "rejected", reason: "typeMismatch", issues: [{ operation: 1, detail: "typeMismatch" }], entries: [] }
      - { status: "rejected", reason: "typeMismatch", issues: [{ operation: 0, detail: "typeMismatch" }], entries: [] }
      - { status: "accepted", entries: [{ entry: "@Plan:1", current: { type: ":Plan", entries: [{ key: "days", value: { type: ":List", items: [] } }, { key: "due", value: { type: ":Date", value: "2026-01-31" } }, { key: "stops", value: { type: ":List", items: [{ type: ":Stop", entries: [{ key: "clock", value: { type: ":Time", value: "10:00" } }] }] } }, { key: "wins", value: { type: ":Number.int64", value: "0" } }] }, proposed: { type: ":Plan", entries: [{ key: "days", value: { type: ":List", items: [] } }, { key: "due", value: { type: ":Date", value: "2027-01-01" } }, { key: "stops", value: { type: ":List", items: [{ type: ":Stop", entries: [{ key: "clock", value: { type: ":Time", value: "10:00" } }, { key: "day", value: { type: ":Date", value: "2026-05-11" } }] }] } }, { key: "wins", value: { type: ":Number.int64", value: "0" } }] }, fields: ["due", "stops[1].day"] }] }
      - { status: "rejected", reason: "fieldRule", issues: [{ operation: 0, detail: "fieldRule" }], entries: [] }
      - { status: "rejected", reason: "fieldRule", issues: [{ operation: 0, detail: "fieldRule" }], entries: [] }
    changeProposals:
      - { id: 1, author: 2, transaction: 1, entries: [{ entry: "@Plan:1", current: { type: ":Plan", entries: [{ key: "days", value: { type: ":List", items: [] } }, { key: "due", value: { type: ":Date", value: "2026-01-31" } }, { key: "stops", value: { type: ":List", items: [{ type: ":Stop", entries: [{ key: "clock", value: { type: ":Time", value: "10:00" } }] }] } }, { key: "wins", value: { type: ":Number.int64", value: "0" } }] }, proposed: { type: ":Plan", entries: [{ key: "days", value: { type: ":List", items: [] } }, { key: "due", value: { type: ":Date", value: "2026-03-10" } }, { key: "span", value: { type: ":Duration", value: "PT1M30S" } }, { key: "stops", value: { type: ":List", items: [{ type: ":Stop", entries: [{ key: "clock", value: { type: ":Time", value: "10:00" } }] }] } }, { key: "wins", value: { type: ":Number.int64", value: "0" } }] }, fields: ["due", "span"] }] }
      - { id: 4, author: 2, transaction: 4, entries: [{ entry: "@Plan:1", current: { type: ":Plan", entries: [{ key: "days", value: { type: ":List", items: [] } }, { key: "due", value: { type: ":Date", value: "2026-01-31" } }, { key: "stops", value: { type: ":List", items: [{ type: ":Stop", entries: [{ key: "clock", value: { type: ":Time", value: "10:00" } }] }] } }, { key: "wins", value: { type: ":Number.int64", value: "0" } }] }, proposed: { type: ":Plan", entries: [{ key: "days", value: { type: ":List", items: [] } }, { key: "due", value: { type: ":Date", value: "2027-01-01" } }, { key: "stops", value: { type: ":List", items: [{ type: ":Stop", entries: [{ key: "clock", value: { type: ":Time", value: "10:00" } }, { key: "day", value: { type: ":Date", value: "2026-05-11" } }] }] } }, { key: "wins", value: { type: ":Number.int64", value: "0" } }] }, fields: ["due", "stops[1].day"] }] }
    changeAnswers:
      - { id: 1, author: 2, transaction: 1, status: "rejected", reason: "refused" }
      - { id: 2, author: 2, transaction: 2, status: "rejected", reason: "typeMismatch", issues: [{ operation: 1, detail: "typeMismatch" }] }
      - { id: 3, author: 2, transaction: 3, status: "rejected", reason: "typeMismatch", issues: [{ operation: 0, detail: "typeMismatch" }] }
      - { id: 4, author: 2, transaction: 4, status: "rejected", reason: "refused" }
      - { id: 5, author: 2, transaction: 5, status: "rejected", reason: "fieldRule", issues: [{ operation: 0, detail: "fieldRule" }] }
      - { id: 6, author: 2, transaction: 6, status: "rejected", reason: "fieldRule", issues: [{ operation: 0, detail: "fieldRule" }] }
```

---

## Test: printed stores with date and time fields load back

A store document reads the date and time fields of a state schema from quoted ISO text and of a Program's record from their
constructor forms; the printed stores load back into the same entries.

### Case description

```yaml
gesBlock: case
id: store-documents
sources:
  - name: store-documents.ges
    program: main
handles:
  schemas: ["schema :Stop as { clock: :Time, day: :Date optional }\nschema :Plan as { due: :Date between '2026-01-01' and '2030-12-31' optional, start: :DateTime optional, span: :Duration exact optional, period: :Duration calendar optional, stops: :List(:Stop) max 3 default [], days: :List(:Date) max 3 default [], wins: :Number integer between 0 and 100 default 0 }\nhandle @Plan of :Plan with id :Number integer between 0 and 999\n"]
  resolvers: []
  sources: [Plan]
  access: { Plan: writable }
  lists:
    - type: "Plan"
      handles: []
  answers: []
stepActions:
  look:
    - loadStores: { document: ":Store(@Plan)\n4: [due: '2026-02-10', start: '2026-03-01T10:00', span: 'PT1M30S', period: 'P1Y2M', days: ['2026-05-01'], stops: [[clock: '11:15', day: '2026-05-11']]]\n" }
      expectResult: true
    - loadStores: { document: ":Store(@Task)\n1: [due: :Date('2026-02-10'), span: :Duration('P1D')]\n" }
      expectResult: true
    - printStores: {}
      expectResult: true
    - resetHost: host
      expectResult: true
    - startHost: host
      expectResult: true
    - loadStores: { printed: true }
      expectResult: true
```

### Source code under test

```ges
module main
record :Task as { due: :Date default :Date('2026-01-31'), start: :DateTime, clock: :Time, stamp: :Instant, month: :YearMonth, week: :YearWeek, span: :Duration, dates: :List(:Date) max 3 default [] }
handle @Task of :Task with id :Number integer between 1 and 99
on Look(plan as @Plan) {
  emit Out(due: plan.due, start: plan.start, span: plan.span, period: plan.period, days: plan.days, stop: plan.stops[1] as :Text, task: @Task(1).due, taskSpan: @Task(1).span)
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
      args:
        - { name: plan, value: { type: ":Handle", value: "@Plan:4" } }
    local:
      - { name: "Out", args: [{ name: "due", value: { type: ":Date", value: "2026-02-10" } }, { name: "start", value: { type: ":DateTime", value: "2026-03-01T10:00" } }, { name: "span", value: { type: ":Duration", value: "PT1M30S" } }, { name: "period", value: { type: ":Duration", value: "P1Y2M" } }, { name: "days", value: { type: ":List", items: [{ type: ":Date", value: "2026-05-01" }] } }, { name: "stop", value: { type: ":Text", value: ":Record(\"Stop\", [clock: :Time(\"11:15\"), day: :Date(\"2026-05-11\")])" } }, { name: "task", value: { type: ":Date", value: "2026-02-10" } }, { name: "taskSpan", value: { type: ":Duration", value: "P1D" } }] }
```

---

## Test: the host reads its wall clock once per logical message

Every call of `:host.now()` in one logical message, in each of its handlers, gives the same `:Instant`; the next message
that calls it reads the clock again, and a message that does not call it reads nothing.

### Case description

```yaml
gesBlock: case
id: host-now
sources:
  - name: host-now.ges
    program: main
```

### Source code under test

```ges
module main
on Tick { emit First(now: :host.now(), again: :host.now()) }
on Tick { emit Second(now: :host.now(), iso: :host.now().iso, type: type of :host.now(), elapsed: :host.now() - :Instant('2026-12-16T09:00Z')) }
on Quiet { emit Still() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| tick | Tick | completion | |
| quiet | Quiet | completion | |
| again | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  tick:
    input:
      args: []
    local:
      - { name: "First", args: [{ name: "now", value: { type: ":Instant", value: "2026-12-16T09:00Z" } }, { name: "again", value: { type: ":Instant", value: "2026-12-16T09:00Z" } }] }
      - { name: "Second", args: [{ name: "now", value: { type: ":Instant", value: "2026-12-16T09:00Z" } }, { name: "iso", value: { type: ":Text", value: "2026-12-16T09:00Z" } }, { name: "type", value: { type: ":Type", value: ":Instant" } }, { name: "elapsed", value: { type: ":Duration", value: "PT0S" } }] }
  quiet:
    input:
      args: []
    local:
      - { name: "Still", args: [] }
  again:
    input:
      args: []
    local:
      - { name: "First", args: [{ name: "now", value: { type: ":Instant", value: "2026-12-16T09:00:01Z" } }, { name: "again", value: { type: ":Instant", value: "2026-12-16T09:00:01Z" } }] }
      - { name: "Second", args: [{ name: "now", value: { type: ":Instant", value: "2026-12-16T09:00:01Z" } }, { name: "iso", value: { type: ":Text", value: "2026-12-16T09:00:01Z" } }, { name: "type", value: { type: ":Type", value: ":Instant" } }, { name: "elapsed", value: { type: ":Duration", value: "PT1S" } }] }
```
