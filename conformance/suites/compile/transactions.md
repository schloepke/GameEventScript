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

> **Since: 0.7.0**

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

## Test: remove first without from names a binding

`first` is an ordinary name when `from` does not follow on the same line, so an undeclared one is reported at its place.

### Case description

```yaml
gesBlock: case
id: remove-first-without-from
sources:
  - name: remove-first-without-from.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 0, name: :Text default "" }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction {
    remove first
    set @Unit(1).hp to 3
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.unresolvedVariable
  sourceName: remove-first-without-from.ges
  line: 6
  column: 12
  endLine: 6
  endColumn: 17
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

The conflict and overwrite clauses belong to `.gess` handle declarations; an internal store's owner is its own host. *Since: 0.7.0.*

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

`leases` belongs to `.gess` handle declarations; an internal store is declared `with id` or `keyed by`. *Since: 0.7.0.*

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

## Test: a nested verb path on an internal store passes its records through their constructors

The store learns the default records of the path and the bound of its List once, then the verb is one `TransactionPath`. The value
is cast to the type of its place, with the uncast one behind the indexes. Behind the verbs the elements of `trail` pass the
constructor of `:Pos` before the entry passes that of `:Unit`.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-store
kind: bytecodeSnapshot
sources:
  - name: nested-path-internal-store.ges
    program: main
```

### Source code under test

```ges
module main
record :Pos as { x: :Number clamped between 0 and 9 default 0 }
record :Unit as { pos: :Pos, trail: :List(:Pos) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go(at) {
  transaction {
    set @Unit(1).trail[at].x to 3
    append :Pos(x: 1) to @Unit(1).trail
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
.region "Source: nested-path-internal-store.ges"

.segment source "nested-path-internal-store.ges"

module main
record :Pos as { x: :Number clamped between 0 and 9 default 0 }
record :Unit as { pos: :Pos, trail: :List(:Pos) max 2 default [] }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go(at) {
  transaction {
    set @Unit(1).trail[at].x to 3
    append :Pos(x: 1) to @Unit(1).trail
  }
}

.region-end "Source: nested-path-internal-store.ges"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Text"

.segment text

T_at:				.text "at"
T_Go:				.text "Go"
T_x:				.text "x"
T_Pos:				.text "Pos"
T_pos:				.text "pos"
T_trail:			.text "trail"
T_Unit:				.text "Unit"
T_trail___x:		.text "trail[].x"
T_main:				.text "main"

.region-end "Text"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Lists"

.segment lists

U16_0:				.u16 [0]
U16_1:				.u16 []
Keys_2:				.texts [T_x] // "x"
Keys_3:				.texts [T_pos, T_trail] // "pos", "trail"
U16_4:				.u16 [58184, 26798, 14633, 62575, 6, 0, 65535, 1, 0, 0, 0, 99, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 44, 0, 0, 0]
Records_5:			.registers [r1]
Indexes_6:			.registers [r0, r1]

.region-end "Lists"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Bindings"

.segment bind

Handler_Go:			.bind MessageHandler id=0 name=T_Go args=[T_at] entry=Go // "Go(at)"
Record_Pos:			.bind Record id=0 name=T_Pos args=[T_x] entry=record_Pos // "Pos(x)"
Record_Unit:		.bind Record id=1 name=T_Unit args=[T_pos, T_trail] entry=record_Unit // "Unit(pos, trail)"
StoreType_Unit:		.bind StoreType id=none name=T_Unit hash=0xf46f392968aee348 state=T_Unit id=integer(1..99) entryBytes=44 // "@Unit"

.region-end "Bindings"
// -------------------------------------------------------------------------------

// -------------------------------------------------------------------------------
.region "Code"

.segment code

.source-line "nested-path-internal-store.ges" 5 | on Go(at) {
Go:					 // handler Go(at)
					RegisterLocals #6

.source-line "nested-path-internal-store.ges" 6 |   transaction {
					TransactionBegin

.source-line "nested-path-internal-store.ges" 7 |     set @Unit(1).trail[at].x to 3
					TransactionPath Defaults, T_Unit, T_trail___x, Go_11 // "Unit", "trail[].x"
					TransactionDefaults T_Unit, Go_8 // "Unit"
					StageNothing
					StageNothing
					CreateRecord r1, Record_Unit // "Unit(pos, trail)"
					TransactionVerb SetDefaults, T_Unit, r1 // "Unit"
Go_8:				StageNothing
					CreateRecord r1, Record_Pos // "Pos(x)"
					TransactionPath SetDefaults, T_Unit, T_trail___x, Records_5, #0 // "Unit", "trail[].x"
Go_11:				LoadInteger r1, #1
					MakeHandle r2, T_Unit, r1 // "Unit"
					LoadInteger r1, #3
					CastNumeric r3, r1
					TransactionPath Set, T_Unit, r2, r3, T_trail___x, Indexes_6 flags=CheckedCast // "Unit", "trail[].x"

.source-line "nested-path-internal-store.ges" 8 |     append :Pos(x: 1) to @Unit(1).trail
					TransactionDefaults T_Unit, Go_21 // "Unit"
					StageNothing
					StageNothing
					CreateRecord r2, Record_Unit // "Unit(pos, trail)"
					TransactionVerb SetDefaults, T_Unit, r2 // "Unit"
Go_21:				LoadInteger r2, #1
					MakeHandle r1, T_Unit, r2 // "Unit"
					StageInteger #1
					CreateRecord r2, Record_Pos // "Pos(x)"
					CastCustom r3, r2, T_Pos // "Pos"
					TransactionVerb Append, T_Unit, r1, r3, #1, #2 // "Unit"

.source-line "nested-path-internal-store.ges" 6 |   transaction {
Go_27:				TransactionNext r1, T_Unit, Go_51 // "Unit"
					MemberAccess r2, T_pos, r1 // "pos"
					MemberAccess r3, T_trail, r1 // "trail"
					IteratorCreateOrJump r1, r3, Go_46
					ListBuilderCreate r4
Go_32:				IteratorNext r5, r1, Go_44
					JumpIfNothing r5, Go_42
					MemberAccess r6, T_x, r5 // "x"
					StageRegister r6
					CreateRecord r5, Record_Pos // "Pos(x)"
					JumpIfNothing r6, Go_42
					MemberAccess r6, T_x, r5 // "x"
					JumpIfNothing r6, Go_41
					Jump Go_42
Go_41:				TransactionVerb Reject, FieldRule
Go_42:				ListBuilderAdd r4, r5
					Jump Go_32
Go_44:				IteratorClose r1
					ListBuilderFinish r3, r4
Go_46:				StageRegister r2
					StageRegister r3
					CreateRecord r2, Record_Unit // "Unit(pos, trail)"
					TransactionReplace T_Unit, r2 // "Unit"
					Jump Go_27
Go_51:				TransactionCommit

.source-line "nested-path-internal-store.ges" 5 | on Go(at) {
					ReturnVoid

.source-line "nested-path-internal-store.ges" 2 | record :Pos as { x: :Number clamped between 0 and 9 default 0 }
record_Pos:			 // record Pos(x)
					RegisterLocals #2
					JumpIfNothing r0(x), record_Pos_56
					Jump record_Pos_57
record_Pos_56:		LoadInteger r0(x), #0
record_Pos_57:		CastNumeric r0(x), r0(x)
					LoadInteger r1, #0
					LoadInteger r2, #9
					Clamp r0(x), r0(x), r1, r2
					CastNumeric r0(x), r0(x)
					StageRegister r0(x)
					CreateMap r1, Keys_2 // "x"
					CreateRecordValue r2, r1, T_Pos // "Pos"
					ReturnValue r2

.source-line "nested-path-internal-store.ges" 3 | record :Unit as { pos: :Pos, trail: :List(:Pos) max 2 default [] }
record_Unit:		 // record Unit(pos, trail)
					RegisterLocals #4
					CastCustom r0(pos), r0(pos), T_Pos // "Pos"
					JumpIfNothing r1(trail), record_Unit_70
					Jump record_Unit_71
record_Unit_70:		CreateList r1(trail)
record_Unit_71:		ListBuilderCreate r2
					LoadInteger r3, #0
					LoadInteger r4, #2
					Cast r1(trail), r1(trail), List flags=KeepFailure
					JumpIfNothing r1(trail), record_Unit_90
					Count r3, r1(trail)
					Greater r5, r3, r4
					JumpIfTrue r5, record_Unit_90
					IteratorCreateOrJump r3, r1(trail), record_Unit_90
record_Unit_80:		IteratorNext r4, r3, record_Unit_87
					CastCustom r4, r4, T_Pos // "Pos"
					JumpIfNothing r4, record_Unit_85
					ListBuilderAdd r2, r4
					Jump record_Unit_80
record_Unit_85:		IteratorClose r3
					Jump record_Unit_90
record_Unit_87:		IteratorClose r3
					ListBuilderFinish r1(trail), r2
					Jump record_Unit_91
record_Unit_90:		LoadNothing r1(trail)
record_Unit_91:		StageRegister r0(pos)
					StageRegister r1(trail)
					CreateMap r2, Keys_3 // "pos", "trail"
					CreateRecordValue r3, r2, T_Unit // "Unit"
					ReturnValue r3

.region-end "Code"
// -------------------------------------------------------------------------------

```

---

## Test: a nested path on an internal store names a field of the record

`:Card` has no field `color`.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-unknown
sources:
  - name: nested-path-internal-unknown.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [] }
record :Step as { card: :Card }
record :Flow as { card: :Card, steps: :List(:Step) max 3 default [], any: :Number default 0 }
handle @Flow of :Flow with id :Number integer between 0 and 9
on Go {
  transaction { set @Flow(1).card.color to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-internal-unknown.ges, line: 7, column: 17 }
```

---

## Test: a nested path on an internal store names a computed field

The record computes `level`, at any depth.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-computed
sources:
  - name: nested-path-internal-computed.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [] }
record :Step as { card: :Card }
record :Flow as { card: :Card, steps: :List(:Step) max 3 default [], any: :Number default 0 }
handle @Flow of :Flow with id :Number integer between 0 and 9
on Go {
  transaction { set @Flow(1).steps[1].card.level to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-internal-computed.ges, line: 7, column: 17 }
```

---

## Test: a nested path on an internal store goes on below a List

A List of records needs the index of an element.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-list
sources:
  - name: nested-path-internal-list.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [] }
record :Step as { card: :Card }
record :Flow as { card: :Card, steps: :List(:Step) max 3 default [], any: :Number default 0 }
handle @Flow of :Flow with id :Number integer between 0 and 9
on Go {
  transaction { set @Flow(1).steps.card.points to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-internal-list.ges, line: 7, column: 17 }
```

---

## Test: a nested path on an internal store goes on below a number

`any` holds no record.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-no-record
sources:
  - name: nested-path-internal-no-record.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [] }
record :Step as { card: :Card }
record :Flow as { card: :Card, steps: :List(:Step) max 3 default [], any: :Number default 0 }
handle @Flow of :Flow with id :Number integer between 0 and 9
on Go {
  transaction { set @Flow(1).any.points to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-internal-no-record.ges, line: 7, column: 17 }
```

---

## Test: remove takes no nested place of an internal store

`remove` removes an entry; `set` to `nothing` gives a field its default.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-remove
sources:
  - name: nested-path-internal-remove.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [] }
record :Step as { card: :Card }
record :Flow as { card: :Card, steps: :List(:Step) max 3 default [], any: :Number default 0 }
handle @Flow of :Flow with id :Number integer between 0 and 9
on Go {
  transaction { remove @Flow(1).card.points }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-internal-remove.ges, line: 7, column: 17 }
```

---

## Test: a nested path on an internal store takes the verbs of its place

`add` changes numbers, and `tags` holds Texts.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-arithmetic
sources:
  - name: nested-path-internal-arithmetic.ges
    program: main
```

### Source code under test

```ges
module main
record :Card as { points: :Number default 5, level: :Number computed by points * 2, tags: :List(:Text) max 2 default [] }
record :Step as { card: :Card }
record :Flow as { card: :Card, steps: :List(:Step) max 3 default [], any: :Number default 0 }
handle @Flow of :Flow with id :Number integer between 0 and 9
on Go {
  transaction { add 1 to @Flow(1).card.tags }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-internal-arithmetic.ges, line: 7, column: 17 }
```

---

## Test: a nested path on an internal store stops at a schema type

The field holds a schema type of an external handle type, for which a script has no constructor: `set` the field to a whole value.

### Case description

```yaml
gesBlock: case
id: nested-path-internal-schema-type
sources:
  - name: nested-path-internal-schema-type.ges
    program: main
handles:
  schemas: ["schema :Card as { points: :Number integer between 0 and 100 default 5 }\nschema :Flow as { card: :Card }\nhandle @Flow of :Flow with id :Number integer between 0 and 999\n"]
  resolvers: []
```

### Source code under test

```ges
module main
record :Note as { card: :Card }
handle @Note of :Note with id :Number integer between 0 and 9
on Go(flow as @Flow) {
  transaction { set @Note(1).card to flow.card }
  transaction { set @Note(1).card.points to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: nested-path-internal-schema-type.ges, line: 6, column: 17 }
```

---

## Test: a failure is no start of a verb path

A verb path starts at a handle. A `:Failure(...)` has a type of its own, so a path that starts at one is refused like one that starts at any other value.

### Case description

```yaml
gesBlock: case
id: verb-path-failure
kind: compileError
sources:
  - name: verb-path-failure.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  transaction { set :Failure(#other) to 1 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: verb-path-failure.ges, line: 3, column: 17 }
```
