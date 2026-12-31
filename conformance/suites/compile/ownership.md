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

> **Since: 0.7.0**

These cases verify the compile-time half of [ownership](../../../specs/Language.md#ownership): a transaction block that
writes an external handle type the compilation marks `readOnly` is `validate.invalidVerb`, a block that writes a type
marked `acceptsChanges` compiles and sends a change request at run time, a verb through a binding of a projected handle type reaches only the top-level state fields the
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
compile: {messages: off}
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
have is `validate.undeclaredExtension`, also when the compilation offers the library.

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
  code: validate.undeclaredExtension
  symbol: "host.memory()"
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

## Test: a verb reaches a field a projection takes from inside a Record

`:Iconic` takes `icon` along `look.icon`, so `set reactor.icon` writes that place of the state; the Program names the place by
its path in the state.

### Case description

```yaml
gesBlock: case
id: projection-verb-nested-field
compile: {messages: off}
kind: bytecode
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
opcodes:
  contains: ["TransactionPath"]
  excludes: ["TransactionStore"]
warnings: []
```

---

## Test: a verb names an added field by its path

> **Since: Unreleased**

A field an `extend schema` block adds has no position both sides know, so every verb names it, as it names a place inside a field.

### Case description

```yaml
gesBlock: case
id: added-field-verb
compile: {messages: off}
kind: bytecode
sources:
  - name: added-field-verb.ges
    program: main
handles:
  schemas:
    - "open schema :Heat as { name: :Text max 16, tags: :List(:Text max 8) max 4 }\nhandle @Reactor of :Heat with id :Number integer between 0 and 255\n"
    - "extend schema :Heat with { armor: :Number optional, marks: :List(:Number) max 4 optional }\n"
  resolvers: []
```

### Source code under test

```ges
module main
on Change(reactor as @Reactor) {
  transaction {
    set reactor.armor to 1
    add 1 to reactor.armor
    append 2 to reactor.marks
    set reactor.marks[1] to 3
    remove first from reactor.marks
  }
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["TransactionPath"]
  excludes: ["TransactionStore", "TransactionArithmetic", "TransactionVerb"]
warnings: []
```

---

## Test: a declared field keeps its position beside added fields

> **Since: Unreleased**

The position of a declared field counts only declared fields, so the Program runs the same on a host without the block.

### Case description

```yaml
gesBlock: case
id: added-field-declared-verb
compile: {messages: off}
kind: bytecode
sources:
  - name: added-field-declared-verb.ges
    program: main
handles:
  schemas:
    - "open schema :Heat as { name: :Text max 16, tags: :List(:Text max 8) max 4 }\nhandle @Reactor of :Heat with id :Number integer between 0 and 255\n"
    - "extend schema :Heat with { armor: :Number optional, marks: :List(:Number) max 4 optional }\n"
  resolvers: []
```

### Source code under test

```ges
module main
on Change(reactor as @Reactor) {
  transaction {
    set reactor.name to 'a'
    append 'b' to reactor.tags
  }
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["TransactionStore", "TransactionVerb"]
  excludes: ["TransactionPath"]
warnings: []
```

---

## Test: a verb does not reach the rest of a Record a projection takes a field from

`:Iconic` shows only `look.icon`, so the record `look` itself is no place of the view: `validate.invalidVerb`.

### Case description

```yaml
gesBlock: case
id: projection-verb-whole-record
sources:
  - name: projection-verb-whole-record.ges
    program: main
handles:
  schemas: ["schema :Look as { icon: :Text max 8 }\nschema :Heat as { name: :Text max 16, look: :Look }\nprojection :Iconic of :Heat as { name, icon: look.icon }\nhandle @Reactor of :Heat with id :Number integer between 0 and 255\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Paint(reactor as @Reactor(:Iconic)) {
  transaction { set reactor.look.icon to 'fire' }
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidVerb, sourceName: projection-verb-whole-record.ges, line: 3, column: 17 }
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

---

## Test: every namespace below host is reserved

The namespaces below `host` belong to GES as well. The library has no function there, so a call or a test is `validate.undeclaredExtension`; `:hosted` and `:app.host` are ordinary namespaces, which the environment declares.

### Case description

```yaml
gesBlock: case
id: nested-host-functions
sources:
  - name: nested-host-functions.ges
    program: main
```

### Source code under test

```ges
module main
on Probe(value) {
  let first be :host.time.now()
  let second be :host.host.storage()
  let third be :host.now.deep.now 1
  let fourth be value is :host.time.late
  let fifth be [:hosted.now(), :app.host.now(), value is :app.host.late]
  emit Out(first, second, third, fourth, fifth)
}
```

### Expectation

```yaml
gesBlock: expect
errors:
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.time.now()", sourceName: nested-host-functions.ges, line: 3, column: 16 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.host.storage()", sourceName: nested-host-functions.ges, line: 4, column: 17 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.now.deep.now(_)", sourceName: nested-host-functions.ges, line: 5, column: 16 }
  - { phase: validate, code: validate.undeclaredExtension, symbol: "host.time.late(_)", sourceName: nested-host-functions.ges, line: 6, column: 17 }
```
