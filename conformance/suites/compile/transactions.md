---
formatVersion: 1
suiteId: compile.transactions
title: Transaction and internal store diagnostics
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [stores, transactions, validation]
---

# Transaction and internal store diagnostics

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the compile-time rules of [transactions](../../../specs/Language.md#transactions) and
[internal stores](../../../specs/Language.md#internal-stores): `validate.verbOutsideTransaction`,
`validate.forbiddenInTransaction`, `validate.invalidHandleDeclaration`, `validate.invalidVerb`, `validate.invalidTransactionKey` and
`validate.internalHandleOutbound` ([Diagnostics](../../../specs/Diagnostics.md)).

---

## Test: a verb outside a transaction block

Store verbs are written only inside a transaction block.

### Case description

```yaml
gesBlock: case
id: verb-outside-transaction
sources:
  - name: verb-outside-transaction.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  set @Unit(1).hp to 3
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.verbOutsideTransaction
  sourceName: verb-outside-transaction.ges
  line: 5
  column: 3
  endLine: 5
  endColumn: 23
```

---

## Test: a transaction block cannot send messages

Sends belong after the commit, never inside the block.

### Case description

```yaml
gesBlock: case
id: send-in-transaction
sources:
  - name: send-in-transaction.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction {
    set @Unit(1).hp to 3
    emit Done
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInTransaction
  sourceName: send-in-transaction.ges
  line: 7
  column: 5
  endLine: 7
  endColumn: 14
```

---

## Test: transaction blocks cannot be nested

A transaction block inside another is forbidden.

### Case description

```yaml
gesBlock: case
id: nested-transaction
sources:
  - name: nested-transaction.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction {
    transaction { set @Unit(1).hp to 3 }
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInTransaction
  sourceName: nested-transaction.ges
  line: 6
  column: 5
  endLine: 6
  endColumn: 41
```

---

## Test: a handle stores a record type of the program

`handle` names a record the program declares.

### Case description

```yaml
gesBlock: case
id: handle-of-unknown-record
sources:
  - name: handle-of-unknown-record.ges
    program: main
```

### Source code under test

```ges
module main
handle @Unit of :Ghost with id :Number integer between 1 and 99
on Go { emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidHandleDeclaration
  symbol: "Ghost"
  sourceName: handle-of-unknown-record.ges
  line: 2
  column: 1
  endLine: 2
  endColumn: 64
```

---

## Test: an internal store needs bounded fields

Every field of a stored record has a bounded size, so a List field needs a bound.

### Case description

```yaml
gesBlock: case
id: handle-unbounded-field
sources:
  - name: handle-unbounded-field.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { scores: :List(:Number) default [] }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go { emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidHandleDeclaration
  symbol: "scores"
  sourceName: handle-unbounded-field.ges
  line: 3
  column: 1
  endLine: 3
  endColumn: 63
```

---

## Test: an internal store nests records at most eight levels deep

The type hash and the entry bound read nested records eight levels below the stored record, so a ninth level is not
allowed.

### Case description

```yaml
gesBlock: case
id: handle-nested-too-deep
sources:
  - name: handle-nested-too-deep.ges
    program: main
```

### Source code under test

```ges
module main
record :L9 as { value: :Number default 0 }
record :L8 as { next: :L9 }
record :L7 as { next: :L8 }
record :L6 as { next: :L7 }
record :L5 as { next: :L6 }
record :L4 as { next: :L5 }
record :L3 as { next: :L4 }
record :L2 as { next: :L3 }
record :L1 as { next: :L2 }
record :Slot as { next: :L1 }
handle @Slot of :Slot with id :Number integer between 1 and 99
on Go { emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidHandleDeclaration
  symbol: "next"
  sourceName: handle-nested-too-deep.ges
  line: 12
  column: 1
  endLine: 12
  endColumn: 63
```

---

## Test: an internal store needs labeled fields

A store document names every field it writes, so a stored record cannot declare a positional field.

### Case description

```yaml
gesBlock: case
id: handle-positional-field
sources:
  - name: handle-positional-field.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { _ hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go { emit Done }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidHandleDeclaration
  symbol: "hp"
  sourceName: handle-positional-field.ges
  line: 3
  column: 1
  endLine: 3
  endColumn: 63
```

---

## Test: arithmetic verbs change numbers

`add` on a Text field is `validate.invalidVerb`.

### Case description

```yaml
gesBlock: case
id: add-to-text
sources:
  - name: add-to-text.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { add 1 to @Unit(1).name }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidVerb
  symbol: "add"
  sourceName: add-to-text.ges
  line: 5
  column: 17
  endLine: 5
  endColumn: 39
```

---

## Test: set writes one entry, not a store

`set` cannot target a whole store.

### Case description

```yaml
gesBlock: case
id: set-whole-store
sources:
  - name: set-whole-store.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidVerb
  symbol: "set"
  sourceName: set-whole-store.ges
  line: 5
  column: 17
  endLine: 5
  endColumn: 31
```

---

## Test: a computed field is not a verb target

A field the record computes follows from the other fields; `set` on it is `validate.invalidVerb`.

### Case description

```yaml
gesBlock: case
id: set-computed-field
sources:
  - name: set-computed-field.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, double: :Number computed by hp * 2 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).double to 4 }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidVerb
  symbol: "set"
  sourceName: set-computed-field.ges
  line: 5
  column: 17
  endLine: 5
  endColumn: 41
```

---

## Test: a published message cannot carry an internal handle

An internal handle never leaves its host; publish its id instead.

### Case description

```yaml
gesBlock: case
id: publish-internal-handle
sources:
  - name: publish-internal-handle.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  publish Seen(unit: @Unit(1))
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.internalHandleOutbound
  symbol: "@Unit"
  sourceName: publish-internal-handle.ges
  line: 5
  column: 22
  endLine: 5
  endColumn: 30
```

---

## Test: an internal store has no conflict policy

The conflict and overwrite clauses belong to `.gess` handle declarations; an internal store's owner is its own host. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: internal-store-conflicts
sources:
  - name: internal-store-conflicts.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0 }
handle @Unit of :Unit with id :Number integer between 1 and 99 conflicts keep
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
  sourceName: internal-store-conflicts.ges
  line: 3
  column: 64
  endLine: 3
  endColumn: 73
```

---

## Test: an internal store is no lease type

`leases` belongs to `.gess` handle declarations; an internal store is declared `with id` or `keyed by`. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: internal-store-leases
sources:
  - name: internal-store-leases.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0 }
handle @Unit of :Unit with id :Number integer between 1 and 99
handle @Lease of :Unit leases @Unit idle 900s
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: parse
  code: parse.syntax
  sourceName: internal-store-leases.ges
  line: 4
  column: 24
  endLine: 4
  endColumn: 30
```

---

## Test: a transaction key is a Text or an integral Number

A Boolean key is `validate.invalidTransactionKey`.

### Case description

```yaml
gesBlock: case
id: transaction-key-boolean
sources:
  - name: transaction-key-boolean.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction keyed by true { add 1 to @Unit(1).hp }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidTransactionKey
  sourceName: transaction-key-boolean.ges
  line: 5
  column: 24
  endLine: 5
  endColumn: 28
```

---

## Test: a transaction key Text is not empty

An empty Text key is `validate.invalidTransactionKey`.

### Case description

```yaml
gesBlock: case
id: transaction-key-empty-text
sources:
  - name: transaction-key-empty-text.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction keyed by "" { add 1 to @Unit(1).hp }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidTransactionKey
  sourceName: transaction-key-empty-text.ges
  line: 5
  column: 24
  endLine: 5
  endColumn: 26
```

---

## Test: a transaction key Number is integral

A fractional key is `validate.invalidTransactionKey`.

### Case description

```yaml
gesBlock: case
id: transaction-key-fraction
sources:
  - name: transaction-key-fraction.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction keyed by 1.5 { add 1 to @Unit(1).hp }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidTransactionKey
  sourceName: transaction-key-fraction.ges
  line: 5
  column: 24
  endLine: 5
  endColumn: 27
```

---

## Test: a nested verb path compiles to one opcode with its path and indexes

A verb at a place inside a field compiles to one `TransactionPath` with the path's text, `[]` for each index, and the registers of
the indexes in path order; the indexes run before the value. A verb at a field or one of its elements keeps its opcode.

### Case description

```yaml
gesBlock: case
id: nested-path-opcodes
kind: bytecodeSnapshot
sources:
  - name: nested-path-opcodes.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at + 1].card.tags[at] to 'x'
    add 2 to flow.card.points
    remove first from flow.card.tags
    set flow.steps[at] to :Record('Step', [name: 'A'])
  }
}
```

### Expected Game Event Script Assembler

```gesa
// -------------------------------------------------------------------------------
//  Module: main
//  Type: Game Event Script Assembler
//  Format version: 1.0
// -------------------------------------------------------------------------------

.gesb 1
.module "main"
.program-version 0

// -------------------------------------------------------------------------------
.region "Source: nested-path-opcodes.ges"

.segment source "nested-path-opcodes.ges"

module main
on Go(flow as @Flow, at) {
  transaction {
    set flow.steps[at + 1].card.tags[at] to 'x'
    add 2 to flow.card.points
    remove first from flow.card.tags
    set flow.steps[at] to :Record('Step', [name: 'A'])
  }
}

.region-end "Source: nested-path-opcodes.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_flow:				.text "flow"
T_at:				.text "at"
T_Go:				.text "Go"
T_Flow:				.text "Flow"
T__Flow:			.text "@Flow"
T_x:				.text "x"
T_steps___card_tags__:	.text "steps[].card.tags[]"
T_card_points:		.text "card.points"
T_card_tags:		.text "card.tags"
T_Step:				.text "Step"
T_A:				.text "A"
T_name:				.text "name"
T_record:			.text "record"
T_13:				.text "_"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0, 1]
Indexes_1:			.registers []
U16_2:				.u16 [22625, 54597, 38870, 45599]
Indexes_3:			.registers [r3, r1]
Keys_4:				.texts [T_name] // "name"
Args_5:				.registers [r3, r2]
Names_6:			.texts [T_13, T_13] // "_", "_"

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_flow, T_at] entry=Go // "Go(flow, at)"
HandleType_Flow:	.bind HandleType id=none name=T_Flow hash=0xb21f97d6d5455861 // "@Flow"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "nested-path-opcodes.ges" 2 | on Go(flow as @Flow, at) {
Go:					 // handler Go(flow, at)
					RegisterLocals #3
					CastCustom r0(flow), r0(flow), T__Flow // "@Flow"

.source-line "nested-path-opcodes.ges" 3 |   transaction {
					TransactionBegin

.source-line "nested-path-opcodes.ges" 4 |     set flow.steps[at + 1].card.tags[at] to 'x'
					LoadInteger r2, #1
					Add r3, r1(at), r2
					LoadText r2, T_x // "x"
					TransactionPath Set, T_Flow, r0(flow), r2, T_steps___card_tags__, Indexes_3 // "Flow", "steps[].card.tags[]"

.source-line "nested-path-opcodes.ges" 5 |     add 2 to flow.card.points
					LoadInteger r3, #2
					TransactionPath Add, T_Flow, r0(flow), r3, T_card_points, Indexes_1 // "Flow", "card.points"

.source-line "nested-path-opcodes.ges" 6 |     remove first from flow.card.tags
					TransactionPath RemoveFirst, T_Flow, r0(flow), T_card_tags, Indexes_1 // "Flow", "card.tags"

.source-line "nested-path-opcodes.ges" 7 |     set flow.steps[at] to :Record('Step', [name: 'A'])
					LoadText r3, T_Step // "Step"
// compiler-generated
					StageText T_A // "A"

.source-line "nested-path-opcodes.ges" 7 |     set flow.steps[at] to :Record('Step', [name: 'A'])
					CreateMap r2, Keys_4 // "name"
					ConstructData r4, T_record, Args_5, Names_6 // "record", "_", "_"
					TransactionStore T_Flow, r0(flow), r4, #1, r1(at) flags=Element // "Flow"

.source-line "nested-path-opcodes.ges" 3 |   transaction {
					TransactionCommit

.source-line "nested-path-opcodes.ges" 2 | on Go(flow as @Flow, at) {
					ReturnVoid

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: a nested path names a field its record lacks

`:Card` has no field `color`: `validate.invalidVerb`.

### Case description

```yaml
gesBlock: case
id: nested-path-unknown-field
sources:
  - name: nested-path-unknown-field.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { set flow.card.color to 'red' }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-unknown-field.ges, line: 3, column: 17 }
```

---

## Test: a nested path names a computed field

A computed field follows from the other fields of its record, so no verb sets it, at any depth.

### Case description

```yaml
gesBlock: case
id: nested-path-computed-field
sources:
  - name: nested-path-computed-field.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { set flow.card.level to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-computed-field.ges, line: 3, column: 17 }
```

---

## Test: an index follows a field that is no List

`points` is a Number, so it has no elements.

### Case description

```yaml
gesBlock: case
id: nested-path-index-no-list
sources:
  - name: nested-path-index-no-list.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { set flow.card.points[1] to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-index-no-list.ges, line: 3, column: 17 }
```

---

## Test: a path goes on below a List without an index

`steps` is a List of records; a path goes on only below one of its elements.

### Case description

```yaml
gesBlock: case
id: nested-path-list-without-index
sources:
  - name: nested-path-list-without-index.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { set flow.steps.name to 'A' }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-list-without-index.ges, line: 3, column: 17 }
```

---

## Test: a path goes on below a field that holds no record

`bio` is a Text, so no path goes on below it.

### Case description

```yaml
gesBlock: case
id: nested-path-below-scalar
sources:
  - name: nested-path-below-scalar.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { set flow.card.bio.size to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-below-scalar.ges, line: 3, column: 17 }
```

---

## Test: append at a nested place that is no List

`append` needs a bounded List at the end of the path, at any depth.

### Case description

```yaml
gesBlock: case
id: nested-path-append-no-list
sources:
  - name: nested-path-append-no-list.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { append 'x' to flow.card.bio }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-append-no-list.ges, line: 3, column: 17 }
```

---

## Test: append to a nested List of an exact length

A List with an exact length takes no further element.

### Case description

```yaml
gesBlock: case
id: nested-path-append-exact
sources:
  - name: nested-path-append-exact.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { append 1 to flow.card.grid }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-append-exact.ges, line: 3, column: 17 }
```

---

## Test: arithmetic at a nested place that is a Text

`add` needs a number field or element, at any depth.

### Case description

```yaml
gesBlock: case
id: nested-path-arithmetic-text
sources:
  - name: nested-path-arithmetic-text.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { add 1 to flow.card.bio }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-arithmetic-text.ges, line: 3, column: 17 }
```

---

## Test: a nested path starts at a field its view does not show

`:Shown` has no field `steps`, so no path through it starts there.

### Case description

```yaml
gesBlock: case
id: nested-path-not-shown
sources:
  - name: nested-path-not-shown.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow(:Shown)) {
  transaction { set flow.steps[1].name to 'A' }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-not-shown.ges, line: 3, column: 17 }
```

---

## Test: a nested path names one element at a time

A List has no Lists as elements, so a second index follows no List.

### Case description

```yaml
gesBlock: case
id: nested-path-double-index
sources:
  - name: nested-path-double-index.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { set flow.card.tags[1][2] to 'A' }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-double-index.ges, line: 3, column: 17 }
```

---

## Test: a nested path names a value of the host

`.@key` belongs to the host and is no field.

### Case description

```yaml
gesBlock: case
id: nested-path-host-member
sources:
  - name: nested-path-host-member.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { set flow.card.@key to 'A' }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-host-member.ges, line: 3, column: 17 }
```

---

## Test: remove takes no nested place

`remove` removes an entry; `set` to `nothing` removes the value at a place.

### Case description

```yaml
gesBlock: case
id: nested-path-remove
sources:
  - name: nested-path-remove.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(flow as @Flow) {
  transaction { remove flow.card.bio }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-remove.ges, line: 3, column: 17 }
```

---

## Test: a nested path of more than 16 names and indexes

A [change path](../../../specs/HostRuntime.md#change-paths) has at most 16 names and indexes; `n[1].n[1]` and so on to `v` has 17.

### Case description

```yaml
gesBlock: case
id: nested-path-seventeen-parts
sources:
  - name: nested-path-seventeen-parts.ges
    program: main
handles:
  schemas: ["schema :D9 as { v: :Number }\nschema :D8 as { n: :List(:D9) max 1 }\nschema :D7 as { n: :List(:D8) max 1 }\nschema :D6 as { n: :List(:D7) max 1 }\nschema :D5 as { n: :List(:D6) max 1 }\nschema :D4 as { n: :List(:D5) max 1 }\nschema :D3 as { n: :List(:D4) max 1 }\nschema :D2 as { n: :List(:D3) max 1 }\nschema :D1 as { n: :List(:D2) max 1 }\nhandle @Deep of :D1 with id :Number integer between 0 and 9\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(deep as @Deep) {
  transaction { set deep.n[1].n[1].n[1].n[1].n[1].n[1].n[1].n[1].v to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-seventeen-parts.ges, line: 3, column: 17 }
```

---

## Test: a verb on an internal store goes no deeper than a field

The entries of a store this Program declares are built by the constructors of their records, so a verb changes a whole field:
`set` the record instead.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-store
sources:
  - name: nested-path-internal-store.ges
    program: main
handles:
  schemas: ["schema :Card as { bio: :Text max 8 optional, points: :Number integer between 0 and 100 default 5, level: :Number computed by points * 2, tags: :List(:Text max 4) max 3 default [], grid: :List(:Number) exactly 2 default 0 }\nschema :Step as { name: :Text max 8, card: :Card optional }\nschema :Flow as { card: :Card, steps: :List(:Step) max 4 default [], wins: :Number default 0 }\nprojection :Shown of :Flow as { title: card, bio: card.bio, wins }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
record :Pos as { x: :Number default 0 }
record :Unit as { pos: :Pos default :Pos(0) }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction { set @Unit(1).pos.x to 3 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-internal-store.ges, line: 6, column: 17 }
```
