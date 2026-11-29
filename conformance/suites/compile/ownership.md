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
writes an external handle type the compilation marks `readOnly` or `acceptsChanges` is `validate.invalidVerb`, and the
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

## Test: a type that only accepts changes cannot be written by a block

A `set` on `@Target` marked `acceptsChanges` is `validate.invalidVerb` at the verb's path.

### Case description

```yaml
gesBlock: case
id: accepts-changes-mark-rejects-block
sources:
  - name: accepts-changes-mark-rejects-block.ges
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
error:
  phase: validate
  code: validate.invalidVerb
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
