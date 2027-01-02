---
formatVersion: 1
suiteId: formatting.documents
title: The layout of documents
categories: [conformance]
tags: [formatting]
---

# The layout of documents

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

How the formatter lays documents and stores out (specs/Layout.md). It changes only white space and line breaks.

---

## Test: the lines of entries

Every open bracket is one level of two spaces deeper. Entries on one line stay there, and nobody adds or removes a comma.

### Case description

```yaml
gesBlock: case
id: entries
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd"}
```

### Source code under test

```ges
title:"A"
count :   12
size: [ width: 1 ,height: 2 ]
cost: [
    buildCost: 80,   weight: 550kg
  slotSize: 1,
]
units: [[name: #a], [
name: #b
]]
```

### The formatted source

```ges
title: "A"
count: 12
size: [width: 1, height: 2]
cost: [
  buildCost: 80, weight: 550kg
  slotSize: 1,
]
units: [[name: #a], [
  name: #b
]]
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: the spelling of values

Numbers, texts, tags and handles stay as they are written.

### Case description

```yaml
gesBlock: case
id: values
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd", "text": "a: 1_000\nb: 'it''s' \nc: 21.4kN\nd: -3\ne: #tag\nf: @Unit:1\ng: @Unit:'a b'\nh: :Vector( x: 0m,y: -0.8m )\ni: :Dice[ 6 ,5 ]\nk: :Range(from: 1,to: 5)\nl: 1e3\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "a: 1_000\nb: 'it''s'\nc: 21.4kN\nd: -3\ne: #tag\nf: @Unit:1\ng: @Unit:'a b'\nh: :Vector(x: 0m, y: -0.8m)\ni: :Dice[6, 5]\nk: :Range(from: 1, to: 5)\nl: 1e3\n"
```


## Test: a text over several lines

The lines inside a text are its value and never change.

### Case description

```yaml
gesBlock: case
id: text-lines
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd"}
```

### Source code under test

```ges
a:   "one
   two
 three"
b: [x:   'four
  five', y: 1]
```

### The formatted source

```ges
a: "one
   two
 three"
b: [x: 'four
  five', y: 1]
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: blocks

A block whose parts go on behind its comma is one level deeper than its head.

### Case description

```yaml
gesBlock: case
id: blocks
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd"}
```

### Source code under test

```ges
:Schema(:UI_View)
body: column gap: 2,
// the role goes on behind the comma
      role: #main {
text level,size: 12
  row rows, set: showAll,
      value: true {
  text label, at: value
      spacer
  }
  @UI_View:sampleRow
      [kind: #badge,path: level]
}
```

### The formatted source

```ges
:Schema(:UI_View)
body: column gap: 2,
  // the role goes on behind the comma
  role: #main {
  text level, size: 12
  row rows, set: showAll,
    value: true {
    text label, at: value
    spacer
  }
  @UI_View:sampleRow
  [kind: #badge, path: level]
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a store document

The entries of a section are one level deeper.

### Case description

```yaml
gesBlock: case
id: store
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd"}
```

### Source code under test

```ges
:Store(@Unit, @Crate)
@Unit{
  1: [energy: 1 ,name: 'a']
      2: [energy: 2, name: 'b'] // the second

}
@Crate {
}
```

### The formatted source

```ges
:Store(@Unit, @Crate)
@Unit {
  1: [energy: 1, name: 'a']
  2: [energy: 2, name: 'b'] // the second
}
@Crate {
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: comments at every place

A comment stays before the word it stands before and behind the line it ends.

### Case description

```yaml
gesBlock: case
id: comments-places
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd"}
```

### Source code under test

```ges
// first
:Schema(:A) // the header
// before an entry
a: 1// one
b: [ // behind a bracket
      // before an element
  1, // behind a comma
  2
      // the last of a list
] // behind a list
c: 3
// last
```

### The formatted source

```ges
// first
:Schema(:A) // the header
// before an entry
a: 1 // one
b: [ // behind a bracket
  // before an element
  1, // behind a comma
  2
  // the last of a list
] // behind a list
c: 3
// last
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: comments in a column

Comments in a column stay in one; each other comment stands one space behind its entry.

### Case description

```yaml
gesBlock: case
id: comments-aligned
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd"}
```

### Source code under test

```ges
a: 1      // one
longer: 2 // near the column
bcd:   3 // three

d: 4      // the column of others
e: 5                // alone
```

### The formatted source

```ges
a: 1      // one
longer: 2 // near the column
bcd: 3    // three

d: 4      // the column of others
e: 5 // alone
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: empty lines

At most one stays, and none behind an opening bracket, before a closing one and at the ends.

### Case description

```yaml
gesBlock: case
id: empty-lines
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd", "text": "\n\na: 1\n\n\n\nb: [\n\n  1\n\n\n  2\n\n]\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "a: 1\n\nb: [\n  1\n\n  2\n]\n"
```


## Test: a document with errors

It is not formatted; the formatter reports all errors.

### Case description

```yaml
gesBlock: case
id: syntax-errors
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd"}
```

### Source code under test

```ges
a: 1
a: 2
b: [1, 2
c: #
```

### Expectation

```yaml
gesBlock: expect
errors: [{"code": "document.duplicateKey", "line": 2, "column": 1}, {"code": "document.unclosedBracket", "line": 3, "column": 4}, {"code": "document.unquotedText", "line": 4, "column": 1}]
```


## Test: an empty document

An empty text stays empty.

### Case description

```yaml
gesBlock: case
id: empty
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd", "text": ""}
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```


## Test: white space alone

It leaves an empty text.

### Case description

```yaml
gesBlock: case
id: only-space
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gesd", "text": "  \n\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: ""
```
