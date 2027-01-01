---
formatVersion: 1
suiteId: runtime.constant-operands
title: "Operators with literal, constant and variable operands"
kind: scriptApi
level: atomic
categories: [conformance]
---

# Operators with literal, constant and variable operands

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

An operation gives the same result whether its operands are literals, constants or variables, so also where a compiler folds it.
Each row holds the operation, its results and the expected text; `wrong` lists the rows that differ.

---

## Test: the smallest and greatest value with Bytes

Bytes compare byte by byte with each other and rank behind every other kind but dates and times.

### Case description

```yaml
gesBlock: case
id: extremes-with-bytes
sources:
  - name: extremes-with-bytes.ges
    program: main
```

### Source code under test

```ges
constant $text be "a"
constant $number be 5
constant $absent be nothing
on Start {
  let low be :Bytes("0102")
  let high be :Bytes("ff")
  let long be :Bytes("010200")
  let text be "a"
  let number be 5
  let list be [1]
  let map be [a: 1]
  let dice be :Dice[1, 2]
  let range be :Range(1, 3)
  let absent be nothing
  let date be :Date(2026, 1, 2)
  let rows be [
    ['min of :Bytes("0102") and :Bytes("ff")', min of :Bytes("0102") and :Bytes("ff"), ':Bytes("0102")'],
    ['min of low and high', min of low and high, ':Bytes("0102")'],
    ['max of :Bytes("0102") and :Bytes("ff")', max of :Bytes("0102") and :Bytes("ff"), ':Bytes("ff")'],
    ['max of low and high', max of low and high, ':Bytes("ff")'],
    ['max of :Bytes("ff") and :Bytes("0102")', max of :Bytes("ff") and :Bytes("0102"), ':Bytes("ff")'],
    ['max of high and low', max of high and low, ':Bytes("ff")'],
    ['min of :Bytes("010200") and :Bytes("0102")', min of :Bytes("010200") and :Bytes("0102"), ':Bytes("0102")'],
    ['min of long and low', min of long and low, ':Bytes("0102")'],
    ['max of :Bytes("0102") and :Bytes("010200")', max of :Bytes("0102") and :Bytes("010200"), ':Bytes("010200")'],
    ['max of low and long', max of low and long, ':Bytes("010200")'],
    ['min of :Bytes("0102") and "a"', min of :Bytes("0102") and "a", 'a'],
    ['min of low and text', min of low and text, 'a'],
    ['max of :Bytes("0102") and "a"', max of :Bytes("0102") and "a", ':Bytes("0102")'],
    ['max of low and text', max of low and text, ':Bytes("0102")'],
    ['min of 5 and :Bytes("0102")', min of 5 and :Bytes("0102"), '5'],
    ['min of number and low', min of number and low, '5'],
    ['max of 5 and :Bytes("0102")', max of 5 and :Bytes("0102"), ':Bytes("0102")'],
    ['max of number and low', max of number and low, ':Bytes("0102")'],
    ['min of :Bytes("0102") and [1]', min of :Bytes("0102") and [1], '[1]'],
    ['min of low and list', min of low and list, '[1]'],
    ['max of [1] and :Bytes("0102")', max of [1] and :Bytes("0102"), ':Bytes("0102")'],
    ['max of list and low', max of list and low, ':Bytes("0102")'],
    ['min of :Bytes("0102") and [a: 1]', min of :Bytes("0102") and [a: 1], '[a: 1]'],
    ['min of low and map', min of low and map, '[a: 1]'],
    ['min of :Bytes("0102") and :Dice[1, 2]', min of :Bytes("0102") and :Dice[1, 2], ':Dice[2, 1]'],
    ['min of low and dice', min of low and dice, ':Dice[2, 1]'],
    ['max of :Dice[1, 2] and :Bytes("0102")', max of :Dice[1, 2] and :Bytes("0102"), ':Bytes("0102")'],
    ['max of dice and low', max of dice and low, ':Bytes("0102")'],
    ['min of :Bytes("0102") and :Range(1, 3)', min of :Bytes("0102") and :Range(1, 3), ':Range(from: 1, to: 3, step: 1)'],
    ['min of low and range', min of low and range, ':Range(from: 1, to: 3, step: 1)'],
    ['max of :Range(1, 3) and :Bytes("0102")', max of :Range(1, 3) and :Bytes("0102"), ':Bytes("0102")'],
    ['max of range and low', max of range and low, ':Bytes("0102")'],
    ['min of :Bytes("0102") and nothing', min of :Bytes("0102") and nothing, 'nothing'],
    ['min of low and absent', min of low and absent, 'nothing'],
    ['max of nothing and :Bytes("0102")', max of nothing and :Bytes("0102"), 'nothing'],
    ['max of absent and low', max of absent and low, 'nothing'],
    ['min of :Bytes("0102") and :Date(2026, 1, 2)', min of :Bytes("0102") and :Date(2026, 1, 2), 'nothing'],
    ['min of low and date', min of low and date, 'nothing'],
    ['max of :Bytes("0102") and "a" and :Bytes("ff")', max of :Bytes("0102") and "a" and :Bytes("ff"), ':Bytes("ff")'],
    ['max of low and text and high', max of low and text and high, ':Bytes("ff")'],
    ['min of 5 and "a"', min of 5 and "a", '5'],
    ['min of $number and $text', min of $number and $text, '5'],
    ['min of number and text', min of number and text, '5'],
    ['max of 5 and "a"', max of 5 and "a", 'a'],
    ['max of $number and $text', max of $number and $text, 'a'],
    ['max of number and text', max of number and text, 'a']
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where r[2] as :Text <> r[3]][:select r => [r[1], r[2] as :Text]])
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
    input: { args: [] }
    local:
      - name: Done
        args:
          - { name: rows, value: { type: ":Number.int64", value: "46" } }
          - { name: wrong, value: { type: ":List", items: [] } }
```

---

## Test: the smallest and greatest value with handles

Handles order by their key; values of one rank without a finer order count as equal, so the first operand stays.

### Case description

```yaml
gesBlock: case
id: extremes-with-handles
sources:
  - name: extremes-with-handles.ges
    program: main
```

### Source code under test

```ges
record :State as { hp: :Number default 1 }
handle @Unit of :State with id :Text max 9
handle @Base of :State with id :Text max 9
on Start {
  let late be @Unit("b")
  let early be @Unit("a")
  let base be @Base("z")
  let range be :Range(1, 3)
  let sequence be :Series(fibonacci)
  let bytes be :Bytes("01")
  let signature be :Handler(Go())
  let rows be [
    ['min of @Unit("b") and @Unit("a")', min of @Unit("b") and @Unit("a"), '@Unit:a'],
    ['min of late and early', min of late and early, '@Unit:a'],
    ['max of @Unit("a") and @Unit("b")', max of @Unit("a") and @Unit("b"), '@Unit:b'],
    ['max of early and late', max of early and late, '@Unit:b'],
    ['min of @Unit("b") and @Base("z")', min of @Unit("b") and @Base("z"), '@Base:z'],
    ['min of late and base', min of late and base, '@Base:z'],
    ['max of @Base("z") and @Unit("b")', max of @Base("z") and @Unit("b"), '@Unit:b'],
    ['max of base and late', max of base and late, '@Unit:b'],
    ['min of @Unit("b") and :Range(1, 3)', min of @Unit("b") and :Range(1, 3), '@Unit:b'],
    ['min of late and range', min of late and range, '@Unit:b'],
    ['max of @Unit("b") and :Range(1, 3)', max of @Unit("b") and :Range(1, 3), '@Unit:b'],
    ['max of late and range', max of late and range, '@Unit:b'],
    ['min of :Range(1, 3) and @Unit("b")', min of :Range(1, 3) and @Unit("b"), ':Range(from: 1, to: 3, step: 1)'],
    ['min of range and late', min of range and late, ':Range(from: 1, to: 3, step: 1)'],
    ['max of :Range(1, 3) and @Unit("b")', max of :Range(1, 3) and @Unit("b"), ':Range(from: 1, to: 3, step: 1)'],
    ['max of range and late', max of range and late, ':Range(from: 1, to: 3, step: 1)'],
    ['min of :Series(fibonacci) and :Range(1, 3)', min of :Series(fibonacci) and :Range(1, 3), ':Series(fibonacci, offset: 0)'],
    ['min of sequence and range', min of sequence and range, ':Series(fibonacci, offset: 0)'],
    ['max of :Range(1, 3) and :Series(fibonacci)', max of :Range(1, 3) and :Series(fibonacci), ':Range(from: 1, to: 3, step: 1)'],
    ['max of range and sequence', max of range and sequence, ':Range(from: 1, to: 3, step: 1)'],
    ['min of :Bytes("01") and @Unit("b")', min of :Bytes("01") and @Unit("b"), '@Unit:b'],
    ['min of bytes and late', min of bytes and late, '@Unit:b'],
    ['max of @Unit("b") and :Bytes("01")', max of @Unit("b") and :Bytes("01"), ':Bytes("01")'],
    ['max of late and bytes', max of late and bytes, ':Bytes("01")'],
    ['max of @Unit("b") and :Handler(Go())', max of @Unit("b") and :Handler(Go()), ':Handler(Go())'],
    ['max of late and signature', max of late and signature, ':Handler(Go())']
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where r[2] as :Text <> r[3]][:select r => [r[1], r[2] as :Text]])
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
    input: { args: [] }
    local:
      - name: Done
        args:
          - { name: rows, value: { type: ":Number.int64", value: "26" } }
          - { name: wrong, value: { type: ":List", items: [] } }
```

---

## Test: a Range with a Percentage

A Percentage counts as its ratio in `:Range(...)`, as in `from ... to ...`; `parse` follows the constructor.

### Case description

```yaml
gesBlock: case
id: range-with-percentage
sources:
  - name: range-with-percentage.ges
    program: main
```

### Source code under test

```ges
constant $half be 50%
constant $one be 1
constant $three be 3
constant $full be 100%
constant $zero be 0
constant $flag be true
constant $meter be 2m
on Start {
  let half be 50%
  let one be 1
  let three be 3
  let full be 100%
  let zero be 0
  let flag be true
  let meter be 2m
  let rows be [
    [':Range(50%, 3)', :Range(50%, 3), ':Range(from: 0.5, to: 3, step: 1)'],
    [':Range($half, $three)', :Range($half, $three), ':Range(from: 0.5, to: 3, step: 1)'],
    [':Range(half, three)', :Range(half, three), ':Range(from: 0.5, to: 3, step: 1)'],
    [':Range(0, 100%)', :Range(0, 100%), ':Range(from: 0, to: 1, step: 1)'],
    [':Range($zero, $full)', :Range($zero, $full), ':Range(from: 0, to: 1, step: 1)'],
    [':Range(zero, full)', :Range(zero, full), ':Range(from: 0, to: 1, step: 1)'],
    [':Range(0, 1, 50%)', :Range(0, 1, 50%), ':Range(from: 0, to: 1, step: 0.5)'],
    [':Range($zero, $one, $half)', :Range($zero, $one, $half), ':Range(from: 0, to: 1, step: 0.5)'],
    [':Range(zero, one, half)', :Range(zero, one, half), ':Range(from: 0, to: 1, step: 0.5)'],
    [':Range(50%, 100%, 50%)', :Range(50%, 100%, 50%), ':Range(from: 0.5, to: 1, step: 0.5)'],
    [':Range($half, $full, $half)', :Range($half, $full, $half), ':Range(from: 0.5, to: 1, step: 0.5)'],
    [':Range(half, full, half)', :Range(half, full, half), ':Range(from: 0.5, to: 1, step: 0.5)'],
    [':Range(from: 50%, to: 3)', :Range(from: 50%, to: 3), ':Range(from: 0.5, to: 3, step: 1)'],
    [':Range(from: $half, to: $three)', :Range(from: $half, to: $three), ':Range(from: 0.5, to: 3, step: 1)'],
    [':Range(from: half, to: three)', :Range(from: half, to: three), ':Range(from: 0.5, to: 3, step: 1)'],
    ['(from 50% to 3)', (from 50% to 3), ':Range(from: 0.5, to: 3, step: 1)'],
    ['(from $half to $three)', (from $half to $three), ':Range(from: 0.5, to: 3, step: 1)'],
    ['(from half to three)', (from half to three), ':Range(from: 0.5, to: 3, step: 1)'],
    ['failure of :Range(true, 3)', failure of :Range(true, 3), '#invalidCast'],
    ['failure of :Range($flag, $three)', failure of :Range($flag, $three), '#invalidCast'],
    ['failure of :Range(flag, three)', failure of :Range(flag, three), '#invalidCast'],
    ['failure of :Range(50%, 2m)', failure of :Range(50%, 2m), '#invalidCast'],
    ['failure of :Range($half, $meter)', failure of :Range($half, $meter), '#invalidCast'],
    ['failure of :Range(half, meter)', failure of :Range(half, meter), '#invalidCast'],
    ['(parse ":Range(50%, 3)")', (parse ':Range(50%, 3)'), ':Range(from: 0.5, to: 3, step: 1)'],
    ['(parse strict ":Range(0, 1, 50%)")', (parse strict ':Range(0, 1, 50%)'), ':Range(from: 0, to: 1, step: 0.5)']
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where r[2] as :Text <> r[3]][:select r => [r[1], r[2] as :Text]])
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
    input: { args: [] }
    local:
      - name: Done
        args:
          - { name: rows, value: { type: ":Number.int64", value: "26" } }
          - { name: wrong, value: { type: ":List", items: [] } }
```

---

## Test: membership and text boundaries with nothing

`nothing` is a member where an item equals it, and only a container that is `nothing` gives `nothing`.

### Case description

```yaml
gesBlock: case
id: membership-with-nothing
sources:
  - name: membership-with-nothing.ges
    program: main
```

### Source code under test

```ges
constant $absent be nothing
constant $text be "nothing"
constant $number be 5
on Start {
  let absent be nothing
  let text be "nothing"
  let number be 5
  let list be [1, 2]
  let holding be [1, nothing]
  let map be [a: nothing]
  let range be :Range(0, 3)
  let bytes be :Bytes("00")
  let vector be :Vector(0, 0, 0)
  let failed be :Failure(#blocked)
  let rows be [
    ['(nothing in "nothing")', (nothing in "nothing"), 'false'],
    ['($absent in $text)', ($absent in $text), 'false'],
    ['(absent in text)', (absent in text), 'false'],
    ['(nothing in 5)', (nothing in 5), 'false'],
    ['($absent in $number)', ($absent in $number), 'false'],
    ['(absent in number)', (absent in number), 'false'],
    ['(nothing in [1, 2])', (nothing in [1, 2]), 'false'],
    ['(absent in list)', (absent in list), 'false'],
    ['(nothing in [1, nothing])', (nothing in [1, nothing]), 'true'],
    ['(absent in holding)', (absent in holding), 'true'],
    ['(nothing in [a: nothing])', (nothing in [a: nothing]), 'false'],
    ['(absent in map)', (absent in map), 'false'],
    ['(nothing in :Range(0, 3))', (nothing in :Range(0, 3)), 'false'],
    ['(absent in range)', (absent in range), 'false'],
    ['(nothing in :Bytes("00"))', (nothing in :Bytes("00")), 'false'],
    ['(absent in bytes)', (absent in bytes), 'false'],
    ['(nothing in :Vector(0, 0, 0))', (nothing in :Vector(0, 0, 0)), 'false'],
    ['(absent in vector)', (absent in vector), 'false'],
    ['(nothing in nothing)', (nothing in nothing), 'nothing'],
    ['($absent in $absent)', ($absent in $absent), 'nothing'],
    ['(absent in absent)', (absent in absent), 'nothing'],
    ['(nothing in :Failure(#blocked))', (nothing in :Failure(#blocked)), 'nothing'],
    ['(absent in failed)', (absent in failed), 'nothing'],
    ['(nothing ∉ [1, 2])', (nothing ∉ [1, 2]), 'true'],
    ['(absent ∉ list)', (absent ∉ list), 'true'],
    ['(nothing ∉ [1, nothing])', (nothing ∉ [1, nothing]), 'false'],
    ['(absent ∉ holding)', (absent ∉ holding), 'false'],
    ['(nothing ∉ nothing)', (nothing ∉ nothing), 'nothing'],
    ['($absent ∉ $absent)', ($absent ∉ $absent), 'nothing'],
    ['(absent ∉ absent)', (absent ∉ absent), 'nothing'],
    ['(:Failure(#blocked) in [1, nothing])', (:Failure(#blocked) in [1, nothing]), 'true'],
    ['(failed in holding)', (failed in holding), 'true'],
    ['(:Failure(#blocked) in [1, 2])', (:Failure(#blocked) in [1, 2]), 'false'],
    ['(failed in list)', (failed in list), 'false'],
    ['failure of (5 in :Failure(#blocked))', failure of (5 in :Failure(#blocked)), '#blocked'],
    ['failure of (number in failed)', failure of (number in failed), '#blocked'],
    ['(nothing in values of [a: nothing])', (nothing in values of [a: nothing]), 'true'],
    ['(absent in values of map)', (absent in values of map), 'true'],
    ['(nothing in values of [1, 2])', (nothing in values of [1, 2]), 'false'],
    ['(absent in values of list)', (absent in values of list), 'false'],
    ['(nothing in values of nothing)', (nothing in values of nothing), 'nothing'],
    ['($absent in values of $absent)', ($absent in values of $absent), 'nothing'],
    ['(absent in values of absent)', (absent in values of absent), 'nothing'],
    ['(nothing starts with "nothing")', (nothing starts with "nothing"), 'nothing'],
    ['($absent starts with $text)', ($absent starts with $text), 'nothing'],
    ['(absent starts with text)', (absent starts with text), 'nothing'],
    ['("nothing" starts with nothing)', ("nothing" starts with nothing), 'false'],
    ['($text starts with $absent)', ($text starts with $absent), 'false'],
    ['(text starts with absent)', (text starts with absent), 'false'],
    ['([1, 2] starts with nothing)', ([1, 2] starts with nothing), 'false'],
    ['(list starts with absent)', (list starts with absent), 'false'],
    ['(nothing ends with "nothing")', (nothing ends with "nothing"), 'nothing'],
    ['($absent ends with $text)', ($absent ends with $text), 'nothing'],
    ['(absent ends with text)', (absent ends with text), 'nothing'],
    ['("nothing" ends with nothing)', ("nothing" ends with nothing), 'false'],
    ['($text ends with $absent)', ($text ends with $absent), 'false'],
    ['(text ends with absent)', (text ends with absent), 'false'],
    ['failure of (:Failure(#blocked) starts with "nothing")', failure of (:Failure(#blocked) starts with "nothing"), '#blocked'],
    ['failure of (failed starts with text)', failure of (failed starts with text), '#blocked']
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where r[2] as :Text <> r[3]][:select r => [r[1], r[2] as :Text]])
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
    input: { args: [] }
    local:
      - name: Done
        args:
          - { name: rows, value: { type: ":Number.int64", value: "59" } }
          - { name: wrong, value: { type: ":List", items: [] } }
```

---

## Test: integer division with negative operands

`div` rounds down and `mod` takes the sign of the divisor, also where the compiler computes them.

### Case description

```yaml
gesBlock: case
id: floor-division
sources:
  - name: floor-division.ges
    program: main
```

### Source code under test

```ges
constant $seven be 7
constant $minus be -7
constant $two be 2
constant $less be -2
on Start {
  let seven be 7
  let minus be -7
  let two be 2
  let less be -2
  let rows be [
    ['(-7 div 2)', (-7 div 2), '-4'],
    ['($minus div $two)', ($minus div $two), '-4'],
    ['(minus div two)', (minus div two), '-4'],
    ['((min of -7) div 2)', ((min of -7) div 2), '-4'],
    ['((min of $minus) div $two)', ((min of $minus) div $two), '-4'],
    ['((min of minus) div two)', ((min of minus) div two), '-4'],
    ['((min of -7) mod 2)', ((min of -7) mod 2), '1'],
    ['((min of $minus) mod $two)', ((min of $minus) mod $two), '1'],
    ['((min of minus) mod two)', ((min of minus) mod two), '1'],
    ['(7 div -2)', (7 div -2), '-4'],
    ['($seven div $less)', ($seven div $less), '-4'],
    ['(seven div less)', (seven div less), '-4'],
    ['((min of 7) div -2)', ((min of 7) div -2), '-4'],
    ['((min of $seven) div $less)', ((min of $seven) div $less), '-4'],
    ['((min of seven) div less)', ((min of seven) div less), '-4'],
    ['((min of 7) mod -2)', ((min of 7) mod -2), '-1'],
    ['((min of $seven) mod $less)', ((min of $seven) mod $less), '-1'],
    ['((min of seven) mod less)', ((min of seven) mod less), '-1'],
    ['(-7 div -2)', (-7 div -2), '3'],
    ['($minus div $less)', ($minus div $less), '3'],
    ['(minus div less)', (minus div less), '3'],
    ['((min of -7) div -2)', ((min of -7) div -2), '3'],
    ['((min of $minus) div $less)', ((min of $minus) div $less), '3'],
    ['((min of minus) div less)', ((min of minus) div less), '3'],
    ['((min of -7) mod -2)', ((min of -7) mod -2), '-1'],
    ['((min of $minus) mod $less)', ((min of $minus) mod $less), '-1'],
    ['((min of minus) mod less)', ((min of minus) mod less), '-1'],
    ['(7 div 2)', (7 div 2), '3'],
    ['($seven div $two)', ($seven div $two), '3'],
    ['(seven div two)', (seven div two), '3'],
    ['((min of 7) div 2)', ((min of 7) div 2), '3'],
    ['((min of $seven) div $two)', ((min of $seven) div $two), '3'],
    ['((min of seven) div two)', ((min of seven) div two), '3'],
    ['((min of 7) mod 2)', ((min of 7) mod 2), '1'],
    ['((min of $seven) mod $two)', ((min of $seven) mod $two), '1'],
    ['((min of seven) mod two)', ((min of seven) mod two), '1'],
    ['((-9223372036854775807 - 1) ^ 1)', ((-9223372036854775807 - 1) ^ 1), '-9223372036854775808'],
    ['((min of (-9223372036854775807 - 1)) div 2)', ((min of (-9223372036854775807 - 1)) div 2), '-4611686018427387904']
  ]
  emit Done(rows: rows[:count], wrong: rows[:filter r where r[2] as :Text <> r[3]][:select r => [r[1], r[2] as :Text]])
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
    input: { args: [] }
    local:
      - name: Done
        args:
          - { name: rows, value: { type: ":Number.int64", value: "38" } }
          - { name: wrong, value: { type: ":List", items: [] } }
```

---

## Test: arithmetic beyond the binary64 range

A product, sum or difference whose magnitude is beyond binary64 is the signed infinity.

### Case description

```yaml
gesBlock: case
id: overflow-to-infinity
sources:
  - name: overflow-to-infinity.ges
    program: main
```

### Source code under test

```ges
constant $huge be 100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0
constant $low be -100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0
constant $ten be 10
on Start {
  let huge be 100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0
  let low be -100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0
  let ten be 10
  emit Done(
    products: [100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0 * 10, $huge * $ten, huge * ten],
    sums: [100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0 + 100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0, $huge + $huge, huge + huge],
    differences: [-100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0 - 100000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.0, $low - $huge, low - huge]
  )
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
    input: { args: [] }
    local:
      - name: Done
        args:
          - { name: products, value: { type: ":List", items: [{ type: ":Number.binary64", value: "Infinity" }, { type: ":Number.binary64", value: "Infinity" }, { type: ":Number.binary64", value: "Infinity" }] } }
          - { name: sums, value: { type: ":List", items: [{ type: ":Number.binary64", value: "Infinity" }, { type: ":Number.binary64", value: "Infinity" }, { type: ":Number.binary64", value: "Infinity" }] } }
          - { name: differences, value: { type: ":List", items: [{ type: ":Number.binary64", value: "-Infinity" }, { type: ":Number.binary64", value: "-Infinity" }, { type: ":Number.binary64", value: "-Infinity" }] } }
```
