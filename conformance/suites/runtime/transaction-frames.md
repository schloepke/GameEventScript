---
formatVersion: 1
suiteId: runtime.transaction-frames
title: Frame budgets and transaction blocks
kind: scriptApi
level: scenario
categories: [conformance]
tags: [transactions, stores, host, limits]
---

# Frame budgets and transaction blocks

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

A handler never pauses inside a [transaction block](../../../specs/Language.md#transactions): a frame whose budget ends
there runs over it until the block ends and reports what it executed
([HostRuntime](../../../specs/HostRuntime.md#frames-and-transaction-blocks)). `frameOpcodes` lists the reported steps of
each frame.

---

## Test: a block longer than the budget runs to its end

With a budget of 1 every step is a frame of its own, up to the step before the block. The frame that begins the block runs
all of it and reports its steps; the frames after it are single steps again, since the host carries nothing over.

### Case description

```yaml
gesBlock: case
id: longer-than-budget
sources:
  - name: longer-than-budget.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Go(by) {
  let start be by + 1
  transaction {
    set @Count(1).n to start
    add by to @Count(1).n
    add 1 to @Count(2).n
  }
  emit Out(first: @Count(1).n, second: @Count(2).n)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | frames | 1 |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args:
        - { name: by, value: { type: ":Number.int64", value: "2" } }
    local:
      - name: Out
        args:
          - { name: first, value: { type: ":Number.int64", value: "5" } }
          - { name: second, value: { type: ":Number.int64", value: "1" } }
    paused: true
    frameOpcodes: [1, 1, 1, 27, 1, 1, 1, 1, 1, 1, 1, 1, 0]
```

---

## Test: a budget that ends at the edges of a block

The handler runs 5 steps before its block, and the block ends with step 16. A budget that ends just before the block pauses there.
One that ends with the first step of the block or with the last but one runs over to its end. One that ends with the last
step of the block pauses behind it without an overrun, and one step more runs one step of what follows.

### Case description

```yaml
gesBlock: case
id: budget-at-block-edges
sources:
  - name: budget-at-block-edges.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Go(by) {
  let start be by + 1
  let twice be start * 2
  transaction {
    set @Count(1).n to twice
    add by to @Count(1).n
  }
  emit Out(n: @Count(1).n)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Go | completion | |
| before | Go | frames | 5 |
| begins | Go | frames | 6 |
| inside | Go | frames | 15 |
| ends | Go | frames | 16 |
| after | Go | frames | 17 |

### Expectation

```yaml
gesBlock: expect
steps:
  fill:
    input:
      args:
        - { name: by, value: { type: ":Number.int64", value: "2" } }
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "8" } }
  before:
    input:
      args:
        - { name: by, value: { type: ":Number.int64", value: "2" } }
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "8" } }
    paused: true
    frameOpcodes: [5, 11, 5, 0]
  begins:
    input:
      args:
        - { name: by, value: { type: ":Number.int64", value: "2" } }
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "8" } }
    paused: true
    frameOpcodes: [16, 5]
  inside:
    input:
      args:
        - { name: by, value: { type: ":Number.int64", value: "2" } }
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "8" } }
    paused: true
    frameOpcodes: [16, 5]
  ends:
    input:
      args:
        - { name: by, value: { type: ":Number.int64", value: "2" } }
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "8" } }
    paused: true
    frameOpcodes: [16, 5]
  after:
    input:
      args:
        - { name: by, value: { type: ":Number.int64", value: "2" } }
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "8" } }
    paused: true
    frameOpcodes: [17, 4]
```

---

## Test: the overrun ends the frame before the next handler and message

The first handler's block uses more than the whole budget, so the frame ends with the block, before the native handler of the
same message. The next frame gets its full budget and goes on with the rest of the handler, the native handler, which costs no
steps, and the following messages.

### Case description

```yaml
gesBlock: case
id: following-handler-and-message
nativeHandlers:
  - message: Go
    priority: -1
    emit:
      - name: Second
        args:
          - { name: n, value: { type: ":Number.int64", value: "0" } }
sources:
  - name: following-handler-and-message.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Go {
  transaction {
    for step from 1 to 3 { add step to @Count(1).n }
  }
  emit Next()
}
on Next { emit Third(n: @Count(1).n) }
on Later { emit Fourth() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | frame | 20 |
| rest | Later | frame | 20 |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    paused: true
    frameOpcodes: [33]
  rest:
    local:
      - name: Next
      - name: Second
        args:
          - { name: n, value: { type: ":Number.int64", value: "0" } }
      - name: Fourth
      - name: Third
        args:
          - { name: n, value: { type: ":Number.int64", value: "6" } }
    paused: false
    frameOpcodes: [11]
```

---

## Test: functions a block calls do not pause

The block calls a function that loops and calls another one. None of their steps ends the frame, though each would use up
the budget many times.

### Case description

```yaml
gesBlock: case
id: functions-inside-a-block
sources:
  - name: functions-inside-a-block.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
function double(n) { return n * 2 }
function total(last) {
  return ((from 1 to last) as :Range)[:fold sum be 0, n => sum + double(n: n)]
}
on Go {
  transaction { set @Count(1).n to total(last: 10) }
  emit Out(n: @Count(1).n)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | frames | 2 |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "110" } }
    paused: true
    frameOpcodes: [132, 2, 2, 1]
```

---

## Test: the charge of a lazy Record inside a block does not pause

Building the whole Record inside the block charges one step per declared field, which the frame reports with the steps of
the block. The eager Record of the same fields costs three steps less.

### Case description

```yaml
gesBlock: case
id: lazy-charge-inside-a-block
requires:
  optional: [lazy-records]
sources:
  - name: lazy-charge-inside-a-block.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Fill { transaction { set @Count(1).n to 1 } }
on Go(contact) {
  transaction { set @Count(1).n to (contact as :Map)[:count] }
  emit Out(n: @Count(1).n)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| fill | Fill | completion | |
| eager | Go | frames | 2 |
| lazy | Go | frames | 2 |

### Expectation

```yaml
gesBlock: expect
steps:
  eager:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "2" } }
    paused: true
    frameOpcodes: [10, 2, 2, 1]
  lazy:
    input:
      args:
        - name: contact
          value:
            type: ":Contact"
            form: lazy
            absent: [range]
            entries:
              - { key: label, value: { type: ":Text", value: "rock" } }
              - { key: strength, value: { type: ":Number.int64", value: "7" } }
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "2" } }
    paused: true
    frameOpcodes: [13, 2, 2, 1]
```

---

## Test: a frame pauses between two blocks

A frame that ran over its budget in one block ends with it, also when another block follows at once.

### Case description

```yaml
gesBlock: case
id: blocks-in-a-row
sources:
  - name: blocks-in-a-row.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Go {
  transaction { add 1 to @Count(1).n }
  transaction { add 1 to @Count(1).n }
  emit Out(n: @Count(1).n)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | frames | 1 |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "2" } }
    paused: true
    frameOpcodes: [1, 18, 7, 1, 1, 1, 1, 1, 0]
```

---

## Test: a repeat of a key opens no block

The repeat skips the body and only names the first transaction, so it opens no block and its frames stay single steps.

### Case description

```yaml
gesBlock: case
id: repeated-key
sources:
  - name: repeated-key.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Go {
  let result be transaction keyed by 'once' { add 1 to @Count(1).n }
  emit Out(n: @Count(1).n, id: result.@id)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Go | frames | 1 |
| repeat | Go | frames | 1 |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "1" } }
          - { name: id, value: { type: ":Number.int64", value: "1" } }
    paused: true
    frameOpcodes: [1, 1, 18, 1, 1, 1, 1, 1, 1, 0]
  repeat:
    local:
      - name: Out
        args:
          - { name: n, value: { type: ":Number.int64", value: "1" } }
          - { name: id, value: { type: ":Number.int64", value: "1" } }
    paused: true
    frameOpcodes: [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0]
```

---

## Test: a rejected block runs to its end

The verb on a type mismatch rejects the block. Its remaining verbs change nothing, and the frame ends with the block all the same.

### Case description

```yaml
gesBlock: case
id: rejected-block
sources:
  - name: rejected-block.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Go {
  let result be transaction {
    set @Count(1).n to "many"
    add 1 to @Count(2).n
  }
  emit Out(reason: result.reason as :Text, n: @Count[:count])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | frames | 1 |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local:
      - name: Out
        args:
          - { name: reason, value: { type: ":Text", value: "#typeMismatch" } }
          - { name: n, value: { type: ":Number.int64", value: "0" } }
    paused: true
    frameOpcodes: [1, 24, 1, 1, 1, 1, 1, 0]
```

---

## Test: the step limit of the handler ends a block that does not stop

The first frames use one step each before the block. The frame that begins it runs the rest of the handler's 60 steps and stops
with the limit. The block writes nothing and takes no transaction id, and the next message runs as usual.

### Case description

```yaml
gesBlock: case
id: limit-inside-a-block
runtimeLimits:
  maxExecutionSteps: 60
sources:
  - name: limit-inside-a-block.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Break {
  let result be transaction keyed by 'once' {
    add 1 to @Count(1).n
    for step from 1 to 100 { add 1 to @Count(2).n }
  }
  emit Out(id: result.@id)
}
on Look {
  let result be transaction keyed by 'once' { add 1 to @Count(2).n }
  emit Out(entries: @Count[:count], second: @Count(2).n, id: result.@id)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| break | Break | frames | 1 |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  break:
    paused: true
    frameOpcodes: [1, 1, 58]
    runtimeLimits:
      include:
        - { name: MaxExecutionSteps, limit: 60 }
  look:
    local:
      - name: Out
        args:
          - { name: entries, value: { type: ":Number.int64", value: "1" } }
          - { name: second, value: { type: ":Number.int64", value: "1" } }
          - { name: id, value: { type: ":Number.int64", value: "1" } }
```

---

## Test: a block whose last step is the last one allowed commits

The handler may execute 19 steps, the last of which ends its block. The block commits, and the handler stops with the limit behind it.

### Case description

```yaml
gesBlock: case
id: limit-at-the-end-of-a-block
runtimeLimits:
  maxExecutionSteps: 19
sources:
  - name: limit-at-the-end-of-a-block.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Go {
  transaction { add 1 to @Count(1).n }
  emit Out(n: @Count(1).n)
}
on Look { emit Seen(n: @Count(1).n) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | frames | 2 |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    paused: false
    frameOpcodes: [19]
    runtimeLimits:
      include:
        - { name: MaxExecutionSteps, limit: 19 }
  look:
    local:
      - name: Seen
        args:
          - { name: n, value: { type: ":Number.int64", value: "1" } }
```

---

## Test: a fault inside a block ends the block and the handler

The extension fails in the middle of the block, in the frame that ran over its budget. The block writes nothing; the frame reports
the steps up to the fault, and the handler after it runs in the next pump.

### Case description

```yaml
gesBlock: case
id: fault-inside-a-block
sources:
  - name: fault-inside-a-block.ges
    program: main
```

### Source code under test

```ges
module main
record :Count as { n: :Number default 0 }
handle @Count of :Count with id :Number integer between 0 and 9
on Go {
  transaction {
    add 1 to @Count(1).n
    set @Count(2).n to :test.fail()
  }
}
on Look { emit Seen(n: @Count[:count], id: @Transaction[:count]) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | frames | 1 |
| look | Look | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    paused: true
    frameOpcodes: [1, 21]
    diagnostics:
      - phase: runtime
        programName: "main"
        handlerName: "Go()"
        code: runtime.extensionCallFailed
  look:
    local:
      - name: Seen
        args:
          - { name: n, value: { type: ":Number.int64", value: "0" } }
          - { name: id, value: { type: ":Number.int64", value: "0" } }
```
