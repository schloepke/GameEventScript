<!-- Copyright 2026 Stephan Schlöpke -->
<!-- SPDX-License-Identifier: Apache-2.0 -->

# GES documents

> **Since: 0.5.0**

This document owns GES documents: human-editable data files whose values are
written exactly like GES data literals. The standard file extension is `.gesd`.
A document is read into an immutable `GesDocument` whose root is always a Map or
a Record, and a `GesDocument` can be printed back to document text.

Documents reuse [literal recognition](Semantics/Text.md#literal-recognition-from-text)
of `parse` for every value. They add a bracket-free root, line breaks as entry
separators, comments, a schema header and strict error reporting. The `parse`
expression and the public literal parsing API are unchanged. GES never reads or
writes files: hosts pass document text in and receive document text back.

```gesd
:Schema(:DriveUnit)
// Engine and gearbox of a light tracked drone.
id: 'drive.tracked.basic'
kind: #drive
tier: 1
name: 'Basic Track Drive'
cost: [buildCost: 80, weight: 550kg, slotSize: 1]
heatModel: [
  heatCapacity: 100
  passiveCoolingPerSecond: 2   // per second
  shutdownHeat: 90
  criticalHeat: 100
]
maxSpeed: 10m/s
maxForce: 21.4kN
efficiency: 90%
mount: :Vector(x: 0m, y: -0.8m)
```

## Text and trivia

Document text is a sequence of Unicode scalars. One leading U+FEFF byte order
mark is ignored. Lines end at `LF`, `CRLF` or `CR`; each counts as one line
break. Whitespace is ASCII space and tab plus line breaks; other Unicode
whitespace is not trivia.

A comment starts with `//` outside quoted Text and extends to the end of its
line, excluding the line break. A comment may appear wherever whitespace is
allowed: on its own line, after the schema header, after a key, after a value
or inside a container. `//` also ends an unquoted value token, so `90%// note`
is the Percentage `90%` followed by a comment. Comments and layout are trivia;
they are not part of the document value.

## Root and entries

The root is written without brackets as a sequence of entries. Text containing
only trivia, with or without a schema header, is an empty root.

```text
document   = [ header ] { entry }
entry      = key ":" [ value ]
key        = LowerName | quoted Text | handle     ; handle: Since: 0.7.0
```

- Keys follow the Map literal rules of `parse`: a bare
  [`LowerName`](Semantics/Text.md#portable-name-grammars) or a quoted Text
  key with single or double delimiters, doubled to escape. Quoted keys may
  contain any Text, including empty Text.
- The value starts on the same line as its key. An entry whose `:` is followed
  only by trivia up to the end of the line, a comma, a closing bracket or the end
  of the text is a key-only entry with the value `true`, as in Map literals.
- Every value is one complete data literal as recognized by `parse`:
  `nothing`, Booleans, Numbers, Percentages, Quantities including prefixed unit
  spellings, quoted Text, Tags, Lists, Maps, Dice, Bytes, Vector, Point and the
  [explicit data forms](Semantics/Text.md#explicit-data-forms). Explicit forms
  construct their values with the same rules as `parse`, except that a failed
  construction is an error rather than `nothing` (see [Strictness](#strictness)).
- `:Failure(#tag)` and `:Failure(#tag, [key: value])` are the [failure](Language.md#failures) data form (*Since: Unreleased*). A document without a
  schema keeps the failure and prints it in this form; where a schema or a state type directs the reading or printing, a failure stays where the type
  has a [`:Failure` alternative](Schemas.md#failures) and is a plain `nothing` elsewhere.
- Program Record constructors such as `:Hit(5)` are not resolved: documents
  have no Program, so the form is an unknown type. `:Record("Hit", [...])`
  writes Record data directly.
- Entries in the root and inside every container are separated by a comma or a
  line break. Several entries on one line need commas. One comma may follow the
  last entry of the root or of a container, also at the end of a line; an empty
  entry between two commas is invalid.
- A line break directly after an opening `[` or `(`, before a closing `]` or
  `)`, and between entries is trivia. Containers may therefore span lines. A
  value never continues on the next line unless it is inside a container or a
  quoted Text.

These separator rules apply in the root and in Lists, Maps, Dice, Vector/Point
components and explicit constructor arguments, including Message and Handler
forms. Inside a Message form, `with` and its tag list follow the same rules.
Argument labels and Vector/Point component labels stay on the line of their
`:`; a labeled argument's value may follow on a later line because argument
lists have no key-only entries. The type name of a typed form follows its `:`
directly, as in `:Vector(...)` or `:Record(...)`.

### Handles

> **Since: 0.7.0**

Documents also read [handles](Language.md#handles), which `parse` does not: a value or a Map key that starts with
`@` is a handle in its [text form](Language.md#handle-text-form).

The document below follows this schema; `unit` is an `@Unit~` field, so its handle may carry a version or a ref:

```gess
schema :Sighting as {
    target: @Target
    seen: :List(@Target) max 16
    unit: @Unit~ optional
    memory: :Map(@Target → :Contact) max 64
}
```

```gesd
:Schema(:Sighting)
target: @Target:3
seen: [@Target:3, @Target:17]
unit: @Unit:drone.gnabblo~#live
memory: [
  @Target:3: [label: 'Alpha', strength: 42]
]
```

```text
handle     = "@" TypeName ":" id [ "~" ( version | ref ) ] [ "/" part ]
id, part   = integer | bare | quoted Text
ref        = "#" TagName | quoted Text
```

- Reading uses no store. An id or part that is an optional `-` followed by decimal digits without a leading zero
  reads as an integer, otherwise as Text; a Text that looks like an integer is therefore quoted, `@Unit:'7'`. A bare
  id consists of ASCII letters, digits, `.`, `_` and `-`; a bare part also contains `/` and runs to the next
  whitespace, comma, closing bracket or comment. A bare part never starts with `/` and never contains `//`, which
  begins a comment; such a part is quoted, `@Unit:drone.gnabblo/'a//b'`.
- A version of exactly 40 or 64 hexadecimal digits is a hash and reads as its bytes; any other version is a decimal
  revision within Int64. A ref names a version through the owner: `~#live` takes the characters of a tag, any other
  ref is quoted Text, `~'1.0'` or `~'feature/x'`, so `/` always separates the part. The document keeps a ref as
  written, and the host resolves it with `ResolveRef` before the value reaches a script.
- A handle key carries neither a version nor a ref, because Map keys compare by identity only. A Map may mix Text and
  handle keys; a Record root takes only field names.
- Everything else about the handle, whether its type exists, its id fits and a version is required or allowed, is
  checked against a schema; plain reading accepts any well-formed handle. Against a schema, only an `@Name~` field
  takes a version or a ref.

### Type-directed names

> **Since: 0.7.0**

Checked against a [schema](#checking-against-a-schema), a document may write some values by their bare name, where
the field's type says what the name means:

| Field type | Bare | Explicit |
| --- | --- | --- |
| `:Type ...` | `@Generator`, `@Generator(:Display)`, `:Navigation`, `:Quantity(m)`, `:List(:Actor) max 3` | `:Type(@Generator)`, `:Type(:List(:Actor) max 3)` |
| `:HandlerSet` | `GeneratorActions`, a message set of the schema set | `:HandlerSet(SetLevel(level), Stop())` |
| `:Handler ...` | `SetLevel(level)` | `:Handler(SetLevel(level))` |
| `:Text ...` with an [anchor](Schemas.md#dependent-fields) | `fault.text` | `'fault.text'` |
| `:Tag ... name in f`, with [`when`](Schemas.md#conditions-of-a-name) only where it applies | `showAll` | `#showAll` |

```text
name       = typeref | word { "." word } | MessageName "(" [ label { "," label } ] ")"
typeref    = "@" TypeName [ "(" ":" TypeName ")" ] | ":" TypeName [ "(" unit ")" ]
           | ":List" "(" typeref ")" [ ( "max" | "exactly" ) bound ]
label      = LowerName | "_"
```

- A bare name stands where a value stands and ends where a value ends. Reading turns a value that is no literal but a
  bare name into a name; the schema check gives it the value of its explicit form. A message set stands for the
  handler set of its messages in declared order, each with its argument labels, `_` for an unlabeled one.
- Every other place reports the error plain reading reports for it, at the same position: a field whose type takes no
  name, a Map's free data, the arguments of an explicit form, and plain reading itself, so no document changes its
  meaning. `true`, `false`, `nothing` and number tokens keep their literal meaning; a path segment spelled like one is
  quoted.
- A type value, bare or explicit, names what the schema set declares: a schema or projection, a
  [named type](Schemas.md#dependent-fields), a tag set, a handle type, a built-in type, or a List type of any of them.
  A name the set does not declare is `document.unknownName`; a type of the wrong kind for the field's
  bound is `document.fieldType`. A bare message set the set does not declare is `document.unknownName`, a message
  `document.fieldType`. *Since: 0.7.0 — tag sets and List types.*
- A List type, bare or inside `:Type(...)`, may hold spaces or tabs inside its parentheses and before and after `max` or
  `exactly`, never a line break; `bound` is a positive decimal integer below 10^12 without a leading zero, and List
  types nest at most 32 deep. Other text, as `max 0` or `:List(:Text max 8)`, is no type reference: explicit, it is
  `document.invalidLiteral`; bare, it keeps the error plain reading reports. The value is the canonical text that
  [Schemas](Schemas.md#dependent-fields) defines. In a store, `:List(@Generator)` reads as the List form of a
  [reference](#references), so a List type of handle types is written explicitly there, `:Type(:List(@Generator))`,
  and prints so. *Since: 0.7.0 — List types.*
- [Store files](#stores) read their entries and imported state documents this way, since each entry is checked
  against its type's state schema; an entry of an internal type, which has no schema, keeps the plain reading errors.
  In a store, `@Name` without `~` is a [reference](#references), except where only a `:Type` value fits and no handle
  does: there it is that type, as in `source: @Generator`.
- Highlighting judges a document with a schema header, and a store file, as such a document, so its bare names are no
  errors there.

### Type-directed values

> **Since: 0.7.0**

Checked against a schema, a field of a [date and time type](Schemas.md#date-and-time) also reads its value from quoted
ISO text in the type's [form](Semantics/Time.md#reading):

| Field type | Quoted text | Explicit |
| --- | --- | --- |
| `:Date`, `:Time`, `:DateTime`, `:Instant`, `:YearWeek`, `:YearMonth`, `:Duration ...` | `'2026-12-16'`, `'17:00'`, `'P1M'` | `:Date('2026-12-16')`, `:Time('17:00')`, `:Duration('P1M')` |

- Plain reading keeps a quoted text a Text; only the schema check and a model of the schema read it as the value. A text
  that is not in the form is `document.invalidLiteral`, a value outside the field's range or with a part its Duration form
  excludes `document.outOfRange`, and a value of another kind, also the form of another date and time type,
  `document.fieldType`.
- In a union, an alternative takes a text only where it comes first among those that read a text: `:Text | :Date` keeps
  it a Text, `:Date | :Text` reads it as a Date when it is one.
- Printing against a schema writes such a field's value as its quoted [written text](Semantics/Time.md#writing), so the
  printed document reads back to the same value; without a schema, and in free data, the value prints in its explicit
  form. `document format` rewrites no text without `--blocks`.

### Blocks

> **Since: 0.7.0**

Read like bare names, a document may spell a record of a schema with a [block form](Schemas.md#block-forms) as a
*block*: a head word, an optional positional value, labelled values and an optional body between braces.

```gesd
:Schema(:UI_View)
root: column gap: #s, role: #main {
  text title, wrap:
  spacer
  when addBefore {
    icon 'plus'
  }
  [kind: #badge]
}
```

```text
block      = head [ parts ] [ body ]
head       = TagName                               ; not true, false, nothing
parts      = first { "," part }
first      = part | positional
part       = label ":" [ value ]                   ; a key-only label is true, as in Maps
positional = value                                 ; a value or a bare name holding no block, at any depth
label      = LowerName
body       = "{" [ element { sep element } [ "," ] ] "}"
element    = block | value
sep        = "," | line break
```

- Only the reading that reads bare names reads blocks: a document checked against a schema, a store file's entries and
  imported state documents. Plain reading (`GesDocument`, a document without a header in `document check`, `parse`)
  reads none.
- A block stands where a value stands outside explicit forms: a root entry's value, a Map entry's value, a List item and
  a body element. It never stands inside an explicit form, as a positional or labelled value or anywhere inside one, such
  as an item of a List that is a labelled value (all take values and bare names, so a lone word is fine there), as the
  value of a store file's entry, which stays a Map literal, or in a header.
- A value is a block when it starts with a word that is a TagName other than `true`, `false` and `nothing`, contains no
  `.`, is not followed directly by `(`, and is followed either directly by `{` or by spaces or tabs and then `{` or the
  start of a value: a quote, `@`, `:`, `[`, `#`, a digit, a sign, `.`, a letter or `_`. A comment or a line break after
  the word ends it, so a lone word stays a [bare name](#type-directed-names).
- The parts are an optional positional value directly after the head, then labelled values. After a comma the parts
  continue when, after spaces, line breaks and comments, a label and its `:` follow; otherwise the comma belongs to the
  enclosing container. A line break without a comma ends the parts, so `value time spacer` fails at `spacer`, and a
  label repeated within one block is `document.duplicateKey` at the later label.
- A body's `{` stands on the line of the head or of the last part. Its elements are separated like List items: a comma
  or a line break, one trailing comma, and line breaks after `{` and before `}` are trivia. Inside a body, `}` also ends
  an unquoted value token, a bare name and a bare handle or reference.
- After the parts and the body, the enclosing container's separator rules apply.
- Every text that reads as a block failed reading before, since reading rejects any token after a bare name on its
  line, so plain data is never read as a block and no document changes its meaning. Reading only builds the block; the
  [schema check](Schemas.md#block-documents) gives it a record where a schema with a block form is expected, and a
  block anywhere else keeps the error reading reported for its text before blocks were read. Since blocks are checked
  after reading, a reading error later in the text comes first.
- Highlighting judges a document with a schema header, and a store file, as such a document: their blocks are no
  errors there, and the head words read as blocks are categorized as [tags](SyntaxHighlighting.md#ges-documents).
- Printing writes blocks only when the blocks layout option asks for them, and only where a schema directs printing
  ([recommended layout](#recommended-layout)); otherwise a record is written as a Map, also when its text was a block.

## Strictness

A document is valid or invalid as a whole; reading never produces a partial
value and never falls back to Text.

- Text values must be quoted. An unquoted word such as `name: Basic Track Drive`
  is an error.
- Duplicate keys are an error at every level, including the root, Maps, Record
  fields and argument labels of explicit forms. Keys compare by decoded Text
  identity, so `a` and `'a'` are duplicates.
- Number tokens with an unknown unit suffix, invalid Tag names, malformed
  containers, unclosed brackets or quoted Text and trailing input are errors.
- A number token that is recognized but constructs `nothing`, such as `NaN`,
  `Infinity%` or a percentage that overflows binary64 like `1e400%`, is an error
  instead of the value `nothing`; `Infinity` and `-Infinity` remain numbers.
- An explicit form other than `:Nothing(...)` whose arguments are recognized but
  construct `nothing`, such as `:Range(1)`, `:Number("abc")` or
  `:Message(Done(v: 1) with 5)`, and a `:Failure(...)` without a Tag or with other details than a Map or Record, is an error instead of the value `nothing`.

The result is plain immutable data. Maps sort their keys as usual. Reading has no
access to host bindings, extensions, registries or scripts and evaluates no
expressions.

## Schema header

An optional header names the document's schema. It is the first non-trivia item
of the document; comments and blank lines may precede it and a comment may
follow it on the same line. The first entry starts on a later line.

```text
header     = ":Schema" "(" schema { "," label ":" value } ")"
schema     = ":" TypeName | quoted Text
```

- `:Schema(:DriveUnit)` references a record type, written in the source type
  syntax. The type name follows [`TypeName`](Semantics/Text.md#portable-name-grammars)
  and must not be a built-in type name such as `List`, `Map`, `Record` or
  `Number`. The root becomes a Record of that type whose fields are the
  entries; every key must then be a `LowerName` field name.
- `:Schema('DriveUnit.gess')` references a schema file by a non-empty quoted
  Text path. The host interprets the path, typically relative to the document.
  The root is a Map carrying that reference.
- The header follows the separator rules of constructor arguments. No labeled
  arguments are defined yet; any labeled argument is an error, so later versions
  can add labels such as a version without changing the meaning of existing
  documents.
- At most one header is allowed. A header after the first entry or a second
  header is an error.

The schema is a reference only. Reading does not load `.gess` files, look up
record definitions or validate fields; that is the job of a schema check. Hosts inspect `GesDocument.Schema` to
decide how to interpret the document.

### Checking against a schema

> **Since: 0.5.0**

A schema is a declaration in a `.gess` file, written in the one schema language of
[GES schemas](Schemas.md), which also describes the compact binary encoding.
`:Schema(:DriveUnit)` refers to a `schema` of a schema set, `:Schema('DriveUnit.gess')`
to a file and its root schema. Plain reading stays as specified here; the separate
operation [`CheckDocument`](Schemas.md#document-checking) of a schema set reports missing,
unknown and mistyped fields and values out of range with their document positions, without
implicit unit casts. A handle whose type, id or version does not fit its field is `document.fieldType`; a version or
a ref on a handle of an `@Name` field, which takes neither, is `document.unexpectedVersion` (*Since: 0.7.0* —
handles). A document never sets a schema's [computed fields](Schemas.md#computed-fields); one that does fails
with `document.unknownField`.

## Errors

An invalid document fails with a document error (C# `GesDocumentException`,
Swift `GesDocumentError`). It carries a stable `code`, a diagnostic message
that is not part of the contract, and the 1-based `line` and `column` of the
offending position, counted in Unicode scalars from the start of the text,
excluding a leading byte order mark. A line break ends its line; the column of the
first scalar after it is 1. Reading reports exactly one error, and a [validation](#all-errors) all of them. Errors detected
while reading the text, including the input, nesting and item limits, come first,
in reading order. Only a completely read text is then constructed: failed
explicit forms and the Range materialization total are reported in construction
order, which evaluates arguments before their form and siblings left to right.

| Code | Reported when | Position |
| --- | --- | --- |
| `document.invalidKey` | an entry does not start with a key, or a Record root key is not a field name | start of the entry |
| `document.missingColon` | a key is not followed by `:` on its line | first position after the key and any spaces and comments on its line |
| `document.duplicateKey` | a key or label repeats in the same container | start of the repeated key |
| `document.unquotedText` | a value token that starts with an ASCII letter or `_` is not a literal | start of the token |
| `document.unknownUnit` | a number is followed by a suffix that is not a unit spelling | start of the token |
| `document.ambiguousUnit` | a number is followed by exactly one of the ambiguous data spellings `KB`, `Kb`, `kb`, `KB/s`, `Kb/s` or `kb/s`, which mean `kB` or `KiB` (*Since: 0.7.0*) | start of the token |
| `document.invalidLiteral` | any other value or explicit form is not a valid literal, or a number token or explicit form constructs `nothing` | start of the value; the `:` of a form |
| `document.unknownType` | a typed form names an unknown or non-constructible type | the `:` of the form |
| `document.unexpectedToken` | input appears where an entry, separator or closing bracket is expected | that input |
| `document.unclosedBracket` | the text ends inside a container or argument list | the opening `[` or `(` |
| `document.unclosedText` | the text ends inside quoted Text | the opening delimiter |
| `document.invalidSchemaHeader` | the header has no, a non-schema or a labeled argument, or a built-in type name | start of the offending argument |
| `document.misplacedSchemaHeader` | a header follows the first entry or another header | the `:` of that header |
| `document.invalidHandle` | a value or key starting with `@` is not a well-formed handle, or a handle key has a version or ref *Since: 0.7.0.* | the `@` |
| `document.unexpectedModule` | a `module` block appears outside a [store](#stores) file *Since: 0.7.0.* | the word `module` |
| `document.invalidBlock` | the [schema check](Schemas.md#block-documents) finds a positional value or a body in a block whose schema has no `block value` or `block body` field *Since: 0.7.0.* | the positional value; the `{` |
| `document.limitExceeded` | a literal parsing limit is exceeded | see below |

The token of `document.unquotedText`, `document.unknownUnit`, `document.ambiguousUnit` and
`document.invalidLiteral` extends to the next whitespace, comma, bracket,
closing parenthesis or comment. A number token is a number with an unknown unit
when it starts with an optional sign and a decimal digit, or a sign or `.`
followed by a decimal digit, and its longest numeric prefix
`[+-]? (Digits ["." [Digits]] | "." Digits) [("e" | "E") [+-]? Digits]`, where
`Digits` is a decimal digit followed by digits or `_`, is followed by an ASCII
letter, `°` or `/`; it is a number with an ambiguous unit when the rest after
that prefix is exactly one of the ambiguous data spellings. A token that starts with an optional sign and `0x` is never
a number with a unit; an invalid one such as `0x10m` or `0x` is
`document.invalidLiteral`. An explicit form whose arguments are themselves valid but do
not form a valid constructor call, such as a Vector with mixed units, reports
`document.invalidLiteral` at the `:` of the form; an invalid nested argument
reports its own error first.

### All errors

> **Since: Unreleased**

A validation finds every error of a document: `GesDocument.Validate` those of reading it, and `GesSchemaSet.ValidateDocument` also those
against its schema. `document check`, `build` and the [highlighting](SyntaxHighlighting.md#ges-documents) show them, and
[reading a store](#reading-a-store) reports them for each file. Every other operation, such as reading a document at run time, still ends with the first error.
A document has an error in a validation exactly when that operation fails.

Each error has its phase, code, message and range. Errors of reading and of constructing forms have the phase `document`, those against a schema the
phase `schema`, also that of a bare word, which the schema may know as a name. They stand in the order of their places; where two stand at one place, that of reading comes first. An error that the
document has as a whole, such as a header that names no schema of the set, has no place and comes first. The range begins at the position of the error and
ends with the token there. It is empty where none begins.

At most 100 errors of a document, or of a file of a store, are reported. If there are more, one further error `document.moreErrors` follows, in the phase `document`, at the
place of the first that was left out. Its message tells how many were.

#### Reading on after an error

A part that cannot be read gives one error, and reading goes on behind it:

| Broken part | Reading goes on |
| --- | --- |
| a value or an explicit form | at the end of its entry: the next comma or line break outside the brackets and quotes opened in it, or the bracket that closes its container |
| a key, or its missing `:` | on the next line of the same container |
| a bracket that is never closed, or one too many | behind the text whose brackets do not match; nothing in it is judged, because nobody knows where it belongs |
| a quoted text that is never closed | on the next line |
| the schema or store header | on the next line; nothing is checked against a schema, and a reference is no error |
| a limit | not at all |

A bracket too many may be meant for an earlier line, so the text that nobody judges begins at the nearest line before it that is indented like the
line of the bracket, when that line opens something. It ends with the bracket, or, when a value follows right behind it, at the end of that line
or before the bracket that closes the container.

In text whose brackets do not match only the first error is reported. When that one is an error of a value, which is wrong wherever it belongs, the
first bracket without a partner is reported too: one never closed at its place as `document.unclosedBracket`, one too many as `document.unexpectedToken`.

A text over several lines is valid. Only where a document has an error already, a text counts as not closed on its first line when what follows its
closing quote cannot follow a value, or when its line has an odd number of quotes. So one missing quote is one error at its own place, and not several behind it.

#### Checking beside errors

Every part that was read is checked against the schema, each alone: a field, a List element, a Map entry, the entry of a store. An explicit form with an error inside
constructs nothing, and only its arguments are judged.

A [union](Schemas.md#document-checking) first looks at the form of a value: its kind, its type name, the word of a tag and the head word of a [block](#blocks).

- If one alternative takes the form, the value is checked like a field of that type, and every error in it is reported, at any depth.
- If none takes it, the value has one error, that of the document check.
- If several take it, they are tried in their order. The first that fits is taken. If none fits, the value has one error, that of the alternative that
  came furthest.
- If an alternative fits only as far as the value could be read, which is so for every record of which a part could not, it is taken when it is the only one left. Otherwise the value has no further error.

#### Errors that follow from others

An error that another one may have caused is not reported, because it would vanish with the repair of the first:

- A value with an error is present and fits everything. So is a field that lacks its value because of an error.
- A container in which something could not be read misses no field and has enough elements. A root List in it may declare any name.
- What depends on such a value is not judged: a field whose type, condition or names come from another one, a default taken from another field, an anchor below it.
- A field that commas connect with an unreadable part before it may belong to a block in that part, so it is not reported as unknown. In the body of a block, a labelled part that cannot be read directly behind another is silent too.
- A collection in brackets of which no entry could be read whole may be a List or a Map, so it fits everything.
- Two parts of one constructed value have one place. Equal errors of them are reported once.
- A reference, a root or a pin is not reported as unknown where its store has a file or an import that could not be read, or an entry whose id is not known.

A validation may therefore leave out the error with which reading ends, when that one follows from another error in the list.

```gesd
:Schema(:Loadout)
units: [
  [name: 'Scout', count: 13],
  [name: 'Tank' count: 2],
  [name: 'Drone', count: 0]
]
facing: #up
```

With the schema of [Document checking](Schemas.md#document-checking) this document has four errors: `document.outOfRange` at `13`,
`document.unexpectedToken` at the second `count`, `document.outOfRange` at `0` and `document.fieldType` at `#up`.

### Limits

Documents use the fixed [literal parsing limits](HostRuntime.md#literal-parsing-limits)
of the public literal parsing API: at most 1,048,576 input scalars, 64 nested
containers, 65,536 entries and items in total and a total of 10,000 Range items
materialized into Lists. Root entries count as items; the root itself does not
consume a nesting level. *Since: 0.7.0 — blocks:* a [block](#blocks) with parts or a body counts like its Map and List spelling: the
block one nesting level and its head one item, the positional value and each labelled value one item, the body one
further nesting level and one item, and each element one item; a lone word counts as one item, like any value. Exceeding a limit fails with `document.limitExceeded`,
which additionally exposes the stable limit name and its value. The position is
line 1, column 1 for the input length, the container or item that exceeds the
bound for nesting and items, and the `:` of the List form whose materialization
exceeds the Range total. No additional limits apply.

*Since: Unreleased —* the input scalars and items are defaults that a reader of [store files](#stores) can change with
`GesDocumentLimits`, a host for the [documents it loads and prints](HostRuntime.md#store-document-limits); the error then carries the limit that applied.
Nesting and the Range total stay fixed.

*Since: Unreleased —* the CLIs read store files, the files they import and [state documents](#state-documents) with the limits a
host has for its stores by default, `GesDocumentLimits.Stores`, so `document check`, `store export` and the build steps that run
them read what such a host loads. To `document check` a document is a state document when its header is `:Schema(:Name)` and
`Name` is the state of a handle type that the schemas of `--schema` or a Program of `--program` declare, whether or not the check
reads a store of that type. Every other document keeps the limits above, so a document the check accepts is one `GesDocument`
reads. The console's `:show` and the check of `document format`, which judge no document for an application, take every document up to the
limits of stores. The [layout](Layout.md) itself has no limit of length.

> **Since: Unreleased** — the kind of a text that is too long

A text of any length is a [store file](#stores) exactly when it begins with a `:Store` header, after an optional byte order
mark, white space and comments. So a document that is too long is reported as such where a store file could stand as well, a state
document read alone or through an entry import included. A store file that is too long keeps the types its header names.

## The document value

A `GesDocument` holds its root value and an optional schema reference.

- The root is a Map or a Record. A document with a record type schema has a
  Record root of that type; a document with a file schema or without a schema
  has a Map root.
- The schema reference has a kind, record type or file, and a name: the type
  name or the path.
- Hosts build a document from a Map or Record value. A Record's type name
  becomes the record type schema and must be a valid, non-built-in `TypeName`;
  its field keys must be `LowerName` field names, as when reading.
  A Map has no schema unless a file schema is attached; a record type schema
  cannot be attached to a Map, and a Record cannot carry a different schema.
  Every other root kind is rejected, and so is any value inside the root whose
  literal text does not read back: External values, Dice rolls below 1 and
  nested Records whose type name does not follow `TypeName`.
- Two documents are equal when their root values and schema references are
  equal. Comments and layout are never part of a document.

## Printing

Printing writes document text for a document. The output is normative only
through the round trip below; its layout is a recommendation.

### Round trip

Reading the printed text of a document with any conforming implementation
produces an equal document: the same schema reference and a bit-identical root
value. Every scalar keeps its kind, Int64 or Binary64 storage, exact bits after
zero and integral-storage canonicalization, unit and Percentage kind, and every
nested value keeps its kind and structure. The guarantee holds when one
implementation prints and another reads, for every document whose printed text
stays within the [limits](#limits). Documents contain no value that cannot be
printed.

Printed text must satisfy these rules so that every implementation can read it:

- A document with a schema reference starts with its header, `:Schema(:TypeName)`
  or `:Schema("path")`; a document without one prints no header.
- Each root entry starts on its own line. Lines end with `LF`; non-empty output
  ends with exactly one line break. An empty document without a header prints
  empty text.
- Keys that are `LowerName` are written bare; other keys are written as quoted
  Text. Text values are quoted with doubled delimiters. Text containing line
  breaks is written with its line breaks inside the quotes.
- A handle is written in its text form; a ref is written as read. *Since: 0.7.0.*
- A Quantity may be written with a prefixed unit spelling only if reading that
  spelling yields exactly the same value; otherwise it uses the base symbol.

### Recommended layout

> Informative. Implementations may differ in these details, including their
> numeric spelling and the switch to exponent notation.

The layout of a text that somebody wrote is that of [Layout](Layout.md). This section is about printing a value, and about
`ges document format --blocks`, which prints a document anew and therefore refuses one with comments (`format.comment`).

- Print the header, then one root entry per line as `key: value`, in Map order.
  `ges document format --blocks` keeps the entry order
  of the text in every Map instead, and a record written as a block or lone word keeps the order of its parts: the
  head word's field, the positional value's, the labels', the body's; entries the text does not write, such as schema
  defaults, follow in Map order. *Since: 0.7.0.*
- Print a List, Map or the field Map of a `:Record(...)` form inline, such as
  `[a: 1, b: 2]`, when the complete line, including indentation and key, fits the
  line width and the container contains no Text with a line break. Otherwise use
  block form: the opening bracket ends the line, each entry follows on its own
  line one indentation level deeper without commas, and the closing bracket
  stands on its own line at the parent's indentation. Empty containers and all
  other values are always printed inline.
- Write values with the canonical text of `as :Text`, Text quoted with double
  delimiters, except for scalar Quantities, including those inside Lists, Maps,
  Records and Message arguments. With prefixed units enabled, choose among the
  base symbol and the decimal prefixes accepted for that unit, `km`/`mm`, `ms`,
  `t`, `kN`, `kJ`/`MJ`, `mW`/`kW`/`MW`, `kV`, `kHz`, `cm²`/`km²`,
  `mW/m²`/`kW/m²`, `mW/K`/`kW/K`/`MW/K`, `kJ/K`/`MJ/K`, `kPa`/`MPa`,
  `kJ/kg`/`MJ/kg`, `kJ/(kg·K)`, `kN·m` and `mΩ`/`kΩ`/`MΩ`, the spelling whose magnitude lies in [1, 1000), or otherwise
  the one closest to that interval on a logarithmic scale. `cm` and `hPa` are read but
  never chosen, because `mm` and the base symbol or `kPa` cover their magnitudes. Prefixes keep the
  unit symbol rather than its ASCII spelling. `Wh`, `kWh`, `Ah`, `mAh` and `/s` are never
  chosen. Zero, infinities, units without prefixes such as `m/s`, `m³`, `dB` or
  `°/s`, and Vector, Point, Range and Series components use the base symbol.
- Print a store document ([printing stores](HostRuntime.md#printing-stores)) with its
  header, then the entries of a single type at the root, or each type with entries as
  a section `@Type {` … `}` whose entries are indented one level, each entry as
  `key: [fields]` with the key in the text of its handle without type and version.
  A type with a state schema writes its entries by the schema-directed rule below. *Since: 0.7.0.*
- Print a document checked against the schema its header names by the schema-directed rule. *Since: 0.7.0.*
- The schema-directed rule writes a value by its [bare name](#type-directed-names) where its field reads one and the
  name reads back as that value: a type, a handler, a Text or Tag with an anchor, and a handler set that a message set
  of the schema set declares in the same order, the first such set in code-point order of the names. A name under
  [`when`](Schemas.md#conditions-of-a-name) always keeps its explicit form, `#body` or `'body'`, which reads back whether
  or not the clause applies. *Since: 0.7.0
  —* A word that an alternative before the one reading the name could read first keeps its explicit form, such as
  `'spacer'`: a schema with a [block form](Schemas.md#block-forms) whose head words contain it, which would read it as a
  lone word, or a [dependent type](Schemas.md#dependent-fields), whose types the document selects. A nested record
  whose field holds exactly that one schema is written as a Map of its fields, whose values follow the same rule,
  unless an alternative before the schema, such as `:Map` or `:Flags`, would accept that Map; every other value,
  such a record included, keeps its explicit form. *Since: 0.7.0 —* A Box, Poly or Disc of the geometry library is written
  as a document writes it, the Map `[lower: ..., upper: ...]` of its corners, the List of its points and the Map
  `[center: ..., radius: ...]`, each Point in the unit of the value.
- *Since: 0.7.0 —* blocks. With the blocks option, the schema-directed rule writes a record of a schema with a
  [block form](Schemas.md#block-forms) as a [block](#blocks) wherever reading that block back gives the same record:
  where the [block document](Schemas.md#block-documents) rule chooses the record's schema for the head word, and, for a
  record that holds only its head word, written as a lone word, where no alternative before the record's schema could
  read the word as another bare name (a Text or Tag with an anchor, a declared message set of that name, a dependent
  type). Elsewhere, and for a record a store entry holds as its value, the record is a Map as before.
  - A block is the head word, then a space and the positional value when the `block value` field is present, then the
    other present fields except the word and the body as `label: value` parts separated by `, `, in the order of the
    text when formatting text and in declared field order when printing a value, then ` {` and the body when the
    `block body` field is present: each element on its own line one level deeper, without commas, and `}` on its own
    line at the block's indentation; an empty body is `{}`.
  - Positional and labelled values follow the schema-directed rule but hold no blocks with parts or a body at any depth:
    a record there, also as an item or entry value of a List or Map there, is a Map or a lone word.
  - A List or Map that holds a block with parts or a body is written in block form, one entry per line without commas,
    so no comma follows a block's parts and no later entry is read as a label.
  - Reading printed blocks gives the same records, so blocks printed from a record spelling and printed again from those
    blocks differ only in layout.
- Printing options: indentation (default 2 spaces, at most 100), maximum line
  width (default 100 Unicode scalars), prefixed units (default on) and blocks (default off). Disabling
  prefixed units prints every Quantity with its base symbol. Printing without a schema ignores blocks.

The same formatter is available for a single value. Its block form separates
entries with commas as well as line breaks, so the result reads back with `parse`
within the literal parsing limits; it is not a document unless the value is
printed as a document. A value that contains [handles](#handles) reads back only as a document.

## Stores

> **Since: 0.7.0**

A store is a set of documents that together describe many objects of one
[handle type](Schemas.md#handles), each under a stable id: the units, hulls or
weapons of a game. One set of files may hold the stores of several types. Every entry is the state of one object, written like a state
document and checked against the type's state schema. Entries refer to each other
by short references instead of complete handles. A store spans files through
imports and is read as a whole; GES never reads files itself, the host passes the
text of each requested file.

```gesd
:Store(@Unit)
import 'drones/heavy.gesd'

scout: [name: 'Scout', hull: @hull.light, escort: nothing]

module drone {
  gnabblo: [name: 'Gnabblo', hull: @hull.light, escort: @scout]
  brakk: import 'drones/brakk.gesd'
}

module hull {
  light: [name: 'Light Hull', armor: 20]
}
```

### The store model

A store is one read API, whatever its entries come from: [files](#reading-a-store), versioned
[sources through handles](#reading-from-handles), or the cache of a [network receiver](Network.md#stores). Every store
offers the same reads:

- the entry of an id, with its handle, state and origin;
- all entries in id order, and the entries of one module in the same order;
- the index of a [projection](Schemas.md#projections) of its type: every entry's handle in id order with the
  projection's version;
- use as the [resolver](#stores-as-resolvers) of its type.

Every entry has exactly one version, the one its handle carries: the content hash of its state for a
type `versioned by hash(#ges)`; an entry of a type with another version form carries none. A host holds at most one store per
handle type, the one it registers as that type's resolver.

A store has one owner, which is the only party that answers index and resolve requests for its entries; every other
holder of the same type's entries only reads. The owner is the host that reads the store's files or registers its
source, or across a network the side whose route [`owns`](Network.md#declaration) the type. A receiver's cache of
another side's entries is a store of the same type that the receiver reads but does not own.

Scripts do not see stores: they receive handles and read states through the resolver, as for any other handle type.

### Store files

```text
store      = header { item | section }
header     = ":Store" "(" type { "," type } ")"
type       = "@" TypeName
section    = type "{" { item } "}"
item       = import | module | entry
import     = "import" quoted Text
module     = "module" name "{" { entry } "}"
entry      = key ":" ( value | "import" quoted Text )
key        = segment [ "/" part ]
segment    = bare | quoted Text
part       = bare-part | quoted Text
name       = word { "." word }
word       = 1*( ASCII letter | digit | "_" | "-" )
```

- A store file starts with its header, which names the handle types of its entries,
  each once; comments and blank lines may precede it. Each type is a handle type with
  a state. A store file contains no other header.
- A section `@Type { ... }` holds the items of one type of the header; another type is
  `store.sectionType` at the section's `@`. Sections do not nest: an `@` that starts an
  item inside a section is `document.unexpectedToken`. The same type may have several
  sections; their items add up. A line break directly after a section's `{` and before
  its `}` is trivia, and its items follow the separator rules.
- In a file of one type, the root is that type's body: entries, modules and imports may
  stand at the root, and sections of the type may follow as well. In a file of several
  types, only sections and imports stand at the root; a root entry is
  `document.unexpectedToken` and a root module `document.unexpectedModule`.
- Items follow the separator rules of root entries: a comma or a line break separates
  them. A `module` block is one item; a line break directly after its `{` and before its
  `}` is trivia, and its entries follow the same separator rules.
- `import` and `module` start an item only when no `:` follows the word; `import: 5`
  and `module: 5` are ordinary entries.
- A key is the id of the entry in the [text form of a handle](#handles), without type
  and version: a bare segment of ASCII letters, digits, `.`, `_` and `-`, or a quoted
  Text, and for a type with a part `/` and the part, `alpha/3` or `'b c'/north`. A
  module name is one or more words of ASCII letters, digits, `_` and `-` joined by `.`.
- Modules group the entries of a type whose id is Text and which has no root. A module
  entry of another type is `store.unexpectedModule` at the module name, once per block.
  Module blocks do not nest. The same module may appear in several blocks and files;
  its entries add up.
- An entry's value is a Map literal of the state's fields, read with the rules of
  documents and with [references](#references); another value is
  `document.unexpectedToken` at its start. Instead of a value, `import 'path'`
  takes the entry's state from a state document: a document whose header is
  `:Schema(:StateName)` of the store's state, which may also contain references.
- An `import 'path'` in the body of a type (a section, or the root of a file of one
  type) adds that type's part of a further store file, whose header must name the type.
  Its root entries become root entries of the type and its modules join the modules of
  that name. An `import` at the root of a file of several types adds a further store
  file whose header names only types of the importing header; it adds the part of every
  type that is read. Imports stand only at the root or directly in a section, never
  inside a module.

A document read as a plain document rejects a `:Store` header with
`document.invalidSchemaHeader` and a `module` block with `document.unexpectedModule`;
references are `document.invalidHandle` there, and in a document checked against its schema alone. Only a store read
and a [state document read against stores](#state-documents) resolve them.

### Ids

The key of an entry is read against the id form of its type, and a key that does not fit
is `store.invalidId` at the key:

- A type whose id is `:Text max n` and which has no root: the id is the module name, a `.` and
  the key, or only the key for an entry at the root. `module drone { gnabblo: ... }`
  declares the id `drone.gnabblo`. An id whose UTF-8 length exceeds the id's `max` does
  not fit.
- A type whose id is a Number takes an integer key, an optional `-` and decimal digits
  without a leading zero, within the id's range: `7`, `-3`. A quoted key, a fraction,
  an exponent, a leading zero or `+` does not fit.
- A type with an [id of several values](Schemas.md#ids-of-several-values) takes a quoted key, its canonical text:
  `'["Partner","urgent"]': { ... }`. Another spelling does not fit, and the message names the right one. Like a Number id it
  is the whole id, so a `module` block is `store.unexpectedModule`. *Since: 0.7.0.*
- A type with a root takes its root's id form, and a part in that type's part form
  exactly when the type declares one: `alpha/3` for `attached to @Tag with part
  :Number`, `alpha` for `attached to @Tag`. The root must be an entry of the root type's
  store when that store is read in the same read or passed as a dependency; otherwise
  `store.unknownReference` at the key. A host loading its own stores accepts a part whose
  root is missing ([Loading stores](HostRuntime.md#loading-stores)).

Apart from the first form, the id of an entry is its handle in text form without type and
version: `-3`, `'b c'/north`. Ids are unique across all files and roots of a store; a
repeated id is `store.duplicateId` at the later entry, which names the first one. Stores
of different types may use the same ids.

Store modules are names in a data file. They are unrelated to the
[module declaration](Language.md) of a script source and follow their own name rule.

### References

```text
reference  = "@" name [ "~" ]
pinned     = handle-without-version "~"
```

- A reference names an entry of the handle type that its place in the state schema
  declares: a field `escort: @Unit` in an `@Enemy` entry looks `@scout` up in the store
  of `@Unit`, as does a List element, a handle Map value or a handle Map key of that type.
  Where the schema declares no handle type, the reference names an entry of the referring
  entry's own type; a union of several handle types is `store.ambiguousReference`, and
  such places need the complete handle.
- In the own type, a reference with more than one segment, `@hull.light`, is the
  complete id. A reference with one segment, `@scout`, names an entry of the referring
  entry's module or a root entry; if both exist it is `store.ambiguousReference`, if
  neither exists `store.unknownReference`. In another type a reference is always the
  complete id, `@hull.light` or `@-3`; that type's store must be read in the same read or
  passed as a dependency, otherwise the reference is `store.unknownReference`. An id with
  a part or a quoted id needs the complete handle.
- A complete handle, `@Unit:hull.light`, names the entry with that id as well. A handle of
  another type names an entry of that type's store when that type is read in the same
  read or the host passed its store as a dependency; otherwise an unpinned handle of
  another type is not checked. An unpinned complete handle may name a missing entry, as a
  handle whose entry a transaction removed does, so that every printed state reads back;
  its id must still fit the type. A reference and a pinned handle must name an entry.
- `@` followed by a `TypeName`, `:` and directly the start of an id is a handle; every
  other `@` followed by a name is a reference. A reference may be a Map key; then it
  carries no `~`. Where the schema declares a `:Type` and no handle type, `@name` without `~` is no reference but the
  [type it names](#type-directed-names).
- A reference reads as the handle of the named entry, `@Unit:hull.light`, without a
  version. With a trailing `~`, a reference or a complete handle of an entry is pinned:
  it carries the content hash of the named entry as its version. Pinning needs a type
  `versioned by hash(#ges)`, otherwise it is `store.invalidPin`, and the named
  entry's store: the own one, one read in the same read or a dependency. A type is never
  read implicitly. Pinned references, across all types of a read, must not form a cycle,
  which is `store.dependencyCycle`; unpinned references may, because the game resolves
  them.
- The resulting handle is checked against its field like every other handle: an `@Name~`
  field needs a pinned reference.

An unknown reference carries a suggestion: the first id in id order whose last segment
equals the reference's last segment; otherwise the id with the smallest edit distance,
at most 3, to the written id, the first in id order among equals. A one-segment
reference compares with the ids of both the own module and the root. Without such an id
there is no suggestion.

Only the first 100 unknown references of one read search for a suggestion, in the order in which the read reports its
[errors](#reading-a-store), not the order in which it finds them. Later ones are reported with their code and position but
without a suggestion, so that many wrong references to a large store take time in proportion to the documents. One read is
one call that reads or loads stores, or a state document alone, whatever number of roots, imports and types it covers. A
reference counts whether or not its search finds an id; errors that search nothing do not count: other codes, a reference
to a type without a known store and an entry whose root is missing.
*Since: Unreleased — limit of 100.*

### State documents

> **Since: 0.7.0**

A state document of a handle type may also be read alone, outside a store, against stores already read
(`GesStore.ReadState`, Swift `GesStore.readState`): a loadout that names the units of a store, for instance. Its
header must be `:Schema(:StateName)` of the type's state; a document without one, or a store file, is
`store.importKind`, another schema `store.importType`, both without a position. It is read like the state of a root
entry of the type, with these differences:

- It has no id and joins no store. Every reference names the complete id in the store of its type, the type its place
  declares or else the document's own type: `@chassis.rover.basic` and `@scout` alike. The store of the own type is
  one of the given stores like any other; a reference or a pinned handle of a type without a given store is
  `store.unknownReference`.
- Pins carry the content hash of the named entry; the given stores are complete, so pins cannot form a cycle.
- Its errors are reported together as for a store read, positioned in the document, without root or path.
- What it names in [Lists of other entries](Schemas.md#names-in-another-entry) is compared with the given stores, and the
  entries its [restricted handles](Schemas.md#restricted-handles) name are tested there.

The result is the state, its references read as handles of the named entries. `document check` reads a document whose
header names the state of a type it reads as a store this way.

### Import paths

An import path is a non-empty quoted Text of segments separated by `/`. It is relative
to the directory of the importing file; a leading `/` makes it relative to the root.
Empty segments and `.` are ignored and `..` steps up one directory. A path that steps
above the root is `store.importOutsideRoot`. The host interprets the resulting
root-relative path; a file it does not have is `store.importMissing`.

A file that imports a file on its own import chain is `store.importCycle`. A file
reached a second time on another path contributes nothing further, so every file
contributes each of its types once. A root or section import must name a store file
and an entry import a state document of the entry type's state; another kind of file
is `store.importKind`. A store file without the importing section's type, a root
import that names a type the importing header does not, and a state of another type
are `store.importType`.

### Reading a store

A host reads the stores of one or more distinct handle types in one read, from one or
more named roots, each with the path of its root file, and optionally the stores of
other types they depend on. The root file of each root is a store file whose header
names at least one of the read types, otherwise `store.importType` at its header. Roots
are read in the given order and every file in import order: its own items first, an
import's file at the import.

Only the read types are read: the whole of every reached file is still read, so its
reading errors do not depend on the read types, but the sections of other types are
dropped and their imports are never requested from the host. A root import is requested,
since it may hold a read type; a file whose header names none of the read types adds
nothing. Once every root file was read, a read type that no root file's header names is
`store.typeNotInHeader` at the header of the first root file. A read type in a header
without any entry is an empty store.

The result holds one store per read type, in the given order. A store holds its type and every entry, sorted by id in [scalar order](Semantics/Determinism.md#text-order). An entry has
its id, its handle, its state and its origin. The handle carries the id, and for a type
`versioned by hash(#ges)` the content hash of the state. The state is a Record of
the state type with the schema's defaults applied, exactly as a resolver's state. The
origin names the root, the root-relative path of the file and the line and column of
the entry's key. The entries of one module are those whose id starts with the module
name and `.`, in the same order.

Reading reports every error instead of the first one. Each error has a code, a message
that is not part of the contract, the root, path, line and column of its position, the
field path of a schema error, optionally a second position, which `document check`, `store export` and `build` print on
a line of its own as `path(line,column): note: The entry is declared here.` unless the message names it, and, for an unknown
reference among the first 100, the [suggested id](#references). Errors are ordered by file in reading order and by position
within a file. Reading proceeds in three steps, each also beside errors of the others, which hide [what follows from them](#errors-that-follow-from-others)
(*Since: Unreleased*; before, a file reported one reading error, an entry one schema error, and a reading error ended the read behind the first step):

1. Every file is read, with the codes and positions of [documents](#errors) and [all its errors](#all-errors); import errors are reported at the import's path.
2. Ids are checked, per type, and in the same pass references are resolved and every entry
   is checked against the state schema. The
   entry check skips an entry whose key the id check rejects: an invalid id, a module of a
   type without modules, or an id that repeats an earlier one. So a repeated id and an
   unknown reference or schema error of another entry are reported together. *Since:
   0.7.0 — one pass.*
3. The names that entries give to [Lists of other entries](Schemas.md#names-in-another-entry) are compared with the
   checked states of those entries, defaults included, and the entry each [restricted handle](Schemas.md#restricted-handles)
   names is tested by the rule of its projection (`document.invalidEntry`), whatever file or order they come from; entries
   may name each other in a circle. Nothing is compared with an entry that has an error itself, or with one that is missing or whose type has no known
   store. *Since: 0.7.0.*

Errors of all types of a read share this order and fail the whole read.

| Code | Reported when | Position |
| --- | --- | --- |
| `store.importMissing` | the host has no file for a root or an import | the import's path; no line and column for a root file |
| `store.importOutsideRoot` | an import path steps above the root | the import's path |
| `store.importCycle` | an import names a file on its own import chain | the import's path |
| `store.importKind` | a root file or root import is no store file, or an entry import or a state document read alone no state document of a type schema | the import's path; the start of a root file; none for a state document |
| `store.importType` | such a file names another handle or state type | the import's path; the header of a root file; none for a state document |
| `store.sectionType` | a section names a type its file's header does not name | the section's `@` |
| `store.typeNotInHeader` | a read type is named by no root file's header | the header of the first root file |
| `store.unexpectedModule` | a module holds entries of a type with a root or without a Text id | the module name |
| `store.invalidId` | a key does not fit the type's id form | the entry's key |
| `store.duplicateId` | an id repeats | the later key; the second position is the first key |
| `store.unknownReference` | a reference, a pinned handle or a handle whose id does not fit names no entry of a known store, a reference's type has no known store, or an entry's root names no entry | the `@`; the key of an entry whose root is missing |
| `store.ambiguousReference` | a one-segment reference names both a module and a root entry, or its place declares several handle types | the `@` |
| `store.invalidPin` | a pinned reference to a type without content hashes or without a known store | the `@` |
| `store.dependencyCycle` | pinned references form a cycle | the `@` of the reference that closes it, first in reading order |

At most 100 errors of each file are reported, and [one more](#all-errors) for the rest. *Since: Unreleased.*

Each file stays within the document [limits](#limits) on its own, or within those the reader is given, which hold for a state
document it imports as well. A store has no
further limits; the host decides which files it passes.

An [internal type](Language.md#internal-stores) has no state schema; a host reads it
against the record constructor of a loaded Program that declares it, as
[loading stores](HostRuntime.md#loading-stores) and `document check --program` do, and a
read without that Program refuses it as an argument error. Its id takes the declared
key form and must lie in the declared range, otherwise `store.invalidId`. The
constructor builds the state as a write does: a field equal to its default may be
omitted, a written field the constructor does not take, a computed field included, is
`document.unknownField`, and a field rule that turns a written value into `nothing` is
`document.outOfRange` at the field. The constructor judges an entry as a whole, so an entry has at most one such error, and none beside a
reading error in it.

### Reading from handles

> **Since: 0.7.0**

A store may also be read from versioned sources, such as a repository at a commit. Each
root is then a *root handle* with the path of its root file: a handle of a type without a
root, such as `@Repository:content~#main` of `handle @Repository with id :Text max 64
versioned by hash(#sha1)`. Its id is a logical name of the source, which only the host
interprets; GES reads neither the id nor the files. The root handle's type needs no state.
Every file of that root, the root file included, is requested from the host's *source* by
the root handle and the file's root-relative path:

- the source answers the file's text, or *missing*, which is `store.importMissing` at the
  import's path, and for the root file without line and column;
- a path longer than 256 UTF-8 bytes is `store.importMissing` without asking the source;
- an error the source throws ends the read unchanged.

An answer may carry the version of the root it comes from. A root without a version is
asked as given, a ref included, until an answer passes a version; afterwards it is asked
with that version, so every file of a root comes from one version. A later answer with
another version fails the read with `runtime.handleVersionMismatch`, an answer whose
version is no integer or 20 or 32 bytes with `runtime.handleResolveFailed`. A source
answers an unknown ref as *missing*. A root's name, which origins and errors name, is the
[text form](Language.md#handle-text-form) of the root handle as given, and two roots with
equal text forms are not allowed. The store's *sources* are the root handles with the
version they were read at, in the given order; a store read from named roots has none.

### Stores as resolvers

A store is a [handle resolver](HostRuntime.md#handles) of its type: a host that
registers it lets scripts read the states of its entries. It answers a handle of a
known id with the entry's state and, for a type `versioned by hash(#ges)`, its content hash, and
every other handle as *missing*. A handle that carries another version is checked by
the host as for every resolver and fails with `runtime.handleVersionMismatch`.

### Creating and printing stores

> **Since: 0.7.0**

A store can also be *created* from its entries without files, as a native source or a database holds them: a handle type
with a state that is not [internal](Language.md#internal-stores), and for each entry a handle of that type and its state,
a Record of the state type, in any order. Each handle must have the type's form: a part exactly when the type has one,
and an id and part that a store file could [declare](#ids) — a Text of at most the declared UTF-8 bytes or an integer in
the declared range; it carries no projection and no ref, and its version is not kept. Two handles with the same identity
are not allowed. Each state is checked and completed as a [resolver's](HostRuntime.md#handles) answer that a block
commits: it must fit the state schema, gets its defaults and keeps no computed field. Every violation is an argument
error. The created store holds the entries as a read would: sorted by id, the id that a read of the handle's key gives,
the handle without version or, for a type `versioned by hash(#ges)`, with the content hash of its state, and an origin
without root, path or position. Pinned references inside states are not checked against other stores.

Stores of distinct types, read or created, print as one store document without a host, exactly as a host that owned the
same entries would [print](HostRuntime.md#printing-stores) them: the header names the types in the given order, a single
type writes its entries at the root and several types one section each, a type without entries none; entries follow in
key order, without the fields equal to their defaults, nested records as Maps by the [schema-directed
rule](#recommended-layout), with the given [layout options](#recommended-layout). No store prints as an empty Text.
[Reading](#reading-a-store) the printed document gives the same entries; a network cache does not print.

### Store exports

> **Since: 0.7.0**

A store export carries the entries of read stores to a party that reads them without the store files and without
schemas, such as a browser client. The CLI command `ges store export` writes it from one
[read](#reading-a-store) of store files against their schemas; an [internal type](Language.md#internal-stores) never
leaves its host and has no export. The export is one JSON document:

```json
{"stores":[{"entries":[{"contentHash":"…","handle":{"id":{"type":"Text","value":"hull.light"},"name":"Hull","type":"Handle","version":{"base64":"…","type":"Bytes"}},"state":{"entries":[{"key":"armor","value":{"type":"Number","unit":"","value":"20"}},{"key":"name","value":{"type":"Text","value":"Light Hull"}}],"name":"Hull","type":"Record"}}],"type":"Hull"}],"version":1}
```

- The root object holds exactly `stores` and `version`, which is the JSON integer `1`.
- `stores` holds one object per read type with `type`, the handle type's name without `@`, `entries` and, exactly for
  a type with a root, `root`, the root type's name, which a handle of the type does not carry. The stores are ordered by
  type name in code-point order, each type at most once.
- `entries` holds one object per entry of the store, in the store's id order, with exactly:
  - `handle`: the entry's handle as a `Handle` value object of [value JSON](MessageFormat.md#value-objects), with the
    version the store model gives it: the content hash for a type `versioned by hash(#ges)`, none otherwise;
  - `state`: the entry's state as a value object, the Record of the state type with the schema's defaults applied, as the
    store holds it, with only its stored fields: a reader that holds the [generation layout](Schemas.md#generation-layout)
    or the [model layout](Schemas.md#model-layout) of the state types derives [computed fields](Schemas.md#computed-fields) from it as decoding does (TypeScript
    `GesStaticStore.read(json, layout)`); *Since: 0.7.0 — derived computed fields.*
  - `contentHash`: the [content hash](Schemas.md#content-hash) of the state, for every type, as 64 lowercase hexadecimal
    digits.
- Writers write compact JSON as [product JSON](MessageFormat.md#envelope-and-canonical-writing) does: no whitespace,
  object properties in code-point order and the same escapes. The CLI follows the document with one line feed, so equal
  reads give equal bytes in every port.

Each `handle` and `state` is one value object under the value JSON [limits](MessageFormat.md#limits-and-failures) on its
own, which a state read within the document limits can exceed (`message.resourceLimit`, reported with the entry's handle); the document as a whole keeps only the JSON nesting limit of 256 and has no length or value limit, which the
reader's embedding chooses by what it passes. A
reader accepts JSON whitespace and any property order and rejects what product JSON rejects with its codes:
`message.invalidJson` for invalid JSON or a repeated property, `message.unsupportedVersion` for another `version`, and
`message.invalidValue` for a missing or unknown property, a value object that does not read, a handle of another type than its
store or with a part in a store without `root`, a repeated type or handle identity, or a content hash that is no 64 hexadecimal digits. A reader checks neither the
states against a schema nor the content hashes against the states.

A store read from an export has no owner: it offers the reads of the [store model](#the-store-model) from the export's
data, its entries never change, and its listeners never hear an event. A request for entries answers at once from that
data; a subscription is held without effect, since nothing changes. A change request or compensation fails with
`store.readOnly`, since there is no owner to apply it.
