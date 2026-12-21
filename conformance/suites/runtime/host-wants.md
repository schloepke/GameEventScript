---
formatVersion: 1
suiteId: runtime.host-wants
title: Host Wants and handler revision
kind: scriptApi
level: scenario
categories: [conformance]
tags: [host, dispatch, tags]
---

# Host Wants and handler revision

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

These cases ask the host's `Wants(name, tags)` whether a current registration could take a message, and check
`HandlerRevision` for changes, as defined in [HostRuntime](../../../specs/HostRuntime.md#message-semantics). A
`wantsMessage` action passes the tags as given, with or without `#`; a `handlerRevisionChanged` action reports whether the
revision changed since the previous such action, or since the host was built. Where `Wants` answers false, a following
`Receive` of that message is refused.

---

## Test: Required tags decide the answer

A handler with `matching` is wanted only for messages carrying every required tag; other tags do not matter.

### Case description

```yaml
gesBlock: case
id: required-tags
sources:
  - name: required-tags.ges
    program: main
stepActions:
  untagged:
    - wantsMessage: { name: Sensed, tags: ["#radar"] }
      expectResult: true
    - wantsMessage: { name: Sensed, tags: [radar, "#sonar"] }
      expectResult: true
    - wantsMessage: { name: Sensed }
      expectResult: false
    - wantsMessage: { name: Sensed, tags: ["#sonar"] }
      expectResult: false
    - wantsMessage: { name: Other, tags: ["#radar"] }
      expectResult: false
```

### Source code under test

```ges
on Sensed matching #radar { emit Seen() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| untagged | Sensed | completion | |
| tagged | Sensed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  untagged:
    accepted: false
  tagged:
    input:
      tags: [radar]
    local:
      - name: Seen
```

---

## Test: Alternative groups need one tag of every group

### Case description

```yaml
gesBlock: case
id: alternative-groups
sources:
  - name: alternative-groups.ges
    program: main
stepActions:
  probe:
    - wantsMessage: { name: Obstacle, tags: ["#lidar", "#front"] }
      expectResult: true
    - wantsMessage: { name: Obstacle, tags: ["#front", "#ultrasonic"] }
      expectResult: true
    - wantsMessage: { name: Obstacle, tags: ["#lidar", "#ultrasonic"] }
      expectResult: false
    - wantsMessage: { name: Obstacle, tags: ["#front"] }
      expectResult: false
```

### Source code under test

```ges
on Obstacle as seen matching #lidar | #ultrasonic, #front { emit Seen() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| probe | Obstacle | completion | |
| refused | Obstacle | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  probe:
    input:
      tags: [ultrasonic, front]
    local:
      - name: Seen
  refused:
    input:
      tags: [lidar, ultrasonic]
    accepted: false
```

---

## Test: Excluded tags make a handler unwanted

### Case description

```yaml
gesBlock: case
id: without-filters
sources:
  - name: without-filters.ges
    program: main
stepActions:
  stale:
    - wantsMessage: { name: Ping, tags: ["#radar"] }
      expectResult: true
    - wantsMessage: { name: Ping, tags: ["#radar", "#stale"] }
      expectResult: false
    - wantsMessage: { name: Ping, tags: ["#muted"] }
      expectResult: false
    - wantsMessage: { name: Pong }
      expectResult: true
    - wantsMessage: { name: Pong, tags: ["#other"] }
      expectResult: true
    - wantsMessage: { name: Pong, tags: ["#stale"] }
      expectResult: false
```

### Source code under test

```ges
on Ping matching #radar without #stale { emit PingSeen() }
on Pong without #stale { emit PongSeen() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| stale | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  stale:
    input:
      tags: [radar, stale]
    accepted: false
```

---

## Test: Exact handlers count by name whatever their labels

An exact-signature handler makes its name wanted although a message with other argument labels is still refused.

### Case description

```yaml
gesBlock: case
id: exact-ignores-labels
sources:
  - name: exact-ignores-labels.ges
    program: main
stepActions:
  unlabeled:
    - wantsMessage: { name: Sensed }
      expectResult: true
```

### Source code under test

```ges
on Sensed(range) { emit Seen(range: range) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| unlabeled | Sensed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  unlabeled:
    accepted: false
```

---

## Test: Native subscriptions apply their tag filters until unsubscribed

Exact and name-only native subscriptions with tag filters are wanted like script handlers; subscribing and a successful
unsubscribe change the revision, a repeated unsubscribe does not.

### Case description

```yaml
gesBlock: case
id: native-subscriptions
nativeHandlers:
  - id: exact
    message: Sensed
    parameters: [range]
    matchingTags: ["#radar"]
    withoutTags: ["#stale"]
  - id: named
    message: Probe
    messageName: true
    matchingTags: [sonar]
  - id: late
    message: Late
    initiallySubscribed: false
stepActions:
  probe:
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Sensed, tags: ["#radar"] }
      expectResult: true
    - wantsMessage: { name: Sensed, tags: ["#radar", "#stale"] }
      expectResult: false
    - wantsMessage: { name: Sensed }
      expectResult: false
    - wantsMessage: { name: Probe, tags: ["#sonar"] }
      expectResult: true
    - wantsMessage: { name: Probe }
      expectResult: false
    - wantsMessage: { name: Late }
      expectResult: false
    - subscribeHandler: late
      expectResult: true
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Late }
      expectResult: true
    - unsubscribeHandler: exact
      expectResult: true
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Sensed, tags: ["#radar"] }
      expectResult: false
    - unsubscribeHandler: exact
      expectResult: false
    - handlerRevisionChanged: host
      expectResult: false
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| probe | Probe | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  probe:
    input:
      tags: [sonar]
```

---

## Test: An undeliverable handler is wanted by its own filters

The `undeliverable` fallback makes every name wanted, but only for tags its own `without` accepts.

### Case description

```yaml
gesBlock: case
id: undeliverable-filters
sources:
  - name: undeliverable-filters.ges
    program: main
stepActions:
  ignored:
    - wantsMessage: { name: Known, tags: ["#radar"] }
      expectResult: true
    - wantsMessage: { name: Known }
      expectResult: true
    - wantsMessage: { name: Known, tags: ["#ignored"] }
      expectResult: false
    - wantsMessage: { name: Other }
      expectResult: true
    - wantsMessage: { name: Other, tags: ["#ignored"] }
      expectResult: false
    - wantsMessage: { name: Other, tags: ["#radar", "#ignored"] }
      expectResult: false
```

### Source code under test

```ges
on Known matching #radar { emit KnownSeen() }
on undeliverable as lost without #ignored { emit Lost(name: lost.name) }
on Lost(name) {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| ignored | Other | completion | |
| lost | Other | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  ignored:
    input:
      tags: [ignored]
    accepted: false
  lost:
    local:
      - name: Lost
        args:
          - name: name
            value: { type: ":Text", value: "Other" }
```

---

## Test: System endpoint names are never wanted

Even a catch-all `undeliverable` handler does not make `initialization` or `undeliverable` wanted.

### Case description

```yaml
gesBlock: case
id: system-endpoint-names
sources:
  - name: system-endpoint-names.ges
    program: main
stepActions:
  probe:
    - wantsMessage: { name: initialization }
      expectResult: false
    - wantsMessage: { name: undeliverable }
      expectResult: false
    - wantsMessage: { name: Anything }
      expectResult: true
```

### Source code under test

```ges
on initialization { emit Ready() }
on undeliverable as lost { emit Lost() }
on Lost() {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| probe | Anything | completion | |

### Expectation

```yaml
gesBlock: expect
initialization:
  local:
    - name: Ready
    - name: Lost
steps:
  probe:
    local:
      - name: Lost
```

---

## Test: An initialization-only program wants nothing

### Case description

```yaml
gesBlock: case
id: initialization-only
sources:
  - name: initialization-only.ges
    program: main
stepActions:
  probe:
    - wantsMessage: { name: Ready }
      expectResult: false
    - wantsMessage: { name: initialization }
      expectResult: false
```

### Source code under test

```ges
on initialization { emit Ready() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| probe | Ready | completion | |

### Expectation

```yaml
gesBlock: expect
initialization:
  local:
    - name: Ready
steps:
  probe:
    accepted: false
```

---

## Test: A host that is not ready wants nothing

A reset returns the host to the loading state it has before Start: `Wants` answers false until Start makes it ready again,
and both the reset and the start change the revision; a repeated Start on the ready host changes nothing.

### Case description

```yaml
gesBlock: case
id: not-ready-after-reset
sources:
  - name: not-ready-after-reset.ges
    program: main
stepActions:
  loading:
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Ping }
      expectResult: true
    - handlerRevisionChanged: host
      expectResult: false
    - resetHost: host
      expectResult: true
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Ping }
      expectResult: false
  started:
    - startHost: host
      expectResult: true
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Ping }
      expectResult: true
    - startHost: host
      expectResult: true
    - handlerRevisionChanged: host
      expectResult: false
```

### Source code under test

```ges
on Ping { emit Pong() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| loading | Ping | completion | |
| started | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  loading:
    accepted: false
    hostReady: false
  started:
    hostReady: true
    local:
      - name: Pong
```

---

## Test: Later loads count while pending and stop counting when their initialization fails

A Program loaded on a ready host is wanted while its initialization is still pending; a failed initialization detaches
it, which changes the revision.

### Case description

```yaml
gesBlock: case
id: late-load-pending-and-failed
deferredPrograms: [late, broken]
sources:
  - name: main.ges
    program: main
  - name: late.ges
    program: late
  - name: broken.ges
    program: broken
stepActions:
  pending:
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Late }
      expectResult: false
    - loadProgram: late
      expectResult: true
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Late }
      expectResult: true
  fail:
    - loadProgram: broken
      expectResult: true
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Broken }
      expectResult: true
  after:
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Broken }
      expectResult: false
    - wantsMessage: { name: Late }
      expectResult: true
```

### Source code under test

```ges
module main
on Tick { emit Ticked() }
```

```ges
module late
on initialization { emit Booted() }
on Late { emit LateSeen() }
```

```ges
module broken
on initialization { let outcome be :test.declaredFault() }
on Broken { emit BrokenSeen() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| pending | Tick | enqueue | |
| fail | Tick | completion | |
| after | Broken | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  pending:
    programStarts: { main: ready, late: pending }
  fail:
    programStarts: { main: ready, late: ready, broken: runtimeError }
    local:
      - name: Booted
      - name: Ticked
      - name: Ticked
    diagnostics:
      - phase: runtime
        code: test.declaredFault
        programName: broken
        handlerName: initialization()
  after:
    accepted: false
```

---

## Test: A captured delivery still runs while Wants is already false

A native handler detaches the only script handler and unsubscribes itself during dispatch: the script handler captured for
this message still runs, while `Wants` answers false at once. Detaching the detached Program again changes nothing.

### Case description

```yaml
gesBlock: case
id: detach-during-dispatch
nativeHandlers:
  - id: controller
    message: Trigger
    priority: 10
    actions:
      - detachProgram: main
        expectResult: true
      - unsubscribeHandler: controller
        expectResult: true
      - wantsMessage: { name: Trigger }
        expectResult: false
      - handlerRevisionChanged: host
        expectResult: true
      - detachProgram: main
        expectResult: false
      - handlerRevisionChanged: host
        expectResult: false
sources:
  - name: detach-during-dispatch.ges
    program: main
stepActions:
  current:
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Trigger }
      expectResult: true
```

### Source code under test

```ges
on Trigger() { emit ScriptSeen() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| current | Trigger | completion | |
| later | Trigger | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  current:
    local:
      - name: ScriptSeen
  later:
    accepted: false
```

---

## Test: Receiving, dispatch and pumping keep the revision

### Case description

```yaml
gesBlock: case
id: dispatch-keeps-revision
nativeHandlers:
  - id: watcher
    message: Pong
    actions:
      - handlerRevisionChanged: host
        expectResult: false
sources:
  - name: dispatch-keeps-revision.ges
    program: main
stepActions:
  first:
    - handlerRevisionChanged: host
      expectResult: true
  queued:
    - handlerRevisionChanged: host
      expectResult: false
  drained:
    - handlerRevisionChanged: host
      expectResult: false
```

### Source code under test

```ges
on Ping { emit Pong() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Ping | completion | |
| queued | Ping | enqueue | |
| drained | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    local:
      - name: Pong
  drained:
    local:
      - name: Pong
      - name: Pong
```

---

## Test: A failed Start wants nothing

A Start whose initialization fails leaves the host not ready: `Wants` answers false for the handlers of the failed group,
and the detaches of the failed Start change the revision.

### Case description

```yaml
gesBlock: case
id: failed-start
deferredPrograms: [broken]
sources:
  - name: main.ges
    program: main
  - name: broken.ges
    program: broken
stepActions:
  failed:
    - resetHost: host
      expectResult: true
    - loadProgram: broken
      expectResult: true
    - wantsMessage: { name: Broken }
      expectResult: false
    - handlerRevisionChanged: host
      expectResult: true
    - startHost: host
      expectResult: false
    - handlerRevisionChanged: host
      expectResult: true
    - wantsMessage: { name: Broken }
      expectResult: false
    - wantsMessage: { name: Tick }
      expectResult: false
```

### Source code under test

```ges
module main
on Tick { emit Ticked() }
```

```ges
module broken
on initialization { let outcome be :test.declaredFault() }
on Broken { emit BrokenSeen() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| failed | Broken | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  failed:
    accepted: false
    hostReady: false
    diagnostics:
      - phase: runtime
        code: test.declaredFault
```
