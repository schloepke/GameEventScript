---
formatVersion: 1
suiteId: compile.names-and-constants
title: "Names, modules, and compile-time constants"
kind: scriptApi
level: atomic
categories: [conformance, compiler, language]
---

# Names, modules, and compile-time constants

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite defines the portable spelling rules for modules and symbols and verifies that scalar constants are resolved entirely during compilation.

---

## Test: scalar constants and numeric names are resolved at compile time

This case verifies that constants may contain digits after their first letter, module paths may contain dotted lowercase components with digits, and variable bindings may use the canonical `_number` suffix.

### Case description

```yaml
gesBlock: case
id: constants-runtime
```

### Source code under test

```ges
module gameplay2.rules3

constant $base2 be 10
constant $label2 be 'ready'
constant $active2 be true
constant $tag2 be #team2
constant $distance2 be 3m
constant $negative2 be -7
constant $none2 be nothing

record :Box2 as {
  value2: :Number
}

function add2(value2, increment2) be value2 + increment2

on Start2 {
  let value_0 be $base2
  let value_1 be add2(value2: value_0, increment2: 5)
  let box2 be :Box2(value2: value_1)
  let seeded2 be random with $base2 (random from 1 to 1)
  emit Done2(value: value_1, label: $label2, active: $active2, tag: $tag2, distance: $distance2, negative: $negative2, none: $none2, seeded: seeded2, box: box2)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| execute | Start2 | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  execute:
    input:
      args: []
    local:
      - name: Done2
        args:
          - name: value
            value: { type: ":Number.int64", value: "15" }
          - name: label
            value: { type: ":Text", value: "ready" }
          - name: active
            value: { type: ":Boolean", value: true }
          - name: tag
            value: { type: ":Tag", value: "team2" }
          - name: distance
            value: { type: ":Quantity.int64", value: "3", unit: ":meter" }
          - name: negative
            value: { type: ":Number.int64", value: "-7" }
          - name: none
            value: { type: ":Nothing" }
          - name: seeded
            value: { type: ":Number.int64", value: "1" }
          - name: box
            value:
              type: ":Box2"
              entries:
                - key: value2
                  value: { type: ":Number.int64", value: "15" }
```

---

## Test: constants are shared by sources in one program

This case verifies that all sources assigned to one program share the same constant namespace when their explicit module identifiers agree.

### Case description

```yaml
gesBlock: case
id: constants-multiple-sources
sources:
  - name: definitions.ges
    program: main
  - name: handlers.ges
    program: main
```

### Source code under test

```ges
module gameplay.shared2
constant $scoreLimit2 be 21
```

```ges
module gameplay.shared2
on Start { emit Done(value: $scoreLimit2) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| execute | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  execute:
    input:
      args: []
    local:
      - name: Done
        args:
          - name: value
            value: { type: ":Number.int64", value: "21" }
```

---

## Test: duplicate constants are rejected across sources

This case verifies that the program-wide constant namespace rejects a second definition with the same name even when it occurs in another source file.

### Case description

```yaml
gesBlock: case
id: duplicate-constant
kind: compileError
sources:
  - name: first.ges
    program: main
  - name: second.ges
    program: main
```

### Source code under test

```ges
module constants
constant $limit be 10
```

```ges
module constants
constant $limit be 20
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.duplicateConstant
  symbol: limit
```

---

## Test: constant initializers must be scalar literals

This case verifies that even a foldable expression is not a constant initializer in V1; derived compile-time behavior belongs in a function until a broader constant-expression contract is specified.

### Case description

```yaml
gesBlock: case
id: nonliteral-constant
kind: compileError
```

### Source code under test

```ges
constant $derived be 10 + 5
on Start { }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: unresolved constants fail compilation

This case verifies that a constant reference is distinct from a local identifier and must resolve against the program-wide constant namespace.

### Case description

```yaml
gesBlock: case
id: unresolved-constant
kind: compileError
```

### Source code under test

```ges
on Start { emit Done(value: $missing) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.unresolvedConstant
  symbol: missing
```

---

## Test: mismatched explicit modules cannot form one program

This case verifies that every nonempty module declaration in a source group names the same lowercase dotted module.

### Case description

```yaml
gesBlock: case
id: mismatched-modules
kind: compileError
sources:
  - name: first.ges
    program: main
  - name: second.ges
    program: main
```

### Source code under test

```ges
module gameplay.first
constant $value be 1
```

```ges
module gameplay.second
on Start { emit Done(value: $value) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidIdentifierCase
  symbol: gameplay.second
```

---

## Test: constant names reject variable subscript suffixes

This case verifies that `_number` is reserved for variable bindings and cannot be used in a program-wide constant name.

### Case description

```yaml
gesBlock: case
id: constant-rejects-variable-subscript
kind: compileError
```

### Source code under test

```ges
constant $value_1 be 10
on Start { emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: module names reject underscores

This case verifies that a module component contains only lowercase ASCII letters and digits after its first letter.

### Case description

```yaml
gesBlock: case
id: module-rejects-underscore
kind: compileError
```

### Source code under test

```ges
module gameplay_rules
on Start { emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: module names reject hyphens

This case verifies that hyphens are never module-component separators; only dots separate lowercase components.

### Case description

```yaml
gesBlock: case
id: module-rejects-hyphen
kind: compileError
```

### Source code under test

```ges
module gameplay-rules
on Start { emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: named constant arithmetic and dynamic multiplication preserve exact results

This case verifies that folded arithmetic and multiplication with a dynamic operand
on either side produce exact integers after a binary roundtrip. The instruction and source-map contract
is checked by the corresponding portable Program dump cases.

### Case description

```yaml
gesBlock: case
id: named-constant-multiplication
compile:
  binaryRoundTrip: true
```

### Source code under test

```ges
module constantresults
constant $rounds be 48
constant $items be 128
on Main(value) {
  emit Done(folded: $rounds * $items, left: $rounds * value, right: value * $rounds)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| execute | Main | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  execute:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "128" }
    local:
      - name: Done
        args:
          - name: folded
            value: { type: ":Number.int64", value: "6144" }
          - name: left
            value: { type: ":Number.int64", value: "6144" }
          - name: right
            value: { type: ":Number.int64", value: "6144" }
```

---

## Test: record fields use keyword-like words plainly and any keyword in backticks

This case verifies that the keyword-like words of an argument label name record fields in a declaration and after `.` without backticks, that any keyword in backticks names a field, and that a field name in backticks reads the field inside a `computed by` expression, where the plain word keeps its keyword meaning.

### Case description

```yaml
gesBlock: case
id: backtick-record-fields
```

### Source code under test

```ges
record :Shape as {
  length: :Quantity(m),
  e: :Number,
  `record`: :Number,
  half: :Quantity(m) computed by `length` / 2,
  sum: :Number computed by `e` + `record`,
  euler: :Boolean computed by e > 2 and `e` = 1
}

on Start {
  let s be :Shape(length: 4m, e: 1, `record`: 7)
  emit Done(length: s.length, half: s.half, e: s.e, quoted: s.`e`, `record`: s.`record`, sum: s.sum, euler: s.euler)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| execute | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  execute:
    input:
      args: []
    local:
      - name: Done
        args:
          - name: length
            value: { type: ":Quantity.int64", value: "4", unit: ":meter" }
          - name: half
            value: { type: ":Quantity.int64", value: "2", unit: ":meter" }
          - name: e
            value: { type: ":Number.int64", value: "1" }
          - name: quoted
            value: { type: ":Number.int64", value: "1" }
          - name: record
            value: { type: ":Number.int64", value: "7" }
          - name: sum
            value: { type: ":Number.int64", value: "8" }
          - name: euler
            value: { type: ":Boolean", value: true }
```

---

## Test: names in backticks bind locals, parameters and labels

This case verifies that a name in backticks is the plain name for local bindings, parameters, argument labels, map keys and reads, including keywords such as the reserved `cancel` and a derivation suffix, and that a contextual word in backticks is a name rather than the word.

### Case description

```yaml
gesBlock: case
id: backtick-locals-and-labels
```

### Source code under test

```ges
function scale(`to`, by) be `to` * by

on Start {
  let `if` be 3
  let `from` be 2
  let `strict` be '5'
  let x_1 be 4
  let `cancel` be 6
  let keys be [`to`: 1, `empty`: 2]
  emit Done(`if`: `if`, `cancel`: `cancel`, plain: scale(to: `if`, by: `x_1`), quoted: scale(`to`: `from`, `by`: x_1), parsed: parse `strict`, key: keys.`empty`)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| execute | Start | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  execute:
    input:
      args: []
    local:
      - name: Done
        args:
          - name: if
            value: { type: ":Number.int64", value: "3" }
          - name: cancel
            value: { type: ":Number.int64", value: "6" }
          - name: plain
            value: { type: ":Number.int64", value: "12" }
          - name: quoted
            value: { type: ":Number.int64", value: "8" }
          - name: parsed
            value: { type: ":Number.int64", value: "5" }
          - name: key
            value: { type: ":Number.int64", value: "2" }
```

---

## Test: empty backticks are not a name

This case verifies that a pair of backticks without a name between them is a syntax error.

### Case description

```yaml
gesBlock: case
id: backtick-empty
kind: compileError
```

### Source code under test

```ges
on Start { let `` be 1; emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: an unclosed backtick is not a name

This case verifies that a backtick without a closing backtick on its line is a syntax error.

### Case description

```yaml
gesBlock: case
id: backtick-unclosed
kind: compileError
```

### Source code under test

```ges
on Start { let `value be 1; emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: a line break ends a backtick name

This case verifies that the closing backtick must stand on the line of the opening one.

### Case description

```yaml
gesBlock: case
id: backtick-line-break
kind: compileError
```

### Source code under test

```ges
on Start {
  let `value
  ` be 1
  emit Done
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: an uppercase name in backticks is not a name

This case verifies that a backtick name holds only the lowercase name form, not a message or type name.

### Case description

```yaml
gesBlock: case
id: backtick-uppercase
kind: compileError
```

### Source code under test

```ges
on Start { let `Fire` be 1; emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: a space in backticks is not a name

This case verifies that a backtick name holds exactly one name.

### Case description

```yaml
gesBlock: case
id: backtick-space
kind: compileError
```

### Source code under test

```ges
on Start { let `a b` be 1; emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: an invalid suffix in backticks is not a name

This case verifies that a backtick name follows the binding-name suffix rule, which forbids leading zeroes.

### Case description

```yaml
gesBlock: case
id: backtick-invalid-suffix
kind: compileError
```

### Source code under test

```ges
on Start { let `value_01` be 1; emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: other keywords need backticks as field names

This case verifies that only the keyword-like words of an argument label name a record field without backticks.

### Case description

```yaml
gesBlock: case
id: plain-keyword-field
kind: compileError
```

### Source code under test

```ges
record :Flags as { if: :Boolean }
on Start { emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: other keywords need backticks after a member dot

This case verifies that only the keyword-like words of an argument label read a record field after `.` without backticks.

### Case description

```yaml
gesBlock: case
id: plain-keyword-member
kind: compileError
```

### Source code under test

```ges
record :Flags as { `if`: :Boolean }
on Start { let flags be :Flags(`if`: true); emit Done(value: flags.if) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
```

---

## Test: extension calls check their function name and labels

This case verifies that extension calls and tests report repeated labels and names with a subscript suffix like calls of functions, with and without parentheses.

### Case description

```yaml
gesBlock: case
id: extension-call-names
kind: compileError
```

### Source code under test

```ges
on Start(value) {
  let first be :test.echo(a: 1, a: 2)
  let second be :test.echo a: 1 a: 2 a: 3
  let third be :test.echo_1(1)
  let fourth be value is :test.echo_1
  let fifth be value is not :test.echo_1
  let sixth be :test.echo(a_1: 1)
  let seventh be value[:test.echo_1 a: 1 a: 2]
  emit Done(first, second, third, fourth, fifth, sixth, seventh)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.duplicatePublishArgument, symbol: test.echo, line: 2, column: 33 }
  - { phase: validate, code: validate.duplicatePublishArgument, symbol: test.echo, line: 3, column: 33 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.echo_1, line: 4, column: 16 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.echo_1, line: 5, column: 17 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.echo_1, line: 6, column: 16 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.echo, line: 7, column: 27 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.echo_1, line: 8, column: 24 }
  - { phase: validate, code: validate.duplicatePublishArgument, symbol: test.echo_1, line: 8, column: 42 }
```

---

## Test: nested extension calls check every segment and their labels

This case verifies that a segment with a subscript suffix is reported once per call with the whole name, in calls and tests, and that repeated labels name the nested function.

### Case description

```yaml
gesBlock: case
id: nested-extension-call-names
kind: compileError
```

### Source code under test

```ges
on Start(value) {
  let first be :test.nested_1.echo(1)
  let second be :test.nested_1.deep.echo_2 1
  let third be value is :test.nested_1.echo
  let fourth be value is not :test.nested.`echo_1`
  let fifth be :test.nested.echo(a: 1, a: 2)
  let sixth be value[:count.echo_1(1)]
  emit Done(first, second, third, fourth, fifth, sixth)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.nested_1.echo, line: 2, column: 16 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.nested_1.deep.echo_2, line: 3, column: 17 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.nested_1.echo, line: 4, column: 16 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: test.nested.echo_1, line: 5, column: 17 }
  - { phase: validate, code: validate.duplicatePublishArgument, symbol: test.nested.echo, line: 6, column: 40 }
  - { phase: validate, code: validate.invalidIdentifierCase, symbol: count.echo_1, line: 7, column: 22 }
```
