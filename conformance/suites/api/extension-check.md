---
formatVersion: 1
suiteId: api.extension-check
title: Registry check of extension declarations
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# Registry check of extension declarations

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the [registry check](../../../specs/PublicApi.md#registry-check): a scripted registry that resolves and lists
given signatures is compared with the `extension` blocks of schema sources. *Since: Unreleased.*

---

## Test: a registry that implements every declaration

All blocks of all sources count, whatever order the registry lists its members in. No namespace means all that the set declares.

### Case description

```yaml
gesBlock: case
id: implements-all
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"]}
    - {"resolves": ["navigation.log(_,tagged)", "navigation.core.id()", "arena.size()", "navigation.reachable(_)", "navigation.bearing(direction)", "navigation.bearing(from,to)", "navigation.normalize(_)"], "lists": ["navigation.log(_,tagged)", "navigation.core.id()", "arena.size()", "navigation.reachable(_)", "navigation.bearing(direction)", "navigation.bearing(from,to)", "navigation.normalize(_)"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["navigation", "arena", "navigation.core"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - []
    - []
    - []
    - []
```

---

## Test: declarations the registry does not resolve

Missing members stand in source order. The identity is the namespace, the name and the ordered labels: another order, a label in place of `_`, another namespace or a different spelling is another function.

### Case description

```yaml
gesBlock: case
id: missing
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": [], "lists": []}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.core.id()", "navigation.log(_,tagged)"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(to,from)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"]}
    - {"resolves": ["navigation.normalize(bearing)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(tagged,_)"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.id()", "navigation.core.iD()", "navigation.log(_,tagged)"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - ["missing navigation.normalize(_)", "missing navigation.bearing(from,to)", "missing navigation.bearing(direction)", "missing navigation.reachable(_)", "missing arena.size()", "missing navigation.core.id()", "missing navigation.log(_,tagged)"]
    - ["missing navigation.reachable(_)", "missing arena.size()"]
    - ["missing navigation.bearing(from,to)"]
    - ["missing navigation.normalize(_)", "missing navigation.log(_,tagged)"]
    - ["missing navigation.core.id()"]
```

---

## Test: members no schema declares

Undeclared members stand after the missing ones, in ascending order of their signatures by Unicode scalars, not in the order of the registry.

### Case description

```yaml
gesBlock: case
id: undeclared
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "navigation.zoom()", "bots.list()", "navigation.bearing(to,from)", "navigation.bearing()", "navigation.core.iD()", "navigation.core.ia()"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "navigation.zoom()", "bots.list()", "navigation.bearing(to,from)", "navigation.bearing()", "navigation.core.iD()", "navigation.core.ia()"]}
    - {"resolves": ["navigation.bearing(to,from)", "navigation.normalize(_)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.bearing(to,from)", "navigation.normalize(_)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - ["undeclared bots.list()", "undeclared navigation.bearing()", "undeclared navigation.bearing(to,from)", "undeclared navigation.core.iD()", "undeclared navigation.core.ia()", "undeclared navigation.zoom()"]
    - ["missing navigation.bearing(from,to)", "undeclared navigation.bearing(to,from)"]
```

---

## Test: only the given namespaces count

A namespace covers itself, not those below or above it. Members of every other namespace are undeclared, also where the set declares them. A namespace given twice counts once.

### Case description

```yaml
gesBlock: case
id: given-namespaces
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "navigation.log(_,tagged)"], "namespaces": ["navigation"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["navigation"]}
    - {"resolves": ["navigation.core.id()"], "lists": ["navigation.core.id()"], "namespaces": ["navigation.core"]}
    - {"resolves": ["arena.size()", "navigation.core.id()"], "lists": ["arena.size()", "navigation.core.id()"], "namespaces": ["navigation.core", "navigation.core"]}
    - {"resolves": [], "lists": [], "namespaces": ["arena", "navigation.core", "arena"]}
    - {"resolves": ["navigation.core.id()", "arena.size()"], "lists": ["navigation.core.id()", "arena.size()"], "namespaces": ["navigation.core", "arena"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - []
    - ["undeclared arena.size()", "undeclared navigation.core.id()"]
    - []
    - ["undeclared arena.size()"]
    - ["missing arena.size()", "missing navigation.core.id()"]
    - []
```

---

## Test: namespaces the set does not declare

An argument error, also beside a declared one: the text is the exact name, without `:` and white space. A namespace that only stands above a declared one is not declared, and the libraries of GES declare theirs in no set.

### Case description

```yaml
gesBlock: case
id: unknown-namespaces
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :ground.deep.core { function id() -> :Number integer }\n"]
  checkExtensions:
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["bots"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["navigation", "bots"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": [""]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": [" navigation"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": [":navigation"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["navigation."]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["Navigation"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["ground"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["ground.deep"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["navigation.reachable"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["host"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["host.time"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "namespaces": ["geometry"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
    - "invalidArgument"
```

---

## Test: a registry that cannot list

It is checked for missing members only. An empty list says that there are no members, which is another answer.

### Case description

```yaml
gesBlock: case
id: unlistable
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()"]}
    - {"resolves": ["navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()"], "lists": []}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - []
    - ["missing navigation.normalize(_)"]
    - []
```

---

## Test: a list that differs from what resolves

What resolves decides about missing members, what is listed about undeclared ones; neither stands in for the other, and a member listed twice is reported once.

### Case description

```yaml
gesBlock: case
id: inexact-lists
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": ["navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()"], "lists": ["navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()", "arena.size()", "bots.list()"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()", "arena.size()", "bots.list()"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - ["missing navigation.normalize(_)"]
    - ["undeclared bots.list()"]
    - []
    - ["undeclared bots.list()"]
```

---

## Test: behind the host library

The library passes on the list behind it without the namespaces of GES, for which it never asks, and leaves out its own functions. Without a registry behind it, it lists no member.

### Case description

```yaml
gesBlock: case
id: host-library
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "behind": ["host"]}
    - {"resolves": ["navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()", "host.storage()", "host.time.zone()", "hosted.f()"], "lists": ["navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()", "host.storage()", "host.time.zone()", "hosted.f()"], "behind": ["host"]}
    - {"resolves": ["navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()"], "behind": ["host"]}
    - {"behind": ["host"], "namespaces": ["arena"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "host.storage()"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "host.storage()"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - []
    - ["missing navigation.normalize(_)", "undeclared bots.list()", "undeclared hosted.f()"]
    - ["missing navigation.normalize(_)"]
    - ["missing arena.size()"]
    - ["undeclared host.storage()"]
```

---

## Test: behind the geometry library

The library passes on the list behind it without the functions it answers itself; the namespace stays open for others.

### Case description

```yaml
gesBlock: case
id: geometry-library
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)"], "behind": ["geometry"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "geometry.size(_)", "geometry.size(of)", "geometry.tile(_)"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "geometry.size(_)", "geometry.size(of)", "geometry.tile(_)"], "behind": ["geometry"]}
    - {"resolves": ["navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()"], "behind": ["geometry"]}
    - {"behind": ["geometry"], "namespaces": ["arena"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - []
    - ["undeclared geometry.size(of)", "undeclared geometry.tile(_)"]
    - ["missing navigation.normalize(_)"]
    - ["missing arena.size()"]
```

---

## Test: behind both libraries

In either order they give the same answer, and one registry that cannot list keeps both from listing.

### Case description

```yaml
gesBlock: case
id: both-libraries
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :navigation {\n  function normalize(_ bearing: :Number) -> :Quantity(°)\n  function bearing(from: :Point(m), to: :Point(m)) -> :Quantity(°) optional\n  function bearing(direction: :Vector(m)) -> :Quantity(°) optional\n  predicate reachable(_ target: :Point(m))\n}\nextension :arena { function size() -> :Vector(m) }\nextension :navigation.core { function id() -> :Number integer }\n", "extension :navigation { function log(_ text: :Text, tagged: :Tag optional) -> :Nothing }\n"]
  checkExtensions:
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()", "geometry.area(_)", "host.now()"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()", "geometry.area(_)", "host.now()"], "behind": ["host", "geometry"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()", "geometry.area(_)", "host.now()"], "lists": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()", "geometry.area(_)", "host.now()"], "behind": ["geometry", "host"]}
    - {"resolves": ["navigation.normalize(_)", "navigation.bearing(from,to)", "navigation.bearing(direction)", "navigation.reachable(_)", "arena.size()", "navigation.core.id()", "navigation.log(_,tagged)", "bots.list()"], "behind": ["host", "geometry"]}
    - {"behind": ["host", "geometry"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - ["undeclared bots.list()"]
    - ["undeclared bots.list()"]
    - []
    - ["missing navigation.normalize(_)", "missing navigation.bearing(from,to)", "missing navigation.bearing(direction)", "missing navigation.reachable(_)", "missing arena.size()", "missing navigation.core.id()", "missing navigation.log(_,tagged)"]
```

---

## Test: a schema that declares functions of the geometry library

The library resolves its own functions, so a declaration of one is implemented.

### Case description

```yaml
gesBlock: case
id: declared-geometry
requires:
  optional: [extension-check]
schemaApi:
  sources: ["extension :geometry {\n  function area(_ shape: :Poly) -> :Number optional\n  function tile(_ at: :Point) -> :Text\n}\n"]
  checkExtensions:
    - {"resolves": ["geometry.tile(_)"], "lists": ["geometry.tile(_)"], "behind": ["geometry"]}
    - {"behind": ["geometry"]}
    - {"resolves": ["geometry.tile(_)"], "lists": ["geometry.tile(_)"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - []
    - ["missing geometry.tile(_)"]
    - ["missing geometry.area(_)"]
```

---

## Test: a set without extensions

Nothing can be missing, everything listed is undeclared, and every namespace is unknown.

### Case description

```yaml
gesBlock: case
id: nothing-declared
requires:
  optional: [extension-check]
schemaApi:
  sources: ["schema :S as { n: :Number }\n"]
  checkExtensions:
    - {"resolves": [], "lists": []}
    - {"resolves": ["arena.size()"], "lists": ["arena.size()"]}
    - {"resolves": ["arena.size()"]}
    - {"resolves": ["arena.size()"], "lists": ["arena.size()"], "namespaces": ["arena"]}
```

### Expectation

```yaml
gesBlock: expect
schema:
  extensionIssues:
    - []
    - ["undeclared arena.size()"]
    - []
    - "invalidArgument"
```
