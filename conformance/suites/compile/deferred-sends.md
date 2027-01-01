---
formatVersion: 1
suiteId: compile.deferred-sends
title: Deferred send diagnostics
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [stores, transactions, deferred-sends, validation]
---

# Deferred send diagnostics

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: 0.7.0**

These cases verify the compile-time rules of [deferred sends](../../../specs/Language.md#deferred-sends):
`validate.invalidWatch`, `validate.boundEntryArgument`, `validate.invalidProjection` ([Diagnostics](../../../specs/Diagnostics.md)) and the forms
the grammar refuses.

---

## Test: a watched operand whose static type is neither a handle nor a store

A watched operand whose static type is neither a handle nor a store.

### Case description

```yaml
gesBlock: case
id: watch-static-wrong-type
sources:
  - name: watch-static-wrong-type.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  emit on change of 5 Changed()
}
on Changed {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidWatch, sourceName: watch-static-wrong-type.ges, line: 5, column: 21 }
```

---

## Test: the `as` binding is the whole value of an argument, never part of an expression

The `as` binding is the whole value of an argument, never part of an expression.

### Case description

```yaml
gesBlock: case
id: bound-entry-in-expression
sources:
  - name: bound-entry-in-expression.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  emit on creation of @Unit as unit named 'u' Spawned(hp: unit.hp)
}
on Spawned(hp) {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.boundEntryArgument, sourceName: bound-entry-in-expression.ges, line: 5, column: 32 }
```

---

## Test: the `as` binding fills exactly one argument

The `as` binding fills exactly one argument.

### Case description

```yaml
gesBlock: case
id: bound-entry-used-twice
sources:
  - name: bound-entry-used-twice.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  emit on creation of @Unit as unit Spawned(a: unit, b: unit)
}
on Spawned(a, b) {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.boundEntryArgument, sourceName: bound-entry-used-twice.ges, line: 5, column: 32 }
```

---

## Test: `every` requires `named`

`every` requires `named`.

### Case description

```yaml
gesBlock: case
id: every-watch-without-name
sources:
  - name: every-watch-without-name.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  emit on every change of @Unit(1) Changed()
}
on Changed {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.syntax, sourceName: every-watch-without-name.ges, line: 5, column: 36 }
```

---

## Test: a transaction outcome happens once and cannot repeat

A transaction outcome happens once and cannot repeat.

### Case description

```yaml
gesBlock: case
id: every-watch-on-outcome
sources:
  - name: every-watch-on-outcome.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  let t be transaction { set @Unit(1).hp to 1 }
  emit on every success of t named 'd' Done()
}
on Done {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: parse, code: parse.syntax, sourceName: every-watch-on-outcome.ges, line: 6, column: 17 }
```

---

## Test: a store watch through an unknown projection

A watched store through a name that is no projection of the type's state schema is `validate.invalidProjection`.

### Case description

```yaml
gesBlock: case
id: watch-store-unknown-projection
sources:
  - name: watch-store-unknown-projection.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Strong of :Contact as { label } where strength > 50\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go {
  emit on every creation of @Target(:Missing) as created named 'seen' Seen(target: created)
}
on Seen(target as @Target) {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidProjection, sourceName: watch-store-unknown-projection.ges, line: 3, column: 29 }
```

---

## Test: a store watch through a projection of an internal type

An internal type has no projections, so a watched `@Unit(:Strong)` is `validate.invalidProjection`.

### Case description

```yaml
gesBlock: case
id: watch-store-internal-projection
sources:
  - name: watch-store-internal-projection.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  emit on every creation of @Unit(:Strong) as created named 'seen' Seen(unit: created)
}
on Seen(unit as @Unit) {}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidProjection, sourceName: watch-store-internal-projection.ges, line: 5, column: 29 }
```

---

## Test: a choice of handles is observed

The type of a guarded choice or a `default` is not known before it runs, so `on change of` takes both; only a static type that is no handle is refused.

### Case description

```yaml
gesBlock: case
id: watch-choice
kind: scriptApi
level: scenario
sources:
  - name: watch-choice.ges
    program: main
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go(first) {
  let chosen be emit on change of (@Unit(1) when first, otherwise @Unit(2)) Changed()
  let fallback be emit on change of (nothing default @Unit(3)) Changed()
  emit Watched(chosen: chosen, fallback: fallback)
}
on Changed {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| run | Go | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  run:
    input: { args: [{ name: first, value: { type: ":Boolean", value: true } }] }
    local:
      - name: Watched
        args:
          - { name: chosen, value: { type: ":Boolean", value: true } }
          - { name: fallback, value: { type: ":Boolean", value: true } }
```
