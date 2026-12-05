---
formatVersion: 1
suiteId: runtime.subscriptions
title: Subscriptions to another host's store
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, host, ownership, subscriptions]
---

# Subscriptions to another host's store

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify how a host counts [subscriptions](../../../specs/HostRuntime.md#subscriptions): an instance's
`subscribe` of a routed type is counted host-wide and reaches the route only for the first holder, `unsubscribe` and
detachment for the last; a subscription of the host's own store is always `true` and only counted; a type without a route or behind a failing route
yields `false`; and a watch of a cache reports `true` only while a subscription covers it.

---

## Test: the route hears the first and the last holder

Two programs subscribe to the same store. The route is asked only when the first instance subscribes and told only when the last one unsubscribes; both instances read `true` throughout.

### Case description

```yaml
gesBlock: case
id: count-across-instances
sources:
  - name: main.ges
    program: main
  - name: other.ges
    program: other
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: []
  access: { Target: cached }
  routes: { Target: owner }
```

### Source code under test

```ges
module main
on SubA { emit OutA(ok: subscribe @Target) }
on UnA { emit OutA(ok: unsubscribe @Target) }
```

```ges
module other
on SubB { emit OutB(ok: subscribe @Target) }
on UnB { emit OutB(ok: unsubscribe @Target) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| a | SubA | completion | |
| b | SubB | completion | |
| ua | UnA | completion | |
| ub | UnB | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  a:
    local: [{ name: OutA, args: [{ name: ok, value: { type: ":Boolean", value: true } }] }]
    subscriptions: [{ event: subscribe, route: owner, type: Target, target: "@Target" }]
  b:
    local: [{ name: OutB, args: [{ name: ok, value: { type: ":Boolean", value: true } }] }]
    subscriptions: []
  ua:
    local: [{ name: OutA, args: [{ name: ok, value: { type: ":Boolean", value: true } }] }]
    subscriptions: []
  ub:
    local: [{ name: OutB, args: [{ name: ok, value: { type: ":Boolean", value: true } }] }]
    subscriptions: [{ event: unsubscribe, route: owner, type: Target, target: "@Target" }]
```

---

## Test: entries, roots and stores are separate targets

An entry, a root's parts and a whole store are three targets. A second `subscribe` of a target the instance holds is `true` without asking the route; unsubscribing a target the instance does not hold is `false`.

### Case description

```yaml
gesBlock: case
id: targets-and-duplicates
sources:
  - name: main.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: []
  access: { Target: cached, Fleet: cached, Ship: cached }
  routes: { Target: owner, Ship: owner }
```

### Source code under test

```ges
module main
on Go(target as @Target, fleet as @Fleet) {
  let a be subscribe target
  let b be subscribe target
  let c be unsubscribe @Target
  let d be subscribe @Ship(fleet)
  let s be subscribe @Ship
  let f be unsubscribe target
  let g be unsubscribe target
  emit Out(a: a, b: b, c: c, d: d, s: s, f: f, g: g)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
        - { name: fleet, value: { type: ":Handle", value: "@Fleet:1" } }
    local: [{ name: Out, args: [{ name: a, value: { type: ":Boolean", value: true } }, { name: b, value: { type: ":Boolean", value: true } }, { name: c, value: { type: ":Boolean", value: false } }, { name: d, value: { type: ":Boolean", value: true } }, { name: s, value: { type: ":Boolean", value: true } }, { name: f, value: { type: ":Boolean", value: true } }, { name: g, value: { type: ":Boolean", value: false } }] }]
    subscriptions:
      - { event: subscribe, route: owner, type: Target, target: "@Target:3" }
      - { event: subscribe, route: owner, type: Ship, target: "@Ship:1" }
      - { event: subscribe, route: owner, type: Ship, target: "@Ship" }
      - { event: unsubscribe, route: owner, type: Target, target: "@Target:3" }
```

---

## Test: the host's own store is subscribed without a route

A store the Program declares is always current: `subscribe` yields `true` and is only counted, and `unsubscribe` yields
`true` for a target the instance holds and `false` for any other.

### Case description

```yaml
gesBlock: case
id: owned-store-noop
sources:
  - name: main.ges
    program: main

```

### Source code under test

```ges
module main
record :Unit as { hp: :Number default 50 }
handle @Unit of :Unit with id :Number integer between 1 and 99
on Go { emit Out(a: subscribe @Unit, b: subscribe @Unit(1), c: unsubscribe @Unit, d: unsubscribe @Unit(2)) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: [{ name: Out, args: [{ name: a, value: { type: ":Boolean", value: true } }, { name: b, value: { type: ":Boolean", value: true } }, { name: c, value: { type: ":Boolean", value: true } }, { name: d, value: { type: ":Boolean", value: false } }] }]
    subscriptions: []
```

---

## Test: a type without a route cannot be subscribed

Without a route to the owner nothing keeps the cache current: `subscribe` yields `false`.

### Case description

```yaml
gesBlock: case
id: no-route-false
sources:
  - name: main.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: []
  access: { Target: cached }
```

### Source code under test

```ges
module main
on Go { emit Out(a: subscribe @Target) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: [{ name: Out, args: [{ name: a, value: { type: ":Boolean", value: false } }] }]
    subscriptions: []
```

---

## Test: a failing route leaves the target unsubscribed

A route that throws counts as unreachable: `subscribe` yields `false`, the host counts nothing, and a later `unsubscribe` is `false` without reaching the route.

### Case description

```yaml
gesBlock: case
id: failing-route-false
sources:
  - name: main.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: []
  access: { Target: cached }
  routes: { Target: fail }
```

### Source code under test

```ges
module main
on Go {
  let a be subscribe @Target
  emit Out(a: a, b: unsubscribe @Target)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: [{ name: Out, args: [{ name: a, value: { type: ":Boolean", value: false } }, { name: b, value: { type: ":Boolean", value: false } }] }]
    subscriptions: [{ event: subscribe, route: fail, type: Target, target: "@Target" }]
```

---

## Test: detaching releases an instance's subscriptions

A detached program gives up its subscriptions: the route hears the end once no program holds the target.

### Case description

```yaml
gesBlock: case
id: detach-releases
sources:
  - name: main.ges
    program: main
  - name: other.ges
    program: other
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: []
  access: { Target: cached }
  routes: { Target: owner }
stepActions:
  first:
    - detachProgram: main
      expectResult: true
  second:
    - detachProgram: other
      expectResult: true
```

### Source code under test

```ges
module main
on Go { subscribe @Target }
```

```ges
module other
on Go { subscribe @Target }
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| first | Tick | completion | |
| second | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
    subscriptions: [{ event: subscribe, route: owner, type: Target, target: "@Target" }]
  first:
    local: []
    subscriptions: []
  second:
    accepted: false
    local: []
    subscriptions: [{ event: unsubscribe, route: owner, type: Target, target: "@Target" }]
```

---

## Test: a watch of a cache needs a covering subscription

A type marked `acceptsChanges` is served by a cache that only the owner's pushes change. Its watch compiles and reports `true` only while the host holds a subscription that covers it: an entry subscription covers the entry's watch but not a store watch, a store subscription covers both.

### Case description

```yaml
gesBlock: case
id: cache-watch-needs-subscription
sources:
  - name: main.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Fleet of :Contact with id :Number integer between 0 and 255\nhandle @Ship of :Contact attached to @Fleet with part :Number integer between 0 and 15\n"]
  resolvers: []
  access: { Target: acceptsChanges }
  routes: { Target: owner }
```

### Source code under test

```ges
module main
on Go(target as @Target) {
  let w1 be emit on change of target Changed()
  subscribe target
  let w2 be emit on change of target Changed()
  let w3 be emit on creation of @Target Changed()
  subscribe @Target
  let w4 be emit on creation of @Target Changed()
  emit Out(w1: w1, w2: w2, w3: w3, w4: w4)
}
on Changed {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local: [{ name: Out, args: [{ name: w1, value: { type: ":Boolean", value: false } }, { name: w2, value: { type: ":Boolean", value: true } }, { name: w3, value: { type: ":Boolean", value: false } }, { name: w4, value: { type: ":Boolean", value: true } }] }]
    subscriptions:
      - { event: subscribe, route: owner, type: Target, target: "@Target:3" }
      - { event: subscribe, route: owner, type: Target, target: "@Target" }
```

## Test: a static subscription of the route covers every watch of the store

A route whose connection keeps the whole store subscribed, as a static network subscription does, covers both entry and store watches without any `subscribe` statement of the host.

### Case description

```yaml
gesBlock: case
id: cache-watch-static-subscription
sources:
  - name: main.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: []
  access: { Target: acceptsChanges }
  routes: { Target: subscribed }
```

### Source code under test

```ges
module main
on Go(target as @Target) {
  let w1 be emit on change of target Changed()
  let w2 be emit on creation of @Target Changed()
  emit Out(w1: w1, w2: w2)
}
on Changed {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local: [{ name: Out, args: [{ name: w1, value: { type: ":Boolean", value: true } }, { name: w2, value: { type: ":Boolean", value: true } }] }]
```
