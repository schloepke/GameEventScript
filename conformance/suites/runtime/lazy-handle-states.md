---
formatVersion: 1
suiteId: runtime.lazy-handle-states
title: Lazy handle states
kind: scriptApi
level: scenario
categories: [conformance]
tags: [handles, values, host]
---

# Lazy handle states

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

A resolver that answers a model gives the host the model's value, which may be a [lazy Record](../../../specs/PublicApi.md#lazy-records)
([model answers](../../../specs/HostRuntime.md#model-answers)). Scripts read such a state like any other; reading its
fields costs no step, and a use of the whole state costs one step per declared field, once per lazy Record, charged to
the host that holds the state ([lazy Records](../../../specs/HostRuntime.md#lazy-records)). Maps the host builds for its
own checks and projections cost nothing; a content hash builds none. A `model` answer makes the adapter answer a model whose value is a
lazy Record of the literal's fields ([handle setup](../../../specs/Conformance/MarkdownFormat.md#handle-setup)).

`Read` and `Show` execute six instructions, `Viewed` seven and `Heavy`, `Weighed` and `Compared` eight.

---

## Test: a model state reads like a Record state

A model answer and a Record answer of the same fields read, convert and compare alike.

### Case description

```yaml
gesBlock: case
id: model-like-record
requires:
  optional: [lazy-records]
sources:
  - name: model-like-record.ges
    program: main
handles:
  schemas: ["schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }\nprojection :ProbeLabel of :Probe as { label, range }\nhandle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Marked of :Probe with id :Number integer between 0 and 255 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Probe:1", record: ":Record(\"Probe\", [label: 'Alpha', range: 120, armed: true])", version: { type: ":Number.int64", value: "1" } }
    - { handle: "@Probe:2", model: ":Record(\"Probe\", [label: 'Alpha', range: 120, armed: true])", version: { type: ":Number.int64", value: "1" } }
```

### Source code under test

```ges
module main
on Compared(probe as @Probe, other as @Probe) {
  let state be probe as :Probe
  emit Out(label: probe.label, armed: probe.armed, equal: state = (other as :Probe), text: state as :Text, isProbe: state is :Probe)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| compared | Compared | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  compared:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:2" }
        - name: other
          value: { type: ":Handle", value: "@Probe:1" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
          - name: armed
            value: { type: ":Boolean", value: true }
          - name: equal
            value: { type: ":Boolean", value: true }
          - name: text
            value: { type: ":Text", value: ":Record(\"Probe\", [armed: true, label: \"Alpha\", range: 120])" }
          - name: isProbe
            value: { type: ":Boolean", value: true }
```

---

## Test: member reads of a model state cost nothing, a whole use costs its fields

With a budget of 6, `Read` reads two fields of a model state within its six instructions. `Show` fits with a Record
state; with a model state, `as :Text` builds the lazy Record of three declared fields, which exceeds the budget.

### Case description

```yaml
gesBlock: case
id: model-member-reads
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 6
sources:
  - name: model-member-reads.ges
    program: main
handles:
  schemas: ["schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }\nprojection :ProbeLabel of :Probe as { label, range }\nhandle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Marked of :Probe with id :Number integer between 0 and 255 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Probe:1", record: ":Record(\"Probe\", [label: 'Alpha', range: 120, armed: true])", version: { type: ":Number.int64", value: "1" } }
    - { handle: "@Probe:2", model: ":Record(\"Probe\", [label: 'Alpha', range: 120, armed: true])", version: { type: ":Number.int64", value: "1" } }
    - { handle: "@Probe:3", model: ":Record(\"Probe\", [label: 'Beta', range: 40, armed: false])", version: { type: ":Number.int64", value: "1" } }
```

### Source code under test

```ges
module main
on Read(probe as @Probe) {
  emit Out(label: probe.label, range: probe.range)
}
on Show(probe as @Probe) {
  let state be probe as :Probe
  emit Out(text: state as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| read | Read | completion | |
| eager | Show | completion | |
| lazy | Show | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  read:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:2" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
          - name: range
            value: { type: ":Number.int64", value: "120" }
    runtimeLimits:
      exclude:
        - any: true
  eager:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:1" }
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Probe\", [armed: true, label: \"Alpha\", range: 120])" }
    runtimeLimits:
      exclude:
        - any: true
  lazy:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:3" }
    local: []
    runtimeLimits:
      include:
        - name: "MaxExecutionSteps"
```

---

## Test: a whole use of a model state costs exactly its declared fields

With a budget of 9, the six instructions of `Show` and the three fields of the model state fit exactly.

### Case description

```yaml
gesBlock: case
id: model-whole-use-fits
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 9
sources:
  - name: model-whole-use-fits.ges
    program: main
handles:
  schemas: ["schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }\nprojection :ProbeLabel of :Probe as { label, range }\nhandle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Marked of :Probe with id :Number integer between 0 and 255 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Probe:2", model: ":Record(\"Probe\", [label: 'Alpha', range: 120, armed: true])", version: { type: ":Number.int64", value: "1" } }
```

### Source code under test

```ges
module main
on Read(probe as @Probe) {
  emit Out(label: probe.label, range: probe.range)
}
on Show(probe as @Probe) {
  let state be probe as :Probe
  emit Out(text: state as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| lazy | Show | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  lazy:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:2" }
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Probe\", [armed: true, label: \"Alpha\", range: 120])" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: a projected model state costs the fields of its view

A model of the full state answers a read through `:ProbeLabel`; the host projects it without building it. With a
budget of 9, `Viewed` reads a field and converts the view of two fields within its seven instructions and the charge
of two; `Ranged` executes one more instruction, so the charge takes it beyond the budget at its last instruction, after
it emitted.

### Case description

```yaml
gesBlock: case
id: model-projection
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 9
sources:
  - name: model-projection.ges
    program: main
handles:
  schemas: ["schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }\nprojection :ProbeLabel of :Probe as { label, range }\nhandle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Marked of :Probe with id :Number integer between 0 and 255 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Probe:4", model: ":Record(\"Probe\", [label: 'Gamma', range: 300, armed: true])", version: { type: ":Number.int64", value: "2" } }
    - { handle: "@Probe:5", model: ":Record(\"Probe\", [label: 'Delta', range: 7, armed: true])", version: { type: ":Number.int64", value: "2" } }
```

### Source code under test

```ges
module main
on Viewed(probe as @Probe(:ProbeLabel)) {
  let view be probe as :ProbeLabel
  emit Out(label: probe.label, text: view as :Text)
}
on Ranged(probe as @Probe(:ProbeLabel)) {
  let view be probe as :ProbeLabel
  emit Out(label: probe.label, range: probe.range, text: view as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| viewed | Viewed | completion | |
| ranged | Ranged | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  viewed:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:4" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Gamma" }
          - name: text
            value: { type: ":Text", value: ":Record(\"ProbeLabel\", [label: \"Gamma\", range: 300])" }
    runtimeLimits:
      exclude:
        - any: true
  ranged:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:5" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Delta" }
          - name: range
            value: { type: ":Number.int64", value: "7" }
          - name: text
            value: { type: ":Text", value: ":Record(\"ProbeLabel\", [label: \"Delta\", range: 7])" }
    runtimeLimits:
      include:
        - name: "MaxExecutionSteps"
```

---

## Test: the host keeps a built model state until its version changes

With a budget of 9, `Show` builds the model state of revision 1 for `as :Text`. The next message's read is answered
`unchanged`, so `Heavy` converts the held state, whose map is built, within its eight instructions. Revision 2 is a
new lazy Record: building it costs three steps again, which takes `Heavy` beyond the budget.

### Case description

```yaml
gesBlock: case
id: model-versions
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 9
sources:
  - name: model-versions.ges
    program: main
handles:
  schemas: ["schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }\nprojection :ProbeLabel of :Probe as { label, range }\nhandle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Marked of :Probe with id :Number integer between 0 and 255 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Probe:2", model: ":Record(\"Probe\", [label: 'Alpha', range: 120, armed: true])", version: { type: ":Number.int64", value: "1" } }
    - { handle: "@Probe:2", unchanged: true }
    - { handle: "@Probe:2", model: ":Record(\"Probe\", [label: 'Alpha', range: 130, armed: true])", version: { type: ":Number.int64", value: "2" } }
```

### Source code under test

```ges
module main
on Read(probe as @Probe) {
  emit Out(label: probe.label, range: probe.range)
}
on Show(probe as @Probe) {
  let state be probe as :Probe
  emit Out(text: state as :Text)
}
on Heavy(probe as @Probe) {
  let state be probe as :Probe
  emit Out(text: state as :Text, label: state.label, range: state.range)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Show | completion | |
| held | Heavy | completion | |
| changed | Heavy | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:2" }
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Probe\", [armed: true, label: \"Alpha\", range: 120])" }
    runtimeLimits:
      exclude:
        - any: true
  held:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:2" }
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Probe\", [armed: true, label: \"Alpha\", range: 120])" }
          - name: label
            value: { type: ":Text", value: "Alpha" }
          - name: range
            value: { type: ":Number.int64", value: "120" }
    runtimeLimits:
      exclude:
        - any: true
  changed:
    input:
      args:
        - name: probe
          value: { type: ":Handle", value: "@Probe:2" }
    local: []
    runtimeLimits:
      include:
        - name: "MaxExecutionSteps"
```

---

## Test: hashing a model state leaves its map to the handler

`@Marked` is versioned by `hash(#ges)`, so the host hashes the model state when it takes the answer. The hash reads its
fields without building its map, so the conversion in `Weighed` builds it: with a budget of 11, the eight instructions
and the three fields of the model state fit exactly.

### Case description

```yaml
gesBlock: case
id: model-content-hash
requires:
  optional: [lazy-records]
runtimeLimits:
  maxExecutionSteps: 11
sources:
  - name: model-content-hash.ges
    program: main
handles:
  schemas: ["schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }\nprojection :ProbeLabel of :Probe as { label, range }\nhandle @Probe of :Probe with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Marked of :Probe with id :Number integer between 0 and 255 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Marked:5", model: ":Record(\"Probe\", [label: 'Echo', range: 9, armed: true])" }
```

### Source code under test

```ges
module main
on Weighed(mark as @Marked) {
  let state be mark as :Probe
  emit Out(text: state as :Text, label: state.label, range: state.range)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| weighed | Weighed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  weighed:
    input:
      args:
        - name: mark
          value: { type: ":Handle", value: "@Marked:5" }
    local:
      - name: Out
        args:
          - name: text
            value: { type: ":Text", value: ":Record(\"Probe\", [armed: true, label: \"Echo\", range: 9])" }
          - name: label
            value: { type: ":Text", value: "Echo" }
          - name: range
            value: { type: ":Number.int64", value: "9" }
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: a model answer's passed content hash is trusted

The resolver passes the content hash `1111…` with the model state of `@Marked:1`, whose content hash differs. Without
model checks the host trusts the hash a model answer passes, so the handle carrying it reads the state. A Record answer
of `@Marked:2` with the same passed hash is hashed and fails with `runtime.handleVersionMismatch`.

### Case description

```yaml
gesBlock: case
id: model-passed-content-hash
requires:
  optional: [lazy-records]
sources:
  - name: model-passed-content-hash.ges
    program: main
handles:
  schemas: ["schema :Probe as { label: :Text max 16, range: :Number integer between 0 and 1000, armed: :Boolean }\nhandle @Marked of :Probe with id :Number integer between 0 and 255 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Marked:1", model: ":Record(\"Probe\", [label: 'Echo', range: 9, armed: true])", version: { type: ":Bytes", value: "1111111111111111111111111111111111111111111111111111111111111111" } }
    - { handle: "@Marked:2", document: ":Schema(:Probe)\nlabel: 'Echo'\nrange: 9\narmed: true\n", version: { type: ":Bytes", value: "1111111111111111111111111111111111111111111111111111111111111111" } }
```

### Source code under test

```ges
module main
on Seen(mark as @Marked) {
  emit Out(label: mark.label)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| model | Seen | completion | |
| record | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  model:
    input:
      args:
        - name: mark
          value: { type: ":Handle", value: "@Marked:1~1111111111111111111111111111111111111111111111111111111111111111" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Echo" }
  record:
    input:
      args:
        - name: mark
          value: { type: ":Handle", value: "@Marked:2~1111111111111111111111111111111111111111111111111111111111111111" }
    diagnostics:
      - phase: runtime
        code: runtime.handleVersionMismatch
        symbol: "@Marked:2~1111111111111111111111111111111111111111111111111111111111111111"
        programName: "main"
        handlerName: "Seen(mark)"
```
