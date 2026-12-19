---
formatVersion: 1
suiteId: runtime.shared-views
title: Several views of another host's store
kind: scriptApi
level: scenario
categories: [conformance]
tags: [stores, host, ownership, subscriptions, projections]
---

# Several views of another host's store

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the scripts of a host that caches [several views](../../../specs/HostRuntime.md#several-views) of one
handle type: subscriptions, watches, store reads, conversions and changes each belong to one view.

---

## Test: each view has subscriptions and watches of its own

The host caches two views of `@Target`, `:Named` and the filtered `:Strong`, and not the full state. A watch is set up only
while its own view is subscribed. The same entry changes in both views: the report of one view fires only the watch of
that view, and the bound entry carries the view, so its handler reads it.

### Case description

```yaml
gesBlock: case
id: two-views-watched-apart
sources:
  - name: two-views-watched-apart.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 default [] }\nprojection :Named of :Contact as { label }\nprojection :Short of :Named as { label }\nprojection :Strong of :Contact as { title: label, strength } where strength > 50\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  caches: [Target]
  access: { Target: cached }
  routes: { Target: owner }
  views:
    Target:
      Named: 
        "@Target:3": ":Record('Named', [label: 'Alpha'])"
        "@Target:4": ":Record('Named', [label: 'Beta'])"
      Strong: 
        "@Target:4": ":Record('Strong', [title: 'Beta', strength: 80])"
stepActions:
  named:
    - reportChanges:
        - { handle: "@Target:4", kind: changed, projection: Named, record: ":Record('Named', [label: 'Better'])" }
  strong:
    - reportChanges:
        - { handle: "@Target:4", kind: changed, projection: Strong, record: ":Record('Strong', [title: 'Best', strength: 90])" }
        - { handle: "@Target:3", kind: created, projection: Strong, record: ":Record('Strong', [title: 'Alpha', strength: 60])" }
  gone:
    - reportChanges:
        - { handle: "@Target:4", kind: removed, projection: Strong }
```

### Source code under test

```ges
module main
on Go {
  let a be subscribe @Target(:Named)
  let early be emit on every change of @Target(:Strong) named 'early' Out(text: 'early')
  let named be emit on every change of @Target(:Named) as entry named 'named' NamedChanged(target: entry)
  let b be subscribe @Target(:Strong)
  let strong be emit on every change of @Target(:Strong) as entry named 'strong' StrongChanged(target: entry)
  let left be emit on every removal of @Target(:Strong) as entry named 'left' Left(target: entry)
  let entered be emit on every creation of @Target(:Strong) as entry named 'entered' Entered(target: entry)
  emit Out(text: 'subscribed ' + (a as :Text) + ' ' + (b as :Text) + ', early ' + (early as :Text) + ', watched ' + ((named and strong and left and entered) as :Text))
}
on NamedChanged(target as @Target(:Named)) { emit Out(text: 'named ' + target.label) }
on StrongChanged(target as @Target(:Strong)) { emit Out(text: 'strong ' + target.title) }
on Entered(target as @Target(:Strong)) { emit Out(text: 'entered ' + target.title) }
on Left(target) { emit Out(text: 'left') }
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| named | Tick | completion | |
| strong | Tick | completion | |
| gone | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: [{ name: Out, args: [{ name: text, value: { type: ":Text", value: "subscribed true true, early false, watched true" } }] }]
    subscriptions:
      - { event: subscribe, route: owner, type: Target, target: "@Target(:Named)" }
      - { event: subscribe, route: owner, type: Target, target: "@Target(:Strong)" }
  named:
    local:
      - { name: NamedChanged, args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "named Better" } }] }
  strong:
    local:
      - { name: StrongChanged, args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }] }
      - { name: Entered, args: [{ name: target, value: { type: ":Handle", value: "@Target:3" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "strong Best" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "entered Alpha" } }] }
  gone:
    local:
      - { name: Left, args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "left" } }] }
```

---

## Test: a subscription names exactly its view

A subscription never widens. `:Short` is read from `:Named`, the view it narrows, but a subscription of it is refused, and so
is one that names no view while the full state is not shared: the script reads `false` and nothing is held. The projection of
a handle names the view too. After `unsubscribe` the next `subscribe` asks the route again.

### Case description

```yaml
gesBlock: case
id: exact-view-or-refused
sources:
  - name: exact-view-or-refused.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 default [] }\nprojection :Named of :Contact as { label }\nprojection :Short of :Named as { label }\nprojection :Strong of :Contact as { title: label, strength } where strength > 50\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  caches: [Target]
  access: { Target: cached }
  routes: { Target: owner }
  views:
    Target:
      Named: 
        "@Target:3": ":Record('Named', [label: 'Alpha'])"
        "@Target:4": ":Record('Named', [label: 'Beta'])"
      Strong: 
        "@Target:4": ":Record('Strong', [title: 'Beta', strength: 80])"
```

### Source code under test

```ges
module main
on Go(target as @Target(:Named)) {
  let short be subscribe @Target(:Short)
  let none be subscribe @Target
  let entry be subscribe target
  let again be subscribe target
  let watch be emit on change of target Out(text: 'changed')
  let ended be unsubscribe target
  let late be emit on change of target Out(text: 'changed')
  let back be subscribe target
  emit Out(text: [short, none, entry, again, watch, ended, late, back] as :Text)
}
on Short(target as @Target(:Short)) { emit Out(text: (subscribe target) as :Text) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| short | Short | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local: [{ name: Out, args: [{ name: text, value: { type: ":Text", value: "[false, false, true, true, true, true, false, true]" } }] }]
    subscriptions:
      - { event: refuse, route: owner, type: Target, target: "@Target(:Short)" }
      - { event: refuse, route: owner, type: Target, target: "@Target" }
      - { event: subscribe, route: owner, type: Target, target: "@Target:3(:Named)" }
      - { event: unsubscribe, route: owner, type: Target, target: "@Target:3(:Named)" }
      - { event: subscribe, route: owner, type: Target, target: "@Target:3(:Named)" }
  short:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local: [{ name: Out, args: [{ name: text, value: { type: ":Text", value: "false" } }] }]
    subscriptions:
      - { event: refuse, route: owner, type: Target, target: "@Target:3(:Short)" }
```

---

## Test: a store is read through each view

Each projection lists and reads the entries of its own view: `:Named` has two, `:Strong` one, and a loop reads the states of the
view it names. Without a projection the full state is meant, which is not shared, so the read is `nothing`. `@cached` asks the
view of the handle.

### Case description

```yaml
gesBlock: case
id: stores-per-view
sources:
  - name: stores-per-view.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 default [] }\nprojection :Named of :Contact as { label }\nprojection :Short of :Named as { label }\nprojection :Strong of :Contact as { title: label, strength } where strength > 50\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  caches: [Target]
  access: { Target: cached }
  routes: { Target: owner }
  views:
    Target:
      Named: 
        "@Target:3": ":Record('Named', [label: 'Alpha'])"
        "@Target:4": ":Record('Named', [label: 'Beta'])"
      Strong: 
        "@Target:4": ":Record('Strong', [title: 'Beta', strength: 80])"
```

### Source code under test

```ges
module main
on Go {
  let count be [@Target(:Named)[:count], @Target(:Strong)[:count], @Target[:count] default 0]
  emit Out(text: count as :Text)
  for target in @Target(:Named)[:values] { emit Out(text: 'named ' + target.label) }
  for entry in @Target(:Strong)[:entries] { emit Out(text: 'strong ' + entry.value.title + ' ' + (entry.value.strength as :Text)) }
  for key in @Target(:Strong)[:keys] { emit Out(text: 'key ' + (key as :Text)) }
}
on Cached(named as @Target(:Named), target) { emit Out(text: [named.@cached, target.@cached] as :Text) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| cached | Cached | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local:
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "[2, 1, 0]" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "named Alpha" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "named Beta" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "strong Beta 80" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "key @Target:4" } }] }
  cached:
    input:
      args:
        - { name: named, value: { type: ":Handle", value: "@Target:3" } }
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local: [{ name: Out, args: [{ name: text, value: { type: ":Text", value: "[true, false]" } }] }]
```

---

## Test: a view answers for itself beside the full state

The full state and `:Strong` are both shared, and the view is ahead of the full state. A handler that read the full state
first still reads `:Strong` from its own view, and a handle passes to `@Target(:Strong)` exactly when that view holds the
entry, whatever the cached full state says of its rule.

### Case description

```yaml
gesBlock: case
id: views-beside-the-full-state
sources:
  - name: views-beside-the-full-state.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 default [] }\nprojection :Named of :Contact as { label }\nprojection :Short of :Named as { label }\nprojection :Strong of :Contact as { title: label, strength } where strength > 50\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  caches: [Target]
  access: { Target: cached }
  routes: { Target: owner }
  views:
    Target:
      Contact: 
        "@Target:3": ":Record('Contact', [label: 'Alpha', strength: 90, tags: []])"
        "@Target:4": ":Record('Contact', [label: 'Beta', strength: 20, tags: []])"
      Strong: 
        "@Target:4": ":Record('Strong', [title: 'Beta', strength: 80])"
```

### Source code under test

```ges
module main
on Go(target as @Target) {
  let full be target.strength
  emit Out(text: [full, through(target), (target as :Strong).strength default 0] as :Text)
}
function through(_ target as @Target(:Strong)) be target.strength default 0
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| outside | Go | completion | |
| inside | Go | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  outside:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    local: [{ name: Out, args: [{ name: text, value: { type: ":Text", value: "[90, 0, 0]" } }] }]
  inside:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:4" } }
    local: [{ name: Out, args: [{ name: text, value: { type: ":Text", value: "[20, 80, 80]" } }] }]
```

---

## Test: a change through a projected handle names its view

A change goes to the view of the handle it is written through, also a removal, whose right the owner decides. A renamed
field names the field of the state. The base of a `conflicts keep` type comes from the state read through the same view; without
such a read there is none. A handle without a projection names no view.

### Case description

```yaml
gesBlock: case
id: changes-name-their-view
sources:
  - name: changes-name-their-view.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 default [] }\nprojection :Named of :Contact as { label }\nprojection :Short of :Named as { label }\nprojection :Strong of :Contact as { title: label, strength } where strength > 50\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  caches: [Target]
  access: { Target: acceptsChanges }
  routes: { Target: owner }
  views:
    Target:
      Named: 
        "@Target:3": ":Record('Named', [label: 'Alpha'])"
        "@Target:4": ":Record('Named', [label: 'Beta'])"
      Strong: 
        "@Target:4": ":Record('Strong', [title: 'Beta', strength: 80])"
```

### Source code under test

```ges
module main
on Write(target as @Target(:Strong)) {
  let seen be target.title
  transaction {
    set target.title to 'Omega'
    add 1 to target.strength
    remove target
  }
}
on Blind(target as @Target(:Named)) { transaction { set target.label to 'Omega' } }
on Plain(target as @Target) { transaction { set target.label to 'Omega' } }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| blind | Blind | completion | |
| plain | Plain | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:4" } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, projection: Strong, entry: "@Target:4", field: label, value: { type: ":Text", value: "Omega" }, base: "bytes:44a88c2e0c" }
          - { verb: add, type: Target, projection: Strong, entry: "@Target:4", field: strength, value: { type: ":Number.int64", value: "1" } }
          - { verb: remove, type: Target, projection: Strong, entry: "@Target:4" }
  blind:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    changeSends:
      - id: 2
        route: owner
        operations:
          - { verb: set, type: Target, projection: Named, entry: "@Target:3", field: label, value: { type: ":Text", value: "Omega" } }
  plain:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:3" } }
    changeSends:
      - id: 3
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:3", field: label, value: { type: ":Text", value: "Omega" } }
```

---

## Test: a change through the only view carries the base of that view

A network that shows `@Target` through one projection only sends changes without a view name. The base of a `conflicts keep` or
`without overwrite` type still comes from the field read through the projected handle, under its name in the state. A field
the handler did not read carries none, nor does the removal of the entry, which the view does not hold as a whole.

### Case description

```yaml
gesBlock: case
id: changes-through-the-only-view
sources:
  - name: changes-through-the-only-view.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nprojection :Strong of :Contact as { title: label, strength }\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\nhandle @Guard of :Contact with id :Number integer between 0 and 65535 without overwrite\n"]
  caches: [Target, Guard]
  access: { Target: acceptsChanges, Guard: acceptsChanges }
  routes: { Target: owner, Guard: owner }
  answers:
    - { handle: "@Target:4", record: ":Record('Strong', [title: 'Beta', strength: 80])" }
    - { handle: "@Guard:4", record: ":Record('Strong', [title: 'Beta', strength: 80])" }
```

### Source code under test

```ges
module main
on Write(target as @Target(:Strong)) {
  let seen be target.title
  transaction {
    set target.title to 'Omega'
    set target.title to 'Psi'
    remove target
  }
}
on Guard(target as @Guard(:Strong)) {
  let seen be target.title
  transaction { set target.title to 'Omega' }
}
on Blind(target as @Target(:Strong)) { transaction { set target.strength to 1 } }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion | |
| guard | Guard | completion | |
| blind | Blind | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:4" } }
    changeSends:
      - id: 1
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:4", field: label, value: { type: ":Text", value: "Omega" }, base: "bytes:44a88c2e0c" }
          - { verb: set, type: Target, entry: "@Target:4", field: label, value: { type: ":Text", value: "Psi" } }
          - { verb: remove, type: Target, entry: "@Target:4" }
  guard:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Guard:4" } }
    changeSends:
      - id: 2
        route: owner
        operations:
          - { verb: set, type: Guard, entry: "@Guard:4", field: label, value: { type: ":Text", value: "Omega" }, base: "bytes:44a88c2e0c" }
  blind:
    input:
      args:
        - { name: target, value: { type: ":Handle", value: "@Target:4" } }
    changeSends:
      - id: 3
        route: owner
        operations:
          - { verb: set, type: Target, entry: "@Target:4", field: strength, value: { type: ":Number.int64", value: "1" } }
```

---

## Test: an acceptance takes the members of its own view

The initial state of the `:Strong` subscription fills that view; its acceptance takes the membership of the watch of `:Strong`
from it without firing. An acceptance of `:Named` before it leaves the watch alone, so the later change is one inside the
view and no creation.

### Case description

```yaml
gesBlock: case
id: acceptance-per-view
sources:
  - name: acceptance-per-view.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100, tags: :List(:Text max 8) max 4 default [] }\nprojection :Named of :Contact as { label }\nprojection :Short of :Named as { label }\nprojection :Strong of :Contact as { title: label, strength } where strength > 50\nhandle @Target of :Contact with id :Number integer between 0 and 65535 conflicts keep\n"]
  caches: [Target]
  access: { Target: cached }
  routes: { Target: owner }
  views:
    Target:
      Named: {}
      Strong: {}
stepActions:
  accept:
    - acceptSubscription:
        target: "@Target"
        projection: Named
        fill: [{ handle: "@Target:4", record: ":Record('Named', [label: 'Beta'])" }]
      expectResult: true
    - acceptSubscription:
        target: "@Target"
        projection: Strong
        fill: [{ handle: "@Target:4", record: ":Record('Strong', [title: 'Beta', strength: 80])" }]
      expectResult: true
  report:
    - reportChanges:
        - { handle: "@Target:4", kind: changed, projection: Strong, record: ":Record('Strong', [title: 'Beta', strength: 90])" }
```

### Source code under test

```ges
module main
on Go {
  subscribe @Target(:Named)
  subscribe @Target(:Strong)
  emit on every creation of @Target(:Strong) named 'entered' Moved(text: 'entered')
  emit on every change of @Target(:Strong) named 'changed' Moved(text: 'changed')
}
on Moved(text) { emit Out(text: text) }
on Tick {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| go | Go | completion | |
| accept | Tick | completion | |
| report | Tick | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  go:
    local: []
    subscriptions:
      - { event: subscribe, route: owner, type: Target, target: "@Target(:Named)" }
      - { event: subscribe, route: owner, type: Target, target: "@Target(:Strong)" }
  accept:
    local: []
  report:
    local:
      - { name: Moved, args: [{ name: text, value: { type: ":Text", value: "changed" } }] }
      - { name: Out, args: [{ name: text, value: { type: ":Text", value: "changed" } }] }
```
