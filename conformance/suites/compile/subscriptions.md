---
formatVersion: 1
suiteId: compile.subscriptions
title: Subscriptions at compile time
kind: compileError
level: atomic
categories: [conformance]
tags: [handles, stores, ownership, subscriptions, diagnostics]
---

# Subscriptions at compile time

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: 0.7.0**

These cases verify the compile-time rules of [subscriptions](../../../specs/Language.md#subscriptions): `subscribe` and
`unsubscribe` take a store, a root or an entry of a type with state, and any other operand the compiler knows is
`validate.invalidSubscription`; neither may appear in a transaction block or a change request handler; and a type the
compilation marks `cached` rejects verbs and change request handlers.

---

## Test: the three forms compile

`subscribe` and `unsubscribe` take a store, a root or an entry and compile to the opcodes `Subscribe` and `Unsubscribe`, as statements and as Boolean expressions.

### Case description

```yaml
gesBlock: case
id: forms-compile
compile: {messages: off}
kind: bytecode
sources:
  - name: forms-compile.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: cached }
```

### Source code under test

```ges
module main
on Go(target as @Target) {
  subscribe @Target
  let a be subscribe target
  let b be unsubscribe target
  unsubscribe @Target
  emit Out(a: a and b)
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["Subscribe", "Unsubscribe"]
warnings: []
```

---

## Test: inline assembly writes the three modes

`Subscribe result, handle` subscribes an entry, `#store` a store named by a Text register and `#root` the parts of the
root handle in its last register.

### Case description

```yaml
gesBlock: case
id: inline-assembly-modes
compile: {messages: off}
kind: bytecode
sources:
  - name: inline-assembly-modes.ges
    program: main
```

### Source code under test

```ges
module main
on Go(target, root) {
  asm {
    let a, b, c
    .register name
    LoadText name, 'Target'
    Subscribe a, target
    Subscribe b, #store, name
    Unsubscribe c, #root, name, root
  }
  emit Out(a: a and b and c)
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["Subscribe", "Subscribe", "Unsubscribe"]
warnings: []
```

---

## Test: an operand of unknown type compiles

An operand whose type is known only at run time compiles; a value that is no handle subscribes nothing there.

### Case description

```yaml
gesBlock: case
id: unknown-operand-compiles
compile: {messages: off}
kind: bytecode
sources:
  - name: unknown-operand-compiles.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: cached }
```

### Source code under test

```ges
module main
on Go(target) {
  emit Out(a: subscribe target)
}
```

### Expectation

```yaml
gesBlock: expect
opcodes:
  contains: ["Subscribe"]
warnings: []
```

---

## Test: a non-handle operand is rejected

A Number is no subscription target: `validate.invalidSubscription` at the operand.

### Case description

```yaml
gesBlock: case
id: number-operand-rejects
sources:
  - name: number-operand-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go {
  subscribe 5
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidSubscription, sourceName: number-operand-rejects.ges, line: 3, column: 13 }
```

---

## Test: the transaction log is rejected

The log `@Transaction` belongs to the host and has no owner to subscribe to.

### Case description

```yaml
gesBlock: case
id: transaction-log-rejects
sources:
  - name: transaction-log-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go {
  subscribe @Transaction
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidSubscription, sourceName: transaction-log-rejects.ges, line: 3, column: 13 }
```

---

## Test: a type without state is rejected

A [stateless type](../../../specs/Schemas.md#handles) has nothing to keep current.

### Case description

```yaml
gesBlock: case
id: stateless-type-rejects
sources:
  - name: stateless-type-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(ref as @Ref) {
  subscribe ref
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidSubscription, sourceName: stateless-type-rejects.ges, line: 3, column: 13 }
```

---

## Test: the store form names a projection of the type's state

`@Target(:Named)` names the subscribed view. A name that is no projection of the type's state is `validate.invalidProjection`.

### Case description

```yaml
gesBlock: case
id: unknown-store-projection-rejects
sources:
  - name: unknown-store-projection-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: cached }
```

### Source code under test

```ges
module main
on Go {
  subscribe @Target(:Named)
  subscribe @Target(:Other)
}
```

### Expectation

```yaml
gesBlock: expect
error: { phase: validate, code: validate.invalidProjection, sourceName: unknown-store-projection-rejects.ges, line: 4, column: 13 }
```

---

## Test: a transaction block cannot subscribe

A block stages state only: `subscribe` inside it is `validate.forbiddenInTransaction`.

### Case description

```yaml
gesBlock: case
id: subscribe-in-transaction
sources:
  - name: subscribe-in-transaction.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: cached }
```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go {
  transaction {
    subscribe @Target
    add 1 to @Unit(1).hp
  }
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInTransaction
```

---

## Test: a change request handler cannot subscribe

A change request handler only decides: `subscribe` in it is `validate.forbiddenInChangeRequest`.

### Case description

```yaml
gesBlock: case
id: subscribe-in-request-handler
sources:
  - name: subscribe-in-request-handler.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  unsubscribe @Target
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.forbiddenInChangeRequest
```

---

## Test: a cached type rejects verbs

A type the compilation marks `cached` is a read-only copy of another host's store: a block that writes it is `validate.invalidVerb`.

### Case description

```yaml
gesBlock: case
id: cached-verb-rejects
sources:
  - name: cached-verb-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: cached }
```

### Source code under test

```ges
module main
on Go(target as @Target) {
  transaction { set target.strength to 3 }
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

## Test: a cached type rejects a change request handler

This host only caches a `cached` type and never receives change requests for it: a handler is `validate.invalidChangeRequestHandler`.

### Case description

```yaml
gesBlock: case
id: cached-request-handler-rejects
sources:
  - name: cached-request-handler-rejects.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Named of :Contact as { label }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Ref with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: cached }
```

### Source code under test

```ges
module main
on changeRequest(request) for @Target {
  accept
}
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidChangeRequestHandler
```
