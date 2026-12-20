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
