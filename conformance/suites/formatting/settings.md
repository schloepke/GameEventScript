---
formatVersion: 1
suiteId: formatting.settings
title: The settings of a layout
categories: [conformance]
tags: [formatting]
---

# The settings of a layout

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

What the settings of an `.editorconfig` change in a layout (specs/Layout.md#settings).

---

## Test: the number of spaces

`indentSize` is one level.

### Case description

```yaml
gesBlock: case
id: indent-size
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"indentSize": 3}}
```

### Source code under test

```ges
on Start(a) {
  if a > 1 { // one
    emit Done(a: a)
  }
}
```

### The formatted source

```ges
on Start(a) {
   if a > 1 { // one
      emit Done(a: a)
   }
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: tabs

With `indentStyle` tab one level is one tab. Spaces inside a line stay spaces.

### Case description

```yaml
gesBlock: case
id: tabs
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"indentStyle": "tab"}, "text": "on Start(a) {\n  if a > 1 { // one\n    emit Done(a: a)\n  }\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "on Start(a) {\n\tif a > 1 { // one\n\t\temit Done(a: a)\n\t}\n}\n"
```


## Test: tabs of another width

A level of four columns over tabs of eight is a tab for two levels and spaces for the rest.

### Case description

```yaml
gesBlock: case
id: tab-width
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"indentStyle": "tab", "indentSize": 4, "tabWidth": 8}, "text": "on Start(a) {\n  if a > 1 { // one\n    emit Done(a: a)\n  }\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "on Start(a) {\n    if a > 1 { // one\n\temit Done(a: a)\n    }\n}\n"
```


## Test: tabs in the source

A tab of the source is white space as any other; its width decides only the column of a comment behind code.

### Case description

```yaml
gesBlock: case
id: tabs-to-spaces
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "text": "on Start(a) {\n\tif a > 1 {\n\t\temit Done(a: a)\t// one\n\t\temit D()\t\t// two\n\t}\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "on Start(a) {\n    if a > 1 {\n        emit Done(a: a) // one\n        emit D()        // two\n    }\n}\n"
```


## Test: line ends

`endOfLine` is written everywhere, also where the source had another one.

### Case description

```yaml
gesBlock: case
id: crlf
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"endOfLine": "crlf"}, "text": "on Start {\n  emit A()\r\n  emit B()\r}\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "on Start {\r\n    emit A()\r\n    emit B()\r\n}\r\n"
```


## Test: line ends by default

Without a setting each line ends with a line feed.

### Case description

```yaml
gesBlock: case
id: lf
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "text": "on Start {\r\n    emit A()\r\n}\r\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "on Start {\n    emit A()\n}\n"
```


## Test: a carriage return

`cr` writes one.

### Case description

```yaml
gesBlock: case
id: cr
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"endOfLine": "cr"}, "text": "on Start {\n    emit A()\n}\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "on Start {\r    emit A()\r}\r"
```


## Test: no line break at the end

`insertFinalNewline` false ends the text with its last word.

### Case description

```yaml
gesBlock: case
id: no-final-newline
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"insertFinalNewline": false}, "text": "constant $a be 1\n\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "constant $a be 1"
```


## Test: a line break at the end

By default the last line ends like all others.

### Case description

```yaml
gesBlock: case
id: final-newline
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "text": "constant $a be 1"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "constant $a be 1\n"
```


## Test: a long line with brackets

Only with a maximum a longer line breaks: the widest outermost bracket with a comma gets a line for each entry. A line that fits stays.

### Case description

```yaml
gesBlock: case
id: maximum-brackets
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"maxLineLength": 60}}
```

### Source code under test

```ges
on Start(unit, target, strength) {
  emit Hit(unit: unit, target: target, strength: strength, damage: 10)
  let b be target
}
```

### The formatted source

```ges
on Start(unit, target, strength) {
    emit Hit(
        unit: unit,
        target: target,
        strength: strength,
        damage: 10
    )
    let b be target
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a long line inside a bracket

Entries that are still too long break in the same way.

### Case description

```yaml
gesBlock: case
id: maximum-nested
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"maxLineLength": 30}}
```

### Source code under test

```ges
on Start(a) {
  emit Hit(first: [alpha: a, beta: a, gamma: a], second: [1, 2])
}
```

### The formatted source

```ges
on Start(a) {
    emit Hit(
        first: [
            alpha: a,
            beta: a,
            gamma: a
        ],
        second: [1, 2]
    )
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a long expression

Without a comma the line breaks before its joints, inside brackets only where the language goes on there.

### Case description

```yaml
gesBlock: case
id: maximum-joints
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"maxLineLength": 40}}
```

### Source code under test

```ges
function size(a, b) be (a > 1 and b > 2 or a < 10 and b < 20)
function pick(a) be #small when a < 1 otherwise #large
```

### The formatted source

```ges
function size(
    a,
    b
) be (
    a > 1 and b > 2 or a < 10 and b < 20
)
function pick(a) be #small when a < 1
    otherwise #large
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: an expression outside brackets

A line break before `and` outside brackets would end the statement, so the line stays as long as it is.

### Case description

```yaml
gesBlock: case
id: maximum-outside
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"maxLineLength": 40}}
```

### Source code under test

```ges
on Start(alpha, beta) {
    let isGood be alpha > 1 and beta > 2 and alpha < 10
}
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```


## Test: a line without a place to break

A word longer than the maximum stays on its line.

### Case description

```yaml
gesBlock: case
id: maximum-words
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"maxLineLength": 20}}
```

### Source code under test

```ges
constant $text be "a long text that no formatter breaks"
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```


## Test: a comment behind a long line

The length of a comment does not count.

### Case description

```yaml
gesBlock: case
id: maximum-comment
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"maxLineLength": 20}}
```

### Source code under test

```ges
constant $a be 1 // a comment that is longer than the maximum
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```


## Test: the width of a line

Each Unicode scalar is one column: this line has 20 of them.

### Case description

```yaml
gesBlock: case
id: maximum-width
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "options": {"maxLineLength": 20}}
```

### Source code under test

```ges
constant $a be "äöü"
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```


## Test: a long line of a schema

A field breaks before `|`, a declaration on one line behind its commas.

### Case description

```yaml
gesBlock: case
id: schema-maximum
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess", "options": {"maxLineLength": 40}}
```

### Source code under test

```ges
schema :Choice as { value: :Number | :Text max 4 | :Boolean, other: :Number }
tags :Names as (#first, #second, #third, #fourth)
```

### The formatted source

```ges
schema :Choice as {
  value: :Number
    | :Text max 4
    | :Boolean,
  other: :Number
}
tags :Names as (
  #first,
  #second,
  #third,
  #fourth
)
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: the indentation of a schema

The settings mean the same in all three languages.

### Case description

```yaml
gesBlock: case
id: schema-indent
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess", "options": {"indentSize": 4}}
```

### Source code under test

```ges
schema :A as {
  x: :Number
}
```

### The formatted source

```ges
schema :A as {
    x: :Number
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a long line of a document

Each entry of the list gets its line.

### Case description

```yaml
gesBlock: case
id: document-maximum
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd", "options": {"maxLineLength": 40}}
```

### Source code under test

```ges
size: [width: 100, height: 200, depth: 300, weight: 400]
```

### The formatted source

```ges
size: [
  width: 100,
  height: 200,
  depth: 300,
  weight: 400
]
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```
