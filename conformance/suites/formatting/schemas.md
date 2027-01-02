---
formatVersion: 1
suiteId: formatting.schemas
title: The layout of schemas
categories: [conformance]
tags: [formatting]
---

# The layout of schemas

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

How the formatter lays schemas out (specs/Layout.md). It changes only white space and line breaks.

---

## Test: the lines of declarations

What a brace holds is one level of two spaces deeper. Fields that stand on one line stay there, with their commas.

### Case description

```yaml
gesBlock: case
id: fields
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
schema   :Size as{width: :Number,height: :Number   optional}
schema :Unit as {
      // what is left
    energy: :Number integer between -5 and 100
  kind: :Tag( #laser,#rocket )   default #laser
   sizes: :List( :Size )max 4
}
```

### The formatted source

```ges
schema :Size as { width: :Number, height: :Number optional }
schema :Unit as {
  // what is left
  energy: :Number integer between -5 and 100
  kind: :Tag(#laser, #rocket) default #laser
  sizes: :List(:Size) max 4
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: unions

One space stands around `|`. An alternative on its own line goes on with the field, one level deeper.

### Case description

```yaml
gesBlock: case
id: unions
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
schema :A as { n: :Number }
schema :Choice as { value: :Number|:Text max 4 |a: :A
  other: :Number
  | :Text max 8
      | :A
}
type :Any as number: :Number|text: :Text max 4
```

### The formatted source

```ges
schema :A as { n: :Number }
schema :Choice as { value: :Number | :Text max 4 | a: :A
  other: :Number
    | :Text max 8
    | :A
}
type :Any as number: :Number | text: :Text max 4
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: failures

A failure keeps its tags and its details.

### Case description

```yaml
gesBlock: case
id: failures
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
schema :Why as {cell::Number}
schema :S as { a: :Number|:Failure( #x,#y )with :Why , b: :Failure  |  :Boolean, c: :List(:Boolean | :Failure(#x)) max 2 }
```

### The formatted source

```ges
schema :Why as { cell: :Number }
schema :S as { a: :Number | :Failure(#x, #y) with :Why, b: :Failure | :Boolean, c: :List(:Boolean | :Failure(#x)) max 2 }
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: computed fields

Operators have one space around them, a sign has none behind it. Only `otherwise` starts a line that goes on with an expression.

### Case description

```yaml
gesBlock: case
id: computed
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
schema :A as {
  a: :Number
  b: :Number computed by a*2- -1
  c: :Number computed by (a+b)/2^2 - a²
  d: :Tag(#x, #y) computed by #x when a>1 and b<2,
  otherwise #y
  e: :Number computed by min of a and b
  f: :Number computed by clamp a between -1 and 1
}
```

### The formatted source

```ges
schema :A as {
  a: :Number
  b: :Number computed by a * 2 - -1
  c: :Number computed by (a + b) / 2 ^ 2 - a²
  d: :Tag(#x, #y) computed by #x when a > 1 and b < 2,
    otherwise #y
  e: :Number computed by min of a and b
  f: :Number computed by clamp a between -1 and 1
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: extension blocks

Functions and their arguments follow the same rules; both arrows keep their spelling.

### Case description

```yaml
gesBlock: case
id: extensions
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
tags :Wind as (#calm,#storm)
extension   :area.deep{function find( _ x: :Number integer,wind: :Wind|:Nothing)->:List( :Point(m) )   optional,predicate near(at: a: :Point(m)|b: :Text,
 by: :Duration   exact optional)


 function clear ()->:Nothing, function scatter(reaches: :List(:Quantity(m) | :Number), margin: :Quantity(m) | :Number, avoiding: :List(:Point(m))) → :List(:Point(m)) optional}
message Ping()
```

### The formatted source

```ges
tags :Wind as (#calm, #storm)
extension :area.deep { function find(_ x: :Number integer, wind: :Wind | :Nothing) -> :List(:Point(m)) optional, predicate near(at: a: :Point(m) | b: :Text,
  by: :Duration exact optional)

  function clear () -> :Nothing, function scatter(reaches: :List(:Quantity(m) | :Number), margin: :Quantity(m) | :Number, avoiding: :List(:Point(m))) → :List(:Point(m)) optional }
message Ping()
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: external types

A unit in parentheses is one word with its type.

### Case description

```yaml
gesBlock: case
id: externals
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
external   :Ring as{constructor(center,radius:  :Quantity(unit) optional),center::Point(unit),constructor ( )
  radius: :Quantity(unit)|:Number}
external :Empty as {  }
```

### The formatted source

```ges
external :Ring as { constructor(center, radius: :Quantity(unit) optional), center: :Point(unit), constructor ()
  radius: :Quantity(unit) | :Number }
external :Empty as {}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: sets of imports

An entry that goes on behind a comma is one level deeper.

### Case description

```yaml
gesBlock: case
id: import-sets
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
module game.scripts

imports Common {
  game.world   // everything
  inbound   DamageEvents  leading( drone ,by )
}
imports DroneScripts {
  Common
  inbound Ping,
  Hit partial from game.world
      :Size, @Unit, :navigation.core, :area from game.maps
  open game.maps
  open outbound Ping
}
```

### The formatted source

```ges
module game.scripts

imports Common {
  game.world // everything
  inbound DamageEvents leading(drone, by)
}
imports DroneScripts {
  Common
  inbound Ping,
    Hit partial from game.world
  :Size, @Unit, :navigation.core, :area from game.maps
  open game.maps
  open outbound Ping
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: open schemas and added fields

Roles and words before a declaration belong to its line.

### Case description

```yaml
gesBlock: case
id: open
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
wire(sea)   model open schema :Boat as { id: :Text max 4 }
extend   schema :Crew with {name: :Text max 8 optional,

  rank: :Tag(#a, #b) optional}
open schema :Crew as { }
```

### The formatted source

```ges
wire(sea) model open schema :Boat as { id: :Text max 4 }
extend schema :Crew with { name: :Text max 8 optional,

  rank: :Tag(#a, #b) optional }
open schema :Crew as {}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: messages, sets and handles

A message keeps its arguments on their lines.

### Case description

```yaml
gesBlock: case
id: messages
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
schema :Unit as { id: :Number integer between 1 and 9, energy: :Number }
handle @Unit of :Unit   with id :Number integer between 1 and 9 versioned   by revision
message Hit( _ damage: :Number,
by: @Unit
)
messages DamageEvents as ( Hit ,Gone )
message Gone()
constant $limit be   10
parameter seats: :Number
projection :Part of :Unit as{ energy }
  where energy>1
```

### The formatted source

```ges
schema :Unit as { id: :Number integer between 1 and 9, energy: :Number }
handle @Unit of :Unit with id :Number integer between 1 and 9 versioned by revision
message Hit(_ damage: :Number,
  by: @Unit
)
messages DamageEvents as (Hit, Gone)
message Gone()
constant $limit be 10
parameter seats: :Number
projection :Part of :Unit as { energy }
  where energy > 1
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a network

Its routes, parties and limits are lines of their own.

### Case description

```yaml
gesBlock: case
id: network
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
tags :Team as (#a, #b)
messages Up as (Ping)
message Ping()
network :Net as {
  party   team: :Team
      party seat: :Number integer between 1 and 2
  trim  text from client
  client   sends Up reliable
}
```

### The formatted source

```ges
tags :Team as (#a, #b)
messages Up as (Ping)
message Ping()
network :Net as {
  party team: :Team
  party seat: :Number integer between 1 and 2
  trim text from client
  client sends Up reliable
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
formatting: {"language": "gess"}
```

### Source code under test

```ges
// first
module game.a // the module
// before a constant
constant $n be 1// one
// before a schema
schema :A as { // behind the brace
      // before a field
  x: :Number, // behind a comma
  y: :Number // behind a field
    | :Text max 4 // behind an alternative
      // the last of a schema
}
tags :T as ( // behind a parenthesis
#a, // behind a tag
   // before a tag
#b
  // before a parenthesis
)
message M( // behind a parenthesis
  // before an argument
  x: :Number // behind an argument
)
// last
```

### The formatted source

```ges
// first
module game.a // the module
// before a constant
constant $n be 1 // one
// before a schema
schema :A as { // behind the brace
  // before a field
  x: :Number, // behind a comma
  y: :Number // behind a field
    | :Text max 4 // behind an alternative
  // the last of a schema
}
tags :T as ( // behind a parenthesis
  #a, // behind a tag
  // before a tag
  #b
  // before a parenthesis
)
message M( // behind a parenthesis
  // before an argument
  x: :Number // behind an argument
)
// last
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: comments in a column

Comments that stand in a column stay in one, and a single comment stands one space behind its code.

### Case description

```yaml
gesBlock: case
id: comments-aligned
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
schema :A as {
    short: :Number        // one
    aLongerName: :Number  // two

    other:   :Number   // three
}
```

### The formatted source

```ges
schema :A as {
  short: :Number        // one
  aLongerName: :Number  // two

  other: :Number // three
}
```

### Expectation

```yaml
gesBlock: expect
formatted: true
```


## Test: a source without declarations

A source of comments and white space keeps its comments.

### Case description

```yaml
gesBlock: case
id: empty
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess", "text": "\n\n  // nothing\n\n\n"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "// nothing\n"
```


## Test: a mark at the start

A byte order mark stays at the start.

### Case description

```yaml
gesBlock: case
id: byte-order-mark
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess", "text": "\uFEFF // first\n\n  module\tengine.damage2 // the module\nconstant $a be 1"}
```

### Expectation

```yaml
gesBlock: expect
formatted: "\uFEFF// first\n\nmodule engine.damage2 // the module\nconstant $a be 1\n"
```


## Test: a source with errors

A source with syntax errors is not formatted; the formatter reports all of them. Errors of its rules are none: the unknown type of the second source does not matter.

### Case description

```yaml
gesBlock: case
id: syntax-error
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
schema :A as { x :Number, y: }
constant a be 1
```

### Expectation

```yaml
gesBlock: expect
errors: [{"code": "schema.syntax", "line": 1, "column": 19}, {"code": "schema.syntax", "line": 1, "column": 30}, {"code": "schema.syntax", "line": 2, "column": 10}]
```


## Test: a source that does not link

Only the syntax decides.

### Case description

```yaml
gesBlock: case
id: unknown-type
kind: formatting
level: atomic
requires:
  optional: [formatting]
formatting: {"language": "gess"}
```

### Source code under test

```ges
schema :A as { x: :Unknown }
```

### Expectation

```yaml
gesBlock: expect
formatted: false
```
