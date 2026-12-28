---
formatVersion: 1
suiteId: runtime.function-calls
title: Calls of exported functions through a host
kind: scriptApi
level: scenario
categories: [conformance]
tags: [functions, host, transactions]
---

# Calls of exported functions through a host

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the [calls of exported functions through a host](../../../specs/HostRuntime.md#function-calls-of-a-host): a
call is one transaction, whose blocks are checked one by one and committed once, and what it sends and sets waits for that
commit. Each step makes its calls before it receives its message.

---

## Test: a call reads, changes and sends, and gives its value

A call without a pump has its value at once. It reads and changes the stores as a handler does, and its message waits in the
queue until the host pumps. The observer hears the call around its commit and its sends.

### Case description

```yaml
gesBlock: case
id: function-call-changes-a-store
requires:
  optional: [function-calls]
sources:
  - name: function-call-changes-a-store.ges
    program: main
stepActions:
  calls:
    - {"callFunction": {"name": "make", "labels": ["_"], "args": ["@Unit:1"]}, "expectResult": "completed 1"}
    - {"callFunction": {"name": "absorb", "labels": ["_", "damage"], "args": ["@Unit:1", "5"]}, "expectResult": "completed 2"}
    - {"callFunction": {"name": "hp", "labels": ["_"], "args": ["@Unit:1"]}, "expectResult": "completed 8"}
    - {"callFunction": {"name": "absorb", "labels": ["_", "damage"], "args": ["@Unit:1", "2"]}, "expectResult": "completed 0"}
    - {"callFunction": {"name": "absorb", "labels": ["_", "damage"], "args": ["@Unit:1", "12"]}, "expectResult": "completed 9"}
    - {"callFunction": {"name": "hp", "labels": ["_"], "args": ["@Unit:1"]}, "expectResult": "completed 0"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function absorb(_ unit as @Unit, damage as :Number) {
  let past be damage - unit.armor
  let through be past when past > 0 otherwise 0
  transaction { subtract through from unit.hp }
  if unit.hp = 0 { emit Died(unit: unit) }
  return through
}
export function make(_ unit as @Unit) {
  let t be transaction { set unit.name to 'scout' }
  return t.@id
}
export function hp(_ unit as @Unit) be unit.hp
on Died(unit) { emit Buried(hp: unit.hp) }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| calls | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  calls:
    local:
      - {"name": "Died", "tags": [], "args": [{"name": "unit", "value": {"type": ":Handle", "value": "@Unit:1"}}]}
      - {"name": "Buried", "tags": [], "args": [{"name": "hp", "value": {"type": ":Number.int64", "value": "0"}}]}
    trace:
      - {"event": "functionStarted", "function": "make(_)"}
      - {"event": "transactionCommitted", "id": "1", "delta": 39}
      - {"event": "functionCompleted", "function": "make(_)", "status": "completed", "steps": 66}
      - {"event": "functionStarted", "function": "absorb(_,damage)"}
      - {"event": "transactionCommitted", "id": "2", "delta": 0}
      - {"event": "functionCompleted", "function": "absorb(_,damage)", "status": "completed", "steps": 50}
      - {"event": "functionStarted", "function": "hp(_)"}
      - {"event": "functionCompleted", "function": "hp(_)", "status": "completed", "steps": 4}
      - {"event": "functionStarted", "function": "absorb(_,damage)"}
      - {"event": "transactionCommitted", "id": "3", "delta": 0}
      - {"event": "functionCompleted", "function": "absorb(_,damage)", "status": "completed", "steps": 49}
      - {"event": "functionStarted", "function": "absorb(_,damage)"}
      - {"event": "transactionCommitted", "id": "4", "delta": 0}
      - {"event": "emit", "message": {"name": "Died", "tags": [], "args": [{"name": "unit", "value": {"type": ":Handle", "value": "@Unit:1"}}]}, "id": "1", "accepted": true}
      - {"event": "functionCompleted", "function": "absorb(_,damage)", "status": "completed", "steps": 51}
      - {"event": "functionStarted", "function": "hp(_)"}
      - {"event": "functionCompleted", "function": "hp(_)", "status": "completed", "steps": 4}
      - {"event": "dispatchStarted", "message": {"name": "Died", "tags": [], "args": [{"name": "unit", "value": {"type": ":Handle", "value": "@Unit:1"}}]}, "id": "1", "signatureId": "Died(unit)"}
      - {"event": "emit", "message": {"name": "Buried", "tags": [], "args": [{"name": "hp", "value": {"type": ":Number.int64", "value": "0"}}]}, "id": "0", "accepted": false}
      - {"event": "dispatchCompleted", "message": {"name": "Died", "tags": [], "args": [{"name": "unit", "value": {"type": ":Handle", "value": "@Unit:1"}}]}, "id": "1", "signatureId": "Died(unit)"}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "2", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "2", "signatureId": "Tick()"}
```

---

## Test: each block of a call is checked at once and all commit together

A later block and a later read see what the blocks before them left. A rejected block takes back its own changes only, also in an
entry an earlier block changed, and the function reads its result. The accepted blocks share one transaction id, the rejected one has
its own, and the commit writer hears one commit.

### Case description

```yaml
gesBlock: case
id: function-call-is-one-transaction
requires:
  optional: [function-calls, commit-writer]
sources:
  - name: function-call-is-one-transaction.ges
    program: main
handles:
  schemas: ["schema :Order as { name: :Text max 16 default 'new', total: :Number integer between 0 and 100 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\n"]
  resolvers: []
  storage: [Order]
  access: { Order: writable }
  listeners: { Order: record }
  commitWriter: [write]
stepActions:
  call:
    - {"callFunction": {"name": "run", "labels": ["_", "two"], "args": ["@Order:1", "@Order:2"]}, "expectResult": "completed [3, 5, \"new\", nothing, 2, 1, #applied, 2, #fieldRule, true, #rejected]"}
    - {"callFunction": {"name": "log", "labels": ["_"], "args": ["1"]}, "expectResult": "completed [#applied, nothing, 1]"}
    - {"callFunction": {"name": "log", "labels": ["_"], "args": ["2"]}, "expectResult": "completed [#rejected, #fieldRule, 1]"}
```

### Source code under test

```ges
record :Tally as { count: :Number default 0 }
handle @Tally of :Tally with id :Number integer between 1 and 9
export function run(_ one as @Order, two as @Order) {
  let a be transaction { set one.total to 3; add 1 to @Tally(1).count }
  let seen be one.total
  let b be transaction { set two.total to 4; set one.total to 200; set one.name to 'lost' }
  let c be transaction { add 2 to one.total; add 1 to @Tally(1).count }
  return [seen, one.total, one.name, two.total, @Tally(1).count, a.@id, a.status, b.@id, b.reason, c.@id = a.@id, @Transaction(b.@id).status]
}
export function log(_ id) be [@Transaction(id).status, @Transaction(id).reason, @Tally[:count]]
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
    storeChanges:
      - {"type": "Order", "created": ["@Order:1"], "changed": [], "removed": []}
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "name", "value": {"type": ":Text", "value": "new"}}, {"key": "total", "value": {"type": ":Number.int64", "value": "5"}}]}, "revision": 1}]}
    trace:
      - {"event": "functionStarted", "function": "run(_,two)"}
      - {"event": "transactionCommitted", "id": "1", "delta": 53}
      - {"event": "transactionRejected", "id": "2", "reason": "fieldRule"}
      - {"event": "functionCompleted", "function": "run(_,two)", "status": "completed", "steps": 70}
      - {"event": "functionStarted", "function": "log(_)"}
      - {"event": "functionCompleted", "function": "log(_)", "status": "completed", "steps": 11}
      - {"event": "functionStarted", "function": "log(_)"}
      - {"event": "functionCompleted", "function": "log(_)", "status": "completed", "steps": 11}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "1", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "1", "signatureId": "Tick()"}
```

---

## Test: a failure, a limit and a fault undo the whole call

A call that ends otherwise than with a value changes nothing, sends nothing and takes no transaction id, whether it returns a
failure, reaches its step limit or faults. The next transaction has the id the first would have had. The observer hears the rejected
blocks of an undone call with the id 0.

### Case description

```yaml
gesBlock: case
id: function-call-undone
requires:
  optional: [function-calls]
sources:
  - name: function-call-undone.ges
    program: main
stepActions:
  undone:
    - {"callFunction": {"name": "change", "labels": ["_"], "args": ["1"]}, "expectResult": "failed #broken [mode: 1]"}
    - {"callFunction": {"name": "change", "labels": ["_"], "args": ["2"], "stepLimit": 1000}, "expectResult": "limitReached runtime.functionLimitReached MaxExecutionSteps"}
    - {"callFunction": {"name": "change", "labels": ["_"], "args": ["3"]}, "expectResult": "faulted test.declaredFault"}
  done:
    - {"callFunction": {"name": "next"}, "expectResult": "completed [1, 1, nothing]"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function change(_ mode) {
  transaction { set @Unit(1).hp to 1; set @Unit(2).name to 'x' }
  transaction { set @Unit(2).hp to 7; set @Unit(1).hp to 'x' }
  emit Seen(mode: mode)
  emit after 1s named 'later' Seen(mode: mode)
  if mode = 1 { fail #broken with [mode: mode] }
  if mode = 2 { for i from 1 to 5000 { let x be i } }
  if mode = 3 { return :test.declaredFault() }
  return mode
}
export function next() {
  let t be transaction { set @Unit(3).hp to 5 }
  return [t.@id, @Unit[:count], @Unit(1).hp]
}
export function cancelled() be 1
on Seen(mode) { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| undone | Tick | completion | |
| done | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  undone:
    local: []
    runtimeLimits: {"include": [{"name": "MaxExecutionSteps", "limit": 1000}]}
    diagnostics:
      - {"phase": "runtime", "code": "test.declaredFault"}
    trace:
      - {"event": "functionStarted", "function": "change(_)"}
      - {"event": "transactionRejected", "id": "0", "reason": "typeMismatch"}
      - {"event": "functionCompleted", "function": "change(_)", "status": "failed", "steps": 128}
      - {"event": "functionStarted", "function": "change(_)"}
      - {"event": "runtimeLimit", "runtimeLimit": {"name": "MaxExecutionSteps", "limit": 1000}}
      - {"event": "transactionRejected", "id": "0", "reason": "typeMismatch"}
      - {"event": "functionCompleted", "function": "change(_)", "status": "limitReached", "steps": 1000}
      - {"event": "functionStarted", "function": "change(_)"}
      - {"event": "diagnostic", "diagnostic": {"phase": "runtime", "code": "test.declaredFault"}}
      - {"event": "transactionRejected", "id": "0", "reason": "typeMismatch"}
      - {"event": "functionCompleted", "function": "change(_)", "status": "faulted", "steps": 104}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "1", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "1", "signatureId": "Tick()"}
  done:
    local: []
    trace:
      - {"event": "functionStarted", "function": "next()"}
      - {"event": "transactionCommitted", "id": "1", "delta": 37}
      - {"event": "functionCompleted", "function": "next()", "status": "completed", "steps": 50}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "2", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "2", "signatureId": "Tick()"}
```

---

## Test: sends wait until the call completes and keep their order

Messages, publications and delayed sends reach the host in the order of the function, after its commit. The answers the function read
are those of a handler, also for a message nobody receives.

### Case description

```yaml
gesBlock: case
id: function-call-sends-in-order
requires:
  optional: [function-calls]
sources:
  - name: function-call-sends-in-order.ges
    program: main
publishSink: accept
stepActions:
  call:
    - {"callFunction": {"name": "send"}, "expectResult": "completed nothing"}
  later:
    - {"advanceMicroseconds": "1000000"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function send() {
  emit First(hp: @Unit(1).hp)
  let p be publish Second()
  transaction { set @Unit(1).hp to 4 }
  let d be emit after 1s Third()
  emit Nobody()
  emit Fourth(p: p, d: d)
}
on First(hp) { emit Got(n: 1, now: @Unit(1).hp) }
on Second { }
on Third { }
on Fourth(p, d) { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |
| later | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local:
      - {"name": "First", "tags": [], "args": [{"name": "hp", "value": {"type": ":Nothing"}}]}
      - {"name": "Second", "tags": [], "args": []}
      - {"name": "Third", "tags": [], "args": []}
      - {"name": "Nobody", "tags": [], "args": []}
      - {"name": "Fourth", "tags": [], "args": [{"name": "p", "value": {"type": ":Boolean", "value": "true"}}, {"name": "d", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Got", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "now", "value": {"type": ":Number.int64", "value": "4"}}]}
    outbound:
      - {"name": "Second", "tags": [], "args": []}
    trace:
      - {"event": "functionStarted", "function": "send()"}
      - {"event": "transactionCommitted", "id": "1", "delta": 37}
      - {"event": "emit", "message": {"name": "First", "tags": [], "args": [{"name": "hp", "value": {"type": ":Nothing"}}]}, "id": "1", "accepted": true}
      - {"event": "publish", "message": {"name": "Second", "tags": [], "args": []}, "id": "2", "result": {"localAccepted": true, "outboundAttempted": true, "outboundAccepted": true, "anyAccepted": true}}
      - {"event": "scheduled", "message": {"name": "Third", "tags": [], "args": []}, "id": "3", "deadline": "1000000", "publish": false}
      - {"event": "emit", "message": {"name": "Third", "tags": [], "args": []}, "id": "3", "accepted": true}
      - {"event": "emit", "message": {"name": "Nobody", "tags": [], "args": []}, "id": "0", "accepted": false}
      - {"event": "emit", "message": {"name": "Fourth", "tags": [], "args": [{"name": "p", "value": {"type": ":Boolean", "value": "true"}}, {"name": "d", "value": {"type": ":Boolean", "value": "true"}}]}, "id": "4", "accepted": true}
      - {"event": "functionCompleted", "function": "send()", "status": "completed", "steps": 75}
      - {"event": "dispatchStarted", "message": {"name": "First", "tags": [], "args": [{"name": "hp", "value": {"type": ":Nothing"}}]}, "id": "1", "signatureId": "First(hp)"}
      - {"event": "emit", "message": {"name": "Got", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "now", "value": {"type": ":Number.int64", "value": "4"}}]}, "id": "0", "accepted": false}
      - {"event": "dispatchCompleted", "message": {"name": "First", "tags": [], "args": [{"name": "hp", "value": {"type": ":Nothing"}}]}, "id": "1", "signatureId": "First(hp)"}
      - {"event": "dispatchStarted", "message": {"name": "Second", "tags": [], "args": []}, "id": "2", "signatureId": "Second()"}
      - {"event": "dispatchCompleted", "message": {"name": "Second", "tags": [], "args": []}, "id": "2", "signatureId": "Second()"}
      - {"event": "dispatchStarted", "message": {"name": "Fourth", "tags": [], "args": [{"name": "p", "value": {"type": ":Boolean", "value": "true"}}, {"name": "d", "value": {"type": ":Boolean", "value": "true"}}]}, "id": "4", "signatureId": "Fourth(p,d)"}
      - {"event": "dispatchCompleted", "message": {"name": "Fourth", "tags": [], "args": [{"name": "p", "value": {"type": ":Boolean", "value": "true"}}, {"name": "d", "value": {"type": ":Boolean", "value": "true"}}]}, "id": "4", "signatureId": "Fourth(p,d)"}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "5", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "5", "signatureId": "Tick()"}
  later:
    local: []
    trace:
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "6", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "6", "signatureId": "Tick()"}
      - {"event": "dispatchStarted", "message": {"name": "Third", "tags": [], "args": []}, "id": "3", "signatureId": "Third()"}
      - {"event": "dispatchCompleted", "message": {"name": "Third", "tags": [], "args": []}, "id": "3", "signatureId": "Third()"}
```

---

## Test: a held send keeps its place in the queue

With three places a call holds three messages; the fourth send finds the queue full and only its statement form lets the call go on.
A cancel in the call gives back the place of a timer it set. What waits in the queue counts as well.

### Case description

```yaml
gesBlock: case
id: function-call-reserves-places
requires:
  optional: [function-calls]
sources:
  - name: function-call-reserves-places.ges
    program: main
runtimeLimits: { maxQueuedMessages: 3 }
stepActions:
  three:
    - {"callFunction": {"name": "fill", "labels": ["_"], "args": ["3"]}, "expectResult": "completed 3"}
  strict:
    - {"callFunction": {"name": "strict", "labels": ["_"], "args": ["4"]}, "expectResult": "limitReached runtime.functionLimitReached MaxQueuedMessages"}
    - {"callFunction": {"name": "strict", "labels": ["_"], "args": ["2"]}, "expectResult": "completed 2"}
    - {"callFunction": {"name": "strict", "labels": ["_"], "args": ["2"]}, "expectResult": "limitReached runtime.functionLimitReached MaxQueuedMessages"}
  timers:
    - {"callFunction": {"name": "swap"}, "expectResult": "completed [true, true, true, true, true, false, true]"}
    - {"callFunction": {"name": "clear"}, "expectResult": "completed [true, false, true, false]"}
    - {"callFunction": {"name": "strict", "labels": ["_"], "args": ["3"]}, "expectResult": "completed 3"}
```

### Source code under test

```ges
export function fill(_ n) {
  for i from 1 to n { emit Ping(n: i) }
  return n
}
export function strict(_ n) {
  for i from 1 to n { let ok be emit Ping(n: i) }
  return n
}
export function swap() {
  let a be emit after 1s named 'a' Ping(n: 1)
  let b be emit after 1s named 'b' Ping(n: 2)
  let c be emit after 1s named 'c' Ping(n: 3)
  let again be emit after 2s named 'a' Ping(n: 4)
  let gone be cancel 'b'
  let twice be cancel 'b'
  let d be emit after 1s Ping(n: 5)
  return [a, b, c, again, gone, twice, d]
}
export function clear() {
  let named be cancel named
  let second be cancel named
  let all be cancel all
  let none be cancel all
  return [named, second, all, none]
}
on Ping(n) { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| three | Tick | completion | |
| strict | Tick | completion | |
| timers | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  three:
    local:
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "2"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "3"}}]}
    runtimeLimits: {"include": [{"name": "MaxQueuedMessages", "limit": 3}]}
    accepted: false
  strict:
    local:
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "2"}}]}
    runtimeLimits: {"include": [{"name": "MaxQueuedMessages", "limit": 3}, {"name": "MaxQueuedMessages", "limit": 3}]}
  timers:
    local:
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "2"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "3"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "4"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "5"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "2"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "3"}}]}
    runtimeLimits: {"include": [{"name": "MaxQueuedMessages", "limit": 3}]}
    accepted: false
```

---

## Test: a send statement that finds the queue full drops its message

The call completes, and the release reports the dropped message as the host reports one of a handler, although a cancel has made room by
then.

### Case description

```yaml
gesBlock: case
id: function-call-drops-a-statement
requires:
  optional: [function-calls]
sources:
  - name: function-call-drops-a-statement.ges
    program: main
runtimeLimits: { maxQueuedMessages: 2 }
stepActions:
  call:
    - {"callFunction": {"name": "fill"}, "expectResult": "completed true"}
```

### Source code under test

```ges
export function fill() {
  emit after 1s named 'a' Ping(n: 1)
  emit Ping(n: 2)
  emit Ping(n: 3)
  let gone be cancel 'a'
  return gone
}
on Ping(n) { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local:
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "2"}}]}
      - {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "3"}}]}
    runtimeLimits: {"include": [{"name": "MaxQueuedMessages", "limit": 2}]}
    trace:
      - {"event": "functionStarted", "function": "fill()"}
      - {"event": "scheduled", "message": {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}]}, "id": "1", "deadline": "1000000", "publish": false, "name": "'a'", "period": "0"}
      - {"event": "emit", "message": {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "1"}}]}, "id": "1", "accepted": true}
      - {"event": "emit", "message": {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "2"}}]}, "id": "2", "accepted": true}
      - {"event": "runtimeLimit", "runtimeLimit": {"name": "MaxQueuedMessages", "limit": 2}}
      - {"event": "emit", "message": {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "3"}}]}, "id": "0", "accepted": false}
      - {"event": "discarded", "id": "1"}
      - {"event": "functionCompleted", "function": "fill()", "status": "completed", "steps": 12}
      - {"event": "dispatchStarted", "message": {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "2"}}]}, "id": "2", "signatureId": "Ping(n)"}
      - {"event": "dispatchCompleted", "message": {"name": "Ping", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "2"}}]}, "id": "2", "signatureId": "Ping(n)"}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "3", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "3", "signatureId": "Tick()"}
```

---

## Test: named sends count against their limit with those of the host

The names of the host and those of the call share the limit. A name the call has ended is free again, and a replaced one costs nothing.

### Case description

```yaml
gesBlock: case
id: function-call-counts-names
requires:
  optional: [function-calls]
sources:
  - name: function-call-counts-names.ges
    program: main
runtimeLimits: { maxNamedTimers: 2 }
stepActions:
  call:
    - {"callFunction": {"name": "several"}, "expectResult": "completed [true, true, true, true]"}
    - {"callFunction": {"name": "set", "labels": ["_"], "args": ["'b'"]}, "expectResult": "completed true"}
    - {"callFunction": {"name": "set", "labels": ["_"], "args": ["'d'"]}, "expectResult": "limitReached runtime.functionLimitReached MaxNamedTimers"}
```

### Source code under test

```ges
export function set(_ name) be emit after 1s named name Ping()
export function several() {
  let a be emit after 2s named 'a' Ping()
  let gone be cancel 'a'
  let b be emit after 1s named 'b' Ping()
  let c be emit after 1s named 'c' Ping()
  return [a, gone, b, c]
}
on Ping { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local:
      - {"name": "Ping", "tags": [], "args": []}
      - {"name": "Ping", "tags": [], "args": []}
      - {"name": "Ping", "tags": [], "args": []}
      - {"name": "Ping", "tags": [], "args": []}
    pendingTimers:
      - {"name": "'c'", "deadline": "1000000", "period": "0", "message": "Ping", "program": "main", "publish": false}
      - {"name": "'b'", "deadline": "1000000", "period": "0", "message": "Ping", "program": "main", "publish": false}
    runtimeLimits: {"include": [{"name": "MaxNamedTimers", "limit": 2}]}
    trace:
      - {"event": "functionStarted", "function": "several()"}
      - {"event": "scheduled", "message": {"name": "Ping", "tags": [], "args": []}, "id": "1", "deadline": "2000000", "publish": false, "name": "'a'", "period": "0"}
      - {"event": "emit", "message": {"name": "Ping", "tags": [], "args": []}, "id": "1", "accepted": true}
      - {"event": "discarded", "id": "1"}
      - {"event": "scheduled", "message": {"name": "Ping", "tags": [], "args": []}, "id": "2", "deadline": "1000000", "publish": false, "name": "'b'", "period": "0"}
      - {"event": "emit", "message": {"name": "Ping", "tags": [], "args": []}, "id": "2", "accepted": true}
      - {"event": "scheduled", "message": {"name": "Ping", "tags": [], "args": []}, "id": "3", "deadline": "1000000", "publish": false, "name": "'c'", "period": "0"}
      - {"event": "emit", "message": {"name": "Ping", "tags": [], "args": []}, "id": "3", "accepted": true}
      - {"event": "functionCompleted", "function": "several()", "status": "completed", "steps": 18}
      - {"event": "functionStarted", "function": "set(_)"}
      - {"event": "discarded", "id": "2"}
      - {"event": "scheduled", "message": {"name": "Ping", "tags": [], "args": []}, "id": "4", "deadline": "1000000", "publish": false, "name": "'b'", "period": "0"}
      - {"event": "emit", "message": {"name": "Ping", "tags": [], "args": []}, "id": "4", "accepted": true}
      - {"event": "functionCompleted", "function": "set(_)", "status": "completed", "steps": 4}
      - {"event": "functionStarted", "function": "set(_)"}
      - {"event": "runtimeLimit", "runtimeLimit": {"name": "MaxNamedTimers", "limit": 2}}
      - {"event": "functionCompleted", "function": "set(_)", "status": "limitReached", "steps": 3}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "5", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "5", "signatureId": "Tick()"}
```

---

## Test: a deferred send begins to watch when the call completes

A change the call made itself does not fire it; a condition that holds after the commit fires it at once. Its result is the one a
handler would have read. A result send about a block of the call fires with the outcome the block had.

### Case description

```yaml
gesBlock: case
id: function-call-watches
requires:
  optional: [function-calls]
sources:
  - name: function-call-watches.ges
    program: main
stepActions:
  watch:
    - {"callFunction": {"name": "watch"}, "expectResult": "completed [true, true, true, false, true]"}
  hit:
    - {"callFunction": {"name": "hit"}, "expectResult": "completed nothing"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function watch() {
  let change be emit on change of @Unit(1) Changed()
  let made be emit on creation of @Unit(1) Made()
  let t be transaction { set @Unit(1).hp to 4 }
  let bad be transaction { set @Unit(1).hp to 'x' }
  let good be emit on success of t Good()
  let never be emit on failure of t Never()
  let failed be emit on failure of bad Bad()
  return [change, made, good, never, failed]
}
export function hit() { transaction { lower @Unit(1).hp to at most 2 } }
on Changed { }
on Made { }
on Good { }
on Never { }
on Bad { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| watch | Tick | completion | |
| hit | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  watch:
    local:
      - {"name": "Made", "tags": [], "args": []}
      - {"name": "Good", "tags": [], "args": []}
      - {"name": "Bad", "tags": [], "args": []}
    trace:
      - {"event": "functionStarted", "function": "watch()"}
      - {"event": "transactionCommitted", "id": "1", "delta": 37}
      - {"event": "transactionRejected", "id": "2", "reason": "typeMismatch"}
      - {"event": "emit", "message": {"name": "Made", "tags": [], "args": []}, "id": "1", "accepted": false}
      - {"event": "emit", "message": {"name": "Good", "tags": [], "args": []}, "id": "2", "accepted": false}
      - {"event": "emit", "message": {"name": "Bad", "tags": [], "args": []}, "id": "3", "accepted": false}
      - {"event": "functionCompleted", "function": "watch()", "status": "completed", "steps": 90}
      - {"event": "dispatchStarted", "message": {"name": "Made", "tags": [], "args": []}, "id": "1", "signatureId": "Made()"}
      - {"event": "dispatchCompleted", "message": {"name": "Made", "tags": [], "args": []}, "id": "1", "signatureId": "Made()"}
      - {"event": "dispatchStarted", "message": {"name": "Good", "tags": [], "args": []}, "id": "2", "signatureId": "Good()"}
      - {"event": "dispatchCompleted", "message": {"name": "Good", "tags": [], "args": []}, "id": "2", "signatureId": "Good()"}
      - {"event": "dispatchStarted", "message": {"name": "Bad", "tags": [], "args": []}, "id": "3", "signatureId": "Bad()"}
      - {"event": "dispatchCompleted", "message": {"name": "Bad", "tags": [], "args": []}, "id": "3", "signatureId": "Bad()"}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "4", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "4", "signatureId": "Tick()"}
  hit:
    local:
      - {"name": "Changed", "tags": [], "args": []}
    trace:
      - {"event": "functionStarted", "function": "hit()"}
      - {"event": "transactionCommitted", "id": "3", "delta": 0}
      - {"event": "emit", "message": {"name": "Changed", "tags": [], "args": []}, "id": "5", "accepted": false}
      - {"event": "functionCompleted", "function": "hit()", "status": "completed", "steps": 40}
      - {"event": "dispatchStarted", "message": {"name": "Changed", "tags": [], "args": []}, "id": "5", "signatureId": "Changed()"}
      - {"event": "dispatchCompleted", "message": {"name": "Changed", "tags": [], "args": []}, "id": "5", "signatureId": "Changed()"}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "6", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "6", "signatureId": "Tick()"}
```

---

## Test: a paused handler reads the new state when it goes on

The handler pauses in its loop. The call changes the entry it has read: a value it bound stays, a new read sees the change, and its verb
works on the new state. The call is reported inside the dispatch of the handler, whose diagnostics and random stream it leaves alone.

### Case description

```yaml
gesBlock: case
id: function-call-beside-a-paused-handler
requires:
  optional: [function-calls]
sources:
  - name: function-call-beside-a-paused-handler.ges
    program: main
stepActions:
  call:
    - {"callFunction": {"name": "hit", "labels": ["_"], "args": ["3"]}, "expectResult": "completed 6"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function hit(_ by) {
  transaction { subtract by from @Unit(1).hp }
  return @Unit(1).hp
}
on Work {
  let unit be @Unit(1)
  transaction { set unit.hp to 9 }
  let before be unit.hp
  for i from 1 to 40 { let x be i }
  let after be unit.hp
  transaction { subtract 1 from unit.hp }
  emit Out(before: before, after: after, end: unit.hp)
}
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| begin | Work | frame | 90 |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  begin:
    local: []
    paused: true
    trace:
      - {"event": "dispatchStarted", "message": {"name": "Work", "tags": [], "args": []}, "id": "1", "signatureId": "Work()"}
  call:
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "before", "value": {"type": ":Number.int64", "value": "9"}}, {"name": "after", "value": {"type": ":Number.int64", "value": "6"}}, {"name": "end", "value": {"type": ":Number.int64", "value": "5"}}]}
    trace:
      - {"event": "functionStarted", "function": "hit(_)"}
      - {"event": "transactionCommitted", "id": "2", "delta": 0}
      - {"event": "functionCompleted", "function": "hit(_)", "status": "completed", "steps": 42}
      - {"event": "emit", "message": {"name": "Out", "tags": [], "args": [{"name": "before", "value": {"type": ":Number.int64", "value": "9"}}, {"name": "after", "value": {"type": ":Number.int64", "value": "6"}}, {"name": "end", "value": {"type": ":Number.int64", "value": "5"}}]}, "id": "0", "accepted": false}
      - {"event": "dispatchCompleted", "message": {"name": "Work", "tags": [], "args": []}, "id": "1", "signatureId": "Work()"}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "2", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "2", "signatureId": "Tick()"}
```

---

## Test: a call is refused while its host cannot run it

A native handler runs inside the host, so a call from it is refused, and so is one before the host started and one of a detached
program. A refusal is no exception, runs nothing and is not reported.

### Case description

```yaml
gesBlock: case
id: function-call-refused
requires:
  optional: [function-calls]
sources:
  - name: function-call-refused.ges
    program: main
nativeHandlers:
  - id: inside
    message: Trigger
    actions:
      - {"callFunction": {"name": "one"}, "expectResult": "refused runtime.functionBusy"}
stepActions:
  inside:
    - {"callFunction": {"name": "one"}, "expectResult": "completed 1"}
  reset:
    - {"resetHost": "host", "expectResult": true}
    - {"callFunction": {"name": "one"}, "expectResult": "refused runtime.functionNotReady"}
    - {"startHost": "host", "expectResult": true}
    - {"callFunction": {"name": "one"}, "expectResult": "completed 1"}
  detached:
    - {"detachProgram": "main", "expectResult": true}
    - {"callFunction": {"name": "one"}, "expectResult": "refused runtime.functionNotReady"}
```

### Source code under test

```ges
export function one() be 1
on Trigger { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| inside | Trigger | completion | |
| reset | Tick | completion | |
| detached | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  inside:
    local: []
    trace:
      - {"event": "functionStarted", "function": "one()"}
      - {"event": "functionCompleted", "function": "one()", "status": "completed", "steps": 3}
      - {"event": "dispatchStarted", "message": {"name": "Trigger", "tags": [], "args": []}, "id": "1", "signatureId": "Trigger()"}
      - {"event": "dispatchCompleted", "message": {"name": "Trigger", "tags": [], "args": []}, "id": "1", "signatureId": "Trigger()"}
      - {"event": "dispatchStarted", "message": {"name": "Trigger", "tags": [], "args": []}, "id": "1", "signatureId": "Trigger()"}
      - {"event": "dispatchCompleted", "message": {"name": "Trigger", "tags": [], "args": []}, "id": "1", "signatureId": "Trigger()"}
  reset:
    local: []
    trace:
      - {"event": "reset"}
      - {"event": "functionStarted", "function": "one()"}
      - {"event": "functionCompleted", "function": "one()", "status": "completed", "steps": 3}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "2", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "2", "signatureId": "Tick()"}
  detached:
    local: []
    accepted: false
    trace: []
```

---

## Test: a program loaded later takes calls after its initialization

Until the pump has run the initialization of a program that joined a ready host, its functions are refused; those of the other
programs are not.

### Case description

```yaml
gesBlock: case
id: function-call-not-initialized
requires:
  optional: [function-calls]
sources:
  - name: function-call-not-initialized.ges
    program: main
  - name: function-call-not-initialized-late.ges
    program: late
deferredPrograms: [late]
stepActions:
  load:
    - {"loadProgram": "late", "expectResult": true}
    - {"callFunction": {"name": "two", "program": "late"}, "expectResult": "refused runtime.functionNotReady"}
    - {"callFunction": {"name": "one"}, "expectResult": "completed 1"}
  ready:
    - {"callFunction": {"name": "two", "program": "late"}, "expectResult": "completed 2"}
```

### Source code under test

```ges
export function one() be 1
on Tick { }
```

```ges
on initialization { let x be 1 }
export function two() be 2
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| load | Tick | completion | |
| ready | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  load:
    local: []
  ready:
    local: []
```

---

## Test: functions draw from random states of their own

Each prepared function has a random state derived from the seed of the host, the load position of its program and its signature, or
from the seed it is prepared with. It goes on from call to call and begins again with a reset. The handlers draw what they would
draw without any call.

### Case description

```yaml
gesBlock: case
id: function-call-random
requires:
  optional: [function-calls]
sources:
  - name: function-call-random.ges
    program: main
random: { seed: 42 }
stepActions:
  first:
    - {"callFunction": {"name": "draw"}, "expectResult": "completed [902, 863]"}
    - {"callFunction": {"name": "draw"}, "expectResult": "completed [845, 55]"}
    - {"callFunction": {"name": "other"}, "expectResult": "completed [169, 584]"}
    - {"callFunction": {"name": "draw", "seed": 7}, "expectResult": "completed [142, 78]"}
  again:
    - {"resetHost": "host", "expectResult": true}
    - {"startHost": "host", "expectResult": true}
    - {"callFunction": {"name": "draw"}, "expectResult": "completed [902, 863]"}
    - {"callFunction": {"name": "draw", "seed": 7}, "expectResult": "completed [142, 78]"}
```

### Source code under test

```ges
export function draw() be [random from 1 to 1000, random from 1 to 1000]
export function other() be [random from 1 to 1000, random from 1 to 1000]
on Draw { emit Drawn(n: random from 1 to 1000) }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Draw | completion | |
| again | Draw | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    local:
      - {"name": "Drawn", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "743"}}]}
  again:
    local:
      - {"name": "Drawn", "tags": [], "args": [{"name": "n", "value": {"type": ":Number.int64", "value": "103"}}]}
```

---

## Test: a call keeps the time it began with and fires no due timer

The wall clock is read once at the beginning, so both readings agree, and the next call reads it again. A timer that became due before
the call waits for the next pump, and a cancel of the call still finds it.

### Case description

```yaml
gesBlock: case
id: function-call-clock
requires:
  optional: [function-calls]
sources:
  - name: function-call-clock.ges
    program: main
stepActions:
  due:
    - {"advanceMicroseconds": "2000000"}
    - {"callFunction": {"name": "time"}, "expectResult": "completed [true, \":Instant(\"\"2026-12-16T09:00Z\"\")\"]"}
    - {"callFunction": {"name": "time"}, "expectResult": "completed [true, \":Instant(\"\"2026-12-16T09:00:01Z\"\")\"]"}
    - {"callFunction": {"name": "stop"}, "expectResult": "completed [true, false]"}
```

### Source code under test

```ges
export function time() be [:host.now() = :host.now(), :host.now() as :Text]
export function stop() be [cancel 'a', cancel 'a']
on Arm {
  emit after 1s named 'a' Ping()
  emit after 1s Pong()
}
on Ping { }
on Pong { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| arm | Arm | completion | |
| due | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  arm:
    local:
      - {"name": "Ping", "tags": [], "args": []}
      - {"name": "Pong", "tags": [], "args": []}
    pendingTimers:
      - {"name": "'a'", "deadline": "1000000", "period": "0", "message": "Ping", "program": "main", "publish": false}
    trace:
      - {"event": "dispatchStarted", "message": {"name": "Arm", "tags": [], "args": []}, "id": "1", "signatureId": "Arm()"}
      - {"event": "scheduled", "message": {"name": "Ping", "tags": [], "args": []}, "id": "2", "deadline": "1000000", "publish": false, "name": "'a'", "period": "0"}
      - {"event": "emit", "message": {"name": "Ping", "tags": [], "args": []}, "id": "2", "accepted": true}
      - {"event": "scheduled", "message": {"name": "Pong", "tags": [], "args": []}, "id": "3", "deadline": "1000000", "publish": false}
      - {"event": "emit", "message": {"name": "Pong", "tags": [], "args": []}, "id": "3", "accepted": true}
      - {"event": "dispatchCompleted", "message": {"name": "Arm", "tags": [], "args": []}, "id": "1", "signatureId": "Arm()"}
  due:
    local: []
    trace:
      - {"event": "functionStarted", "function": "time()"}
      - {"event": "functionCompleted", "function": "time()", "status": "completed", "steps": 10}
      - {"event": "functionStarted", "function": "time()"}
      - {"event": "functionCompleted", "function": "time()", "status": "completed", "steps": 10}
      - {"event": "functionStarted", "function": "stop()"}
      - {"event": "discarded", "id": "2"}
      - {"event": "functionCompleted", "function": "stop()", "status": "completed", "steps": 9}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "4", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "4", "signatureId": "Tick()"}
      - {"event": "dispatchStarted", "message": {"name": "Pong", "tags": [], "args": []}, "id": "3", "signatureId": "Pong()"}
      - {"event": "dispatchCompleted", "message": {"name": "Pong", "tags": [], "args": []}, "id": "3", "signatureId": "Pong()"}
```

---

## Test: keyed blocks of a call

A block that repeats a key of the same call gives the first result without running. The key counts from the commit on, for calls
and handlers alike; the key of an undone call is free again.

### Case description

```yaml
gesBlock: case
id: function-call-keys
requires:
  optional: [function-calls]
sources:
  - name: function-call-keys.ges
    program: main
stepActions:
  call:
    - {"callFunction": {"name": "pay", "labels": ["_", "by"], "args": ["'a'", "0"]}, "expectResult": "failed #nothingToPay"}
    - {"callFunction": {"name": "pay", "labels": ["_", "by"], "args": ["'a'", "2"]}, "expectResult": "completed [true, 1, 8]"}
    - {"callFunction": {"name": "pay", "labels": ["_", "by"], "args": ["'a'", "3"]}, "expectResult": "completed [true, 1, 8]"}
    - {"callFunction": {"name": "pay", "labels": ["_", "by"], "args": ["'b'", "3"]}, "expectResult": "completed [true, 2, 5]"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function pay(_ key, by) {
  let first be transaction keyed by key { subtract by from @Unit(1).hp }
  let again be transaction keyed by key { subtract by from @Unit(1).hp }
  if by = 0 { fail #nothingToPay }
  return [first.@id = again.@id, first.@id, @Unit(1).hp]
}
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
```

---

## Test: each block of a call meets the storage limit with those before it

The bytes the accepted blocks add count for the next one. A rejected block gives its bytes back, and one that only frees bytes is
always accepted. A script reads the bytes as the call has left them.

### Case description

```yaml
gesBlock: case
id: function-call-storage-limit
requires:
  optional: [function-calls]
sources:
  - name: function-call-storage-limit.ges
    program: main
stepActions:
  call:
    - {"setStorageLimit": "100", "expectResult": true}
    - {"callFunction": {"name": "grow"}, "expectResult": "completed [38, #applied, #storageLimit, true, #applied, #applied, 2]"}
    - {"callFunction": {"name": "size"}, "expectResult": "completed 73"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function grow() {
  let start be @Unit[:bytes]
  let a be transaction { set @Unit(1).name to 'aaaa' }
  let one be @Unit[:bytes] - start
  let b be transaction { set @Unit(2).name to 'aaaa'; set @Unit(3).name to 'aaaa' }
  let same be @Unit[:bytes] - start = one
  let c be transaction { set @Unit(1).name to 'a' }
  let d be transaction { set @Unit(2).name to 'aaaa' }
  return [one, a.status, b.reason, same, c.status, d.status, @Unit[:count]]
}
export function size() be @Unit[:bytes]
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
```

---

## Test: the lists of a store show what the call left

Keys, values, entries and the parts of a root come in key order with the entries the call created and without those it removed. A
block does not see its own verbs, and a rejected one leaves no trace.

### Case description

```yaml
gesBlock: case
id: function-call-lists-staged-entries
requires:
  optional: [function-calls]
sources:
  - name: function-call-lists-staged-entries.ges
    program: main
stepActions:
  call:
    - {"callFunction": {"name": "lists"}, "expectResult": "completed [[@Unit:2, @Unit:5], [@Unit:1, @Unit:2], [\"1\": :Record(\"Unit\", [armor: 3, hp: 1, name: \"new\"]), \"2\": :Record(\"Unit\", [armor: 3, hp: 2, name: \"new\"])], 2, [@Part:2/0, @Part:2/3, @Part:5/1], 3, 2, true]"}
    - {"callFunction": {"name": "after"}, "expectResult": "completed [[@Unit:1, @Unit:2], [@Part:2/0, @Part:2/3, @Part:5/1]]"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
record :Part as { load: :Number default 1 }
handle @Part of :Part keyed by @Unit with part :Number integer between 0 and 9
export function lists() {
  transaction { set @Unit(5).hp to 5; set @Unit(2).hp to 2; set @Part(@Unit(5), 1).load to 7; set @Part(@Unit(2), 3).load to 8 }
  let first be @Unit[:keys]
  transaction { remove @Unit(5); set @Unit(1).hp to 1; set @Part(@Unit(2), 0).load to @Unit[:count] }
  transaction { set @Unit(9).hp to 'x'; remove @Unit(2) }
  return [first, @Unit[:keys], @Unit[:values][:map u by u.hp], @Unit[:count], @Part[:keys], @Part[:count], @Part(@Unit(2), 0).load, @Unit(5) has value]
}
export function after() be [@Unit[:keys], @Part[:keys]]
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
```

---

## Test: a removed root takes its entries with it inside a call

A cascade also removes the entries an earlier block of the call created, a restriction sees them, and a block that writes an entry of a
root the call has removed is rejected.

### Case description

```yaml
gesBlock: case
id: function-call-roots
requires:
  optional: [function-calls]
sources:
  - name: function-call-roots.ges
    program: main
handles:
  schemas: ["schema :Named as { name: :Text max 8 default '' }\nhandle @Ship of :Named with id :Number integer between 1 and 99\nhandle @Crew of :Named keyed by @Ship with part :Number integer between 1 and 9 on remove cascade\nhandle @Cargo of :Named keyed by @Ship on remove restrict\n"]
  resolvers: []
  storage: [Ship, Crew, Cargo]
  access: { Ship: writable, Crew: writable, Cargo: writable }
  listeners: { Crew: record }
stepActions:
  call:
    - {"callFunction": {"name": "cascade", "labels": ["_", "one", "two", "three"], "args": ["@Ship:1", "@Crew:1/1", "@Crew:1/2", "@Crew:1/3"]}, "expectResult": "completed [#applied, #applied, #applied, #missingRoot, 0, 0]"}
    - {"callFunction": {"name": "restrict", "labels": ["_", "cargo", "free"], "args": ["@Ship:2", "@Cargo:2", "false"]}, "expectResult": "completed [#missingRoot, 1]"}
    - {"callFunction": {"name": "restrict", "labels": ["_", "cargo", "free"], "args": ["@Ship:2", "@Cargo:2", "true"]}, "expectResult": "completed [nothing, 0]"}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function cascade(_ ship as @Ship, one as @Crew, two as @Crew, three as @Crew) {
  let make be transaction { set ship.name to 'a'; set one.name to 'x' }
  let more be transaction { set two.name to 'y' }
  let kill be transaction { remove ship }
  let orphan be transaction { set three.name to 'z' }
  return [make.status, more.status, kill.status, orphan.reason, @Crew[:count], @Ship[:count]]
}
export function restrict(_ ship as @Ship, cargo as @Cargo, free) {
  transaction { set ship.name to 'b'; set cargo.name to 'c' }
  if free { transaction { remove cargo } }
  let kill be transaction { remove ship }
  return [kill.reason, @Ship[:count]]
}
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
```

---

## Test: a commit that its writer refuses rejects the call

The function has read its blocks as applied and is over by then, so the caller learns of the refusal. Nothing of the call counts, and the
next one takes the revision and the id the refused one was offered.

### Case description

```yaml
gesBlock: case
id: function-call-rejected
requires:
  optional: [function-calls, commit-writer]
sources:
  - name: function-call-rejected.ges
    program: main
handles:
  schemas: ["schema :Order as { total: :Number integer between 0 and 100 default 0 }\nhandle @Order of :Order with id :Number integer between 1 and 99 versioned by revision\n"]
  resolvers: []
  storage: [Order]
  access: { Order: writable }
  listeners: { Order: record }
  commitWriter: [fail]
stepActions:
  call:
    - {"callFunction": {"name": "set", "labels": ["_", "by"], "args": ["@Order:1", "5"]}, "expectResult": "rejected #sourceFailed"}
    - {"callFunction": {"name": "read", "labels": ["_"], "args": ["@Order:1"]}, "expectResult": "completed [nothing, nothing]"}
```

### Source code under test

```ges
export function set(_ one as @Order, by) {
  let t be transaction { set one.total to by }
  emit Set(by: by)
  return [t.status, t.@id, one.total, one.@version]
}
export function read(_ one as @Order) be [one.total, @Transaction(1).status]
on Set(by) { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Order"], "changes": [{"kind": "created", "entry": "@Order:1", "state": {"type": ":Order", "entries": [{"key": "total", "value": {"type": ":Number.int64", "value": "5"}}]}, "revision": 1}]}
    trace:
      - {"event": "functionStarted", "function": "set(_,by)"}
      - {"event": "transactionRejected", "id": "0", "reason": "sourceFailed"}
      - {"event": "functionCompleted", "function": "set(_,by)", "status": "rejected", "steps": 16}
      - {"event": "functionStarted", "function": "read(_)"}
      - {"event": "functionCompleted", "function": "read(_)", "status": "completed", "steps": 10}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "1", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "1", "signatureId": "Tick()"}
```

---

## Test: one call writes one source

The block that changes a second source is rejected with `#severalSources`, and the call commits the first. A block for a type another host
owns is a request of its own, which leaves with the messages of the call; its transaction is pending for the function and
settles later.

### Case description

```yaml
gesBlock: case
id: function-call-several-sources
requires:
  optional: [function-calls]
sources:
  - name: function-call-several-sources.ges
    program: main
handles:
  schemas: ["schema :Contact as { strength: :Number integer between 0 and 100 default 0 }\nschema :Dock as { size: :Number integer between 0 and 9 default 1 }\nhandle @Target of :Contact with id :Number integer between 0 and 99\nhandle @Dock of :Dock with id :Number integer between 0 and 99\n"]
  access: { Target: acceptsChanges, Dock: writable }
  sources: [Dock]
  answers:
    - { handle: "@Dock:1", missing: true }
  routes: { Target: owner }
stepActions:
  call:
    - {"callFunction": {"name": "both", "labels": ["_", "target"], "args": ["@Dock:1", "@Target:1"]}, "expectResult": "completed [#applied, #severalSources, #pending, 3, true, nothing]"}
  answer:
    - {"receiveChangeAnswer": {"id": 3, "decision": "accept"}, "expectResult": true}
```

### Source code under test

```ges
record :Unit as { hp: :Number clamped between 0 and 10 default 10, armor: :Number default 3, name: :Text default 'new' }
handle @Unit of :Unit with id :Number integer between 0 and 99
export function both(_ dock as @Dock, target as @Target) {
  let own be transaction { set @Unit(1).hp to 4 }
  let other be transaction { set dock.size to 4 }
  let asked be transaction { set target.strength to 7 }
  let sent be emit on success of asked Accepted()
  return [own.status, other.reason, asked.status, asked.@id, sent, dock.size]
}
on Accepted { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |
| answer | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
    changeSends:
      - {"id": 3, "route": "owner", "operations": [{"verb": "set", "type": "Target", "entry": "@Target:1", "path": "strength", "value": {"type": ":Number.int64", "value": "7"}}]}
    trace:
      - {"event": "functionStarted", "function": "both(_,target)"}
      - {"event": "transactionCommitted", "id": "1", "delta": 37}
      - {"event": "transactionRejected", "id": "2", "reason": "severalSources"}
      - {"event": "functionCompleted", "function": "both(_,target)", "status": "completed", "steps": 89}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "1", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "1", "signatureId": "Tick()"}
  answer:
    local:
      - {"name": "Accepted", "tags": [], "args": []}
    trace:
      - {"event": "emit", "message": {"name": "Accepted", "tags": [], "args": []}, "id": "2", "accepted": false}
      - {"event": "dispatchStarted", "message": {"name": "Accepted", "tags": [], "args": []}, "id": "2", "signatureId": "Accepted()"}
      - {"event": "dispatchCompleted", "message": {"name": "Accepted", "tags": [], "args": []}, "id": "2", "signatureId": "Accepted()"}
      - {"event": "dispatchStarted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "3", "signatureId": "Tick()"}
      - {"event": "dispatchCompleted", "message": {"name": "Tick", "tags": [], "args": []}, "id": "3", "signatureId": "Tick()"}
```

---

## Test: a call subscribes when it completes

Each answer looks at what the call has subscribed and ended before. The route hears of what is left when the call completes, and nothing
of an undone one.

### Case description

```yaml
gesBlock: case
id: function-call-subscribes
requires:
  optional: [function-calls]
sources:
  - name: function-call-subscribes.ges
    program: main
handles:
  schemas: ["schema :Contact as { strength: :Number integer between 0 and 100 default 0 }\nhandle @Target of :Contact with id :Number integer between 0 and 99\n"]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
stepActions:
  undone:
    - {"callFunction": {"name": "join", "labels": ["_", "keep"], "args": ["@Target:1", "false"]}, "expectResult": "failed #no"}
  call:
    - {"callFunction": {"name": "join", "labels": ["_", "keep"], "args": ["@Target:1", "true"]}, "expectResult": "completed [true, true, true, false, true, true]"}
  leave:
    - {"callFunction": {"name": "leave", "labels": ["_"], "args": ["@Target:1"]}, "expectResult": "completed [true, true, false]"}
```

### Source code under test

```ges
export function join(_ one as @Target, keep) {
  let a be subscribe one
  let b be subscribe one
  let c be unsubscribe one
  let d be unsubscribe one
  let g be subscribe one
  let w be emit on every change of one named 'w' Changed()
  if not keep { fail #no }
  return [a, b, c, d, g, w]
}
export function leave(_ one as @Target) {
  let w be cancel 'w'
  let a be unsubscribe one
  return [w, a, emit on change of one Changed()]
}
on Changed { }
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| undone | Tick | completion | |
| call | Tick | completion | |
| leave | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  undone:
    local: []
  call:
    local: []
    subscriptions:
      - {"event": "subscribe", "route": "owner", "type": "Target", "target": "@Target:1"}
      - {"event": "unsubscribe", "route": "owner", "type": "Target", "target": "@Target:1"}
      - {"event": "subscribe", "route": "owner", "type": "Target", "target": "@Target:1"}
  leave:
    local: []
    subscriptions:
      - {"event": "unsubscribe", "route": "owner", "type": "Target", "target": "@Target:1"}
```

---

## Test: the step limit of a call

The limit of the preparation replaces that of the host, and the limit of one call replaces both. The steps of a call are those a handler
would need.

### Case description

```yaml
gesBlock: case
id: function-call-step-limits
requires:
  optional: [function-calls]
sources:
  - name: function-call-step-limits.ges
    program: main
runtimeLimits: { maxExecutionSteps: 200 }
stepActions:
  call:
    - {"callFunction": {"name": "count", "labels": ["_"], "args": ["3"], "steps": true}, "expectResult": "completed 3 after 16 steps"}
    - {"callFunction": {"name": "count", "labels": ["_"], "args": ["200"]}, "expectResult": "limitReached runtime.functionLimitReached MaxExecutionSteps"}
    - {"callFunction": {"name": "count", "labels": ["_"], "args": ["200"], "callLimit": 5000}, "expectResult": "completed 200"}
    - {"callFunction": {"name": "count", "labels": ["_"], "args": ["200"], "stepLimit": 5000}, "expectResult": "completed 200"}
    - {"callFunction": {"name": "count", "labels": ["_"], "args": ["200"], "stepLimit": 5000, "callLimit": 10, "steps": true}, "expectResult": "limitReached runtime.functionLimitReached MaxExecutionSteps after 10 steps"}
```

### Source code under test

```ges
export function count(_ n) {
  let sum be 0
  for i from 1 to n { let x be i }
  return n
}
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
    runtimeLimits: {"include": [{"name": "MaxExecutionSteps", "limit": 200}, {"name": "MaxExecutionSteps", "limit": 10}]}
```

---

## Test: a call commits once to a native source

The blocks read what those before them left, although the source knows nothing of the call before its end. Then it gets each entry once
with its final state, and nothing about an entry the call created and removed.

### Case description

```yaml
gesBlock: case
id: function-call-native-source
requires:
  optional: [function-calls]
sources:
  - name: function-call-native-source.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16 default '', strength: :Number integer between 0 and 100 default 0 }\nhandle @Target of :Contact with id :Number integer between 0 and 99\n"]
  access: { Target: writable }
  sources: [Target]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:4", missing: true }
stepActions:
  call:
    - {"callFunction": {"name": "move", "labels": ["_", "two", "by"], "args": ["@Target:3", "@Target:4", "20"]}, "expectResult": "failed #strong"}
    - {"callFunction": {"name": "read", "labels": ["_"], "args": ["@Target:3"]}, "expectResult": "completed 42"}
    - {"callFunction": {"name": "move", "labels": ["_", "two", "by"], "args": ["@Target:3", "@Target:4", "5"]}, "expectResult": "completed [[47, \"made\"], 52, true, true]"}
    - {"callFunction": {"name": "read", "labels": ["_"], "args": ["@Target:3"]}, "expectResult": "completed 52"}
```

### Source code under test

```ges
export function move(_ one as @Target, two as @Target, by) {
  let a be transaction { add by to one.strength; set two.label to 'made' }
  let seen be [one.strength, two.label]
  let b be transaction { add by to one.strength; remove two }
  if one.strength > 60 { fail #strong }
  return [seen, one.strength, two.@missing, a.@id = b.@id]
}
export function read(_ one as @Target) be one.strength
on Tick { }
on Arm { emit on every change of @Target as changed named 'w' Changed(target: changed) }
on Changed(target) { emit Now(strength: target.strength) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| watch | Arm | completion | |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  watch:
    local: []
  call:
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "target", "value": {"type": ":Handle", "value": "@Target:3"}}]}
      - {"name": "Now", "tags": [], "args": [{"name": "strength", "value": {"type": ":Number.int64", "value": "52"}}]}
```

---

## Test: a call reads the leases of its host

The lease type is an ordinary store to a function. A lease keeps others from an entry, not the scripts of its owner, whose block changes
the leased entry.

### Case description

```yaml
gesBlock: case
id: function-call-leases
requires:
  optional: [function-calls]
sources:
  - name: function-call-leases.ges
    program: main
handles:
  schemas: ["schema :Doc as { hits: :Number integer between 0 and 100 default 0 }\nschema :Editor as { who: :Text max 8 }\nhandle @Doc of :Doc with id :Number integer between 1 and 99\nhandle @DocLease of :Editor leases @Doc idle 10s grace 5s\n"]
  storage: [Doc]
  leases: {"type": "DocLease", "policy": [{"grant": ":Record(\"Editor\", [who: \"ada\"])"}]}
stepActions:
  free:
    - {"lease": {"open": true}, "expectResult": true}
    - {"callFunction": {"name": "look", "labels": ["_", "doc"], "args": ["@DocLease:1", "@Doc:1"]}, "expectResult": "completed [nothing, true, 0, #applied, 1]"}
  held:
    - {"lease": {"request": {"session": 1, "operations": [{"verb": "set", "type": "DocLease", "entry": "@DocLease:1"}]}}, "expectResult": true}
    - {"callFunction": {"name": "look", "labels": ["_", "doc"], "args": ["@DocLease:1", "@Doc:1"]}, "expectResult": "completed [\"ada\", false, 1, #applied, 2]"}
```

### Source code under test

```ges
export function look(_ lease as @DocLease, doc as @Doc) {
  let t be transaction { add 1 to doc.hits }
  return [lease.who, lease.@missing, @DocLease[:count], t.status, doc.hits]
}
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| free | Tick | completion | |
| held | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  free:
    local: []
    leases:
      - "session 1"
  held:
    local: []
    leases:
      - "asked @Doc:1 session 1 party 1 idle 10000000"
      - "created @DocLease:1"
      - "accepted"
```

---

## Test: a lazy state costs a call what it costs a handler

A read of one field of a model state costs no step; the use of the whole state costs one for each of its three fields, charged to the call.
With the limit of the record state the model state does not fit.

### Case description

```yaml
gesBlock: case
id: function-call-lazy-state
requires:
  optional: [function-calls, lazy-records]
sources:
  - name: function-call-lazy-state.ges
    program: main
handles:
  schemas: ["schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }\nhandle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000\n"]
  answers:
    - { handle: "@Probe:1", record: ":Record(\"Probe\", [label: 'Alpha', range: 120, armed: true])", version: { type: ":Number.int64", value: "1" } }
    - { handle: "@Probe:2", model: ":Record(\"Probe\", [label: 'Alpha', range: 120, armed: true])", version: { type: ":Number.int64", value: "1" } }
stepActions:
  call:
    - {"callFunction": {"name": "range", "labels": ["_"], "args": ["@Probe:1"], "steps": true}, "expectResult": "completed 120 after 4 steps"}
    - {"callFunction": {"name": "range", "labels": ["_"], "args": ["@Probe:2"], "steps": true}, "expectResult": "completed 120 after 4 steps"}
    - {"callFunction": {"name": "show", "labels": ["_"], "args": ["@Probe:1"], "steps": true}, "expectResult": "completed :Record(\"Probe\", [armed: true, label: \"Alpha\", range: 120]) after 5 steps"}
    - {"callFunction": {"name": "show", "labels": ["_"], "args": ["@Probe:2"], "steps": true}, "expectResult": "completed :Record(\"Probe\", [armed: true, label: \"Alpha\", range: 120]) after 8 steps"}
    - {"callFunction": {"name": "show", "labels": ["_"], "args": ["@Probe:1"], "callLimit": 5}, "expectResult": "completed :Record(\"Probe\", [armed: true, label: \"Alpha\", range: 120])"}
    - {"callFunction": {"name": "show", "labels": ["_"], "args": ["@Probe:2"], "callLimit": 5}, "expectResult": "limitReached runtime.functionLimitReached MaxExecutionSteps"}
```

### Source code under test

```ges
export function range(_ probe as @Probe) be probe.range
export function show(_ probe as @Probe) be probe as :Probe as :Text
on Tick { }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| call | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  call:
    local: []
    runtimeLimits: {"include": [{"name": "MaxExecutionSteps", "limit": 5}]}
```
