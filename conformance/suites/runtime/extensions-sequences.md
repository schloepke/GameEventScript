---
formatVersion: 1
suiteId: "runtime.extensions-sequences"
title: "RuntimeExtensionsSequences"
categories: [conformance]
---

# RuntimeExtensionsSequences

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies portable extension calls together with sequence and pipeline execution.

---

## Test: extensions support unary variadic labeled and predicate calls

This runtime case exercises “extensions support unary variadic labeled and predicate calls” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0001
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "extensions support unary variadic labeled and predicate calls.ges"
    program: main
```

### Source code under test

```ges
on Start(value, heading, target) {
  let values be [10, 20, 30]
  let floored be floor value
  let flooredCall be floor(value)
  let floorPredicate be nothing
  let maxed be max of 2 and 8 and 5
  let turnA be :nav.shortestTurn from: heading to: target
  let turnB be :nav.shortestTurn(from: heading, to: target)
  let northA be heading is :nav.isNorth
  let northB be :nav.isNorth heading
  let vectorTotal be :test.vectorSum :Vector(1m, 2m, 3m)
  let asList be ([10, 20, 30]) as :List
  emit Done(floored: floored, flooredCall: flooredCall, floorPredicate: floorPredicate, maxed: maxed, turnA: turnA, turnB: turnB, northA: northA, northB: northB, vectorTotal: vectorTotal, valuesIsList: values is :List, valuesLen: values[:count], list2: asList[2])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    input:
      args:
        - name: "value"
          value:
            type: ":Number.binary64"
            value: "10.75"
        - name: "heading"
          value:
            type: ":Quantity.binary64"
            value: "350"
            unit: ":degree"
        - name: "target"
          value:
            type: ":Quantity.binary64"
            value: "10"
            unit: ":degree"
    local:
      - name: "Done"
        args:
          - name: "floored"
            value:
              type: ":Number.int64"
              value: "10"
          - name: "flooredCall"
            value:
              type: ":Number.int64"
              value: "10"
          - name: "floorPredicate"
            value:
              type: ":Nothing"
          - name: "maxed"
            value:
              type: ":Number.int64"
              value: "8"
          - name: "turnA"
            value:
              type: ":Quantity.int64"
              value: "20"
              unit: ":degree"
          - name: "turnB"
            value:
              type: ":Quantity.int64"
              value: "20"
              unit: ":degree"
          - name: "northA"
            value:
              type: ":Boolean"
              value: true
          - name: "northB"
            value:
              type: ":Boolean"
              value: true
          - name: "vectorTotal"
            value:
              type: ":Quantity.int64"
              value: "6"
              unit: ":meter"
          - name: "valuesIsList"
            value:
              type: ":Boolean"
              value: true
          - name: "valuesLen"
            value:
              type: ":Number.int64"
              value: "3"
          - name: "list2"
            value:
              type: ":Number.int64"
              value: "20"
```

---

## Test: built-in series support term take drop and first term coercion

This runtime case exercises “built-in series support term take drop and first term coercion” and verifies the declared messages, values, and execution result.

### Case description

```yaml
gesBlock: case
id: case-0002
kind: scriptApi
level: scenario
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
sources:
  - name: "built-in series support term take drop and first term coercion.ges"
    program: main
```

### Source code under test

```ges
on Start() {
  let fib be series fibonacci
  let fact be series factorial
  let naturals be from 0 to 9
  let odd be from 1 to 9 step 2
  let dropped be fib[:drop first 5]
  emit Done(fibIsSeries: fib is :Series, droppedIsSeries: dropped is :Series, noLookup: fib[1], seriesLen: fib[:count], badTerm: fib[:term 'x'], takeLast: fib[:take last 2], dropLast: fib[:drop last 1], filterNothing: fib[:filter item where true], bareFirst: fib as :Number, naturalZero: naturals[1], naturalThree: naturals[4], oddFourth: odd[5], fibZero: fib[:term 0], fibOne: fib[:term 1], fibSeven: fib[:term 7], droppedZero: dropped[:term 0], factZero: fact[:term 0], factFive: fact[:term 5], firstNaturals: naturals[:take first 4], firstOdd: odd[:take first 3])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| step-0001 | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  step-0001:
    local:
      - name: "Done"
        args:
          - name: "fibIsSeries"
            value:
              type: ":Boolean"
              value: true
          - name: "droppedIsSeries"
            value:
              type: ":Boolean"
              value: true
          - name: "noLookup"
            value:
              type: ":Nothing"
          - name: "seriesLen"
            value:
              type: ":Nothing"
          - name: "badTerm"
            value:
              type: ":Nothing"
          - name: "takeLast"
            value:
              type: ":Nothing"
          - name: "dropLast"
            value:
              type: ":Nothing"
          - name: "filterNothing"
            value:
              type: ":Nothing"
          - name: "bareFirst"
            value:
              type: ":Number.int64"
              value: "0"
          - name: "naturalZero"
            value:
              type: ":Number.int64"
              value: "0"
          - name: "naturalThree"
            value:
              type: ":Number.int64"
              value: "3"
          - name: "oddFourth"
            value:
              type: ":Number.int64"
              value: "9"
          - name: "fibZero"
            value:
              type: ":Number.int64"
              value: "0"
          - name: "fibOne"
            value:
              type: ":Number.int64"
              value: "1"
          - name: "fibSeven"
            value:
              type: ":Number.int64"
              value: "13"
          - name: "droppedZero"
            value:
              type: ":Number.int64"
              value: "5"
          - name: "factZero"
            value:
              type: ":Number.int64"
              value: "1"
          - name: "factFive"
            value:
              type: ":Number.int64"
              value: "120"
          - name: "firstNaturals"
            value:
              type: ":Range.int64"
              from: "0"
              to: "3"
              step: "1"
          - name: "firstOdd"
            value:
              type: ":Range.int64"
              from: "1"
              to: "5"
              step: "2"
```

---

## Test: r25-extension-short-form-parse-number

This case accepts parse as a unary extension argument and agrees with the parenthesized call form.

### Case description

```yaml
gesBlock: case
id: r25-extension-short-form-parse-number
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start(value) { emit Done(short: :test.echo parse value, parenthesized: :test.echo(parse value)) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "42"
    local:
      - name: Done
        args:
          - name: "short"
            value:
              type: ":Number.int64"
              value: "42"
          - name: "parenthesized"
            value:
              type: ":Number.int64"
              value: "42"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r25-extension-short-form-parse-text

This case accepts parse as a unary extension argument and agrees with the parenthesized call form.

### Case description

```yaml
gesBlock: case
id: r25-extension-short-form-parse-text
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start(value) { emit Done(short: :test.echo parse value, parenthesized: :test.echo(parse value)) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "Hello"
    local:
      - name: Done
        args:
          - name: "short"
            value:
              type: ":Text"
              value: "Hello"
          - name: "parenthesized"
            value:
              type: ":Text"
              value: "Hello"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: r25-extension-parse-precedence

This case keeps parse inside the unary extension argument and addition outside that argument.

### Case description

```yaml
gesBlock: case
id: r25-extension-parse-precedence
kind: scriptApi
level: atomic
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start(value) { emit Done(value: :math.floor parse value + 1.5) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input:
      args:
        - name: "value"
          value:
            type: ":Text"
            value: "2.7"
    local:
      - name: Done
        args:
          - name: "value"
            value:
              type: ":Number.binary64"
              value: "3.5"
    runtimeLimits:
      exclude:
        - any: true
```

---

## Test: an unexpected extension failure reports a stable runtime error

This case exercises an extension function that throws an exception other than a
deliberately reported fault. The handler ends with a diagnosable runtime error;
no local message is emitted.

### Case description

```yaml
gesBlock: case
id: extension-call-unexpected-failure
kind: scriptApi
level: atomic
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
```

### Source code under test

```ges
module callbackfailures

on Start {
  let outcome be :test.fail()
  emit Done(outcome: outcome)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    diagnostics:
      - phase: runtime
        programName: "callbackfailures"
        handlerName: "Start()"
        code: runtime.extensionCallFailed
```

---

## Test: a declared extension fault reports its own stable code

This case exercises an extension function that deliberately reports a defined
failure. The handler ends with a diagnosable runtime error carrying the
extension's own code; no local message is emitted.

### Case description

```yaml
gesBlock: case
id: extension-call-declared-fault
kind: scriptApi
level: atomic
comparison:
  binary64:
    mode: ulp
    maxUlps: 4096
```

### Source code under test

```ges
module callbackfailures

on Start {
  let outcome be :test.declaredFault()
  emit Done(outcome: outcome)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    diagnostics:
      - phase: runtime
        programName: "callbackfailures"
        handlerName: "Start()"
        code: test.declaredFault
```

---

## Test: an unexpected extension failure survives random-scope cleanup

This scenario's failing extension leaves a seeded random scope open. Cleanup must preserve
its original diagnostic, stop that handler before its emit, and allow the next
handler to run. A later message must draw from the untouched host stream.

### Case description

```yaml
gesBlock: case
id: extension-call-unexpected-failure-random-cleanup
kind: scriptApi
level: scenario
random:
  sequence: ["42"]
```

### Source code under test

```ges
module callbackfailures

on Start {
  let outcome be :test.failWithRandomScope()
  emit MustNotRun(outcome: outcome)
}

on Start {
  emit Continued
}

on Check {
  emit Done(value: random from 1 to 100)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |
| check | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: "Continued"
    diagnostics:
      - phase: runtime
        programName: "callbackfailures"
        handlerName: "Start()"
        code: runtime.extensionCallFailed
        symbol: "test.failWithRandomScope"
  check:
    local:
      - name: "Done"
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
```

---

## Test: a declared extension failure survives random-scope cleanup

This scenario's failing extension leaves a seeded random scope open. Cleanup must preserve
its original diagnostic, stop that handler before its emit, and allow the next
handler to run. A later message must draw from the untouched host stream.

### Case description

```yaml
gesBlock: case
id: extension-call-declared-failure-random-cleanup
kind: scriptApi
level: scenario
random:
  sequence: ["42"]
```

### Source code under test

```ges
module callbackfailures

on Start {
  let outcome be :test.declaredFaultWithRandomScope()
  emit MustNotRun(outcome: outcome)
}

on Start {
  emit Continued
}

on Check {
  emit Done(value: random from 1 to 100)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |
| check | Check | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: "Continued"
    diagnostics:
      - phase: runtime
        programName: "callbackfailures"
        handlerName: "Start()"
        code: test.declaredFault
  check:
    local:
      - name: "Done"
        args:
          - name: "value"
            value:
              type: ":Number.int64"
              value: "42"
```

---

## Test: extension-result-postfix-chains

This case verifies chained suffixes on parenthesized extension results while preserving short-form argument binding.

### Case description

```yaml
gesBlock: case
id: extension-result-postfix-chains
kind: scriptApi
level: scenario
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start() {
  emit Done(
    member: :test.echo([nested: [id: 7]]).nested.id,
    indexed: :test.echo([[id: 3], [id: 5]])[2].id,
    pipeline: :test.echo([1, 2, 3])[:filter item where item > 1][:count],
    precedence: :test.echo([id: 3]).id ^ 2 + 1,
    split: :test.echo('a,b')[:split on ','][:count],
    nested: :test.echo(:test.echo([id: 8]).id),
    short: (:test.toJson [id: 7].id) = :test.toJson(7),
    grouped: (:test.echo [id: 9]).id
  )
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - name: "member"
            value:
              type: ":Number.int64"
              value: "7"
          - name: "indexed"
            value:
              type: ":Number.int64"
              value: "5"
          - name: "pipeline"
            value:
              type: ":Number.int64"
              value: "2"
          - name: "precedence"
            value:
              type: ":Number.int64"
              value: "10"
          - name: "split"
            value:
              type: ":Number.int64"
              value: "2"
          - name: "nested"
            value:
              type: ":Number.int64"
              value: "8"
          - name: "short"
            value:
              type: ":Boolean"
              value: true
          - name: "grouped"
            value:
              type: ":Number.int64"
              value: "9"
```

---

## Test: extension calls as an index

This case verifies that an extension call is an index expression in brackets, with and without parentheses, and that selector steps may follow it.

### Case description

```yaml
gesBlock: case
id: extension-call-index
kind: scriptApi
level: scenario
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start() {
  let rows be [[1, 2], [3, 4, 5]]
  emit Done(
    grouped: rows[:test.echo(2)],
    short: rows[:test.echo 1],
    member: rows[:test.echo([id: 2]).id][1],
    sum: [10, 20, 30][:test.echo(1) + 1],
    steps: rows[:test.echo(2) :reverse],
    selected: [1, 2][:select v => :test.truth :last],
    key: [a: 7][:test.echo('a')]
  )
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: grouped, value: { type: ":List", items: [{ type: ":Number.int64", value: "3" }, { type: ":Number.int64", value: "4" }, { type: ":Number.int64", value: "5" }] } }
          - { name: short, value: { type: ":List", items: [{ type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "2" }] } }
          - { name: member, value: { type: ":Number.int64", value: "3" } }
          - { name: sum, value: { type: ":Number.int64", value: "20" } }
          - { name: steps, value: { type: ":List", items: [{ type: ":Number.int64", value: "5" }, { type: ":Number.int64", value: "4" }, { type: ":Number.int64", value: "3" }] } }
          - { name: selected, value: { type: ":Boolean", value: true } }
          - { name: key, value: { type: ":Number.int64", value: "7" } }
```

---

## Test: Text literals that read like selectors and extension calls

This case verifies that a Text literal stays a literal, also when its content begins with a colon: a member after it reads the literal, and it is an operand and an element like every other Text.

### Case description

```yaml
gesBlock: case
id: colon-text-literals
kind: scriptApi
level: scenario
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start() {
  emit Done(
    member: ":ab".length,
    spaced: (":test".truth),
    operand: :test.echo ":count",
    combined: [":zip", ":union"],
    chained: [":first", "b"][:first],
    compared: [":split", "b"][:filter v where v is ":split" :count],
    index: [`first`: 1][:test.echo ":first"]
  )
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: member, value: { type: ":Nothing" } }
          - { name: spaced, value: { type: ":Nothing" } }
          - { name: operand, value: { type: ":Text", value: ":count" } }
          - { name: combined, value: { type: ":List", items: [{ type: ":Text", value: ":zip" }, { type: ":Text", value: ":union" }] } }
          - { name: chained, value: { type: ":Text", value: ":first" } }
          - { name: compared, value: { type: ":Number.int64", value: "1" } }
          - { name: index, value: { type: ":Nothing" } }
```

---

## Test: an extension call without arguments ends at its line

This case verifies that the line break after an extension call without parentheses and arguments separates it from a statement, a declaration and the next field of a record, and that an argument or an operator on the next line still continues the call.

### Case description

```yaml
gesBlock: case
id: extension-call-line-end
kind: scriptApi
level: scenario
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
record :Probe as {
  first: :Boolean computed by :test.truth
  second: :Boolean computed by :test.truth
  third: :Text default 'c'
}
handle @Box of :Content with id :Number integer between 0 and 9
record :Content as { count: :Number }
function truth() be :test.truth
handle @Bin of :Content with id :Number integer between 0 and 9
function holds() be :test.truth
constant $one be 1

on Start() {
  let plain be :test.truth
  let set be :test.nested.deep.truth // a comment
  let after be 2

  transaction {
    let inner be :test.truth
    set @Box(1) to :Content(count: 3)
    let other be :test.truth
    add $one to @Box(1).count
  }
  let assigned be :test.truth
  if assigned { emit Step(0) }
  let counted be :test.truth
  for i in [1] { emit Step(i) }
  let drawn be :test.truth
  random with 3 { emit Step(2) }
  let raw be :test.truth
  asm { let seven; LoadInteger seven, 7 }
  let sent be :test.truth
  emit Done(
    values: [plain, set, after, assigned, counted, drawn, raw, sent, truth(), holds()],
    stored: @Box(1).count,
    probe: :Probe()
  )
  let operand be :test.echo
    after
  let listed be :nav.shortestTurn
    from: 10° to: 30°
  let tagged be :test.echo
    of 5
  let grouped be :test.echo
    (6)
  let joined be :test.truth
    and after > 1
  let text be :test.truth
    as :Text
  emit Continued(operand, listed, tagged, grouped, joined, text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Step
        args:
          - { name: "_", value: { type: ":Number.int64", value: "0" } }
      - name: Step
        args:
          - { name: "_", value: { type: ":Number.int64", value: "1" } }
      - name: Step
        args:
          - { name: "_", value: { type: ":Number.int64", value: "2" } }
      - name: Done
        args:
          - { name: "values", value: { type: ":List", items: [{ type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Number.int64", value: "2" }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }, { type: ":Boolean", value: true }] } }
          - { name: "stored", value: { type: ":Number.int64", value: "4" } }
          - { name: "probe", value: { type: ":Probe", entries: [{ key: first, value: { type: ":Boolean", value: true } }, { key: second, value: { type: ":Boolean", value: true } }, { key: third, value: { type: ":Text", value: "c" } }] } }
      - name: Continued
        args:
          - { name: "_", value: { type: ":Number.int64", value: "2" } }
          - { name: "_", value: { type: ":Quantity.int64", value: "20", unit: "°" } }
          - { name: "_", value: { type: ":Number.int64", value: "5" } }
          - { name: "_", value: { type: ":Number.int64", value: "6" } }
          - { name: "_", value: { type: ":Boolean", value: true } }
          - { name: "_", value: { type: ":Text", value: "true" } }
```

---

## Test: nested extension namespaces in every call position

This case verifies that the longest dotted path names the function, with parentheses, without them, with labels, after `of`, after `is`, inside selectors, as an operand and in inline assembly, and that a field of a result needs parentheses.

### Case description

```yaml
gesBlock: case
id: nested-extension-calls
kind: scriptApi
level: scenario
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
function through(_ value) be :test.nested.echo(value)
predicate north(_ value) be value is :nav.core.isNorth

on Start() {
  let rows be [[1, 2], [3, 4, 5]]
  let assembled be asm {
    CallExternal assembled, :test.nested.echo(14)
  }
  emit Done(
    grouped: :test.nested.echo(1),
    short: :test.nested.echo 2 + 1,
    tagged: :test.nested.echo of 4,
    labeled: :nav.core.shortestTurn(from: 10°, to: 30°),
    ungrouped: :nav.core.shortestTurn from: 30° to: 10°,
    bare: :test.nested.deep.truth,
    parentheses: :test.nested.deep.truth(),
    tested: 0° is :nav.core.isNorth,
    negated: 90° is not :nav.core.isNorth,
    declared: 90° is north,
    called: through(5),
    member: :test.nested.echo([id: 6]).id,
    shortMember: (:test.nested.echo [id: 7]).id,
    indexed: :test.nested.echo(rows)[2][:count],
    index: rows[:test.nested.echo(2) :reverse],
    selected: [8, 90][:filter v where v is not :nav.core.isNorth :select v => :test.nested.echo v],
    operand: :test.nested.echo :test.echo :test.nested.echo 9,
    keywords: :test.`if`.`empty`(10) + :test.length.distance 11,
    parsed: parse ':test.nested.echo(1)',
    assembled: assembled
  )
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: grouped, value: { type: ":Number.int64", value: "1" } }
          - { name: short, value: { type: ":Number.int64", value: "3" } }
          - { name: tagged, value: { type: ":Number.int64", value: "4" } }
          - { name: labeled, value: { type: ":Quantity.int64", value: "20", unit: "°" } }
          - { name: ungrouped, value: { type: ":Quantity.int64", value: "-20", unit: "°" } }
          - { name: bare, value: { type: ":Boolean", value: true } }
          - { name: parentheses, value: { type: ":Boolean", value: true } }
          - { name: tested, value: { type: ":Boolean", value: true } }
          - { name: negated, value: { type: ":Boolean", value: true } }
          - { name: declared, value: { type: ":Boolean", value: false } }
          - { name: called, value: { type: ":Number.int64", value: "5" } }
          - { name: member, value: { type: ":Number.int64", value: "6" } }
          - { name: shortMember, value: { type: ":Number.int64", value: "7" } }
          - { name: indexed, value: { type: ":Number.int64", value: "3" } }
          - { name: index, value: { type: ":List", items: [{ type: ":Number.int64", value: "5" }, { type: ":Number.int64", value: "4" }, { type: ":Number.int64", value: "3" }] } }
          - { name: selected, value: { type: ":List", items: [{ type: ":Number.int64", value: "90" }] } }
          - { name: operand, value: { type: ":Number.int64", value: "9" } }
          - { name: keywords, value: { type: ":Number.int64", value: "21" } }
          - { name: parsed, value: { type: ":Text", value: ":test.nested.echo(1)" } }
          - { name: assembled, value: { type: ":Number.int64", value: "14" } }
```

---

## Test: extension namespaces spelled like selector words

This case verifies that a selector word that a dot and a name follow is an extension namespace in brackets as elsewhere, and that the selector keeps its meaning.

### Case description

```yaml
gesBlock: case
id: selector-word-namespaces
kind: scriptApi
level: scenario
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
on Start() {
  let rows be [[1, 2], [3, 4, 5]]
  emit Done(
    index: rows[:count.echo(2)],
    short: rows[:count.echo 1],
    combined: rows[:zip.echo(1)],
    split: rows[:split.echo(1)],
    steps: rows[:count.echo(2) :count],
    after: rows[:select row => :count.echo row[:count] :reverse],
    literal: [:zip.echo(6), :count.echo(7)],
    operand: :test.echo :count.echo 8,
    nested: rows[:shuffle.nested.echo(2)][:last],
    tested: 0° is :count.isNorth,
    plain: rows[:count],
    zipped: [:zip [1], [2]][:first][:sum]
  )
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - name: Done
        args:
          - { name: index, value: { type: ":List", items: [{ type: ":Number.int64", value: "3" }, { type: ":Number.int64", value: "4" }, { type: ":Number.int64", value: "5" }] } }
          - { name: short, value: { type: ":List", items: [{ type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "2" }] } }
          - { name: combined, value: { type: ":List", items: [{ type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "2" }] } }
          - { name: split, value: { type: ":List", items: [{ type: ":Number.int64", value: "1" }, { type: ":Number.int64", value: "2" }] } }
          - { name: steps, value: { type: ":Number.int64", value: "3" } }
          - { name: after, value: { type: ":List", items: [{ type: ":Number.int64", value: "3" }, { type: ":Number.int64", value: "2" }] } }
          - { name: literal, value: { type: ":List", items: [{ type: ":Number.int64", value: "6" }, { type: ":Number.int64", value: "7" }] } }
          - { name: operand, value: { type: ":Number.int64", value: "8" } }
          - { name: nested, value: { type: ":Number.int64", value: "5" } }
          - { name: tested, value: { type: ":Boolean", value: true } }
          - { name: plain, value: { type: ":Number.int64", value: "2" } }
          - { name: zipped, value: { type: ":Number.int64", value: "3" } }
```
