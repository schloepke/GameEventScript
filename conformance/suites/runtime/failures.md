---
formatVersion: 1
suiteId: runtime.failures
title: Failures: a nothing with a reason
categories: [conformance]
tags: [functions, failures]
---

# Failures: a nothing with a reason

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify [failures](../../../specs/Language.md#failures): how a function [fails](../../../specs/Language.md#fail), how a script
[asks](../../../specs/Language.md#asking-for-a-failure) for the reason and [tries](../../../specs/Language.md#try) an expression, and how every operation
[passes a failure on](../../../specs/Language.md#passing-failures-on). The tables of the last part write each operation once with its text, a failure
`f` with the tag `#f`, a second one `g` with `#g` and a plain nothing `n`; `#none` stands for a plain `nothing` and `#value` for any other value.

---

## Test: a function fails

`fail` ends the function with a failure, as a statement or inside an expression, with or without details. A failure is a `nothing`.

### Case description

```yaml
gesBlock: case
id: fail-forms
kind: scriptApi
level: scenario
sources:
  - name: fail-forms.ges
    program: main
```

### Source code under test

```ges
record :Search as { name: :Text }
function find(items, name) {
  for item in items { if item.name = name return item }
  fail #notFound with :Search(name: name)
}
function ratio(a, b) be a / b when b <> 0 otherwise fail #noParts
function price(order) be order.price default fail #missing with [field: "price"]
on Start {
  let missing be find(items: [], name: "axe")
  emit Statement(tag: failure of missing, details: failure details of missing, failed: missing is failure, nothing: missing is nothing)
  emit Found(value: find(items: [[name: "axe", hp: 3]], name: "axe").hp)
  emit Choice(tag: failure of ratio(a: 1, b: 0), details: failure details of ratio(a: 1, b: 0), value: ratio(a: 1, b: 2))
  emit Default(tag: failure of price(order: [a: 1]), details: failure details of price(order: [a: 1]), value: price(order: [price: 3]))
  emit Never(failed: 3 is failure, plain: nothing is failure, tag: failure of nothing, details: failure details of [a: 1])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Statement", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "notFound"}}, {"name": "details", "value": {"type": ":Search", "entries": [{"key": "name", "value": {"type": ":Text", "value": "axe"}}]}}, {"name": "failed", "value": {"type": ":Boolean", "value": "true"}}, {"name": "nothing", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Found", "args": [{"name": "value", "value": {"type": ":Number.int64", "value": "3"}}]}
      - {"name": "Choice", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "noParts"}}, {"name": "details", "value": {"type": ":Nothing"}}, {"name": "value", "value": {"type": ":Number.binary64", "value": "0.5"}}]}
      - {"name": "Default", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "missing"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "field", "value": {"type": ":Text", "value": "price"}}]}}, {"name": "value", "value": {"type": ":Number.int64", "value": "3"}}]}
      - {"name": "Never", "args": [{"name": "failed", "value": {"type": ":Boolean", "value": "false"}}, {"name": "plain", "value": {"type": ":Boolean", "value": "false"}}, {"name": "tag", "value": {"type": ":Nothing"}}, {"name": "details", "value": {"type": ":Nothing"}}]}
    diagnostics: []
```

---

## Test: the tag of fail

The tag may be any expression. A failure in its place is passed on as it is and `with` is ignored; every other value gives `#invalidFailure`.

### Case description

```yaml
gesBlock: case
id: fail-tag
kind: scriptApi
level: scenario
sources:
  - name: fail-tag.ges
    program: main
```

### Source code under test

```ges
constant $reason be #constant
function failWith(tag, details) {
  fail tag with details
}
function constantTag() be fail $reason
on Start {
  let first be failWith(tag: #first, details: [a: 1])
  let second be failWith(tag: first, details: [b: 2])
  emit PassedOn(tag: failure of second, details: failure details of second)
  let wrong be failWith(tag: "text", details: [c: 3])
  emit Invalid(tag: failure of wrong, details: failure details of wrong, nothing: failure of failWith(tag: nothing, details: nothing), number: failure of failWith(tag: 3, details: nothing))
  emit LeftOut(text: failure details of failWith(tag: #x, details: "text"), list: failure details of failWith(tag: #x, details: [1]), nothing: failure details of failWith(tag: #x, details: nothing), tag: failure of failWith(tag: #x, details: 5))
  emit Long(tag: failure of failWith(tag: #averylongtagname, details: nothing), fixed: failure of constantTag())
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "PassedOn", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "first"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "1"}}]}}]}
      - {"name": "Invalid", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "invalidFailure"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "c", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"name": "nothing", "value": {"type": ":Tag", "value": "invalidFailure"}}, {"name": "number", "value": {"type": ":Tag", "value": "invalidFailure"}}]}
      - {"name": "LeftOut", "args": [{"name": "text", "value": {"type": ":Nothing"}}, {"name": "list", "value": {"type": ":Nothing"}}, {"name": "nothing", "value": {"type": ":Nothing"}}, {"name": "tag", "value": {"type": ":Tag", "value": "x"}}]}
      - {"name": "Long", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "averylongtagname"}}, {"name": "fixed", "value": {"type": ":Tag", "value": "constant"}}]}
    diagnostics: []
```

---

## Test: fail and a choice

As a statement, the tag of `fail` is a whole expression, so a choice chooses the tag. In an expression, `fail` takes one operand, and only a choice that starts with `when` belongs to it.

### Case description

```yaml
gesBlock: case
id: fail-choice
kind: scriptApi
level: scenario
sources:
  - name: fail-choice.ges
    program: main
```

### Source code under test

```ges
function statement(c) { fail #a when c otherwise #b }
function prefix(c) be fail when c then #a otherwise #b
function expression(c) be fail #a when c otherwise "value"
function parentheses(c) be fail (#a when c otherwise #b) with [c: c]
on Start {
  emit Statement(yes: failure of statement(c: true), no: failure of statement(c: false))
  emit Prefix(yes: failure of prefix(c: true), no: failure of prefix(c: false))
  emit Expression(yes: failure of expression(c: true), no: expression(c: false))
  emit Parentheses(yes: failure of parentheses(c: true), no: failure of parentheses(c: false))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Statement", "args": [{"name": "yes", "value": {"type": ":Tag", "value": "a"}}, {"name": "no", "value": {"type": ":Tag", "value": "b"}}]}
      - {"name": "Prefix", "args": [{"name": "yes", "value": {"type": ":Tag", "value": "a"}}, {"name": "no", "value": {"type": ":Tag", "value": "b"}}]}
      - {"name": "Expression", "args": [{"name": "yes", "value": {"type": ":Tag", "value": "a"}}, {"name": "no", "value": {"type": ":Text", "value": "value"}}]}
      - {"name": "Parentheses", "args": [{"name": "yes", "value": {"type": ":Tag", "value": "a"}}, {"name": "no", "value": {"type": ":Tag", "value": "b"}}]}
    diagnostics: []
```

---

## Test: fail ends the function everywhere

A `fail` inside a loop, a selector, a nested call or a `random with` ends the function at once, and the random stream of the caller goes on as if nothing had been open.

### Case description

```yaml
gesBlock: case
id: fail-ends
kind: scriptApi
level: scenario
sources:
  - name: fail-ends.ges
    program: main
```

### Source code under test

```ges
function drawn(limit) {
  random with 3 {
    for i from 1 to 5 {
      let value be random with 3 (random 1 to 9) + (nothing default fail #drawn when i > limit otherwise 0)
    }
  }
  return "none"
}
function doubled(xs) be xs[:select x => x * 2 when x > 0 otherwise fail #negative with [x: x]]
function loop(xs) {
  for x in xs and y in x { if y = 3 { fail #three } }
}
function built(x) be [1, [2, x default 3], [a: 4, b: 5 when x is nothing otherwise fail #built]]
predicate positive(x) be x > 0 default fail #unknown
on Start {
  random with 7 {
    let before be random 1 to 1000
    let tag be failure of drawn(limit: 1)
    let after be random 1 to 1000
    random with 7 { emit Random(tag: tag, same: random 1 to 1000 = before, next: random 1 to 1000 = after) }
  }
  emit Selector(tag: failure of doubled(xs: [1, 2, -3, 4]), details: failure details of doubled(xs: [1, 2, -3, 4]), value: doubled(xs: [1, 2]))
  emit Loop(tag: failure of loop(xs: [[1], [2, 3]]))
  emit Built(list: failure of built(x: 1), after: built(x: nothing))
  emit Predicate(tag: failure of (nothing is positive), value: 3 is positive, choice: "no" when nothing is positive otherwise "else")
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Random", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "drawn"}}, {"name": "same", "value": {"type": ":Boolean", "value": "true"}}, {"name": "next", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Selector", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "negative"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "-3"}}]}}, {"name": "value", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "4"}]}}]}
      - {"name": "Loop", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "three"}}]}
      - {"name": "Built", "args": [{"name": "list", "value": {"type": ":Tag", "value": "built"}}, {"name": "after", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}, {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "b", "value": {"type": ":Number.int64", "value": "5"}}]}]}}]}
      - {"name": "Predicate", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "unknown"}}, {"name": "value", "value": {"type": ":Boolean", "value": "true"}}, {"name": "choice", "value": {"type": ":Text", "value": "else"}}]}
    diagnostics: []
```

---

## Test: try binds and handles a failure

The block runs only for a failure. The name is visible in it and afterwards; the reason and the details exist only in the block. A plain `nothing` is no failure.

### Case description

```yaml
gesBlock: case
id: try-let
kind: scriptApi
level: scenario
sources:
  - name: try-let.ges
    program: main
```

### Source code under test

```ges
function make(kind) {
  if kind = #bad { fail #broken with [kind: kind] }
  if kind = #good { return "value" }
}
on Start {
  try let a be make(kind: #bad) on failure as reason, details {
    emit Failed(name: "a", reason: reason, details: details, nothing: a is nothing)
  }
  emit After(tag: failure of a)
  try let b be make(kind: #bad)
  on failure as reason {
    let details be "own"
    emit Failed(name: "b", reason: reason, details: details, nothing: b is nothing)
  }
  try let c be make(kind: #good) on failure { emit Wrong() }
  emit After(tag: c)
  try let d be make(kind: #absent) on failure { emit Wrong() }
  emit After(tag: d is nothing)
  try make(kind: #bad) on failure { emit Failed(name: "expression", reason: nothing, details: nothing, nothing: true) }
  try make(kind: #good) on failure as reason { emit Wrong() }
  if true try make(kind: #bad) on failure as reason { emit Failed(name: "body", reason: reason, details: nothing, nothing: true) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Failed", "args": [{"name": "name", "value": {"type": ":Text", "value": "a"}}, {"name": "reason", "value": {"type": ":Tag", "value": "broken"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "kind", "value": {"type": ":Tag", "value": "bad"}}]}}, {"name": "nothing", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "After", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "broken"}}]}
      - {"name": "Failed", "args": [{"name": "name", "value": {"type": ":Text", "value": "b"}}, {"name": "reason", "value": {"type": ":Tag", "value": "broken"}}, {"name": "details", "value": {"type": ":Text", "value": "own"}}, {"name": "nothing", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "After", "args": [{"name": "tag", "value": {"type": ":Text", "value": "value"}}]}
      - {"name": "After", "args": [{"name": "tag", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Failed", "args": [{"name": "name", "value": {"type": ":Text", "value": "expression"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "details", "value": {"type": ":Nothing"}}, {"name": "nothing", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Failed", "args": [{"name": "name", "value": {"type": ":Text", "value": "body"}}, {"name": "reason", "value": {"type": ":Tag", "value": "broken"}}, {"name": "details", "value": {"type": ":Nothing"}}, {"name": "nothing", "value": {"type": ":Boolean", "value": "true"}}]}
    diagnostics: []
```

---

## Test: try in a function

The block may return or fail with a reason of its own, and a `try` may stand in the block of another one.

### Case description

```yaml
gesBlock: case
id: try-function
kind: scriptApi
level: scenario
sources:
  - name: try-function.ges
    program: main
```

### Source code under test

```ges
function inner(x) be x when x = 3 otherwise fail when x = 1 then #one otherwise #two
function outer(x) {
  try let value be inner(x: x) on failure as reason {
    if reason = #one { return "one" }
    try inner(x: 1) on failure as second { fail #outer with [first: reason, second: second] }
  }
  return value + 1
}
on Start {
  emit Results(a: outer(x: 1), b: failure of outer(x: 2), c: outer(x: 3), d: failure details of outer(x: 2))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Results", "args": [{"name": "a", "value": {"type": ":Text", "value": "one"}}, {"name": "b", "value": {"type": ":Tag", "value": "outer"}}, {"name": "c", "value": {"type": ":Number.int64", "value": "4"}}, {"name": "d", "value": {"type": ":Map", "entries": [{"key": "first", "value": {"type": ":Tag", "value": "two"}}, {"key": "second", "value": {"type": ":Tag", "value": "one"}}]}}]}
    diagnostics: []
```

---

## Test: the value form

`:Failure(#tag)` and `:Failure(#tag, details)` build a failure without ending anything; `parse` reads the same form, and as Text a failure is `nothing`.

### Case description

```yaml
gesBlock: case
id: failure-constructor
kind: scriptApi
level: scenario
sources:
  - name: failure-constructor.ges
    program: main
```

### Source code under test

```ges
on Start {
  let a be :Failure(#own)
  let b be :Failure(details: [n: 1], tag: #late)
  emit Built(a: failure of a, b: failure of b, details: failure details of b, again: failure of :Failure(b, [n: 2]), wrong: failure of :Failure(5))
  let p be parse ":Failure(#p, [n: 1, m: [1, 2]])"
  emit Parsed(tag: failure of p, details: failure details of p, plain: failure of (parse ":Failure(#q)"), labels: failure of (parse ":Failure(tag: #r, details: [a: 1])"), nested: failure of (parse "[1, :Failure(#s)]")[2])
  emit Rejected(text: parse ":Failure(5)", strict: parse strict ":Failure(5)", none: parse strict ":Failure()", details: parse strict ":Failure(#a, 3)", many: parse strict ":Failure(#a, [b: 1], 2)")
  emit Strict(tag: failure of (parse strict ":Failure(#p)"))
  emit AsText(plain: b as :Text, list: [a, 1] as :Text, joined: "x" + (a default "none"))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Built", "args": [{"name": "a", "value": {"type": ":Tag", "value": "own"}}, {"name": "b", "value": {"type": ":Tag", "value": "late"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "again", "value": {"type": ":Tag", "value": "late"}}, {"name": "wrong", "value": {"type": ":Tag", "value": "invalidFailure"}}]}
      - {"name": "Parsed", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "p"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "m", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "n", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "plain", "value": {"type": ":Tag", "value": "q"}}, {"name": "labels", "value": {"type": ":Tag", "value": "r"}}, {"name": "nested", "value": {"type": ":Tag", "value": "s"}}]}
      - {"name": "Rejected", "args": [{"name": "text", "value": {"type": ":Nothing"}}, {"name": "strict", "value": {"type": ":Nothing"}}, {"name": "none", "value": {"type": ":Nothing"}}, {"name": "details", "value": {"type": ":Nothing"}}, {"name": "many", "value": {"type": ":Nothing"}}]}
      - {"name": "Strict", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "p"}}]}
      - {"name": "AsText", "args": [{"name": "plain", "value": {"type": ":Text", "value": "nothing"}}, {"name": "list", "value": {"type": ":Text", "value": "[nothing, 1]"}}, {"name": "joined", "value": {"type": ":Text", "value": "xnone"}}]}
    diagnostics: []
```

---

## Test: containers keep a failure

Lists, Maps, Records, messages and constants of a script keep a failure inside them, so a handler still finds the reason. A typed field of a Record keeps it whatever its type.

### Case description

```yaml
gesBlock: case
id: kept-inside
kind: scriptApi
level: scenario
sources:
  - name: kept-inside.ges
    program: main
```

### Source code under test

```ges
record :Data as { n: :Number, any: :Tag, text: :Text, flag: :Boolean }
on Sent(value, list, number as :Number) {
  emit Received(value: failure of value, details: failure details of value, list: failure of list[1], number: failure of number)
}
on Start {
  let f be :Failure(#f, [n: 1])
  let list be [1, f, [f]]
  emit List(size: list[:count], tag: failure of list[2], nested: failure of list[3][1])
  let map be [a: f, b: [c: f]]
  emit Map(tag: failure of map.a, nested: failure of map.b.c, keys: map[:keys])
  let data be :Data(n: f, any: f, text: f, flag: f)
  emit Record(n: failure of data.n, any: failure of data.any, text: failure of data.text, flag: failure of data.flag)
  emit Sent(value: f, list: [f], number: f)
  emit Joined(tag: failure of ([1] | [f])[2], zipped: failure of ([1] zip [f])[1].right, sorted: failure of [f, 1][:sort ascending], reversed: failure of [f, 1][:reverse][2])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "List", "args": [{"name": "size", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "tag", "value": {"type": ":Tag", "value": "f"}}, {"name": "nested", "value": {"type": ":Tag", "value": "f"}}]}
      - {"name": "Map", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "f"}}, {"name": "nested", "value": {"type": ":Tag", "value": "f"}}, {"name": "keys", "value": {"type": ":List", "items": [{"type": ":Text", "value": "a"}, {"type": ":Text", "value": "b"}]}}]}
      - {"name": "Record", "args": [{"name": "n", "value": {"type": ":Tag", "value": "f"}}, {"name": "any", "value": {"type": ":Tag", "value": "f"}}, {"name": "text", "value": {"type": ":Tag", "value": "f"}}, {"name": "flag", "value": {"type": ":Tag", "value": "f"}}]}
      - {"name": "Sent", "args": [{"name": "value", "value": {"type": ":Nothing"}}, {"name": "list", "value": {"type": ":List", "items": [{"type": ":Nothing"}]}}, {"name": "number", "value": {"type": ":Nothing"}}]}
      - {"name": "Joined", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "f"}}, {"name": "zipped", "value": {"type": ":Tag", "value": "f"}}, {"name": "sorted", "value": {"type": ":Tag", "value": "f"}}, {"name": "reversed", "value": {"type": ":Tag", "value": "f"}}]}
      - {"name": "Received", "args": [{"name": "value", "value": {"type": ":Tag", "value": "f"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "list", "value": {"type": ":Tag", "value": "f"}}, {"name": "number", "value": {"type": ":Tag", "value": "f"}}]}
    diagnostics: []
```

---

## Test: the reason never counts

A failure equals a plain `nothing` and every other failure inside a List, Map or Record, for `:distinct`, groups, set operators and the sort rank. Two failures are compared by their tags.

### Case description

```yaml
gesBlock: case
id: equality
kind: scriptApi
level: scenario
sources:
  - name: equality.ges
    program: main
```

### Source code under test

```ges
record :Data as { n: :Number }
on Start {
  let f be :Failure(#f, [n: 1])
  let g be :Failure(#g)
  emit Direct(equal: f = g, unequal: f <> g, nothing: f = nothing, tags: failure of f = failure of g, same: failure of f = failure of :Failure(#f))
  emit Inside(lists: [f] = [g], nothing: [f] = [nothing], value: [f] = [0], maps: [a: f] = [a: nothing], records: :Data(n: f) = :Data(n: g), messages: Hit(a: f) = Hit(a: g))
  emit Distinct(size: [f, nothing, g][:distinct][:count], first: failure of [g, f][:distinct][1], by: failure of [f, g][:distinct by x => x][1])
  emit Groups(size: [[k: f], [k: g], [k: nothing]][:group by x => x.k][:count])
  emit Sets(union: ([f] | [g])[:count], intersect: ([f] & [nothing])[:count], contains: [nothing][:contains f], member: g in [f])
  emit Order(rank: [f, 1, g, nothing][:take highest 2] = [nothing, 1][:take highest 2], lowest: failure of [1, g, f][:take lowest 1][1])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Direct", "args": [{"name": "equal", "value": {"type": ":Nothing"}}, {"name": "unequal", "value": {"type": ":Nothing"}}, {"name": "nothing", "value": {"type": ":Nothing"}}, {"name": "tags", "value": {"type": ":Boolean", "value": "false"}}, {"name": "same", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Inside", "args": [{"name": "lists", "value": {"type": ":Boolean", "value": "true"}}, {"name": "nothing", "value": {"type": ":Boolean", "value": "true"}}, {"name": "value", "value": {"type": ":Boolean", "value": "false"}}, {"name": "maps", "value": {"type": ":Boolean", "value": "true"}}, {"name": "records", "value": {"type": ":Boolean", "value": "true"}}, {"name": "messages", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Distinct", "args": [{"name": "size", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "first", "value": {"type": ":Tag", "value": "g"}}, {"name": "by", "value": {"type": ":Tag", "value": "f"}}]}
      - {"name": "Groups", "args": [{"name": "size", "value": {"type": ":Number.int64", "value": "1"}}]}
      - {"name": "Sets", "args": [{"name": "union", "value": {"type": ":Number.int64", "value": "2"}}, {"name": "intersect", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "contains", "value": {"type": ":Boolean", "value": "true"}}, {"name": "member", "value": {"type": ":Boolean", "value": "true"}}]}
      - {"name": "Order", "args": [{"name": "rank", "value": {"type": ":Boolean", "value": "true"}}, {"name": "lowest", "value": {"type": ":Tag", "value": "g"}}]}
    diagnostics: []
```

---

## Test: a handler reads the reason

A failure travels through calculations of a handler, a plain `nothing` in between does not hide it, and `default nothing` drops it.

### Case description

```yaml
gesBlock: case
id: handler-try
kind: scriptApi
level: scenario
sources:
  - name: handler-try.ges
    program: main
```

### Source code under test

```ges
function stats(id) be fail #unknown with [id: id]
on Start {
  let hp be stats(id: "x").hp
  let total be (nothing + hp * 2) as :Number
  emit Total(tag: failure of total, dropped: (total default nothing) is failure, value: total default 5)
  if let value be hp { emit Wrong() } else { emit Else(tag: failure of hp) }
  if hp > 3 { emit Wrong() }
  for item in hp { emit Wrong() }
  emit Tail(unknown: failure of (hp > 3 and true), known: hp > 3 and false)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Total", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "unknown"}}, {"name": "dropped", "value": {"type": ":Boolean", "value": "false"}}, {"name": "value", "value": {"type": ":Number.int64", "value": "5"}}]}
      - {"name": "Else", "args": [{"name": "tag", "value": {"type": ":Tag", "value": "unknown"}}]}
      - {"name": "Tail", "args": [{"name": "unknown", "value": {"type": ":Tag", "value": "unknown"}}, {"name": "known", "value": {"type": ":Boolean", "value": "false"}}]}
    diagnostics: []
```

---

## Test: an extension gives a failure

A native function sets a failure as its result; its arguments may be failures, which the call does not test.

### Case description

```yaml
gesBlock: case
id: extension
kind: scriptApi
level: scenario
sources:
  - name: extension.ges
    program: main
```

### Source code under test

```ges
on Start {
  let a be :test.failing('noPath', [x: 1, y: 2])
  let b be :test.failing('aNameOfMoreThanTen', nothing)
  emit Result(a: failure of a, details: failure details of a, b: failure of b, none: failure details of b, echo: failure of :test.echo(a), sum: failure of (a + 1))
  try :test.failing('noPath', nothing) on failure as reason { emit Tried(reason: reason) }
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Result", "args": [{"name": "a", "value": {"type": ":Tag", "value": "noPath"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "y", "value": {"type": ":Number.int64", "value": "2"}}]}}, {"name": "b", "value": {"type": ":Tag", "value": "aNameOfMoreThanTen"}}, {"name": "none", "value": {"type": ":Nothing"}}, {"name": "echo", "value": {"type": ":Tag", "value": "noPath"}}, {"name": "sum", "value": {"type": ":Tag", "value": "noPath"}}]}
      - {"name": "Tried", "args": [{"name": "reason", "value": {"type": ":Tag", "value": "noPath"}}]}
    diagnostics: []
```

---

## Test: the value format of a failure

The value JSON keeps the tag and the details, and leaves out details that are not there.

### Case description

```yaml
gesBlock: case
id: json
kind: scriptApi
level: scenario
sources:
  - name: json.ges
    program: main
```

### Source code under test

```ges
record :Data as { n: :Number }
on Start {
  emit Written(tag: :test.toJson(:Failure(#noPath)), details: :test.toJson([1, :Failure(#noPath, [n: 1])]), data: :test.toJson(:Failure(#noPath, :Data(n: :Failure(#inner)))))
  let a be :test.fromJson('{"value":{"type":"Failure","tag":"noPath"},"version":1}')
  let b be :test.fromJson('{"version":1,"value":{"type":"List","items":[{"details":{"type":"Map","entries":[{"key":"n","value":{"type":"Boolean","value":true}}]},"tag":"aNameOfMoreThanTen","type":"Failure"}]}}')
  emit Read(a: failure of a, none: failure details of a, b: failure of b[1], details: failure details of b[1])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Written", "args": [{"name": "tag", "value": {"type": ":Text", "value": "{\"value\":{\"tag\":\"noPath\",\"type\":\"Failure\"},\"version\":1}"}}, {"name": "details", "value": {"type": ":Text", "value": "{\"value\":{\"items\":[{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"},{\"details\":{\"entries\":[{\"key\":\"n\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"1\"}}],\"type\":\"Map\"},\"tag\":\"noPath\",\"type\":\"Failure\"}],\"type\":\"List\"},\"version\":1}"}}, {"name": "data", "value": {"type": ":Text", "value": "{\"value\":{\"details\":{\"entries\":[{\"key\":\"n\",\"value\":{\"tag\":\"inner\",\"type\":\"Failure\"}}],\"name\":\"Data\",\"type\":\"Record\"},\"tag\":\"noPath\",\"type\":\"Failure\"},\"version\":1}"}}]}
      - {"name": "Read", "args": [{"name": "a", "value": {"type": ":Tag", "value": "noPath"}}, {"name": "none", "value": {"type": ":Nothing"}}, {"name": "b", "value": {"type": ":Tag", "value": "aNameOfMoreThanTen"}}, {"name": "details", "value": {"type": ":Map", "entries": [{"key": "n", "value": {"type": ":Boolean", "value": "true"}}]}}]}
    diagnostics: []
```

---

## Test: passing on: arithmetic

Arithmetic gives the first failing operand from the left, also behind a plain `nothing`.

### Case description

```yaml
gesBlock: case
id: table-arithmetic
kind: scriptApi
level: scenario
sources:
  - name: table-arithmetic.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['f + 1', f + 1, #f],
    ['1 + f', 1 + f, #f],
    ['f + g', f + g, #f],
    ['g + f', g + f, #g],
    ['n + f', n + f, #f],
    ['f + n', f + n, #f],
    ['n + n', n + n, #none],
    ['f - 1', f - 1, #f],
    ['1 - f', 1 - f, #f],
    ['f - g', f - g, #f],
    ['g - f', g - f, #g],
    ['n - f', n - f, #f],
    ['f - n', f - n, #f],
    ['n - n', n - n, #none],
    ['f * 1', f * 1, #f],
    ['1 * f', 1 * f, #f],
    ['f * g', f * g, #f],
    ['g * f', g * f, #g],
    ['n * f', n * f, #f],
    ['f * n', f * n, #f],
    ['n * n', n * n, #none],
    ['f / 1', f / 1, #f],
    ['1 / f', 1 / f, #f],
    ['f / g', f / g, #f],
    ['g / f', g / f, #g],
    ['n / f', n / f, #f],
    ['f / n', f / n, #f],
    ['n / n', n / n, #none],
    ['f div 1', f div 1, #f],
    ['1 div f', 1 div f, #f],
    ['f div g', f div g, #f],
    ['g div f', g div f, #g],
    ['n div f', n div f, #f],
    ['f div n', f div n, #f],
    ['n div n', n div n, #none],
    ['f mod 1', f mod 1, #f],
    ['1 mod f', 1 mod f, #f],
    ['f mod g', f mod g, #f],
    ['g mod f', g mod f, #g],
    ['n mod f', n mod f, #f],
    ['f mod n', f mod n, #f],
    ['n mod n', n mod n, #none],
    ['f rem 1', f rem 1, #f],
    ['1 rem f', 1 rem f, #f],
    ['f rem g', f rem g, #f],
    ['g rem f', g rem f, #g],
    ['n rem f', n rem f, #f],
    ['f rem n', f rem n, #f],
    ['n rem n', n rem n, #none],
    ['f ^ 1', f ^ 1, #f],
    ['1 ^ f', 1 ^ f, #f],
    ['f ^ g', f ^ g, #f],
    ['g ^ f', g ^ f, #g],
    ['n ^ f', n ^ f, #f],
    ['f ^ n', f ^ n, #f],
    ['n ^ n', n ^ n, #none],
    ['-f', -f, #f],
    ['f²', f², #f],
    ['f³', f³, #f],
    ['2 * (3 + f) - g', 2 * (3 + f) - g, #f],
    ['g - 2 * (3 + f)', g - 2 * (3 + f), #g],
    ['0 / 0', 0 / 0, #invalidMath],
    ['1m + 2s', 1m + 2s, #invalidMath],
    ['f + "x"', f + "x", #f],
    ['3m * f', 3m * f, #f],
    ['f / 0', f / 0, #f],
    ['0 mod 0 + f', 0 mod 0 + f, #invalidMath]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "67"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: comparisons and equality

A comparison whose result is unknown because of a failure gives that failure.

### Case description

```yaml
gesBlock: case
id: table-comparisons
kind: scriptApi
level: scenario
sources:
  - name: table-comparisons.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['f < 1', f < 1, #f],
    ['1 < f', 1 < f, #f],
    ['f < g', f < g, #f],
    ['g < f', g < f, #g],
    ['n < f', n < f, #f],
    ['f < n', f < n, #f],
    ['n < n', n < n, #none],
    ['f > 1', f > 1, #f],
    ['1 > f', 1 > f, #f],
    ['f > g', f > g, #f],
    ['g > f', g > f, #g],
    ['n > f', n > f, #f],
    ['f > n', f > n, #f],
    ['n > n', n > n, #none],
    ['f <= 1', f <= 1, #f],
    ['1 <= f', 1 <= f, #f],
    ['f <= g', f <= g, #f],
    ['g <= f', g <= f, #g],
    ['n <= f', n <= f, #f],
    ['f <= n', f <= n, #f],
    ['n <= n', n <= n, #none],
    ['f >= 1', f >= 1, #f],
    ['1 >= f', 1 >= f, #f],
    ['f >= g', f >= g, #f],
    ['g >= f', g >= f, #g],
    ['n >= f', n >= f, #f],
    ['f >= n', f >= n, #f],
    ['n >= n', n >= n, #none],
    ['f = 1', f = 1, #f],
    ['1 = f', 1 = f, #f],
    ['f = g', f = g, #f],
    ['g = f', g = f, #g],
    ['n = f', n = f, #f],
    ['f = n', f = n, #f],
    ['n = n', n = n, #none],
    ['f <> 1', f <> 1, #f],
    ['1 <> f', 1 <> f, #f],
    ['f <> g', f <> g, #f],
    ['g <> f', g <> f, #g],
    ['n <> f', n <> f, #f],
    ['f <> n', f <> n, #f],
    ['n <> n', n <> n, #none],
    ['f is less than 3', f is less than 3, #f],
    ['f is at least g', f is at least g, #f],
    ['f is 5', f is 5, #f],
    ['f is not 5', f is not 5, #f],
    ['5 is (f)', 5 is (f), #f],
    ['f is between 1 and 3', f is between 1 and 3, #f],
    ['2 is between f and 3', 2 is between f and 3, #f],
    ['2 is between 1 and f', 2 is between 1 and f, #f],
    ['2 is between f and g', 2 is between f and g, #f],
    ['0 is between 1 and f', 0 is between 1 and f, #value],
    ['2 is not between f and 3', 2 is not between f and 3, #f],
    ['"a" < f', "a" < f, #f],
    ['1m < f', 1m < f, #f]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "55"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: Boolean logic

The unknown result of a connective is its first failing operand. Where the other operand decides the result alone, the reason is lost.

### Case description

```yaml
gesBlock: case
id: table-logic
kind: scriptApi
level: scenario
sources:
  - name: table-logic.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['f and true', f and true, #f],
    ['true and f', true and f, #f],
    ['f and false', f and false, #value],
    ['false and f', false and f, #value],
    ['f and g', f and g, #f],
    ['n and f', n and f, #f],
    ['f and n', f and n, #f],
    ['f or false', f or false, #f],
    ['false or f', false or f, #f],
    ['f or true', f or true, #value],
    ['true or f', true or f, #value],
    ['f or g', f or g, #f],
    ['n or f', n or f, #f],
    ['f or n', f or n, #f],
    ['f xor true', f xor true, #f],
    ['true xor f', true xor f, #f],
    ['f xor g', f xor g, #f],
    ['g xor f', g xor f, #g],
    ['n xor f', n xor f, #f],
    ['f -> true', f -> true, #value],
    ['f -> false', f -> false, #f],
    ['true -> f', true -> f, #f],
    ['false -> f', false -> f, #value],
    ['f -> g', f -> g, #f],
    ['g -> f', g -> f, #g],
    ['n -> f', n -> f, #f],
    ['not f', not f, #f],
    ['not not f', not not f, #f],
    ['not n', not n, #none],
    ['f and 1', f and 1, #f]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "30"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: member and index reads

A read through a failure gives the failure; a missing member or element stays a plain `nothing`.

### Case description

```yaml
gesBlock: case
id: table-reads
kind: scriptApi
level: scenario
sources:
  - name: table-reads.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['f.x', f.x, #f],
    ['f.x.y', f.x.y, #f],
    ['f[1]', f[1], #f],
    ['f["x"]', f["x"], #f],
    ['f[#x]', f[#x], #f],
    ['[1, 2][f]', [1, 2][f], #f],
    ['[a: 1][f]', [a: 1][f], #f],
    ['f[g]', f[g], #f],
    ['[1, 2][9]', [1, 2][9], #none],
    ['[a: 1].b', [a: 1].b, #none],
    ['n.x', n.x, #none],
    ['n[1]', n[1], #none],
    ['[f, 1][1]', [f, 1][1], #f],
    ['[a: f].a', [a: f].a, #f],
    ['[a: f]["a"]', [a: f]["a"], #f],
    ['"abc"[f]', "abc"[f], #f],
    [':Data(x: 1)[f]', :Data(x: 1)[f], #f],
    ['Order(a: 1)[f]', Order(a: 1)[f], #f],
    [':Vector(1, 2)[f]', :Vector(1, 2)[f], #f],
    ['[a: [f]].a[1]', [a: [f]].a[1], #f]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "20"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: casts

A cast hands the failure on, except the casts that promise a value.

### Case description

```yaml
gesBlock: case
id: table-casts
kind: scriptApi
level: scenario
sources:
  - name: table-casts.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['f as :Number', f as :Number, #f],
    ['f as :Percentage', f as :Percentage, #f],
    ['f as :Quantity(m)', f as :Quantity(m), #f],
    ['f as :Vector', f as :Vector, #f],
    ['f as :Point', f as :Point, #f],
    ['f as :Tag', f as :Tag, #f],
    ['f as :Range', f as :Range, #f],
    ['f as :Series', f as :Series, #f],
    ['f as :Message', f as :Message, #f],
    ['f as :Handler', f as :Handler, #f],
    ['f as :HandlerSet', f as :HandlerSet, #f],
    ['f as :Bytes', f as :Bytes, #f],
    ['f as :Nothing', f as :Nothing, #f],
    ['f as :Instant', f as :Instant, #f],
    ['f as :DateTime', f as :DateTime, #f],
    ['f as :Date', f as :Date, #f],
    ['f as :Time', f as :Time, #f],
    ['f as :YearWeek', f as :YearWeek, #f],
    ['f as :YearMonth', f as :YearMonth, #f],
    ['f as :Duration', f as :Duration, #f],
    ['f as :Data', f as :Data, #f],
    ['f as :Boolean', f as :Boolean, #value],
    ['f as :Text', f as :Text, #value],
    ['f as :List', f as :List, #value],
    ['f as :Map', f as :Map, #value],
    ['f as :Dice', f as :Dice, #value],
    [':Number(f)', :Number(f), #f],
    [':Tag(f)', :Tag(f), #f],
    [':Percentage(f)', :Percentage(f), #f],
    [':Vector(f)', :Vector(f), #f],
    [':Duration(f)', :Duration(f), #f],
    [':Data(x: f).x', :Data(x: f).x, #f],
    [':Number(f, "m")', :Number(f, "m"), #f],
    [':Number(3, f)', :Number(3, f), #f],
    [':Number(f, g)', :Number(f, g), #f],
    [':Range(1, f)', :Range(1, f), #f],
    [':Range(f, g)', :Range(f, g), #f],
    [':Date(f, 1, 1)', :Date(f, 1, 1), #f],
    [':Date(2025, f, g)', :Date(2025, f, g), #f],
    [':Vector(1, f)', :Vector(1, f), #f],
    [':Vector(f, g)', :Vector(f, g), #f],
    [':Point(1, f, 3)', :Point(1, f, 3), #f],
    [':Dice(f)', :Dice(f), #value],
    [':Series("fibonacci", f)', :Series("fibonacci", f), #f],
    ['"x" as :Number', "x" as :Number, #invalidText],
    ['n as :Number', n as :Number, #none]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "46"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: checks

A check of a failure answers as for `nothing`, so its answer is a value.

### Case description

```yaml
gesBlock: case
id: table-checks
kind: scriptApi
level: scenario
sources:
  - name: table-checks.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['f is nothing', f is nothing, #value],
    ['f is :Number', f is :Number, #value],
    ['f is :Nothing', f is :Nothing, #value],
    ['f is not :Text', f is not :Text, #value],
    ['f is empty', f is empty, #value],
    ['empty f', empty f, #value],
    ['f has value', f has value, #value],
    ['f is numeric', f is numeric, #value],
    ['f is integer', f is integer, #value],
    ['f is fractional', f is fractional, #value],
    ['f is :Quantity(m)', f is :Quantity(m), #value],
    ['f is Hit', f is Hit, #value],
    ['f is :Data', f is :Data, #value],
    ['f is failure', f is failure, #value],
    ['f is not failure', f is not failure, #value],
    ['type of f', type of f, #f],
    ['failure of 3', failure of 3, #none],
    ['failure details of f', failure details of f, #none]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "18"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: intrinsics

Every numeric and spatial intrinsic hands its first failing argument on.

### Case description

```yaml
gesBlock: case
id: table-intrinsics
kind: scriptApi
level: scenario
sources:
  - name: table-intrinsics.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['abs f', abs f, #f],
    ['ln f', ln f, #f],
    ['exp f', exp f, #f],
    ['sqrt f', sqrt f, #f],
    ['cbrt f', cbrt f, #f],
    ['floor f', floor f, #f],
    ['ceil f', ceil f, #f],
    ['truncate f', truncate f, #f],
    ['round half even f', round half even f, #f],
    ['round half up f', round half up f, #f],
    ['round half down f', round half down f, #f],
    ['rad f', rad f, #f],
    ['deg f', deg f, #f],
    ['sin f', sin f, #f],
    ['cos f', cos f, #f],
    ['tan f', tan f, #f],
    ['asin f', asin f, #f],
    ['acos f', acos f, #f],
    ['atan f', atan f, #f],
    ['wrap degree f', wrap degree f, #f],
    ['chance f', chance f, #f],
    ['atan2(f, 1)', atan2(f, 1), #f],
    ['atan2(1, f)', atan2(1, f), #f],
    ['atan2(f, g)', atan2(f, g), #f],
    ['hypot(3, f)', hypot(3, f), #f],
    ['hypot(1, f, g)', hypot(1, f, g), #f],
    ['distance(f, :Point(1, 2))', distance(f, :Point(1, 2)), #f],
    ['distance(:Point(1, 2), f)', distance(:Point(1, 2), f), #f],
    ['distance(1, f, g, 2)', distance(1, f, g, 2), #f],
    ['distance(1, 2, 3, f, 5, 6)', distance(1, 2, 3, f, 5, 6), #f],
    ['distance squared(f, g)', distance squared(f, g), #f],
    ['distance squared(1, 2, f, 4)', distance squared(1, 2, f, 4), #f],
    ['distance squared(1, 2, 3, 4, f, 6)', distance squared(1, 2, 3, 4, f, 6), #f],
    ['length squared(f)', length squared(f), #f],
    ['length squared(1, f)', length squared(1, f), #f],
    ['length squared(1, f, g)', length squared(1, f, g), #f],
    ['normalize(f)', normalize(f), #f],
    ['normalize(1, f)', normalize(1, f), #f],
    ['normalize(1, 2, f)', normalize(1, 2, f), #f],
    ['dot(f, g)', dot(f, g), #f],
    ['dot(:Vector(1, 2), f)', dot(:Vector(1, 2), f), #f],
    ['dot(1, 2, f, 4)', dot(1, 2, f, 4), #f],
    ['dot(1, 2, 3, 4, 5, f)', dot(1, 2, 3, 4, 5, f), #f],
    ['cross(f, g)', cross(f, g), #f],
    ['cross(:Vector(1, 2, 3), f)', cross(:Vector(1, 2, 3), f), #f],
    ['cross(1, f, 3, 4)', cross(1, f, 3, 4), #f],
    ['cross(1, 2, 3, 4, f, 6)', cross(1, 2, 3, 4, f, 6), #f],
    ['angle between(f, g)', angle between(f, g), #f],
    ['angle between(:Vector(1, 2), f)', angle between(:Vector(1, 2), f), #f],
    ['angle between(1, 2, 3, f)', angle between(1, 2, 3, f), #f],
    ['angle between(1, 2, 3, 4, 5, f)', angle between(1, 2, 3, 4, 5, f), #f],
    ['clamp f between 1 and 3', clamp f between 1 and 3, #f],
    ['clamp 2 between f and 3', clamp 2 between f and 3, #f],
    ['clamp 2 between 1 and f', clamp 2 between 1 and f, #f],
    ['clamp f between g and 3', clamp f between g and 3, #f],
    ['min of f and 3', min of f and 3, #f],
    ['max of 3 and f', max of 3 and f, #f],
    ['min of f and g', min of f and g, #f],
    ['max of n and f', max of n and f, #f],
    ['sqrt (0 - 1)', sqrt (0 - 1), #invalidMath]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "60"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: choices, defaults and random

`default` and conditions ask for the reason or drop it; the value that a choice selects comes as it is.

### Case description

```yaml
gesBlock: case
id: table-choices
kind: scriptApi
level: scenario
sources:
  - name: table-choices.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['f default 3', f default 3, #value],
    ['f default nothing', f default nothing, #none],
    ['f default g', f default g, #g],
    ['n default f', n default f, #f],
    ['3 default f', 3 default f, #value],
    ['1 when f otherwise 2', 1 when f otherwise 2, #value],
    ['f when true otherwise 2', f when true otherwise 2, #f],
    ['1 when false otherwise f', 1 when false otherwise f, #f],
    ['when f then 1 otherwise g', when f then 1 otherwise g, #g],
    ['random 1 to f', random 1 to f, #f],
    ['random f to g', random f to g, #f],
    ['random from f to 3', random from f to 3, #f],
    ['random 1.0 to f', random 1.0 to f, #f],
    ['random with 3 f', random with 3 f, #f],
    ['from 1 to f', from 1 to f, #f],
    ['from f to g', from f to g, #f],
    ['from 1 to 9 step f', from 1 to 9 step f, #f],
    ['from f to 9 step g', from f to 9 step g, #f]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "18"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: membership and collection operators

Operators over collections hand on a failing collection. A failure as the sought value is absent, and so is the answer.

### Case description

```yaml
gesBlock: case
id: table-membership
kind: scriptApi
level: scenario
sources:
  - name: table-membership.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['1 in f', 1 in f, #f],
    ['f in [1]', f in [1], #value],
    ['f in g', f in g, #f],
    ['1 ∉ f', 1 ∉ f, #f],
    ['f in values of [a: 1]', f in values of [a: 1], #value],
    ['1 in values of f', 1 in values of f, #f],
    ['"ab" starts with f', "ab" starts with f, #value],
    ['f starts with "a"', f starts with "a", #f],
    ['[1] ends with f', [1] ends with f, #value],
    ['f ends with g', f ends with g, #f],
    ['f | [1]', f | [1], #f],
    ['[1] | f', [1] | f, #f],
    ['f | g', f | g, #f],
    ['f & [1]', f & [1], #f],
    ['[1] & f', [1] & f, #f],
    ['f zip [1]', f zip [1], #f],
    ['[1] zip f', [1] zip f, #f],
    ['g zip f', g zip f, #g],
    ['f[:contains 1]', f[:contains 1], #f],
    ['[1][:contains f]', [1][:contains f], #value],
    ['f[:contains any [1]]', f[:contains any [1]], #f],
    ['[1][:contains any f]', [1][:contains any f], #value],
    ['f[:contains all [1]]', f[:contains all [1]], #f],
    ['[1][:contains all f]', [1][:contains all f], #value],
    ['n | [1]', n | [1], #none],
    ['n in [1]', n in [1], #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "26"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: selectors

A selector that gives `nothing` over a failing source gives the failure; a List or a Map keeps the failures inside it.

### Case description

```yaml
gesBlock: case
id: table-selectors
kind: scriptApi
level: scenario
sources:
  - name: table-selectors.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['f[:sum]', f[:sum], #f],
    ['f[:average]', f[:average], #f],
    ['f[:first]', f[:first], #f],
    ['f[:last]', f[:last], #f],
    ['f[:single]', f[:single], #f],
    ['f[:reverse]', f[:reverse], #f],
    ['f[:shuffle]', f[:shuffle], #f],
    ['f[:distinct]', f[:distinct], #f],
    ['f[:sort ascending]', f[:sort ascending], #f],
    ['f[:sort descending]', f[:sort descending], #f],
    ['f[:order by x => x ascending]', f[:order by x => x ascending], #f],
    ['f[:order by x => x descending]', f[:order by x => x descending], #f],
    ['f[:select x => x]', f[:select x => x], #f],
    ['f[:filter x where true]', f[:filter x where true], #f],
    ['f[:take first 2]', f[:take first 2], #f],
    ['f[:take last 2]', f[:take last 2], #f],
    ['f[:take highest 2]', f[:take highest 2], #f],
    ['f[:take lowest 1]', f[:take lowest 1], #f],
    ['f[:drop first 1]', f[:drop first 1], #f],
    ['f[:drop last 1]', f[:drop last 1], #f],
    ['f[:drop highest 1]', f[:drop highest 1], #f],
    ['f[:drop lowest 1]', f[:drop lowest 1], #f],
    ['f[:draw 1]', f[:draw 1], #f],
    ['f[:choose 1]', f[:choose 1], #f],
    ['f[:choose 1 at random]', f[:choose 1 at random], #f],
    ['f[:min x => x]', f[:min x => x], #f],
    ['f[:max x => x]', f[:max x => x], #f],
    ['f[:highest x => x]', f[:highest x => x], #f],
    ['f[:lowest x => x]', f[:lowest x => x], #f],
    ['f[:argmax]', f[:argmax], #f],
    ['f[:argmin]', f[:argmin], #f],
    ['f[:argmax x => x]', f[:argmax x => x], #f],
    ['f[:keys]', f[:keys], #f],
    ['f[:values]', f[:values], #f],
    ['f[:entries]', f[:entries], #f],
    ['f[:group by x => x]', f[:group by x => x], #f],
    ['f[:map x by x]', f[:map x by x], #f],
    ['f[:fold acc be 0, x => acc + x]', f[:fold acc be 0, x => acc + x], #f],
    ['f[:foreach x => x]', f[:foreach x => x], #f],
    ['f[:reduce acc, x => acc + x]', f[:reduce acc, x => acc + x], #f],
    ['f[:term 2]', f[:term 2], #f],
    ['f[:split on whitespace]', f[:split on whitespace], #f],
    ['f[:split on ","]', f[:split on ","], #f],
    ['f[:first x where true]', f[:first x where true], #f],
    ['f[:last x where true]', f[:last x where true], #f],
    ['f[:single x where true]', f[:single x where true], #f],
    ['f[:distinct by x => x]', f[:distinct by x => x], #f],
    ['f[:select x => x][:sum]', f[:select x => x][:sum], #f],
    ['f[:filter x where true][:first]', f[:filter x where true][:first], #f],
    ['f[:has [a: 1]]', f[:has [a: 1]], #f],
    ['f[:take pair]', f[:take pair], #f],
    ['f[:count]', f[:count], #value],
    ['f[:count x where true]', f[:count x where true], #value],
    ['f[:any x where true]', f[:any x where true], #f],
    ['f[:all x where true]', f[:all x where true], #f],
    ['f[:has pair]', f[:has pair], #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "56"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: failures inside a List

`:sum` and `:average` give the first failure in order, and plain `nothing` for an element that is merely no number. Selectors that return an element give it as it is.

### Case description

```yaml
gesBlock: case
id: table-selector-arguments
kind: scriptApi
level: scenario
sources:
  - name: table-selector-arguments.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['[1, f, g][:sum]', [1, f, g][:sum], #f],
    ['[1, g, f][:sum]', [1, g, f][:sum], #g],
    ['[1, "x"][:sum]', [1, "x"][:sum], #none],
    ['["x", f][:sum]', ["x", f][:sum], #f],
    ['[1, f][:average]', [1, f][:average], #f],
    ['["x", g][:average]', ["x", g][:average], #g],
    ['[1, "x"][:average]', [1, "x"][:average], #none],
    ['[1, 2][:sum x => f]', [1, 2][:sum x => f], #f],
    ['[1, 2][:average x => g]', [1, 2][:average x => g], #g],
    ['[f, 1][:first]', [f, 1][:first], #f],
    ['[1, f][:last]', [1, f][:last], #f],
    ['[f][:single]', [f][:single], #f],
    ['[f, 1][:first x where x is failure]', [f, 1][:first x where x is failure], #f],
    ['[f][:min x => 1]', [f][:min x => 1], #f],
    ['[f, 1][:reverse][:last]', [f, 1][:reverse][:last], #f],
    ['[f, g][:distinct][:first]', [f, g][:distinct][:first], #f],
    ['[f, g][:distinct][:count]', [f, g][:distinct][:count], #value],
    ['[[f]][:first][1]', [[f]][:first][1], #f],
    ['[1, 2][:select x => f][2]', [1, 2][:select x => f][2], #f],
    ['[1, 2][:fold acc be 0, x => f]', [1, 2][:fold acc be 0, x => f], #f],
    ['[1, 2, 3][:fold acc be f, x => acc + x]', [1, 2, 3][:fold acc be f, x => acc + x], #f],
    ['[1, f][:reduce acc, x => acc + x]', [1, f][:reduce acc, x => acc + x], #f],
    ['[a: f, b: 1][:values][1]', [a: f, b: 1][:values][1], #f],
    ['[a: f][:entries][1].value', [a: f][:entries][1].value, #f],
    ['[a: f, b: 1][:sum]', [a: f, b: 1][:sum], #f],
    ['[1, f, g][:sort ascending]', [1, f, g][:sort ascending], #f],
    ['[g, f][:sort descending]', [g, f][:sort descending], #g],
    ['[1, 2m][:sort ascending]', [1, 2m][:sort ascending], #none],
    ['[1, f][:order by x => x ascending]', [1, f][:order by x => x ascending], #f],
    ['[1, 2][:order by x => g descending]', [1, 2][:order by x => g descending], #g],
    ['[1, n][:order by x => x ascending]', [1, n][:order by x => x ascending], #none],
    ['[1, f][:select x => x][:sort ascending]', [1, f][:select x => x][:sort ascending], #f],
    ['[1][:sum]', [1][:sum], #value],
    ['[][:sum]', [][:sum], #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "34"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: combined sources and iteration

A combined source over a failure gives the failure; iterating one makes no pass.

### Case description

```yaml
gesBlock: case
id: table-sources
kind: scriptApi
level: scenario
sources:
  - name: table-sources.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['[:union f, [1]]', [:union f, [1]], #f],
    ['[:union [1], f]', [:union [1], f], #f],
    ['[:intersect f, [1]]', [:intersect f, [1]], #f],
    ['[:difference f, [1]]', [:difference f, [1]], #f],
    ['[:zip f, [1]]', [:zip f, [1]], #f],
    ['[:zip [1], f]', [:zip [1], f], #f],
    ['[:lockstep f, [1]]', [:lockstep f, [1]], #f],
    ['[:lockstep [1], g]', [:lockstep [1], g], #g],
    ['[:cartesian f, [1]]', [:cartesian f, [1]], #f],
    ['[:cartesian [1], f]', [:cartesian [1], f], #f],
    ['[:cartesian f, g]', [:cartesian f, g], #f],
    [':List[:select x in f => x]', :List[:select x in f => x], #value],
    [':List[:select x from 1 to f => x]', :List[:select x from 1 to f => x], #value],
    ['[:union [1], [2], f]', [:union [1], [2], f], #f],
    ['[:union [1], g, f]', [:union [1], g, f], #g],
    ['[:intersect [1], f]', [:intersect [1], f], #f],
    ['[:intersect [1], [1], f]', [:intersect [1], [1], f], #f],
    ['[:difference [1], f]', [:difference [1], f], #value],
    ['[:difference [1], [1], f]', [:difference [1], [1], f], #value],
    ['[:zip [1], [2], f]', [:zip [1], [2], f], #f],
    ['[:lockstep [1], [2], f]', [:lockstep [1], [2], f], #f],
    ['[:cartesian [1], [2], f]', [:cartesian [1], [2], f], #f],
    ['[:union n, f]', [:union n, f], #none],
    ['[:union [1], f][:count]', [:union [1], f][:count], #f],
    ['[:union [1], f][:sum]', [:union [1], f][:sum], #f],
    ['[:zip [1], f][:first]', [:zip [1], f][:first], #f],
    ['passes(f)', passes(f), #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "27"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: calls and constructors

Functions, predicates, messages and Records take a failing argument like any other; a predicate gives it as its result, and a typed parameter keeps it.

### Case description

```yaml
gesBlock: case
id: table-calls
kind: scriptApi
level: scenario
sources:
  - name: table-calls.ges
    program: main
```

### Source code under test

```ges
record :Data as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function passes(_ x) {
  for item in x { return nothing }
  return "none"
}
predicate positive(_ x) be x > 0
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let rows be [
    ['same(f)', same(f), #f],
    ['typed(f)', typed(f), #f],
    ['positive(f)', positive(f), #f],
    ['f is positive', f is positive, #f],
    ['f is not positive', f is not positive, #f],
    ['fails(f)', fails(f), #f],
    ['[f, g][:first]', [f, g][:first], #f],
    [':Data(x: f).x', :Data(x: f).x, #f],
    [':Data(x: g).x', :Data(x: g).x, #g],
    ['parse f', parse f, #f],
    ['parse strict f', parse strict f, #f],
    ['parse f default 3', parse f default 3, #value],
    ['parse ":Failure(#g)"', parse ":Failure(#g)", #g],
    ['parse "nothing"', parse "nothing", #none],
    ['parse strict "%%"', parse strict "%%", #invalidText]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "15"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: passing on: declared types

The cast of a parameter or field to its declared type keeps a failure whatever the type, while the same cast written with `as` gives a value. A plain nothing is cast as before.

### Case description

```yaml
gesBlock: case
id: declared-types
kind: scriptApi
level: scenario
sources:
  - name: declared-types.ges
    program: main
```

### Source code under test

```ges
record :Inner as { t: :Text, l: :List(:Number) max 2 }
record :All as { boolean: :Boolean, text: :Text, list: :List, map: :Map, dice: :Dice, number: :Number, quantity: :Quantity(m), percentage: :Percentage, tag: :Tag, vector: :Vector, range: :Range, bytes: :Bytes, date: :Date, message: :Message, handler: :Handler, inner: :Inner }
record :Rules as {
  low: :Number clamped between 0 and 5,
  most: :List(:Text) max 2,
  pair: :List(:Boolean) exactly 2,
  filled: :List(:Text) exactly 2 default "-",
  given: :Text default "d",
  lost: :Text default gone(#lost),
  none: :Boolean default nothing
}
record :Computed as {
  hits: :Number, shots: :Number,
  good: :Boolean computed by hits / shots > 0.5,
  label: :Text computed by label(shots),
  parts: :List computed by gone(#parts),
  missing: :Text computed by nothing,
  after: :Text computed by "is " + label
}
function gone(_ tag) be fail tag
function label(_ x) {
  if x = 0 { fail #noLabel }
  return "ok"
}
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
function asBoolean(_ x as :Boolean) be x
function asText(_ x as :Text) be x
function asList(_ x as :List) be x
function asMap(_ x as :Map) be x
function asDice(_ x as :Dice) be x
function asInner(_ x as :Inner) be x
predicate asTruth(_ x as :Boolean) be x
on Start {
  let f be gone(#f)
  let n be nothing
  let zero be 0
  let all be :All(boolean: f, text: f, list: f, map: f, dice: f, number: f, quantity: f, percentage: f, tag: f, vector: f, range: f, bytes: f, date: f, message: f, handler: f, inner: f)
  let cast be [boolean: f, text: f, list: f, map: f, dice: f, inner: [t: f, l: f]] as :All
  let plain be :All(boolean: n, text: n, list: n, map: n, dice: n)
  let rules be :Rules(low: f, most: f, pair: f, filled: f, given: f)
  let items be :Rules(most: ["a", f], pair: [f, true], filled: [f])
  let nothings be :Rules(low: n, most: ["a", n], pair: [n, n], filled: [n])
  let bad be :Computed(hits: 0, shots: zero)
  let good be :Computed(hits: 3, shots: 4)
  let rows be [
    ['all', all[:values][:count x where x is failure], 16],
    ['every reason', all[:values][:select x => failure of x][:distinct], [#f]],
    ['cast', [cast.boolean, cast.text, cast.list, cast.map, cast.dice, cast.inner.t, cast.inner.l][:count x where failure of x = #f], 7],
    ['the rest of a cast', cast.number is failure, false],
    ['plain', [plain.boolean, plain.text, plain.list, plain.map, plain.dice], [false, "nothing", [], [:], n as :Dice]],
    ['parameters', [asBoolean(f), asText(f), asList(f), asMap(f), asDice(f), asInner(f), asTruth(f)][:count x where failure of x = #f], 7],
    ['plain parameters', [asBoolean(n), asText(n), asList(n), asMap(n), asDice(n), asTruth(n)], [false, "nothing", [], [:], n as :Dice, false]],
    ['explicit casts', [f as :Boolean, f as :Text, f as :List, f as :Map, f as :Dice, :Text(f)], [false, "nothing", [], [:], n as :Dice, "nothing"]],
    ['an explicit cast in between', :All(text: f as :Text).text, "nothing"],
    ['a kept failure and as', asText(f) as :Text, "nothing"],
    ['bounds', [failure of rules.low, failure of rules.most, failure of rules.pair], [#f, #f, #f]],
    ['defaults', [rules.filled, rules.given, rules.none], [["-", "-"], "d", false]],
    ['a failing default', failure of rules.lost, #lost],
    ['elements', [failure of items.most, failure of items.pair, failure of items.filled], [#f, #f, #f]],
    ['plain elements', [nothings.most, nothings.pair, nothings.filled], [["a", "nothing"], [false, false], ["nothing", "-"]]],
    ['computed', [failure of bad.good, failure of bad.label, failure of bad.parts, failure of bad.after], [#invalidMath, #noLabel, #parts, #noLabel]],
    ['computed values', [good.good, good.label, good.after], [true, "ok", "is ok"]],
    ['a plain computed nothing', good.missing, "nothing"]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where not ([r[2]] = [r[3]])][:select r => [r[1], r[2]]])
  emit Typed(flag: f, text: f, list: f, map: f, plain: nothing)
}
on Typed(flag as :Boolean, text as :Text, list as :List, map as :Map, plain as :Text) {
  emit Kept(reasons: [failure of flag, failure of text, failure of list, failure of map], plain: plain)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "18"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
      - {"name": "Typed", "args": [{"name": "flag", "value": {"type": ":Nothing"}}, {"name": "text", "value": {"type": ":Nothing"}}, {"name": "list", "value": {"type": ":Nothing"}}, {"name": "map", "value": {"type": ":Nothing"}}, {"name": "plain", "value": {"type": ":Nothing"}}]}
      - {"name": "Kept", "args": [{"name": "reasons", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "f"}, {"type": ":Tag", "value": "f"}, {"type": ":Tag", "value": "f"}, {"type": ":Tag", "value": "f"}]}}, {"name": "plain", "value": {"type": ":Text", "value": "nothing"}}]}
    diagnostics: []
```

---

## Test: a kept failure in a condition and logic

A failure in a parameter or field of `:Boolean` does what a plain nothing does in the same operation, and an operation that gives nothing because of it hands it on. Each row has the result for a parameter, for a field and for a plain nothing.

### Case description

```yaml
gesBlock: case
id: kept-in-logic
kind: scriptApi
level: scenario
sources:
  - name: kept-in-logic.ges
    program: main
```

### Source code under test

```ges
record :Kept as { b: :Boolean, l: :List, t: :Text, m: :Map, d: :Dice, o: :List(:Number) max 3 }
function gone(_ x) { fail #f }
function chosen(_ x) { if x { return "yes" } else { return "no" } }
function passes(_ x) {
  for item in x { return "pass" }
  return "none"
}
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
function results(b as :Boolean, l as :List, t as :Text, m as :Map, d as :Dice, o as :List, r, n) be [
  ['chosen(b)', chosen(b), chosen(r.b), chosen(n), #value],
  ['(b | 1)', (b | 1), (r.b | 1), (n | 1), #f],
  ['(1 when b otherwise 2)', (1 when b otherwise 2), (1 when r.b otherwise 2), (1 when n otherwise 2), #value],
  ['not b', not b, not r.b, not n, #f],
  ['(b and true)', (b and true), (r.b and true), (n and true), #f],
  ['(b and false)', (b and false), (r.b and false), (n and false), #value],
  ['(b or true)', (b or true), (r.b or true), (n or true), #value],
  ['(b or false)', (b or false), (r.b or false), (n or false), #f],
  ['(b xor true)', (b xor true), (r.b xor true), (n xor true), #f],
  ['(b -> false)', (b -> false), (r.b -> false), (n -> false), #f],
  ['(true -> b)', (true -> b), (true -> r.b), (true -> n), #f],
  ['(b = false)', (b = false), (r.b = false), (n = false), #f],
  ['(b <> true)', (b <> true), (r.b <> true), (n <> true), #f],
  ['(b + 1)', (b + 1), (r.b + 1), (n + 1), #f],
  ['(b default true)', (b default true), (r.b default true), (n default true), #value],
  ['(b is :Boolean)', (b is :Boolean), (r.b is :Boolean), (n is :Boolean), #value],
  ['(b is nothing)', (b is nothing), (r.b is nothing), (n is nothing), #value],
  ['(b has value)', (b has value), (r.b has value), (n has value), #value],
  ['(b as :Boolean)', (b as :Boolean), (r.b as :Boolean), (n as :Boolean), #value]
]
on Start {
  let f be gone(1)
  let rows be results(b: f, l: f, t: f, m: f, d: f, o: f, r: :Kept(b: f, l: f, t: f, m: f, d: f, o: f), n: nothing)
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[5] or outcome(r[3]) <> r[5] or [r[2], r[3]] <> [r[4], r[4]]][:select r => [r[1], outcome(r[2]), outcome(r[3]), r[2], r[4]]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "19"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: a kept failure in text

A failure in a parameter or field of `:Text` does what a plain nothing does in the same operation, and an operation that gives nothing because of it hands it on. Each row has the result for a parameter, for a field and for a plain nothing.

### Case description

```yaml
gesBlock: case
id: kept-in-text
kind: scriptApi
level: scenario
sources:
  - name: kept-in-text.ges
    program: main
```

### Source code under test

```ges
record :Kept as { b: :Boolean, l: :List, t: :Text, m: :Map, d: :Dice, o: :List(:Number) max 3 }
function gone(_ x) { fail #f }
function chosen(_ x) { if x { return "yes" } else { return "no" } }
function passes(_ x) {
  for item in x { return "pass" }
  return "none"
}
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
function results(b as :Boolean, l as :List, t as :Text, m as :Map, d as :Dice, o as :List, r, n) be [
  ['(t + "a")', (t + "a"), (r.t + "a"), (n + "a"), #f],
  ['("a" + t)', ("a" + t), ("a" + r.t), ("a" + n), #f],
  ['(t = "nothing")', (t = "nothing"), (r.t = "nothing"), (n = "nothing"), #f],
  ['(t < "z")', (t < "z"), (r.t < "z"), (n < "z"), #f],
  ['t[:count]', t[:count], r.t[:count], n[:count], #value],
  ['t[:split on ","]', t[:split on ","], r.t[:split on ","], n[:split on ","], #f],
  ['t[:first]', t[:first], r.t[:first], n[:first], #f],
  ['[t, "a"][:sort ascending]', [t, "a"][:sort ascending], [r.t, "a"][:sort ascending], [n, "a"][:sort ascending], #f],
  ['(t default "d")', (t default "d"), (r.t default "d"), (n default "d"), #value],
  ['(empty t)', (empty t), (empty r.t), (empty n), #value],
  ['(t is :Text)', (t is :Text), (r.t is :Text), (n is :Text), #value],
  ['(t as :Text)', (t as :Text), (r.t as :Text), (n as :Text), #value],
  ['(t as :Number)', (t as :Number), (r.t as :Number), (n as :Number), #f],
  ['parse t', parse t, parse r.t, parse n, #f]
]
on Start {
  let f be gone(1)
  let rows be results(b: f, l: f, t: f, m: f, d: f, o: f, r: :Kept(b: f, l: f, t: f, m: f, d: f, o: f), n: nothing)
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[5] or outcome(r[3]) <> r[5] or [r[2], r[3]] <> [r[4], r[4]]][:select r => [r[1], outcome(r[2]), outcome(r[3]), r[2], r[4]]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "14"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: a kept failure in lists, selectors and loops

A failure in a parameter or field of `:List` does what a plain nothing does in the same operation, and an operation that gives nothing because of it hands it on. Each row has the result for a parameter, for a field and for a plain nothing.

### Case description

```yaml
gesBlock: case
id: kept-in-list
kind: scriptApi
level: scenario
sources:
  - name: kept-in-list.ges
    program: main
```

### Source code under test

```ges
record :Kept as { b: :Boolean, l: :List, t: :Text, m: :Map, d: :Dice, o: :List(:Number) max 3 }
function gone(_ x) { fail #f }
function chosen(_ x) { if x { return "yes" } else { return "no" } }
function passes(_ x) {
  for item in x { return "pass" }
  return "none"
}
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
function results(b as :Boolean, l as :List, t as :Text, m as :Map, d as :Dice, o as :List, r, n) be [
  ['(l | [1])', (l | [1]), (r.l | [1]), (n | [1]), #f],
  ['([1] | l)', ([1] | l), ([1] | r.l), ([1] | n), #f],
  ['(l & [1])', (l & [1]), (r.l & [1]), (n & [1]), #f],
  ['([1] - l)', ([1] - l), ([1] - r.l), ([1] - n), #value],
  ['(l = [])', (l = []), (r.l = []), (n = []), #f],
  ['passes(l)', passes(l), passes(r.l), passes(n), #value],
  ['l[:count]', l[:count], r.l[:count], n[:count], #value],
  ['l[:first]', l[:first], r.l[:first], n[:first], #f],
  ['l[:last]', l[:last], r.l[:last], n[:last], #f],
  ['l[:sum]', l[:sum], r.l[:sum], n[:sum], #f],
  ['l[:average]', l[:average], r.l[:average], n[:average], #f],
  ['l[:max x => x]', l[:max x => x], r.l[:max x => x], n[:max x => x], #f],
  ['l[:sort ascending]', l[:sort ascending], r.l[:sort ascending], n[:sort ascending], #f],
  ['l[:distinct]', l[:distinct], r.l[:distinct], n[:distinct], #f],
  ['l[:filter x where x > 1]', l[:filter x where x > 1], r.l[:filter x where x > 1], n[:filter x where x > 1], #f],
  ['l[:select x => x]', l[:select x => x], r.l[:select x => x], n[:select x => x], #f],
  ['l[:any x where x > 1]', l[:any x where x > 1], r.l[:any x where x > 1], n[:any x where x > 1], #f],
  ['l[:all x where x > 1]', l[:all x where x > 1], r.l[:all x where x > 1], n[:all x where x > 1], #f],
  ['(1 in l)', (1 in l), (1 in r.l), (1 in n), #f],
  ['l[1]', l[1], r.l[1], n[1], #f],
  ['l[:fold acc be 0, x => acc + x]', l[:fold acc be 0, x => acc + x], r.l[:fold acc be 0, x => acc + x], n[:fold acc be 0, x => acc + x], #f],
  ['l[:reduce acc, x => acc + x]', l[:reduce acc, x => acc + x], r.l[:reduce acc, x => acc + x], n[:reduce acc, x => acc + x], #f],
  ['l[:group by x => x]', l[:group by x => x], r.l[:group by x => x], n[:group by x => x], #f],
  ['(l default [9])', (l default [9]), (r.l default [9]), (n default [9]), #value],
  ['(empty l)', (empty l), (empty r.l), (empty n), #value],
  ['(l as :List)', (l as :List), (r.l as :List), (n as :List), #value]
]
on Start {
  let f be gone(1)
  let rows be results(b: f, l: f, t: f, m: f, d: f, o: f, r: :Kept(b: f, l: f, t: f, m: f, d: f, o: f), n: nothing)
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[5] or outcome(r[3]) <> r[5] or [r[2], r[3]] <> [r[4], r[4]]][:select r => [r[1], outcome(r[2]), outcome(r[3]), r[2], r[4]]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "26"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: a kept failure in maps, dice and typed lists

A failure in a parameter or field of `:Map`, `:Dice` or `:List(T)` does what a plain nothing does in the same operation, and an operation that gives nothing because of it hands it on. Each row has the result for a parameter, for a field and for a plain nothing.

### Case description

```yaml
gesBlock: case
id: kept-in-map
kind: scriptApi
level: scenario
sources:
  - name: kept-in-map.ges
    program: main
```

### Source code under test

```ges
record :Kept as { b: :Boolean, l: :List, t: :Text, m: :Map, d: :Dice, o: :List(:Number) max 3 }
function gone(_ x) { fail #f }
function chosen(_ x) { if x { return "yes" } else { return "no" } }
function passes(_ x) {
  for item in x { return "pass" }
  return "none"
}
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
function results(b as :Boolean, l as :List, t as :Text, m as :Map, d as :Dice, o as :List, r, n) be [
  ['m.a', m.a, r.m.a, n.a, #f],
  ['m["a"]', m["a"], r.m["a"], n["a"], #f],
  ['m[:keys]', m[:keys], r.m[:keys], n[:keys], #f],
  ['m[:values]', m[:values], r.m[:values], n[:values], #f],
  ['m[:entries]', m[:entries], r.m[:entries], n[:entries], #f],
  ['m[:count]', m[:count], r.m[:count], n[:count], #value],
  ['(m = [:])', (m = [:]), (r.m = [:]), (n = [:]), #f],
  ['(m | [1])', (m | [1]), (r.m | [1]), (n | [1]), #f],
  ['(m default [a: 1]).a', (m default [a: 1]).a, (r.m default [a: 1]).a, (n default [a: 1]).a, #value],
  ['(m as :Map)', (m as :Map), (r.m as :Map), (n as :Map), #value],
  ['passes(m)', passes(m), passes(r.m), passes(n), #value],
  ['d[:sum]', d[:sum], r.d[:sum], n[:sum], #f],
  ['(d + 1)', (d + 1), (r.d + 1), (n + 1), #f],
  ['d[:count]', d[:count], r.d[:count], n[:count], #value],
  ['(d as :Dice)', (d as :Dice), (r.d as :Dice), (n as :Dice), #value],
  ['o[1]', o[1], r.o[1], n[1], #f],
  ['(o | [1])', (o | [1]), (r.o | [1]), (n | [1]), #f]
]
on Start {
  let f be gone(1)
  let rows be results(b: f, l: f, t: f, m: f, d: f, o: f, r: :Kept(b: f, l: f, t: f, m: f, d: f, o: f), n: nothing)
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[5] or outcome(r[3]) <> r[5] or [r[2], r[3]] <> [r[4], r[4]]][:select r => [r[1], outcome(r[2]), outcome(r[3]), r[2], r[4]]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "17"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: arithmetic

Present operands without a result give `#invalidMath`: units that do not fit, a value that is no number, `mod` and `rem` by zero and a result that is no number.

### Case description

```yaml
gesBlock: case
id: reasons-arithmetic
kind: scriptApi
level: scenario
sources:
  - name: reasons-arithmetic.ges
    program: main
```

### Source code under test

```ges
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let zero be 0
  let one be 1
  let three be 3m
  let two be 2s
  let text be "x"
  let list be [1, 2]
  let map be [a: 1]
  let vector be :Vector(1, 2, 3)
  let point be :Point(1, 2, 3)
  let infinite be 1 / 0
  let date be :Date('2026-01-31')
  let rows be [
    ['zero / zero', zero / zero, #invalidMath],
    ['three + two', three + two, #invalidMath],
    ['three - two', three - two, #invalidMath],
    ['three / (5dB)', three / (5dB), #invalidMath],
    ['three * two', three * two, #invalidMath],
    ['three mod two', three mod two, #invalidMath],
    ['three rem two', three rem two, #invalidMath],
    ['three div two', three div two, #invalidMath],
    ['three + one', three + one, #invalidMath],
    ['one mod zero', one mod zero, #invalidMath],
    ['one rem zero', one rem zero, #invalidMath],
    ['three ^ three', three ^ three, #invalidMath],
    ['2 ^ three', 2 ^ three, #invalidMath],
    ['three ^ 2.5', three ^ 2.5, #invalidMath],
    ['(0 - 8) ^ 0.5', (0 - 8) ^ 0.5, #invalidMath],
    ['infinite - infinite', infinite - infinite, #invalidMath],
    ['infinite * zero', infinite * zero, #invalidMath],
    ['infinite / infinite', infinite / infinite, #invalidMath],
    ['infinite mod 2', infinite mod 2, #invalidMath],
    ['infinite rem 2', infinite rem 2, #invalidMath],
    ['50% + one', 50% + one, #invalidMath],
    ['50% - one', 50% - one, #invalidMath],
    ['one + map', one + map, #invalidMath],
    ['one - text', one - text, #invalidMath],
    ['text * 2', text * 2, #invalidMath],
    ['2 * text', 2 * text, #invalidMath],
    ['text / 2', text / 2, #invalidMath],
    ['text div 2', text div 2, #invalidMath],
    ['text mod 2', text mod 2, #invalidMath],
    ['text rem 2', text rem 2, #invalidMath],
    ['text ^ 2', text ^ 2, #invalidMath],
    ['-text', -text, #invalidMath],
    ['-list', -list, #invalidMath],
    ['-map', -map, #invalidMath],
    ['-point', -point, #invalidMath],
    ['text²', text², #invalidMath],
    ['list³', list³, #invalidMath],
    ['map + 1', map + 1, #invalidMath],
    ['1 + map', 1 + map, #invalidMath],
    ['list * 2', list * 2, #invalidMath],
    ['list - map', list - map, #invalidMath],
    ['one / text', one / text, #invalidMath],
    ['#a * 2', #a * 2, #invalidMath],
    ['#a - 1', #a - 1, #invalidMath],
    ['map / 2', map / 2, #invalidMath],
    ['vector + one', vector + one, #invalidMath],
    ['one - vector', one - vector, #invalidMath],
    ['vector + point', vector + point, #invalidMath],
    ['vector * vector', vector * vector, #invalidMath],
    ['vector / vector', vector / vector, #invalidMath],
    ['vector / zero', vector / zero, #invalidMath],
    ['vector div 2', vector div 2, #invalidMath],
    ['vector mod 2', vector mod 2, #invalidMath],
    ['point * 2', point * 2, #invalidMath],
    ['2 * point', 2 * point, #invalidMath],
    ['point / 2', point / 2, #invalidMath],
    ['point + point', point + point, #invalidMath],
    ['vector + :Vector(1m, 2m)', vector + :Vector(1m, 2m), #invalidMath],
    ['date + date', date + date, #invalidMath],
    ['date + 1', date + 1, #invalidMath],
    ['date * 2', date * 2, #invalidMath],
    ['date / 2', date / 2, #invalidMath],
    ['-date', -date, #invalidMath],
    ['date - :Time(`10:00:00`)', date - :Time('10:00:00'), #invalidMath],
    [':Type(:Number) * 2', :Type(:Number) * 2, #invalidMath],
    ['(5dB) + 10%', (5dB) + 10%, #invalidMath],
    ['(5dB) * 50%', (5dB) * 50%, #invalidMath],
    [':Bytes[1] + 1', :Bytes[1] + 1, #invalidMath],
    [':Bytes[1] - :Bytes[1]', :Bytes[1] - :Bytes[1], #invalidMath],
    ['(from 1 to 3) * 2', (from 1 to 3) * 2, #invalidMath],
    ['one / zero', one / zero, #value],
    ['zero ^ zero', zero ^ zero, #value],
    ['text + 1', text + 1, #value],
    ['list + 1', list + 1, #value],
    ['list - 1', list - 1, #value],
    ['three / two', three / two, #value],
    ['three + 10%', three + 10%, #value],
    ['one mod 2', one mod 2, #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "78"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: intrinsics

An intrinsic outside its domain or over a value it does not take gives `#invalidMath`.

### Case description

```yaml
gesBlock: case
id: reasons-intrinsics
kind: scriptApi
level: scenario
sources:
  - name: reasons-intrinsics.ges
    program: main
```

### Source code under test

```ges
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let zero be 0
  let one be 1
  let three be 3m
  let two be 2s
  let text be "x"
  let list be [1, 2]
  let map be [a: 1]
  let vector be :Vector(1, 2, 3)
  let point be :Point(1, 2, 3)
  let infinite be 1 / 0
  let date be :Date('2026-01-31')
  let rows be [
    ['sqrt (zero - 1)', sqrt (zero - 1), #invalidMath],
    ['ln (zero - 1)', ln (zero - 1), #invalidMath],
    ['ln three', ln three, #invalidMath],
    ['exp three', exp three, #invalidMath],
    ['sqrt text', sqrt text, #invalidMath],
    ['ln text', ln text, #invalidMath],
    ['exp text', exp text, #invalidMath],
    ['cbrt text', cbrt text, #invalidMath],
    ['abs text', abs text, #invalidMath],
    ['abs point', abs point, #invalidMath],
    ['floor text', floor text, #invalidMath],
    ['ceil map', ceil map, #invalidMath],
    ['truncate list', truncate list, #invalidMath],
    ['round half even text', round half even text, #invalidMath],
    ['round half up text', round half up text, #invalidMath],
    ['round half down text', round half down text, #invalidMath],
    ['rad three', rad three, #invalidMath],
    ['rad text', rad text, #invalidMath],
    ['deg text', deg text, #invalidMath],
    ['deg 90°', deg 90°, #invalidMath],
    ['deg infinite', deg infinite, #invalidMath],
    ['sin three', sin three, #invalidMath],
    ['sin text', sin text, #invalidMath],
    ['sin infinite', sin infinite, #invalidMath],
    ['cos text', cos text, #invalidMath],
    ['tan three', tan three, #invalidMath],
    ['asin 2', asin 2, #invalidMath],
    ['asin text', asin text, #invalidMath],
    ['acos (0 - 2)', acos (0 - 2), #invalidMath],
    ['acos three', acos three, #invalidMath],
    ['atan three', atan three, #invalidMath],
    ['atan text', atan text, #invalidMath],
    ['wrap degree three', wrap degree three, #invalidMath],
    ['wrap degree text', wrap degree text, #invalidMath],
    ['wrap degree infinite', wrap degree infinite, #invalidMath],
    ['chance text', chance text, #invalidMath],
    ['chance three', chance three, #invalidMath],
    ['chance infinite', chance infinite, #invalidMath],
    ['atan2(three, two)', atan2(three, two), #invalidMath],
    ['atan2(text, 1)', atan2(text, 1), #invalidMath],
    ['hypot(three, two)', hypot(three, two), #invalidMath],
    ['hypot(text, 1)', hypot(text, 1), #invalidMath],
    ['hypot(1, 2, three)', hypot(1, 2, three), #invalidMath],
    ['distance(three, two)', distance(three, two), #invalidMath],
    ['distance(text, 1)', distance(text, 1), #invalidMath],
    ['distance(1, 2, three, 4)', distance(1, 2, three, 4), #invalidMath],
    ['distance(vector, one)', distance(vector, one), #invalidMath],
    ['distance(1, 2, 3, 4, 5, text)', distance(1, 2, 3, 4, 5, text), #invalidMath],
    ['distance squared(three, two)', distance squared(three, two), #invalidMath],
    ['distance squared(1, 2, text, 4)', distance squared(1, 2, text, 4), #invalidMath],
    ['length squared(text)', length squared(text), #invalidMath],
    ['length squared(1, text)', length squared(1, text), #invalidMath],
    ['normalize(:Vector(0, 0, 0))', normalize(:Vector(0, 0, 0)), #invalidMath],
    ['normalize(0, 0)', normalize(0, 0), #invalidMath],
    ['normalize(0, 0, 0)', normalize(0, 0, 0), #invalidMath],
    ['normalize(text)', normalize(text), #invalidMath],
    ['dot(vector, one)', dot(vector, one), #invalidMath],
    ['dot(1, 2, 3, text)', dot(1, 2, 3, text), #invalidMath],
    ['cross(vector, text)', cross(vector, text), #invalidMath],
    ['cross(1, 2, 3, text)', cross(1, 2, 3, text), #invalidMath],
    ['angle between(vector, :Vector(0, 0, 0))', angle between(vector, :Vector(0, 0, 0)), #invalidMath],
    ['angle between(0, 0, 1, 1)', angle between(0, 0, 1, 1), #invalidMath],
    ['angle between(vector, one)', angle between(vector, one), #invalidMath],
    ['clamp text between 1 and 3', clamp text between 1 and 3, #invalidMath],
    ['clamp 2 between three and 5', clamp 2 between three and 5, #invalidMath],
    ['clamp date between 1 and 3', clamp date between 1 and 3, #invalidMath],
    ['clamp 2 between 1 and text', clamp 2 between 1 and text, #invalidMath],
    ['min of three and two', min of three and two, #invalidMath],
    ['max of date and 1', max of date and 1, #invalidMath],
    ['max of three and 1', max of three and 1, #invalidMath],
    ['round half even infinite', round half even infinite, #value],
    ['ln zero', ln zero, #value],
    ['sqrt zero', sqrt zero, #value],
    ['atan infinite', atan infinite, #value],
    ['atan2(0, 0)', atan2(0, 0), #value],
    ['clamp 5 between 1 and 3', clamp 5 between 1 and 3, #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "76"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: sums and ranges

A sum of numbers without a result and a Range of present operands that are no finite numbers give `#invalidMath`; a value of a sum that is no number stays a plain `nothing`.

### Case description

```yaml
gesBlock: case
id: reasons-ranges-and-sums
kind: scriptApi
level: scenario
sources:
  - name: reasons-ranges-and-sums.ges
    program: main
```

### Source code under test

```ges
function fails(_ tag) be fail tag
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let n be nothing
  let zero be 0
  let three be 3m
  let two be 2s
  let text be "x"
  let list be [1, 2]
  let map be [a: 1]
  let infinite be 1 / 0
  let rows be [
    ['[three, two][:sum]', [three, two][:sum], #invalidMath],
    ['[three, two][:average]', [three, two][:average], #invalidMath],
    ['[50%, 1][:sum]', [50%, 1][:sum], #invalidMath],
    ['[infinite, -infinite][:sum]', [infinite, -infinite][:sum], #invalidMath],
    ['[infinite, -infinite][:average]', [infinite, -infinite][:average], #invalidMath],
    ['list[:select i => i / 0 - i / 0][:sum]', list[:select i => i / 0 - i / 0][:sum], #invalidMath],
    ['[1, zero / zero, text as :Number][:sum]', [1, zero / zero, text as :Number][:sum], #invalidMath],
    ['[f, zero / zero][:sum]', [f, zero / zero][:sum], #f],
    ['[zero / zero, f][:sum]', [zero / zero, f][:sum], #invalidMath],
    ['[1, "x"][:sum]', [1, "x"][:sum], #none],
    ['[1, "x"][:average]', [1, "x"][:average], #none],
    ['[1, n][:sum]', [1, n][:sum], #none],
    ['[][:average]', [][:average], #none],
    ['from text to 3', from text to 3, #invalidMath],
    ['from 1 to map', from 1 to map, #invalidMath],
    ['from 1 to 5 step text', from 1 to 5 step text, #invalidMath],
    ['from 1 to infinite', from 1 to infinite, #invalidMath],
    ['(from text to 3)[:sum]', (from text to 3)[:sum], #invalidMath],
    ['(from 1 to map)[:count]', (from 1 to map)[:count], #value],
    ['from f to 3', from f to 3, #f],
    ['from 1 to n', from 1 to n, #none],
    ['from n to text', from n to text, #none],
    ['from 1 to 3 step f', from 1 to 3 step f, #f],
    ['(from text to 3)[:select i => i]', (from text to 3)[:select i => i], #invalidMath]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "24"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: casts

A cast reads a Text or gives `#invalidText`; any other present value without a form in the type gives `#invalidCast`.

### Case description

```yaml
gesBlock: case
id: reasons-casts
kind: scriptApi
level: scenario
sources:
  - name: reasons-casts.ges
    program: main
```

### Source code under test

```ges
record :Item as { x: :Number }
record :Numbers as { list: :List(:Number) }
function fails(_ tag) be fail tag
function typed(_ x as :Number) be x
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let n be nothing
  let zero be 0
  let one be 1
  let three be 3m
  let text be "x"
  let list be [1, 2]
  let map be [a: 1]
  let vector be :Vector(1, 2, 3)
  let date be :Date('2026-01-31')
  let rows be [
    ['text as :Number', text as :Number, #invalidText],
    ['text as :Percentage', text as :Percentage, #invalidText],
    ['"1,2" as :Number', "1,2" as :Number, #invalidText],
    ['"" as :Number', "" as :Number, #invalidText],
    ['"NaN" as :Number', "NaN" as :Number, #invalidText],
    ['"A b" as :Tag', "A b" as :Tag, #invalidText],
    ['"" as :Tag', "" as :Tag, #invalidText],
    ['"zz" as :Bytes', "zz" as :Bytes, #invalidText],
    ['text as :Instant', text as :Instant, #invalidText],
    ['text as :DateTime', text as :DateTime, #invalidText],
    ['("2026-02-3" + one) as :Date', ("2026-02-3" + one) as :Date, #invalidText],
    ['("25:0" + zero) as :Time', ("25:0" + zero) as :Time, #invalidText],
    ['text as :YearWeek', text as :YearWeek, #invalidText],
    ['text as :YearMonth', text as :YearMonth, #invalidText],
    ['text as :Duration', text as :Duration, #invalidText],
    ['typed(text)', typed(text), #invalidText],
    [':Item(x: text).x', :Item(x: text).x, #invalidText],
    ['list as :Number', list as :Number, #invalidCast],
    ['map as :Number', map as :Number, #invalidCast],
    ['vector as :Number', vector as :Number, #invalidCast],
    ['date as :Number', date as :Number, #invalidCast],
    ['#a as :Number', #a as :Number, #invalidCast],
    [':Type(:Number) as :Number', :Type(:Number) as :Number, #invalidCast],
    ['list as :Percentage', list as :Percentage, #invalidCast],
    ['map as :Tag', map as :Tag, #invalidCast],
    ['one as :Tag', one as :Tag, #invalidCast],
    ['one as :Bytes', one as :Bytes, #invalidCast],
    ['map as :Bytes', map as :Bytes, #invalidCast],
    ['[1, 300] as :Bytes', [1, 300] as :Bytes, #invalidCast],
    ['one as :Date', one as :Date, #invalidCast],
    ['map as :Duration', map as :Duration, #invalidCast],
    ['three as :Quantity(s)', three as :Quantity(s), #invalidCast],
    ['text as :Quantity(m)', text as :Quantity(m), #invalidCast],
    ['"3m" as :Quantity(s)', "3m" as :Quantity(s), #invalidCast],
    ['list as :Quantity(m)', list as :Quantity(m), #invalidCast],
    ['text as :Vector', text as :Vector, #invalidCast],
    ['date as :Vector', date as :Vector, #invalidCast],
    ['text as :Point', text as :Point, #invalidCast],
    ['one as :Range', one as :Range, #invalidCast],
    ['text as :Range', text as :Range, #invalidCast],
    ['text as :Series', text as :Series, #invalidCast],
    ['one as :Series', one as :Series, #invalidCast],
    ['one as :Message', one as :Message, #invalidCast],
    ['text as :Message', text as :Message, #invalidCast],
    ['text as :Handler', text as :Handler, #invalidCast],
    ['one as :Handler', one as :Handler, #invalidCast],
    ['text as :HandlerSet', text as :HandlerSet, #invalidCast],
    ['list as :HandlerSet', list as :HandlerSet, #invalidCast],
    ['one as :Type', one as :Type, #invalidCast],
    ['[0] as :Dice', [0] as :Dice, #invalidCast],
    ['["a"] as :Dice', ["a"] as :Dice, #invalidCast],
    ['one as :Item', one as :Item, #invalidCast],
    ['text as :Item', text as :Item, #invalidCast],
    ['list as :Item', list as :Item, #invalidCast],
    ['typed(list)', typed(list), #invalidCast],
    [':Item(x: list).x', :Item(x: list).x, #invalidCast],
    ['n as :Number', n as :Number, #none],
    ['n as :Item', n as :Item, #none],
    ['one as :Nothing', one as :Nothing, #none],
    ['text as :Nothing', text as :Nothing, #none],
    ['f as :Nothing', f as :Nothing, #f],
    ['one as :Text', one as :Text, #value],
    ['one as :Boolean', one as :Boolean, #value],
    ['one as :List', one as :List, #value],
    ['one as :Map', one as :Map, #value],
    ['one as :Dice', one as :Dice, #value],
    ['map as :Item', map as :Item, #value],
    ['"3" as :Number', "3" as :Number, #value],
    ['"50%" as :Percentage', "50%" as :Percentage, #value],
    [':Numbers(list: ["x"]).list', :Numbers(list: ["x"]).list, #invalidText],
    [':Numbers(list: [map]).list', :Numbers(list: [map]).list, #invalidCast],
    [':Numbers(list: [n]).list', :Numbers(list: [n]).list, #none],
    [':Numbers(list: [f]).list', :Numbers(list: [f]).list, #f],
    ['[text as :Number][1]', [text as :Number][1], #invalidText]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "74"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: constructors

A constructor with one argument is a cast. One with several gives `#invalidCast`, unless an argument is `nothing`.

### Case description

```yaml
gesBlock: case
id: reasons-constructors
kind: scriptApi
level: scenario
sources:
  - name: reasons-constructors.ges
    program: main
```

### Source code under test

```ges
function fails(_ tag) be fail tag
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let n be nothing
  let one be 1
  let three be 3m
  let text be "x"
  let list be [1, 2]
  let map be [a: 1]
  let vector be :Vector(1, 2, 3)
  let rows be [
    [':Number(text)', :Number(text), #invalidText],
    [':Percentage(text)', :Percentage(text), #invalidText],
    [':Tag("A b")', :Tag("A b"), #invalidText],
    [':Bytes("zz")', :Bytes("zz"), #invalidText],
    [':Date(text)', :Date(text), #invalidText],
    [':Duration(text)', :Duration(text), #invalidText],
    [':Instant(text)', :Instant(text), #invalidText],
    [':Number(list)', :Number(list), #invalidCast],
    [':Tag(one)', :Tag(one), #invalidCast],
    [':Bytes(one)', :Bytes(one), #invalidCast],
    [':Date(one)', :Date(one), #invalidCast],
    [':Number(3, "nope")', :Number(3, "nope"), #invalidCast],
    [':Number(three, "s")', :Number(three, "s"), #invalidCast],
    [':Number(text, "m")', :Number(text, "m"), #invalidCast],
    [':Range(1, text)', :Range(1, text), #invalidCast],
    [':Range(1m, 3)', :Range(1m, 3), #invalidCast],
    [':Record("no name", map)', :Record("no name", map), #invalidCast],
    [':Record("Item", 1)', :Record("Item", 1), #invalidCast],
    [':Series("primes")', :Series("primes"), #invalidCast],
    [':Series("fibonacci", -1)', :Series("fibonacci", -1), #invalidCast],
    [':Date(2026, 2, 30 + one)', :Date(2026, 2, 30 + one), #invalidCast],
    [':Date(2026, text, 1)', :Date(2026, text, 1), #invalidCast],
    [':Time(24 + one, 0)', :Time(24 + one, 0), #invalidCast],
    [':Duration(days: text)', :Duration(days: text), #invalidCast],
    [':HandlerSet(one)', :HandlerSet(one), #invalidCast],
    [':Vector(text)', :Vector(text), #invalidCast],
    [':Vector(1, text)', :Vector(1, text), #invalidCast],
    [':Vector(1m, 2s)', :Vector(1m, 2s), #invalidCast],
    [':Vector(x: vector, y: 3)', :Vector(x: vector, y: 3), #invalidCast],
    [':Point(1, text, 3)', :Point(1, text, 3), #invalidCast],
    [':Point(vector, 1, 2)', :Point(vector, 1, 2), #invalidCast],
    [':Number(n)', :Number(n), #none],
    [':Number(3, n)', :Number(3, n), #none],
    [':Range(1, n)', :Range(1, n), #none],
    [':Vector(1, n)', :Vector(1, n), #none],
    [':Date(2026, n, 1)', :Date(2026, n, 1), #none],
    [':Nothing(1)', :Nothing(1), #none],
    [':Number(f, "nope")', :Number(f, "nope"), #f],
    [':Number("x", f)', :Number("x", f), #f],
    [':Vector(text, f)', :Vector(text, f), #f],
    [':Date(n, text, f)', :Date(n, text, f), #f],
    [':Failure(1)', :Failure(1), #invalidFailure],
    [':Number("3", "m")', :Number("3", "m"), #value],
    [':Text(one)', :Text(one), #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "44"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: parse strict

`parse strict` of a Text it does not recognize gives `#invalidText`. A form that is recognized and constructs `nothing` gives a plain one, as does an operand that is no Text.

### Case description

```yaml
gesBlock: case
id: reasons-parse
kind: scriptApi
level: scenario
sources:
  - name: reasons-parse.ges
    program: main
```

### Source code under test

```ges
record :Item as { x: :Number }
function fails(_ tag) be fail tag
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let n be nothing
  let one be 1
  let text be "x"
  let rows be [
    ['parse strict "%%"', parse strict "%%", #invalidText],
    ['parse strict text', parse strict text, #invalidText],
    ['parse strict ""', parse strict "", #invalidText],
    ['parse strict "[1, "', parse strict "[1, ", #invalidText],
    ['parse strict "3 KB"', parse strict "3 KB", #invalidText],
    ['parse strict ":Nope(1)"', parse strict ":Nope(1)", #invalidText],
    ['parse strict "nothing"', parse strict "nothing", #none],
    ['parse strict n', parse strict n, #none],
    ['parse strict 5', parse strict 5, #none],
    ['parse 5', parse 5, #none],
    ['parse n', parse n, #none],
    ['parse "nothing"', parse "nothing", #none],
    ['parse strict ":Date(2026, 2, 31)"', parse strict ":Date(2026, 2, 31)", #none],
    ['parse ":Date(2026, 2, 31)"', parse ":Date(2026, 2, 31)", #none],
    ['parse strict "NaN"', parse strict "NaN", #none],
    ['"a,b"[:split on ""]', "a,b"[:split on ""], #none],
    ['one[:split on ","]', one[:split on ","], #none],
    ['parse text', parse text, #value],
    ['parse strict "3m"', parse strict "3m", #value],
    ['parse strict text default 3', parse strict text default 3, #value],
    ['parse strict f', parse strict f, #f],
    ['parse strict ":Failure(#g)"', parse strict ":Failure(#g)", #g],
    ['parse strict ":Item(x: %%)"', parse strict ":Item(x: %%)", #invalidText]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "23"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: absence has none

A missing key, field or element, a selector over a value it does not take, and a comparison, order or truth that present values do not have stay a plain `nothing`.

### Case description

```yaml
gesBlock: case
id: reasons-absent
kind: scriptApi
level: scenario
sources:
  - name: reasons-absent.ges
    program: main
```

### Source code under test

```ges
record :Item as { x: :Number }
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let n be nothing
  let one be 1
  let three be 3m
  let two be 2s
  let text be "x"
  let list be [1, 2]
  let map be [a: 1]
  let date be :Date('2026-01-31')
  let rows be [
    ['map.b', map.b, #none],
    ['map["b"]', map["b"], #none],
    ['list[3]', list[3], #none],
    ['list[0]', list[0], #none],
    ['one.a', one.a, #none],
    ['text.a', text.a, #none],
    ['list.a', list.a, #none],
    ['one[1]', one[1], #none],
    ['date.a', date.a, #none],
    [':Item(x: n).x', :Item(x: n).x, #none],
    ['date < :Duration(days: 1)', date < :Duration(days: 1), #none],
    ['date < one', date < one, #none],
    ['date >= :Time(1, 0)', date >= :Time(1, 0), #none],
    ['not list', not list, #none],
    ['not map', not map, #none],
    ['list and true', list and true, #none],
    ['false or map', false or map, #none],
    ['map xor true', map xor true, #none],
    ['list -> false', list -> false, #none],
    ['one[:first]', one[:first], #none],
    ['one[:sum]', one[:sum], #none],
    ['one[:sort ascending]', one[:sort ascending], #none],
    ['[three, two][:sort descending]', [three, two][:sort descending], #none],
    ['[][:first]', [][:first], #none],
    ['[][:last]', [][:last], #none],
    ['[1, 2][:single]', [1, 2][:single], #none],
    ['[][:max i => i]', [][:max i => i], #none],
    ['one | list', one | list, #none],
    ['list & map', list & map, #none],
    ['one zip list', one zip list, #none],
    ['map[:reverse]', map[:reverse], #none],
    ['one[:keys]', one[:keys], #none],
    ['one[:term 2]', one[:term 2], #none],
    ['list[:term 2]', list[:term 2], #none],
    ['[][:reduce acc, i => acc + i]', [][:reduce acc, i => acc + i], #none],
    ['n + 1', n + 1, #none],
    ['map.b + 1', map.b + 1, #none],
    ['(map.b as :Number) * 2', (map.b as :Number) * 2, #none],
    ['n is 5', n is 5, #none]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "39"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: a nothing operand wins

A `nothing` or a failure among the operands is handed on, first from the left, and a reason of GES never replaces it. The reason itself passes on like every other.

### Case description

```yaml
gesBlock: case
id: reasons-handed-on
kind: scriptApi
level: scenario
sources:
  - name: reasons-handed-on.ges
    program: main
```

### Source code under test

```ges
record :Item as { x: :Number }
function fails(_ tag) be fail tag
function same(_ x) be x
function typed(_ x as :Number) be x
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let g be fails(#g)
  let n be nothing
  let zero be 0
  let three be 3m
  let text be "x"
  let list be [1, 2]
  let rows be [
    ['f + text', f + text, #f],
    ['text + 1 - f', text + 1 - f, #f],
    ['zero / zero + f', zero / zero + f, #invalidMath],
    ['f + zero / zero', f + zero / zero, #f],
    ['text * f', text * f, #f],
    ['n * text', n * text, #none],
    ['text * n', text * n, #none],
    ['three + n', three + n, #none],
    ['zero mod n', zero mod n, #none],
    ['n / zero', n / zero, #none],
    ['f mod zero', f mod zero, #f],
    ['sqrt f', sqrt f, #f],
    ['atan2(text, f)', atan2(text, f), #f],
    ['atan2(text, n)', atan2(text, n), #none],
    ['distance(1, text, n, f)', distance(1, text, n, f), #f],
    ['clamp text between f and g', clamp text between f and g, #f],
    ['clamp text between n and 1', clamp text between n and 1, #none],
    ['min of text and f', min of text and f, #f],
    ['1 + 2 * (zero / zero)', 1 + 2 * (zero / zero), #invalidMath],
    ['(text as :Number) + (zero / zero)', (text as :Number) + (zero / zero), #invalidText],
    ['(zero / zero) + (text as :Number)', (zero / zero) + (text as :Number), #invalidMath],
    ['(list as :Number) < 5', (list as :Number) < 5, #invalidCast],
    ['(zero / zero) = 1', (zero / zero) = 1, #invalidMath],
    ['not (zero / zero)', not (zero / zero), #invalidMath],
    ['(zero / zero) and true', (zero / zero) and true, #invalidMath],
    ['(zero / zero) and false', (zero / zero) and false, #value],
    ['zero / zero default 4', zero / zero default 4, #value],
    ['(zero / zero) as :Text', (zero / zero) as :Text, #value],
    ['(zero / zero) as :Tag', (zero / zero) as :Tag, #invalidMath],
    ['-(text as :Number)', -(text as :Number), #invalidText],
    ['(zero / zero).a', (zero / zero).a, #invalidMath],
    ['list[zero / zero]', list[zero / zero], #invalidMath],
    ['same(zero / zero)', same(zero / zero), #invalidMath],
    ['typed(zero / zero)', typed(zero / zero), #invalidMath],
    ['fails(zero / zero)', fails(zero / zero), #invalidMath],
    [':Item(x: zero / zero).x', :Item(x: zero / zero).x, #invalidMath],
    ['failure details of (zero / zero)', failure details of (zero / zero), #none],
    ['failure of (zero / zero)', failure of (zero / zero), #value],
    ['[zero / zero] = [n]', [zero / zero] = [n], #value],
    ['[text as :Number, n][:distinct][1]', [text as :Number, n][:distinct][1], #invalidText]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "40"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: constant operands

The compiler folds no constant operation that fails, so literals give the same reasons as computed operands.

### Case description

```yaml
gesBlock: case
id: reasons-constant-operands
kind: scriptApi
level: scenario
sources:
  - name: reasons-constant-operands.ges
    program: main
```

### Source code under test

```ges
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let rows be [
    ['0 / 0', 0 / 0, #invalidMath],
    ['0.0 / 0', 0.0 / 0, #invalidMath],
    ['1 mod 0', 1 mod 0, #invalidMath],
    ['1 rem 0', 1 rem 0, #invalidMath],
    ['1.5 mod 0', 1.5 mod 0, #invalidMath],
    ['1.5 rem 0', 1.5 rem 0, #invalidMath],
    ['0 div 0', 0 div 0, #invalidMath],
    ['1m mod 0m', 1m mod 0m, #invalidMath],
    ['1m + 2s', 1m + 2s, #invalidMath],
    ['1m - 2s', 1m - 2s, #invalidMath],
    ['1m mod 2s', 1m mod 2s, #invalidMath],
    ['1m div 2s', 1m div 2s, #invalidMath],
    ['5% + 1', 5% + 1, #invalidMath],
    ['1 - 5%', 1 - 5%, #value],
    ['0 mod 0 + 1', 0 mod 0 + 1, #invalidMath],
    ['1 + 1 mod 0', 1 + 1 mod 0, #invalidMath],
    ['2 * (3 mod 0)', 2 * (3 mod 0), #invalidMath],
    ['-(1 mod 0)', -(1 mod 0), #invalidMath],
    ['"x" as :Number', "x" as :Number, #invalidText],
    ['[1] as :Number', [1] as :Number, #invalidCast],
    ['[a: 1] as :Number', [a: 1] as :Number, #invalidCast],
    ['#a as :Number', #a as :Number, #invalidCast],
    ['("x" as :Number) + 1', ("x" as :Number) + 1, #invalidText],
    ['floor "x"', floor "x", #invalidMath],
    ['ceil [1]', ceil [1], #invalidMath],
    ['truncate #a', truncate #a, #invalidMath],
    ['round half even "x"', round half even "x", #invalidMath],
    ['round half up "x"', round half up "x", #invalidMath],
    ['round half down "x"', round half down "x", #invalidMath],
    ['rad "x"', rad "x", #invalidMath],
    ['rad 3m', rad 3m, #invalidMath],
    ['deg "x"', deg "x", #invalidMath],
    ['deg 3m', deg 3m, #invalidMath],
    ['wrap degree "x"', wrap degree "x", #invalidMath],
    ['wrap degree 3m', wrap degree 3m, #invalidMath],
    ['-"x"', -"x", #invalidMath],
    ['abs "x"', abs "x", #invalidMath],
    ['"x" * 2', "x" * 2, #invalidMath],
    ['2 ^ 3m', 2 ^ 3m, #invalidMath],
    ['nothing + 1', nothing + 1, #none],
    ['1 mod nothing', 1 mod nothing, #none],
    ['nothing as :Number', nothing as :Number, #none],
    ['floor nothing', floor nothing, #none],
    ['not nothing', not nothing, #none],
    ['not [1]', not [1], #none],
    ['1 = nothing', 1 = nothing, #none],
    ['nothing and true', nothing and true, #none],
    ['1 / 0', 1 / 0, #value],
    ['5 div 0', 5 div 0, #value],
    ['10 ^ 200 * 10 ^ 200', 10 ^ 200 * 10 ^ 200, #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "50"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```

---

## Test: reasons of GES: handle unions

A parameter or a field of several handle types takes a handle of one of them; any other present value gives `#invalidCast`.

### Case description

```yaml
gesBlock: case
id: reasons-handle-unions
kind: scriptApi
level: scenario
sources:
  - name: reasons-handle-unions.ges
    program: main
```

### Source code under test

```ges
record :Mark as { at: @Drone | @Rock }
function fails(_ tag) be fail tag
handle @Drone of :Mark with id :Number integer between 0 and 9
handle @Rock of :Mark with id :Number integer between 0 and 9
handle @Tree of :Mark with id :Number integer between 0 and 9
function single(_ x as @Drone) be x
function either(_ x as @Drone | @Rock) be x
function outcome(_ x) be failure of x default (#none when x is nothing otherwise #value)
on Start {
  let f be fails(#f)
  let n be nothing
  let one be 1
  let text be "x"
  let rows be [
    ['single(one)', single(one), #invalidCast],
    ['single(text)', single(text), #invalidCast],
    ['either(one)', either(one), #invalidCast],
    ['either(text)', either(text), #invalidCast],
    ['either(@Drone(1))', either(@Drone(1)), #value],
    ['either(@Rock(1))', either(@Rock(1)), #value],
    ['either(@Tree(1))', either(@Tree(1)), #invalidCast],
    ['either(n)', either(n), #none],
    ['either(f)', either(f), #f],
    [':Mark(at: one).at', :Mark(at: one).at, #invalidCast],
    [':Mark(at: @Tree(1)).at', :Mark(at: @Tree(1)).at, #invalidCast],
    [':Mark(at: n).at', :Mark(at: n).at, #none],
    [':Mark(at: @Rock(1)).at', :Mark(at: @Rock(1)).at, #value]
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where outcome(r[2]) <> r[3]][:select r => [r[1], outcome(r[2])]])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Start | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    local:
      - {"name": "Done", "args": [{"name": "rows", "value": {"type": ":Number.int64", "value": "13"}}, {"name": "wrong", "value": {"type": ":List", "items": []}}]}
    diagnostics: []
```
