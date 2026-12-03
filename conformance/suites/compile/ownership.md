---
formatVersion: 1
suiteId: compile.ownership
title: Access marks and the host namespace
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [handles, transactions, ownership, diagnostics]
---

# Access marks and the host namespace

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the compile-time half of [ownership](../../../specs/Language.md#ownership): a transaction block that
writes an external handle type the compilation marks `readOnly` is `validate.invalidVerb`, a block that writes a type
marked `acceptsChanges` compiles and sends a change request at run time, a watch of a type marked `acceptsChanges` is
`validate.invalidWatch`, a verb through a binding of a projected handle type reaches only the top-level state fields the
projection shows and never the whole entry, and the
`host` namespace has only the functions of the standard host library. The
marks come from the `access` field of the `handles` block
([Markdown format](../../../specs/Conformance/MarkdownFormat.md#handle-setup)); a writable or unmarked type compiles and
the host decides at the commit.

---

## Test: a read-only type cannot be written

A `set` on `@Target` marked `readOnly` is `validate.invalidVerb` at the verb's path.

### Case description

```yaml
gesBlock: case
id: read-only-mark-rejects-block
sources:
  - name: read-only-mark-rejects-block.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: readOnly }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  transaction { set target.strength to 7 }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidVerb
```

---

## Test: a type that only accepts changes is written by a block

A `set` on `@Target` marked `acceptsChanges` compiles: another host owns the type, and the commit sends the block as a
[change request](../../../specs/Language.md#ownership).

### Case description

```yaml
gesBlock: case
id: accepts-changes-mark-compiles-block
kind: bytecode
sources:
  - name: accepts-changes-mark-compiles-block.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: acceptsChanges }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  transaction { set target.strength to 7 }
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["TransactionBegin", "TransactionStore", "TransactionCommit"]
warnings: []
```

---

## Test: the host namespace has only the library's functions

`host` belongs to GES: a function the [standard host library](../../../specs/Language.md#standard-host-library) does not
have is `validate.missingCallable`, also when the compilation offers the library.

### Case description

```yaml
gesBlock: case
id: unknown-host-function
sources:
  - name: unknown-host-function.ges
    program: main
```

### Source code under test

```ges
module main
on Probe { emit Out(free: :host.memory()) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.missingCallable
  symbol: host.memory
```

---

## Test: a watch of an entry the host cannot own is rejected

A deferred send that watches an entry of `@Target`, marked `acceptsChanges` and therefore served by a cache, could never
fire, so it is `validate.invalidWatch` at the operand ([deferred sends](../../../specs/Language.md#deferred-sends)).

### Case description

```yaml
gesBlock: case
id: accepts-changes-entry-watch-rejects
sources:
  - name: accepts-changes-entry-watch-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: acceptsChanges }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  emit on change of target Changed()
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidWatch, sourceName: accepts-changes-entry-watch-rejects.ges, line: 3, column: 21 }
```

---

## Test: a watch of a store the host cannot own is rejected

The store form `@Target` of a type marked `acceptsChanges` is `validate.invalidWatch` too.

### Case description

```yaml
gesBlock: case
id: accepts-changes-store-watch-rejects
sources:
  - name: accepts-changes-store-watch-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: acceptsChanges }
```

### Source code under test

```ges
module main
on Seen {
  emit on creation of @Target Created()
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidWatch, sourceName: accepts-changes-store-watch-rejects.ges, line: 3, column: 23 }
```

---

## Test: a verb through a projection changes only the projection's fields

`limit` is a field of `:Heat` that `:Hot` does not take, so a verb through a binding of `@Reactor(:Hot)` cannot reach
it: `validate.invalidVerb`.

### Case description

```yaml
gesBlock: case
id: projection-verb-outside-fields
sources:
  - name: projection-verb-outside-fields.ges
    program: main
handles:
  schemas: ["schema :Heat as { name: :Text max 16, temperature: :Number integer between 0 and 1000, limit: :Number integer between 0 and 1000 }\nprojection :Hot of :Heat as { title: name, temperature } where temperature > limit\nhandle @Reactor of :Heat with id :Number integer between 0 and 255\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Cool(reactor as @Reactor(:Hot)) {
  transaction { set reactor.limit to 900 }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: projection-verb-outside-fields.ges, line: 3, column: 17 }
```

---

## Test: a verb does not reach a field a projection takes from inside a Record

`:Iconic` takes `icon` along `look.icon`; a verb changes top-level fields only, so `set reactor.icon` is
`validate.invalidVerb`.

### Case description

```yaml
gesBlock: case
id: projection-verb-nested-field
sources:
  - name: projection-verb-nested-field.ges
    program: main
handles:
  schemas: ["schema :Look as { icon: :Text max 8 }\nschema :Heat as { name: :Text max 16, look: :Look }\nprojection :Iconic of :Heat as { name, icon: look.icon }\nhandle @Reactor of :Heat with id :Number integer between 0 and 255\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Paint(reactor as @Reactor(:Iconic)) {
  transaction { set reactor.icon to 'fire' }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: projection-verb-nested-field.ges, line: 3, column: 17 }
```

---

## Test: a binding read through a projection does not set its whole entry

A projection sees only part of the entry, so `set reactor to …` through `@Reactor(:Hot)` is `validate.invalidVerb`;
`remove reactor` through it compiles.

### Case description

```yaml
gesBlock: case
id: projection-verb-whole-entry
sources:
  - name: projection-verb-whole-entry.ges
    program: main
handles:
  schemas: ["schema :Heat as { name: :Text max 16, temperature: :Number integer between 0 and 1000, limit: :Number integer between 0 and 1000 }\nprojection :Hot of :Heat as { title: name, temperature } where temperature > limit\nhandle @Reactor of :Heat with id :Number integer between 0 and 255\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Reset(reactor as @Reactor(:Hot)) {
  transaction { set reactor to :Record('Heat', [name: 'New', temperature: 0, limit: 0]) }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: projection-verb-whole-entry.ges, line: 3, column: 17 }
```
