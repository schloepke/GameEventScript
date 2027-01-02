---
formatVersion: 1
suiteId: formatting.scripts
title: The layout of scripts
categories: [conformance]
tags: [formatting]
---

# The layout of scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

How the formatter lays scripts out (specs/Layout.md). It changes only white space and line breaks.

---

## Test: the lines of blocks

Every open bracket is one level deeper. A statement keeps its line, and a line behind a line break inside a bracket is one level deeper than the line with the bracket.

### Case description

```yaml
gesBlock: case
id: blocks
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
record :Spot as { x: :Number, y: :Number }
record :Move as {
    _ x: :Number
  y: :Number
}
on Start(x,y) {
      let sum be x+y
  if sum>10 {
  emit Big(sum: sum)
      }
    emit Done(
  sum: sum,
        list: [1,
      2, 3]
        )
}
```

### The formatted source

```ges
record :Spot as { x: :Number, y: :Number }
record :Move as {
    _ x: :Number
    y: :Number
}
on Start(x, y) {
    let sum be x + y
    if sum > 10 {
        emit Big(sum: sum)
    }
    emit Done(
        sum: sum,
        list: [1,
            2, 3]
    )
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: else beside the brace

`else` goes to the line of the brace before it where the block before it has several lines. A block on one line keeps its `else` below it, and a brace on a line of its own goes to the line before.

### Case description

```yaml
gesBlock: case
id: else
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start(a)
{
  if a > 1
  {
    emit One()
  }
  else if a > 2 {
    emit Two() }
  else
  {
    emit Three()
  }
  if a > 3 { emit Four() }
  else { emit Five() }
  if a > 5 { emit Six() } else { emit Seven() }
}
```

### The formatted source

```ges
on Start(a) {
    if a > 1 {
        emit One()
    } else if a > 2 {
        emit Two() } else {
        emit Three()
    }
    if a > 3 { emit Four() }
    else { emit Five() }
    if a > 5 { emit Six() } else { emit Seven() }
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a comment between a brace and else

A comment before `else` or `{` keeps its line, so what follows it stays below it.

### Case description

```yaml
gesBlock: case
id: else-comment
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start(a) {
    if a > 1 {
        emit One()
    }
    // otherwise
    else {
        emit Two()
    }
    if a > 2 // the brace stays below
    {
        emit Three()
    }
}
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```


## Test: the space between words

One space stands around operators and keywords and behind a comma, a colon and a semicolon; none stands inside brackets, behind a sign or around a dot. Names, numbers and texts stay as they are written.

### Case description

```yaml
gesBlock: case
id: spaces
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
constant  $limit  be   10
on Start( a , b ) {
  let  c be a+b*-2-( b - a )/3
  let d be [ 1 ,2 , 3 ]
  let data be [x:1,y :2]
  let f be not(a) and(b) or a<>b
  let g be a . name
  let h be -a^2 + a²
  let i be "a  b" + 'c  d'
  let j be floor( -a )
  if let k be a;k>1 { emit  Done( value : k ) }
  let l be a as:Number
  let m be from 1   to 5
  let n be 100m + 1.50m
}
```

### The formatted source

```ges
constant $limit be 10
on Start(a, b) {
    let c be a + b * -2 - (b - a) / 3
    let d be [1, 2, 3]
    let data be [x: 1, y: 2]
    let f be not (a) and (b) or a <> b
    let g be a.name
    let h be -a ^ 2 + a²
    let i be "a  b" + 'c  d'
    let j be floor(-a)
    if let k be a; k > 1 { emit Done(value: k) }
    let l be a as :Number
    let m be from 1 to 5
    let n be 100m + 1.50m
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: what stays as it is

The order, the spelling of names and literals, the kind of the quotes and parentheses without need are the author's.

### Case description

```yaml
gesBlock: case
id: spelling
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start(a) {
    let b be ((a + 1))
    let c be 'one' + "one"
    let d be 1.50 + 1e3 + 2m²
    let root be √a + sqrt a
}
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```


## Test: empty lines

At most one empty line stays. None stays at the start and the end, behind an opening bracket and before a closing one.

### Case description

```yaml
gesBlock: case
id: empty-lines
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "text": "\n\nconstant $a be 1\n\n\n\nconstant $b be 2\non Start {\n\n    emit One()\n\n\n    emit Two()\n\n}\n\n\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "constant $a be 1\n\nconstant $b be 2\non Start {\n    emit One()\n\n    emit Two()\n}\n"
```


## Test: a line that is never broken

Without a maximum no line is broken and no lines are joined.

### Case description

```yaml
gesBlock: case
id: no-break-added
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start { let a be 1
    let b be [1,
        2, 3]; let c be 4
    emit Done(a: a, b: b, c: c, text: "a long text that goes on and on and on and on and on and on and on and on and on and on and on and on and on and on")
}
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```


## Test: choices and the lines of long expressions

A line inside brackets that goes on with an expression is one level deeper than its entry; `otherwise` stands below the entry.

### Case description

```yaml
gesBlock: case
id: choices
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
function size(_ a) be
#small when a < 1, #middle when a < 2,
      otherwise #large
function other(_ a) be (
  #small when a < 1,
      #middle when a < 2,
    otherwise #large
)
predicate isGood(_ a) be (
a > 1
and a < 10
or a = 20
)
```

### The formatted source

```ges
function size(_ a) be
    #small when a < 1, #middle when a < 2,
    otherwise #large
function other(_ a) be (
    #small when a < 1,
    #middle when a < 2,
    otherwise #large
)
predicate isGood(_ a) be (
    a > 1
        and a < 10
        or a = 20
)
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: selectors on lines of their own

A further selector inside the brackets of a selection stands at the level of the first one. A selection on a line of its own goes on with its entry, one level deeper.

### Case description

```yaml
gesBlock: case
id: selectors
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start(units) {
    let near be (units
  [:filter unit where unit.energy > 1]
        [:first])
    emit Done(all: units[:count], some: units
  [:filter unit where unit.energy > 1], list: [
  units
  [:first],
  2
  ])
  let strong be units[
  :filter unit where unit.energy > 1
      :select unit => unit.energy
      ]
}
```

### The formatted source

```ges
on Start(units) {
    let near be (units
        [:filter unit where unit.energy > 1]
        [:first])
    emit Done(all: units[:count], some: units
        [:filter unit where unit.energy > 1], list: [
            units
                [:first],
            2
        ])
    let strong be units[
        :filter unit where unit.energy > 1
        :select unit => unit.energy
    ]
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: comments at every place

A comment stays before the word it stands before and behind the line it ends. One on its own line stands at the level of what follows it, and before a closing bracket at the level of what the bracket holds.

### Case description

```yaml
gesBlock: case
id: comments-places
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
// first
import ges.geometry // imported
// before a declaration
constant $a be 1// behind a constant
record :R as { // behind a brace
  // before a field
 x: :Number, // behind a comma
    y: :Number
 // the last of a record
}
// before a handler
on Start( // behind a parenthesis
a, // behind an argument
// before an argument
b
// before a parenthesis
) { // behind the brace
      // before a statement
  let c be [ // in a list
      1, // one
  2
      // end of the list
  ]
      if c[1] > a { // in a block
  emit Done() // behind a statement
          // the last of a block
  } // behind a block
}
// last
```

### The formatted source

```ges
// first
import ges.geometry // imported
// before a declaration
constant $a be 1 // behind a constant
record :R as { // behind a brace
    // before a field
    x: :Number, // behind a comma
    y: :Number
    // the last of a record
}
// before a handler
on Start( // behind a parenthesis
    a, // behind an argument
    // before an argument
    b
    // before a parenthesis
) { // behind the brace
    // before a statement
    let c be [ // in a list
        1, // one
        2
        // end of the list
    ]
    if c[1] > a { // in a block
        emit Done() // behind a statement
        // the last of a block
    } // behind a block
}
// last
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: the text of a comment

A comment keeps its text, apart from white space at its end.

### Case description

```yaml
gesBlock: case
id: comment-text
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges", "text": "//no space\n//   three spaces\n////\non Start { //\temit  Old( )   \n}\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "//no space\n//   three spaces\n////\non Start { //\temit  Old( )\n}\n"
```


## Test: comments in a column

Comments that stand in a column stay in a column, moved by as much as the longest code before them changes. An empty line ends a column. Code is never aligned.

### Case description

```yaml
gesBlock: case
id: comments-aligned
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start(a,b) {
  let x be a+b       // one
  let longer be a    // two
  let y be 1         // three

  let z be 1 // alone
  let w be    2
  let v be 3      // alone too
}
```

### The formatted source

```ges
on Start(a, b) {
    let x be a + b     // one
    let longer be a    // two
    let y be 1         // three

    let z be 1 // alone
    let w be 2
    let v be 3 // alone too
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a comment that goes on in its column

A comment below one behind code in the same column belongs to it and moves with it.

### Case description

```yaml
gesBlock: case
id: comments-below
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start(a) {
  let x be a + 1    // the first line
                    // the second line
  // a comment of its own
  let y be x
}
```

### The formatted source

```ges
on Start(a) {
    let x be a + 1    // the first line
                      // the second line
    // a comment of its own
    let y be x
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: the columns of a file

A single comment stays in a column that others of the file use; a comment that misses a column by one or two joins it.

### Case description

```yaml
gesBlock: case
id: comments-columns
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
constant $a be 1        // one
constant $bcd be 2      // two
constant $ef be 3        // three

constant $g be 4        // in the same column

constant $h be 5   // elsewhere
```

### The formatted source

```ges
constant $a be 1        // one
constant $bcd be 2      // two
constant $ef be 3       // three

constant $g be 4        // in the same column

constant $h be 5 // elsewhere
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: the statements of a handler

Loops, sends, matches, transactions and requests use the same rules.

### Case description

```yaml
gesBlock: case
id: statements
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
record :Crate as { size: :Number }
handle @Crate of :Crate with id :Number   integer between 1 and 9
on Start(units,by) {
  for unit in units{
  publish Hit(unit : unit) with #a,  #b
  }
  for index from 1 to 3 { emit after 5s Tick(index: index) }
  random with 5{ emit Done(value : random from 1 to 6) }
  let more be units[:filter unit where unit>1:select unit=>unit*2]
}
```

### The formatted source

```ges
record :Crate as { size: :Number }
handle @Crate of :Crate with id :Number integer between 1 and 9
on Start(units, by) {
    for unit in units {
        publish Hit(unit: unit) with #a, #b
    }
    for index from 1 to 3 { emit after 5s Tick(index: index) }
    random with 5 { emit Done(value: random from 1 to 6) }
    let more be units[:filter unit where unit > 1 :select unit => unit * 2]
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: functions, predicates and exports

Both forms of a body keep their lines.

### Case description

```yaml
gesBlock: case
id: functions
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
export function area( size ) be size.w*size.h
function half( _ x ) { return x/2 }
predicate isBig( _ x ) be x>10
function pick(_ x) {
  let y be x+1
      return y when y>1 otherwise 0
}
```

### The formatted source

```ges
export function area(size) be size.w * size.h
function half(_ x) { return x / 2 }
predicate isBig(_ x) be x > 10
function pick(_ x) {
    let y be x + 1
    return y when y > 1 otherwise 0
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: inline assembly

The words of an instruction keep the space between them, and an instruction keeps its line.

### Case description

```yaml
gesBlock: case
id: assembly
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start {
  asm {
  let left
      LoadInteger   left , 6
  }
}
```

### The formatted source

```ges
on Start {
    asm {
        let left
        LoadInteger left, 6
    }
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a source with errors

A source with syntax errors is not formatted; the formatter reports all of them.

### Case description

```yaml
gesBlock: case
id: syntax-error
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
on Start {
  let be 1
  emit Done(
}
on Other { let x 2 }
```

### Expectation

```yaml
gesBlock: expect
errors: [{"code": "parse.syntax", "line": 2, "column": 7}, {"code": "parse.syntax", "line": 4, "column": 1}, {"code": "parse.syntax", "line": 5, "column": 18}]
```


## Test: a file of comments

Comments without any code keep their lines.

### Case description

```yaml
gesBlock: case
id: last-comment
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "ges"}
```

### Source code under test

```ges
   // one


      // two
```

### The formatted source

```ges
// one

// two
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```
