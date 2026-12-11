---
formatVersion: 1
suiteId: runtime.handles
title: Handles in scripts
kind: scriptApi
level: scenario
categories: [conformance]
tags: [handles, schemas, host]
---

# Handles in scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify [handles](../../../specs/Language.md#handles) in scripts: handle parameter types and unions, `is`
checks, the identity members, lazy state reads through the host's resolvers with their per-invocation cache, version
checks and the content hash, `as :State`, Map keys and handle-named timers
([Host runtime](../../../specs/HostRuntime.md#handles)). Each case declares its handle setup and scripted resolver
answers in a `handles` block ([Markdown format](../../../specs/Conformance/MarkdownFormat.md#handle-setup)).

---

## Test: identity members need no state

`@id`, `@version`, `@root`, `@id.root`, `@id.part` and `as :Text` read the handle itself, so no resolver is registered.

### Case description

```yaml
gesBlock: case
id: identity-members
sources:
  - name: identity-members.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(target as @Target, drone as @Drone, file as @RepoFile) {
  emit Out(targetId: target.@id, droneVersion: drone.@version, part: file.@id.part, rootId: file.@id.root, fileVersion: file.@version, root: file.@root, text: target as :Text, droneText: drone as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
        - name: drone
          value: { type: ":Handle", value: "@Drone:7~120" }
        - name: file
          value: { type: ":Handle", value: "@RepoFile:content~3f2a000000000000000000000000000000000001/Units/radar.gesd" }
    local:
      - name: Out
        args:
          - name: targetId
            value: { type: ":Number.int64", value: "3" }
          - name: droneVersion
            value: { type: ":Number.int64", value: "120" }
          - name: part
            value: { type: ":Text", value: "Units/radar.gesd" }
          - name: rootId
            value: { type: ":Text", value: "content" }
          - name: fileVersion
            value: { type: ":Bytes", value: "3f2a000000000000000000000000000000000001" }
          - name: root
            value: { type: ":Handle", value: "@Repository:content" }
          - name: text
            value: { type: ":Text", value: "@Target:3" }
          - name: droneText
            value: { type: ":Text", value: "@Drone:7~120" }
```

---

## Test: authoritative meta members ask the resolver

On an authoritative resolver `@resolved` is true, and `@cached` and `@missing` tell whether the object exists. A handle of a type without a resolver counts as resolved and missing. Meta members chain.

### Case description

```yaml
gesBlock: case
id: meta-members-authoritative
sources:
  - name: meta-members-authoritative.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: [Target]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:9", missing: true }
```

### Source code under test

```ges
module main
on Seen(present as @Target, gone as @Target, drone as @Drone, file as @RepoFile) {
  emit Out(cached: present.@cached, resolved: present.@resolved, missing: present.@missing, goneCached: gone.@cached, goneResolved: gone.@resolved, goneMissing: gone.@missing, droneCached: drone.@cached, droneResolved: drone.@resolved, droneMissing: drone.@missing, part: file.@part, dronePart: drone.@part, rootId: file.@root.@id, rootVersion: file.@root.@version)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: present
          value: { type: ":Handle", value: "@Target:3" }
        - name: gone
          value: { type: ":Handle", value: "@Target:9" }
        - name: drone
          value: { type: ":Handle", value: "@Drone:7~120" }
        - name: file
          value: { type: ":Handle", value: "@RepoFile:content~3f2a000000000000000000000000000000000001/Units/radar.gesd" }
    local:
      - name: Out
        args:
          - name: cached
            value: { type: ":Boolean", value: "true" }
          - name: resolved
            value: { type: ":Boolean", value: "true" }
          - name: missing
            value: { type: ":Boolean", value: "false" }
          - name: goneCached
            value: { type: ":Boolean", value: "false" }
          - name: goneResolved
            value: { type: ":Boolean", value: "true" }
          - name: goneMissing
            value: { type: ":Boolean", value: "true" }
          - name: droneCached
            value: { type: ":Boolean", value: "false" }
          - name: droneResolved
            value: { type: ":Boolean", value: "true" }
          - name: droneMissing
            value: { type: ":Boolean", value: "true" }
          - name: part
            value: { type: ":Text", value: "Units/radar.gesd" }
          - name: dronePart
            value: { type: ":Nothing" }
          - name: rootId
            value: { type: ":Text", value: "content" }
          - name: rootVersion
            value: { type: ":Nothing" }
```

---

## Test: a cache resolver never resolves for meta members

On a cache `@cached` tells whether it holds the object. Outside a resolved argument only a pinned handle the cache holds in exactly that version counts as resolved; otherwise `@resolved` is false and `@missing` is `nothing`.

### Case description

```yaml
gesBlock: case
id: meta-members-cache
sources:
  - name: meta-members-cache.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: [Target, Drone]
  caches: [Target, Drone]
  held: ["@Target:3", "@Drone:7~120"]
```

### Source code under test

```ges
module main
on Seen(held as @Target, other as @Target, pinned as @Drone, older as @Drone) {
  emit Out(cached: held.@cached, resolved: held.@resolved, missing: held.@missing, otherCached: other.@cached, otherResolved: other.@resolved, otherMissing: other.@missing, pinnedCached: pinned.@cached, pinnedResolved: pinned.@resolved, pinnedMissing: pinned.@missing, olderCached: older.@cached, olderResolved: older.@resolved, olderMissing: older.@missing)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: held
          value: { type: ":Handle", value: "@Target:3" }
        - name: other
          value: { type: ":Handle", value: "@Target:4" }
        - name: pinned
          value: { type: ":Handle", value: "@Drone:7~120" }
        - name: older
          value: { type: ":Handle", value: "@Drone:7~119" }
    local:
      - name: Out
        args:
          - name: cached
            value: { type: ":Boolean", value: "true" }
          - name: resolved
            value: { type: ":Boolean", value: "false" }
          - name: missing
            value: { type: ":Nothing" }
          - name: otherCached
            value: { type: ":Boolean", value: "false" }
          - name: otherResolved
            value: { type: ":Boolean", value: "false" }
          - name: otherMissing
            value: { type: ":Nothing" }
          - name: pinnedCached
            value: { type: ":Boolean", value: "true" }
          - name: pinnedResolved
            value: { type: ":Boolean", value: "true" }
          - name: pinnedMissing
            value: { type: ":Boolean", value: "false" }
          - name: olderCached
            value: { type: ":Boolean", value: "false" }
          - name: olderResolved
            value: { type: ":Boolean", value: "false" }
          - name: olderMissing
            value: { type: ":Nothing" }
```

---

## Test: state fields may be named like meta members

A plain member always reads a field of the state, so a state may have fields named `id`, `version`, `root` and `part`.

### Case description

```yaml
gesBlock: case
id: state-fields-named-like-meta
sources:
  - name: state-fields-named-like-meta.ges
    program: main
handles:
  schemas: ["schema :Meta as { id: :Text max 8, version: :Number integer between 0 and 9, root: :Boolean, part: :Text max 8 }\nhandle @Thing of :Meta with id :Number integer between 0 and 99\n"]
  answers:
    - { handle: "@Thing:5", document: ":Schema(:Meta)\nid: 'inner'\nversion: 4\nroot: true\npart: 'p'\n" }
```

### Source code under test

```ges
module main
on Seen(thing as @Thing) {
  emit Out(id: thing.id, version: thing.version, root: thing.root, part: thing.part, metaId: thing.@id)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: thing
          value: { type: ":Handle", value: "@Thing:5" }
    local:
      - name: Out
        args:
          - name: id
            value: { type: ":Text", value: "inner" }
          - name: version
            value: { type: ":Number.int64", value: "4" }
          - name: root
            value: { type: ":Boolean", value: "true" }
          - name: part
            value: { type: ":Text", value: "p" }
          - name: metaId
            value: { type: ":Number.int64", value: "5" }
```

---

## Test: a meta member of another value is nothing

Without a static type a meta member of a value that is not a handle gives `nothing`.

### Case description

```yaml
gesBlock: case
id: meta-member-of-plain-value
sources:
  - name: meta-member-of-plain-value.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(value) { emit Out(id: value.@id, cached: value.@cached) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: value
          value: { type: ":Number.int64", value: "3" }
    local:
      - name: Out
        args:
          - name: id
            value: { type: ":Nothing" }
          - name: cached
            value: { type: ":Nothing" }
```

---

## Test: a cast of a plain value reads no state

A cast to a state schema reads state only when its operand is statically a handle of a type with that schema: `raw as
:Contact` of a Number gives `nothing` and links without a resolver, although the Program names `@Target`.

### Case description

```yaml
gesBlock: case
id: plain-state-cast-needs-no-resolver
sources:
  - name: plain-state-cast-needs-no-resolver.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(target as @Target, raw as :Number) { emit Out(id: target.@id, state: raw as :Contact) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
        - name: raw
          value: { type: ":Number.int64", value: "1" }
    local:
      - name: Out
        args:
          - name: id
            value: { type: ":Number.int64", value: "3" }
          - name: state
            value: { type: ":Nothing" }
```

---

## Test: handle parameters check without converting

A union binds a handle of either type; `~` requires a version; a value of another kind binds `nothing`. `is` tests the same in any expression.

### Case description

```yaml
gesBlock: case
id: parameter-checks-and-unions
sources:
  - name: parameter-checks-and-unions.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(subject as @Drone | @Target, pilot as @Drone~, other as @Target, raw) {
  emit Out(subject: subject, pilot: pilot, other: other, isTarget: subject is @Target, isDrone: subject is @Drone, rawVersioned: raw is @Drone~, rawDrone: raw is @Drone)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: subject
          value: { type: ":Handle", value: "@Target:5" }
        - name: pilot
          value: { type: ":Handle", value: "@Drone:7" }
        - name: other
          value: { type: ":Text", value: "@Target:5" }
        - name: raw
          value: { type: ":Handle", value: "@Drone:7~2" }
    local:
      - name: Out
        args:
          - name: subject
            value: { type: ":Handle", value: "@Target:5" }
          - name: pilot
            value: { type: ":Nothing" }
          - name: other
            value: { type: ":Nothing" }
          - name: isTarget
            value: { type: ":Boolean", value: "true" }
          - name: isDrone
            value: { type: ":Boolean", value: "false" }
          - name: rawVersioned
            value: { type: ":Boolean", value: "true" }
          - name: rawDrone
            value: { type: ":Boolean", value: "true" }
```

---

## Test: equality ignores the version

Two handles of the same object are equal with and without a version; handles of other types or ids differ, and ordering comparisons give `nothing`.

### Case description

```yaml
gesBlock: case
id: equality-ignores-version
sources:
  - name: equality-ignores-version.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(a as @Drone, b as @Drone, c as @Drone, t as @Target) {
  emit Out(same: a = b, other: a = c, kind: a = t, less: a < c)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: a
          value: { type: ":Handle", value: "@Drone:7~2" }
        - name: b
          value: { type: ":Handle", value: "@Drone:7" }
        - name: c
          value: { type: ":Handle", value: "@Drone:8" }
        - name: t
          value: { type: ":Handle", value: "@Target:7" }
    local:
      - name: Out
        args:
          - name: same
            value: { type: ":Boolean", value: "true" }
          - name: other
            value: { type: ":Boolean", value: "false" }
          - name: kind
            value: { type: ":Boolean", value: "false" }
          - name: less
            value: { type: ":Nothing" }
```

---

## Test: a part-less attached type is identified by its root's id

An attached type without a part is one per root: `@Enemy:3` names the Enemy of the Drone 3 and equals itself across root versions, never
the root. `@root` gives the root without a version, `@id.root` its id, and `@id.part` is `nothing`. It orders by type name and
then the root's id.

### Case description

```yaml
gesBlock: case
id: partless-composite-identity
sources:
  - name: partless-composite-identity.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Brain as { aggro: :Number integer between 0 and 10 }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Enemy of :Brain attached to @Drone\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(enemy as @Enemy, later as @Enemy, plain as @Enemy, drone as @Drone, items) {
  emit Out(versions: enemy = later, root: enemy = drone, rootHandle: enemy.@root, rootId: enemy.@id.root, part: enemy.@id.part, text: plain as :Text, versionText: enemy as :Text, sorted: items[:sort ascending])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: enemy
          value: { type: ":Handle", value: "@Enemy:3~1" }
        - name: later
          value: { type: ":Handle", value: "@Enemy:3~2" }
        - name: plain
          value: { type: ":Handle", value: "@Enemy:3" }
        - name: drone
          value: { type: ":Handle", value: "@Drone:3" }
        - name: items
          value: { type: ":List", items: [{ type: ":Handle", value: "@Enemy:4" }, { type: ":Handle", value: "@Drone:3" }, { type: ":Handle", value: "@Enemy:3~2" }, { type: ":Handle", value: "@Drone:9" }] }
    local:
      - name: Out
        args:
          - name: versions
            value: { type: ":Boolean", value: "true" }
          - name: root
            value: { type: ":Boolean", value: "false" }
          - name: rootHandle
            value: { type: ":Handle", value: "@Drone:3" }
          - name: rootId
            value: { type: ":Number.int64", value: "3" }
          - name: part
            value: { type: ":Nothing" }
          - name: text
            value: { type: ":Text", value: "@Enemy:3" }
          - name: versionText
            value: { type: ":Text", value: "@Enemy:3~1" }
          - name: sorted
            value: { type: ":List", items: [{ type: ":Handle", value: "@Drone:3" }, { type: ":Handle", value: "@Drone:9" }, { type: ":Handle", value: "@Enemy:3~2" }, { type: ":Handle", value: "@Enemy:4" }] }
```

---

## Test: a keyed type has its own version

A type keyed by a root is identified by the root's id and its part and carries a version of its own after both:
`@Stats:3/7~12`. Versions do not take part in equality, a keyed handle never equals its root, and handles order by type,
then root id, then part. A Text part with `~` or `/` is quoted. *Since: Unreleased.*

### Case description

```yaml
gesBlock: case
id: keyed-identity
sources:
  - name: keyed-identity.ges
    program: main
handles:
  schemas: ["schema :Brain as { aggro: :Number integer between 0 and 10 }\nhandle @Enemy with id :Number integer between 0 and 99 versioned by revision max 1000\nhandle @Stats of :Brain keyed by @Enemy with part :Number integer between 0 and 9 versioned by revision\nhandle @Tag keyed by @Enemy with part :Text max 16\nhandle @Mind of :Brain keyed by @Enemy versioned by revision\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(stats as @Stats, later as @Stats, enemy as @Enemy, tag as @Tag, mind as @Mind, items) {
  emit Out(versions: stats = later, root: mind = enemy, version: stats.@version, rootHandle: stats.@root, rootId: stats.@id.root, part: stats.@id.part, tagPart: tag.@id.part, text: stats as :Text, tagText: tag as :Text, mindText: mind as :Text, sorted: items[:sort ascending])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: stats
          value: { type: ":Handle", value: "@Stats:3/7~12" }
        - name: later
          value: { type: ":Handle", value: "@Stats:3/7~13" }
        - name: enemy
          value: { type: ":Handle", value: "@Enemy:3~5" }
        - name: tag
          value: { type: ":Handle", value: "@Tag:3/'a~b'" }
        - name: mind
          value: { type: ":Handle", value: "@Mind:3~2" }
        - name: items
          value: { type: ":List", items: [{ type: ":Handle", value: "@Stats:4/0" }, { type: ":Handle", value: "@Stats:3/7~1" }, { type: ":Handle", value: "@Enemy:9" }, { type: ":Handle", value: "@Stats:3/2" }] }
    local:
      - name: Out
        args:
          - name: versions
            value: { type: ":Boolean", value: "true" }
          - name: root
            value: { type: ":Boolean", value: "false" }
          - name: version
            value: { type: ":Number.int64", value: "12" }
          - name: rootHandle
            value: { type: ":Handle", value: "@Enemy:3" }
          - name: rootId
            value: { type: ":Number.int64", value: "3" }
          - name: part
            value: { type: ":Number.int64", value: "7" }
          - name: tagPart
            value: { type: ":Text", value: "a~b" }
          - name: text
            value: { type: ":Text", value: "@Stats:3/7~12" }
          - name: tagText
            value: { type: ":Text", value: "@Tag:3/'a~b'" }
          - name: mindText
            value: { type: ":Text", value: "@Mind:3~2" }
          - name: sorted
            value: { type: ":List", items: [{ type: ":Handle", value: "@Enemy:9" }, { type: ":Handle", value: "@Stats:3/2" }, { type: ":Handle", value: "@Stats:3/7~1" }, { type: ":Handle", value: "@Stats:4/0" }] }
```

---

## Test: a state read resolves a document answer

A member other than the identity members reads the state; the resolver answers with a document naming the state schema.

### Case description

```yaml
gesBlock: case
id: state-read-document
sources:
  - name: state-read-document.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  emit Out(label: target.label, strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
          - name: strength
            value: { type: ":Number.int64", value: "42" }
```

---

## Test: a state read resolves a Record answer and `as :State`

The resolver answers with a Record of the state schema; `as :Contact` gives the whole state.

### Case description

```yaml
gesBlock: case
id: state-read-record
sources:
  - name: state-read-record.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Target:4", record: ":Record(\"Contact\", [label: 'Beta', strength: 7])" }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  let state be target as :Contact
  emit Out(label: state.label, isContact: state is :Contact, strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:4" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Beta" }
          - name: isContact
            value: { type: ":Boolean", value: "true" }
          - name: strength
            value: { type: ":Number.int64", value: "7" }
```

---

## Test: a missing object reads as nothing

Every state read of a missing object and its `as :State` give `nothing`.

### Case description

```yaml
gesBlock: case
id: state-missing
sources:
  - name: state-missing.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Target:9", missing: true }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  emit Out(label: target.label, state: target as :Contact, id: target.@id)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:9" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Nothing" }
          - name: state
            value: { type: ":Nothing" }
          - name: id
            value: { type: ":Number.int64", value: "9" }
```

---

## Test: one answer per object and handler invocation

Within one invocation every read of the same object uses the first answer; the next invocation reads again.

### Case description

```yaml
gesBlock: case
id: state-cache-per-invocation
sources:
  - name: state-cache-per-invocation.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 7\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  emit Out(first: target.strength, second: target.strength, label: target.label)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Seen | completion | |
| second | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Out
        args:
          - name: first
            value: { type: ":Number.int64", value: "42" }
          - name: second
            value: { type: ":Number.int64", value: "42" }
          - name: label
            value: { type: ":Text", value: "Alpha" }
  second:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Out
        args:
          - name: first
            value: { type: ":Number.int64", value: "7" }
          - name: second
            value: { type: ":Number.int64", value: "7" }
          - name: label
            value: { type: ":Text", value: "Beta" }
```

---

## Test: the state is checked against its schema

A document answer that does not fit the state schema fails with `runtime.invalidHandleState` and stops the handler.

### Case description

```yaml
gesBlock: case
id: state-defaults-applied
sources:
  - name: state-defaults-applied.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 420\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  emit Before()
  emit Out(strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Before
    diagnostics:
      - phase: runtime
        code: runtime.invalidHandleState
        symbol: "@Target:3"
        programName: "main"
        handlerName: "Seen(target)"
```

---

## Test: a document must name the state schema

A document whose header names another schema fails with `runtime.invalidHandleState`.

### Case description

```yaml
gesBlock: case
id: state-wrong-schema
sources:
  - name: state-wrong-schema.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Source)\ntext: 'x'\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  emit Out(strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    diagnostics:
      - phase: runtime
        code: runtime.invalidHandleState
        symbol: "@Target:3"
        programName: "main"
        handlerName: "Seen(target)"
```

---

## Test: a failing resolver stops the handler

A resolver that fails ends the read with `runtime.handleResolveFailed`; the next message runs normally.

### Case description

```yaml
gesBlock: case
id: resolver-failure
sources:
  - name: resolver-failure.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Target:3", fail: true }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  emit Out(strength: target.strength)
}
on Ping { emit Pong() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |
| ping | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Target:3"
        programName: "main"
        handlerName: "Seen(target)"
  ping:
    local:
      - name: Pong
```

---

## Test: a revision type takes the passed version

A handle without a version picks up the version the resolver passed for later reads, while `h.@version` keeps the carried one. A passed version that differs from the carried one fails with `runtime.handleVersionMismatch`.

### Case description

```yaml
gesBlock: case
id: revision-passed
sources:
  - name: revision-passed.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Drone:7", document: ":Schema(:DroneState)\naltitude: 120\ncallsign: 'Gnabblo'\n", version: { type: ":Number.int64", value: "3" } }
```

### Source code under test

```ges
module main
on Seen(drone as @Drone) {
  emit Out(altitude: drone.altitude, version: drone.@version)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| plain | Seen | completion | |
| carried | Seen | completion | |
| other | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  plain:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Number.int64", value: "120" }
          - name: version
            value: { type: ":Nothing" }
  carried:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7~3" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Number.int64", value: "120" }
          - name: version
            value: { type: ":Number.int64", value: "3" }
  other:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7~4" }
    diagnostics:
      - phase: runtime
        code: runtime.handleVersionMismatch
        symbol: "@Drone:7~4"
        programName: "main"
        handlerName: "Seen(drone)"
```

---

## Test: unchanged needs a held version

> **Since: Unreleased**

A resolver may answer `unchanged` only for a read whose asker holds a version of a versioned type
(specs/HostRuntime.md#unchanged-answers). A first read holds nothing, and a type without versions holds no version, so
both fail with `runtime.invalidHandleState` and stop the handler.

### Case description

```yaml
gesBlock: case
id: unchanged-without-held-version
sources:
  - name: unchanged-without-held-version.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Drone:7", unchanged: true }
    - { handle: "@Target:3", unchanged: true }
```

### Source code under test

```ges
module main
on Seen(drone as @Drone) {
  emit Before()
  emit Out(altitude: drone.altitude)
}
on Aimed(target as @Target) {
  emit Before()
  emit Out(strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| versioned | Seen | completion | |
| unversioned | Aimed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  versioned:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7" }
    local:
      - name: Before
    diagnostics:
      - phase: runtime
        code: runtime.invalidHandleState
        symbol: "@Drone:7"
        programName: "main"
        handlerName: "Seen(drone)"
  unversioned:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Before
    diagnostics:
      - phase: runtime
        code: runtime.invalidHandleState
        symbol: "@Target:3"
        programName: "main"
        handlerName: "Aimed(target)"
```

---

## Test: the host holds states across handlers

> **Since: Unreleased**

The host holds the state of a versioned type across handlers (specs/HostRuntime.md#state-cache): the first read of the
next handler passes its version, and an `unchanged` answer reads the held state. A type without versions is not held,
so its resolver cannot answer `unchanged`.

### Case description

```yaml
gesBlock: case
id: held-state-across-handlers
sources:
  - name: held-state-across-handlers.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Drone:7", document: ":Schema(:DroneState)\naltitude: 120\ncallsign: 'Gnabblo'\n", version: { type: ":Number.int64", value: "3" } }
    - { handle: "@Drone:7", unchanged: true }
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:3", unchanged: true }
```

### Source code under test

```ges
module main
on Seen(drone as @Drone) {
  emit Out(altitude: drone.altitude)
}
on Aimed(target as @Target) {
  emit Before()
  emit Out(strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Seen | completion | |
| held | Seen | completion | |
| unversioned | Aimed | completion | |
| unheld | Aimed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Number.int64", value: "120" }
  held:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Number.int64", value: "120" }
  unversioned:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Before
      - name: Out
        args:
          - name: strength
            value: { type: ":Number.int64", value: "42" }
  unheld:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Before
    diagnostics:
      - phase: runtime
        code: runtime.invalidHandleState
        symbol: "@Target:3"
        programName: "main"
        handlerName: "Aimed(target)"
```

---

## Test: an unversioned type passes no version

A resolver of a type without versions that passes a version is rejected at the call with an invalid argument; the error escapes the resolver, so the read fails with `runtime.handleResolveFailed`.

### Case description

```yaml
gesBlock: case
id: unversioned-passes-version
sources:
  - name: unversioned-passes-version.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n", version: { type: ":Number.int64", value: "1" } }
```

### Source code under test

```ges
module main
on Seen(target as @Target) {
  emit Out(strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Target:3"
        programName: "main"
        handlerName: "Seen(target)"
```

---

## Test: GES computes the content hash

The content hash of the state `label: 'Alpha', strength: 42` is `a2951261887894b7bc7f72d4af023c7b7576677f76283d8a524f2496b19cdc50`. A handle carrying it reads the state; one carrying another hash, or a passed version that differs, fails with `runtime.handleVersionMismatch`.

### Case description

```yaml
gesBlock: case
id: content-hash-computed
sources:
  - name: content-hash-computed.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Contacted:1", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Contacted:2", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Contacted:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Contacted:4", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n", version: { type: ":Bytes", value: "1111111111111111111111111111111111111111111111111111111111111111" } }
```

### Source code under test

```ges
module main
on Seen(contact as @Contacted) {
  emit Out(label: contact.label)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| plain | Seen | completion | |
| carried | Seen | completion | |
| stale | Seen | completion | |
| passed | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  plain:
    input:
      args:
        - name: contact
          value: { type: ":Handle", value: "@Contacted:1" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
  carried:
    input:
      args:
        - name: contact
          value: { type: ":Handle", value: "@Contacted:2~a2951261887894b7bc7f72d4af023c7b7576677f76283d8a524f2496b19cdc50" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
  stale:
    input:
      args:
        - name: contact
          value: { type: ":Handle", value: "@Contacted:3~0000000000000000000000000000000000000000000000000000000000000000" }
    diagnostics:
      - phase: runtime
        code: runtime.handleVersionMismatch
        symbol: "@Contacted:3~0000000000000000000000000000000000000000000000000000000000000000"
        programName: "main"
        handlerName: "Seen(contact)"
  passed:
    input:
      args:
        - name: contact
          value: { type: ":Handle", value: "@Contacted:4" }
    diagnostics:
      - phase: runtime
        code: runtime.handleVersionMismatch
        symbol: "@Contacted:4"
        programName: "main"
        handlerName: "Seen(contact)"
```

---

## Test: the content hash covers the normalized state

A Record answer with a binary64 strength hashes like the document with an integer one.

### Case description

```yaml
gesBlock: case
id: content-hash-normalized
sources:
  - name: content-hash-normalized.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Contacted:2", record: ":Record(\"Contact\", [label: 'Alpha', strength: 42.0])" }
```

### Source code under test

```ges
module main
on Seen(contact as @Contacted) {
  emit Out(strength: contact.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: contact
          value: { type: ":Handle", value: "@Contacted:2~a2951261887894b7bc7f72d4af023c7b7576677f76283d8a524f2496b19cdc50" }
    local:
      - name: Out
        args:
          - name: strength
            value: { type: ":Number.int64", value: "42" }
```

---

## Test: handles are Map keys

`[:map x by key]` keeps a handle key; `m[h]` and `h in m` look it up, with or without a version.

### Case description

```yaml
gesBlock: case
id: map-keys
sources:
  - name: map-keys.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(drones) {
  let byDrone be drones[:map d by d => d as :Text]
  let first be drones[:first]
  emit Out(count: byDrone[:count], found: byDrone[first], member: first in byDrone, keys: byDrone[:keys][:first] is @Drone)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: drones
          value: { type: ":List", items: [{ type: ":Handle", value: "@Drone:7~1" }, { type: ":Handle", value: "@Drone:2" }] }
    local:
      - name: Out
        args:
          - name: count
            value: { type: ":Number.int64", value: "2" }
          - name: found
            value: { type: ":Text", value: "@Drone:7~1" }
          - name: member
            value: { type: ":Boolean", value: "true" }
          - name: keys
            value: { type: ":Boolean", value: "true" }
```

---

## Test: handles sort and group by the key order

Text comes first, then handles by type name, integer ids numerically and Text ids in scalar order; a composite orders by its root and then its part. Grouping keeps handle keys.

### Case description

```yaml
gesBlock: case
id: sort-and-group-order
sources:
  - name: sort-and-group-order.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(items) {
  emit Out(sorted: items[:sort ascending], groups: items[:group by item => item][:keys])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: items
          value: { type: ":List", items: [{ type: ":Handle", value: "@Target:10" }, { type: ":Handle", value: "@RepoFile:b/z" }, { type: ":Handle", value: "@Drone:7~1" }, { type: ":Text", value: "x" }, { type: ":Handle", value: "@Target:9" }, { type: ":Handle", value: "@RepoFile:a/z" }, { type: ":Handle", value: "@RepoFile:b/a" }] }
    local:
      - name: Out
        args:
          - name: sorted
            value: { type: ":List", items: [{ type: ":Text", value: "x" }, { type: ":Handle", value: "@Drone:7~1" }, { type: ":Handle", value: "@RepoFile:a/z" }, { type: ":Handle", value: "@RepoFile:b/a" }, { type: ":Handle", value: "@RepoFile:b/z" }, { type: ":Handle", value: "@Target:9" }, { type: ":Handle", value: "@Target:10" }] }
          - name: groups
            value: { type: ":List", items: [{ type: ":Text", value: "x" }, { type: ":Handle", value: "@Drone:7~1" }, { type: ":Handle", value: "@RepoFile:a/z" }, { type: ":Handle", value: "@RepoFile:b/a" }, { type: ":Handle", value: "@RepoFile:b/z" }, { type: ":Handle", value: "@Target:9" }, { type: ":Handle", value: "@Target:10" }] }
```

---

## Test: a handle names a timer

A named timer per handle keeps one timer per object, so the second send replaces the first; a handle name differs from the Text name of its text form, which the pending-timer list shows quoted as `'@Drone:7'`.

### Case description

```yaml
gesBlock: case
id: timer-named-by-handle
sources:
  - name: timer-named-by-handle.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(drone as @Drone) {
  emit after 1s named drone Forget(drone: drone)
  emit after 1s named drone Forget(drone: drone)
  emit after 1s named (drone as :Text) Forget(drone: drone)
}
on Forget(drone) { emit Gone() }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7" }
    waiting: true
    pendingTimers:
      - { name: "@Drone:7", deadline: "1000000", period: "0", message: Forget, program: main, publish: false }
      - { name: "'@Drone:7'", deadline: "1000000", period: "0", message: Forget, program: main, publish: false }
    local:
      - { name: Forget, args: [{ name: drone, value: { type: ":Handle", value: "@Drone:7" } }] }
      - { name: Forget, args: [{ name: drone, value: { type: ":Handle", value: "@Drone:7" } }] }
      - { name: Forget, args: [{ name: drone, value: { type: ":Handle", value: "@Drone:7" } }] }
```

---

## Test: the text form uses the bare form whenever it applies

`as :Text` writes the [text form](../../../specs/Language.md#handle-text-form): a Text id or part is bare when it
consists of ASCII letters, digits, `.`, `_` and `-` and does not read as an integer, and is otherwise quoted with a
doubled quote inside. `parse` does not recognize handles, so the text stays Text and `parse strict` gives `nothing`.

### Case description

```yaml
gesBlock: case
id: text-form
sources:
  - name: text-form.ges
    program: main
handles:
  schemas: ["schema :Source as { text: :Text }\nschema :Composition as { name: :Text max 64 }\nhandle @Unit of :Composition with id :Text max 64\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Source attached to @Repository with part :Text max 256\nhandle @UnitSlot of :Composition attached to @Unit with part :Number integer between 0 and 16\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(bare as @Unit, spaced as @Unit, digits as @Unit, quoted as @Unit, file as @RepoFile, slot as @UnitSlot) {
  let text be bare as :Text
  emit Out(bare: text, spaced: spaced as :Text, digits: digits as :Text, quoted: quoted as :Text, file: file as :Text, slot: slot as :Text, parsed: parse text, strict: parse strict text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: bare
          value: { type: ":Handle", value: "@Unit:'drone.gnabblo'" }
        - name: spaced
          value: { type: ":Handle", value: "@Unit:'One Two'" }
        - name: digits
          value: { type: ":Handle", value: "@Unit:'7'" }
        - name: quoted
          value: { type: ":Handle", value: "@Unit:'it''s'" }
        - name: file
          value: { type: ":Handle", value: "@RepoFile:content~3f2a000000000000000000000000000000000001/'Tier 1/radar.gesd'" }
        - name: slot
          value: { type: ":Handle", value: "@UnitSlot:drone.gnabblo/1" }
    local:
      - name: Out
        args:
          - name: bare
            value: { type: ":Text", value: "@Unit:drone.gnabblo" }
          - name: spaced
            value: { type: ":Text", value: "@Unit:'One Two'" }
          - name: digits
            value: { type: ":Text", value: "@Unit:'7'" }
          - name: quoted
            value: { type: ":Text", value: "@Unit:'it''s'" }
          - name: file
            value: { type: ":Text", value: "@RepoFile:content~3f2a000000000000000000000000000000000001/'Tier 1/radar.gesd'" }
          - name: slot
            value: { type: ":Text", value: "@UnitSlot:drone.gnabblo/1" }
          - name: parsed
            value: { type: ":Text", value: "@Unit:drone.gnabblo" }
          - name: strict
            value: { type: ":Nothing" }
```

---

## Test: a part with a double slash is quoted

A bare part never starts with `/` and never contains `//`, which begins a comment in a document; such a part is quoted,
so `/` always separates the part.

### Case description

```yaml
gesBlock: case
id: text-form-part-slashes
sources:
  - name: text-form-part-slashes.ges
    program: main
handles:
  schemas: ["schema :Source as { text: :Text }\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Source attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Seen(double as @RepoFile, leading as @RepoFile, nested as @RepoFile) {
  emit Out(double: double as :Text, leading: leading as :Text, nested: nested as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: double
          value: { type: ":Handle", value: "@RepoFile:content/'Units//radar.gesd'" }
        - name: leading
          value: { type: ":Handle", value: "@RepoFile:content/'/Units/radar.gesd'" }
        - name: nested
          value: { type: ":Handle", value: "@RepoFile:content/Units/Tier1/radar.gesd" }
    local:
      - name: Out
        args:
          - name: double
            value: { type: ":Text", value: "@RepoFile:content/'Units//radar.gesd'" }
          - name: leading
            value: { type: ":Text", value: "@RepoFile:content/'/Units/radar.gesd'" }
          - name: nested
            value: { type: ":Text", value: "@RepoFile:content/Units/Tier1/radar.gesd" }
```

---

## Test: a state with free Map and List fields

A `:Map` or `:List` without an element type holds free data, which the state keeps as it is.

### Case description

```yaml
gesBlock: case
id: state-free-data
sources:
  - name: state-free-data.ges
    program: main
handles:
  schemas: ["schema :Bag as { label: :Text max 16, extra: :Map, items: :List }\nhandle @Bag of :Bag with id :Number integer between 0 and 9 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Bag:1", document: ":Schema(:Bag)\nlabel: 'kit'\nextra: [a: 1]\nitems: [2, 'b']\n" }
```

### Source code under test

```ges
module main
on Seen(bag as @Bag) {
  emit Out(label: bag.label, extra: bag.extra, items: bag.items)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: bag
          value: { type: ":Handle", value: "@Bag:1" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "kit" }
          - name: extra
            value: { type: ":Map", entries: [{ key: "a", value: { type: ":Number.int64", value: "1" } }] }
          - name: items
            value: { type: ":List", items: [{ type: ":Number.int64", value: "2" }, { type: ":Text", value: "b" }] }
```

---

## Test: a revision without a passed version takes the carried one

A resolver of a revision type that passes no version answers for the version the handle carries. A handle that
carries none fails with `runtime.invalidHandleState`, because no receiver could cache the state; a missing object
needs no version.

### Case description

```yaml
gesBlock: case
id: revision-carried-version
sources:
  - name: revision-carried-version.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Drone:8", document: ":Schema(:DroneState)\naltitude: 80\ncallsign: 'Pip'\n" }
    - { handle: "@Drone:9", missing: true }
```

### Source code under test

```ges
module main
on Seen(drone as @Drone) {
  emit Out(altitude: drone.altitude, version: drone.@version)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| carried | Seen | completion | |
| plain | Seen | completion | |
| missing | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  carried:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:8~5" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Number.int64", value: "80" }
          - name: version
            value: { type: ":Number.int64", value: "5" }
  plain:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:8" }
    diagnostics:
      - phase: runtime
        code: runtime.invalidHandleState
        symbol: "@Drone:8"
        programName: "main"
        handlerName: "Seen(drone)"
  missing:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:9" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Nothing" }
          - name: version
            value: { type: ":Nothing" }
```

---

## Test: a read without a static type needs no resolver

A state read or state cast of a value without a static handle type is not linked to a resolver. It resolves through
the type's resolver when the host registered one, and otherwise reads the object as missing without a fault.

### Case description

```yaml
gesBlock: case
id: untyped-read-without-resolver
sources:
  - name: untyped-read-without-resolver.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: [Drone]
  answers:
    - { handle: "@Drone:7", document: ":Schema(:DroneState)\naltitude: 120\ncallsign: 'Gnabblo'\n", version: { type: ":Number.int64", value: "3" } }
```

### Source code under test

```ges
module main
on Seen(drone, target) {
  let state be drone as :DroneState
  emit Out(altitude: drone.altitude, callsign: state.callsign, label: target.label, contact: target as :Contact)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7" }
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Number.int64", value: "120" }
          - name: callsign
            value: { type: ":Text", value: "Gnabblo" }
          - name: label
            value: { type: ":Nothing" }
          - name: contact
            value: { type: ":Nothing" }
```

---

## Test: the content hash applies defaults and leaves out computed fields

The state `reading: 21` of `:Gauge` applies the default `scale: 2` and leaves out the computed `doubled`, so its
content hash is SHA-256 over
`{"entries":[{"key":"reading","value":{"type":"Number","unit":"","value":"21"}},{"key":"scale","value":{"type":"Number","unit":"","value":"2"}}],"name":"Gauge","type":"Record"}`,
`517e7728d0de0905399794e338447197fd1c3030e3f1fbbdeffca1664c152d70`. A document that writes the default hashes the
same; one with another scale does not.

### Case description

```yaml
gesBlock: case
id: content-hash-default-and-computed
sources:
  - name: content-hash-default-and-computed.ges
    program: main
handles:
  schemas: ["schema :Gauge as { reading: :Number integer between 0 and 100, scale: :Number integer between 1 and 10 default 2, doubled: :Number computed by reading * scale }\nhandle @Meter of :Gauge with id :Number integer between 0 and 255 versioned by hash(#ges)\n"]
  answers:
    - { handle: "@Meter:1", document: ":Schema(:Gauge)\nreading: 21\n" }
    - { handle: "@Meter:2", document: ":Schema(:Gauge)\nreading: 21\nscale: 2\n" }
    - { handle: "@Meter:3", document: ":Schema(:Gauge)\nreading: 21\nscale: 3\n" }
```

### Source code under test

```ges
module main
on Seen(meter as @Meter) {
  emit Out(reading: meter.reading, scale: meter.scale)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| defaulted | Seen | completion | |
| written | Seen | completion | |
| other | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  defaulted:
    input:
      args:
        - name: meter
          value: { type: ":Handle", value: "@Meter:1~517e7728d0de0905399794e338447197fd1c3030e3f1fbbdeffca1664c152d70" }
    local:
      - name: Out
        args:
          - name: reading
            value: { type: ":Number.int64", value: "21" }
          - name: scale
            value: { type: ":Number.int64", value: "2" }
  written:
    input:
      args:
        - name: meter
          value: { type: ":Handle", value: "@Meter:2~517e7728d0de0905399794e338447197fd1c3030e3f1fbbdeffca1664c152d70" }
    local:
      - name: Out
        args:
          - name: reading
            value: { type: ":Number.int64", value: "21" }
          - name: scale
            value: { type: ":Number.int64", value: "2" }
  other:
    input:
      args:
        - name: meter
          value: { type: ":Handle", value: "@Meter:3~517e7728d0de0905399794e338447197fd1c3030e3f1fbbdeffca1664c152d70" }
    diagnostics:
      - phase: runtime
        code: runtime.handleVersionMismatch
        symbol: "@Meter:3~517e7728d0de0905399794e338447197fd1c3030e3f1fbbdeffca1664c152d70"
        programName: "main"
        handlerName: "Seen(meter)"
```

---

## Test: ResolveRef turns refs into versions

The host's `ResolveRef` asks the type's resolver for the version a ref names and returns the handle with it: a
revision for `@Drone`, a SHA-256 for the content hash type `@Contacted` and, through the composite type's own
resolver, the root's SHA-1 for `@RepoFile`. A handle without a ref returns unchanged. A resolver that knows no such
ref yields no handle; one that throws, has no answer or returns a version of the wrong kind fails with
`runtime.handleResolveFailed`. The resolved handle reads its state like any other.

### Case description

```yaml
gesBlock: case
id: resolve-ref
sources:
  - name: resolve-ref.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { ref: "@Drone:7~#live", version: { type: ":Number.int64", value: "5" } }
    - { ref: "@Drone:7~#gone", missing: true }
    - { ref: "@Drone:7~'v1'", fail: true }
    - { ref: "@Drone:7~#wrong", version: { type: ":Bytes", value: "00" } }
    - { ref: "@Contacted:4~#live", version: { type: ":Bytes", value: "a2951261887894b7bc7f72d4af023c7b7576677f76283d8a524f2496b19cdc50" } }
    - { ref: "@RepoFile:content~#main/Units/radar.gesd", version: { type: ":Bytes", value: "3f2a000000000000000000000000000000000001" } }
    - { handle: "@Drone:7", document: ":Schema(:DroneState)\naltitude: 120\ncallsign: 'Gnabblo'\n" }
    - { handle: "@Drone:9", missing: true }
  resolveRefs: ["@Drone:7~#live", "@Drone:7~#gone", "@Drone:7~'v1'", "@Drone:7~#unknown", "@Drone:7~#wrong", "@Drone:7~3", "@Contacted:4~#live", "@RepoFile:content~#main/Units/radar.gesd"]
```

### Source code under test

```ges
module main
on Seen(drone as @Drone) {
  emit Out(altitude: drone.altitude, version: drone.@version)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| resolved | Seen | completion | |
| missing | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
resolvedRefs:
  - ref: "@Drone:7~#live"
    value: { type: ":Handle", value: "@Drone:7~5" }
  - ref: "@Drone:7~#gone"
    value: { type: ":Nothing" }
  - ref: "@Drone:7~'v1'"
    error: { phase: runtime, code: runtime.handleResolveFailed, symbol: "@Drone:7~'v1'" }
  - ref: "@Drone:7~#unknown"
    error: { phase: runtime, code: runtime.handleResolveFailed, symbol: "@Drone:7~#unknown" }
  - ref: "@Drone:7~#wrong"
    error: { phase: runtime, code: runtime.handleResolveFailed, symbol: "@Drone:7~#wrong" }
  - ref: "@Drone:7~3"
    value: { type: ":Handle", value: "@Drone:7~3" }
  - ref: "@Contacted:4~#live"
    value: { type: ":Handle", value: "@Contacted:4~a2951261887894b7bc7f72d4af023c7b7576677f76283d8a524f2496b19cdc50" }
  - ref: "@RepoFile:content~#main/Units/radar.gesd"
    value: { type: ":Handle", value: "@RepoFile:content~3f2a000000000000000000000000000000000001/Units/radar.gesd" }
steps:
  resolved:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7~5" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Number.int64", value: "120" }
          - name: version
            value: { type: ":Number.int64", value: "5" }
  missing:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:9" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Nothing" }
          - name: version
            value: { type: ":Nothing" }
```

---

## Test: Receive rejects a handle with a ref

A ref never reaches the VM. Receive rejects an input whose argument holds a handle with a ref with
`wire.unresolvedRef` before enqueuing it, naming the message and argument, so no handler runs; the next input is
received normally.

### Case description

```yaml
gesBlock: case
id: receive-rejects-ref
sources:
  - name: receive-rejects-ref.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  answers:
    - { handle: "@Drone:7", document: ":Schema(:DroneState)\naltitude: 120\ncallsign: 'Gnabblo'\n" }
```

### Source code under test

```ges
module main
on Seen(drone as @Drone) {
  emit Out(altitude: drone.altitude)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| ref | Seen | completion | |
| plain | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  ref:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7~#live" }
    accepted: false
    rejection: { phase: wire, code: wire.unresolvedRef, path: Seen.drone }
  plain:
    input:
      args:
        - name: drone
          value: { type: ":Handle", value: "@Drone:7~5" }
    local:
      - name: Out
        args:
          - name: altitude
            value: { type: ":Number.int64", value: "120" }
```

---

## Test: a projected handle reads only its view

A parameter of type `@Unit(:UnitDisplay)` reads the fields of `:UnitDisplay`. The resolver may answer the full state
or a Record of the projection or of a wider one; the host narrows it, so `as :UnitDisplay` gives the view,
`as :UnitLabel` a narrower one and `is @Unit(:UnitLabel)` holds. The handle's text form carries no projection
([projections](../../../specs/Language.md#projections)).

### Case description

```yaml
gesBlock: case
id: projected-reads
sources:
  - name: projected-reads.ges
    program: main
handles:
  schemas: ["schema :Composition as { name: :Text max 32, icon: :Text max 16, mass: :Number integer between 0 and 1000, label: :Text max 8 }\nprojection :UnitDisplay of :Composition as { name, icon, label }\nprojection :UnitLabel of :UnitDisplay as { label }\nhandle @Unit of :Composition with id :Number integer between 0 and 255\nhandle @Squad of :Composition with id :Number integer between 0 and 255\n"]
  answers:
    - { handle: "@Unit:3", record: ":Record(\"Composition\", [name: 'Radar tower', icon: 'radar', mass: 400, label: 'RT'])" }
    - { handle: "@Unit:4", record: ":Record(\"UnitDisplay\", [name: 'Radar tower', icon: 'radar', label: 'RT'])" }
```

### Source code under test

```ges
module main
on Listed(unit as @Unit(:UnitDisplay)) {
  emit Out(name: unit.name, label: unit.label, view: unit as :UnitDisplay, narrow: unit as :UnitLabel, isLabel: unit is @Unit(:UnitLabel), text: unit as :Text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| full | Listed | completion | |
| projected | Listed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  full:
    input:
      args:
        - name: unit
          value: { type: ":Handle", value: "@Unit:3" }
    local:
      - name: Out
        args:
          - name: name
            value: { type: ":Text", value: "Radar tower" }
          - name: label
            value: { type: ":Text", value: "RT" }
          - name: view
            value: { type: ":UnitDisplay", entries: [{ key: name, value: { type: ":Text", value: "Radar tower" } }, { key: icon, value: { type: ":Text", value: "radar" } }, { key: label, value: { type: ":Text", value: "RT" } }] }
          - name: narrow
            value: { type: ":UnitLabel", entries: [{ key: label, value: { type: ":Text", value: "RT" } }] }
          - name: isLabel
            value: { type: ":Boolean", value: true }
          - name: text
            value: { type: ":Text", value: "@Unit:3" }
  projected:
    input:
      args:
        - name: unit
          value: { type: ":Handle", value: "@Unit:4" }
    local:
      - name: Out
        args:
          - name: name
            value: { type: ":Text", value: "Radar tower" }
          - name: label
            value: { type: ":Text", value: "RT" }
          - name: view
            value: { type: ":UnitDisplay", entries: [{ key: name, value: { type: ":Text", value: "Radar tower" } }, { key: icon, value: { type: ":Text", value: "radar" } }, { key: label, value: { type: ":Text", value: "RT" } }] }
          - name: narrow
            value: { type: ":UnitLabel", entries: [{ key: label, value: { type: ":Text", value: "RT" } }] }
          - name: isLabel
            value: { type: ":Boolean", value: true }
          - name: text
            value: { type: ":Text", value: "@Unit:4" }

```

---

## Test: a handle the party may not see reads as missing

A resolver that answers `SetNotVisible` makes every state read give `nothing`, as for a missing object, and the host
reports `runtime.handleNotVisible` to its observer once per read without ending the handler.

### Case description

```yaml
gesBlock: case
id: not-visible
sources:
  - name: not-visible.ges
    program: main
handles:
  schemas: ["schema :Composition as { name: :Text max 32, icon: :Text max 16, mass: :Number integer between 0 and 1000, label: :Text max 8 }\nprojection :UnitDisplay of :Composition as { name, icon, label }\nprojection :UnitLabel of :UnitDisplay as { label }\nhandle @Unit of :Composition with id :Number integer between 0 and 255\nhandle @Squad of :Composition with id :Number integer between 0 and 255\n"]
  answers:
    - { handle: "@Unit:5", notVisible: true }
```

### Source code under test

```ges
module main
on Listed(unit as @Unit(:UnitDisplay)) {
  emit Out(name: unit.name, view: unit as :UnitDisplay, id: unit.@id)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| hidden | Listed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  hidden:
    input:
      args:
        - name: unit
          value: { type: ":Handle", value: "@Unit:5" }
    local:
      - name: Out
        args:
          - name: name
            value: { type: ":Nothing" }
          - name: view
            value: { type: ":Nothing" }
          - name: id
            value: { type: ":Number.int64", value: "5" }
    diagnostics:
      - phase: runtime
        code: runtime.handleNotVisible
        symbol: "@Unit:5"

```

---

## Test: each alternative of a union keeps its own view

A union of projected handle types binds a handle to the view of the alternative it matches; a member both views have
reads through that view.

### Case description

```yaml
gesBlock: case
id: projected-union
sources:
  - name: projected-union.ges
    program: main
handles:
  schemas: ["schema :Composition as { name: :Text max 32, icon: :Text max 16, mass: :Number integer between 0 and 1000, label: :Text max 8 }\nprojection :UnitDisplay of :Composition as { name, icon, label }\nprojection :UnitLabel of :UnitDisplay as { label }\nhandle @Unit of :Composition with id :Number integer between 0 and 255\nhandle @Squad of :Composition with id :Number integer between 0 and 255\n"]
  answers:
    - { handle: "@Unit:3", record: ":Record(\"Composition\", [name: 'Radar tower', icon: 'radar', mass: 400, label: 'RT'])" }
    - { handle: "@Squad:3", record: ":Record(\"Composition\", [name: 'Radar tower', icon: 'radar', mass: 400, label: 'RT'])" }
```

### Source code under test

```ges
module main
on Listed(item as @Unit(:UnitLabel) | @Squad(:UnitDisplay)) {
  emit Out(label: item.label, label2: item as :UnitLabel, display: item as :UnitDisplay)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| unit | Listed | completion | |
| squad | Listed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  unit:
    input:
      args:
        - name: item
          value: { type: ":Handle", value: "@Unit:3" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "RT" }
          - name: label2
            value: { type: ":UnitLabel", entries: [{ key: label, value: { type: ":Text", value: "RT" } }] }
          - name: display
            value: { type: ":Nothing" }
  squad:
    input:
      args:
        - name: item
          value: { type: ":Handle", value: "@Squad:3" }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "RT" }
          - name: label2
            value: { type: ":UnitLabel", entries: [{ key: label, value: { type: ":Text", value: "RT" } }] }
          - name: display
            value: { type: ":UnitDisplay", entries: [{ key: name, value: { type: ":Text", value: "Radar tower" } }, { key: icon, value: { type: ":Text", value: "radar" } }, { key: label, value: { type: ":Text", value: "RT" } }] }

```

---

## Test: a message cannot widen a view

Sending a projected handle to a handler that reads a wider view binds `nothing` there: the receiving check gives no
view the handle's projection does not narrow. A handler of the same or a narrower view reads it.

### Case description

```yaml
gesBlock: case
id: emit-keeps-view
sources:
  - name: emit-keeps-view.ges
    program: main
handles:
  schemas: ["schema :Composition as { name: :Text max 32, icon: :Text max 16, mass: :Number integer between 0 and 1000, label: :Text max 8 }\nprojection :UnitDisplay of :Composition as { name, icon, label }\nprojection :UnitLabel of :UnitDisplay as { label }\nhandle @Unit of :Composition with id :Number integer between 0 and 255\nhandle @Squad of :Composition with id :Number integer between 0 and 255\n"]
  answers:
    - { handle: "@Unit:3", record: ":Record(\"Composition\", [name: 'Radar tower', icon: 'radar', mass: 400, label: 'RT'])" }
```

### Source code under test

```ges
module main
on Listed(unit as @Unit(:UnitDisplay)) {
  emit Wide(unit: unit)
}
on Wide(unit as @Unit) {
  emit Out(unit: unit, mass: unit.mass)
}
on Wide(unit as @Unit(:UnitLabel)) {
  emit Out(unit: unit, label: unit.label)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| sent | Listed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  sent:
    input:
      args:
        - name: unit
          value: { type: ":Handle", value: "@Unit:3" }
    local:
      - name: Wide
        args:
          - name: unit
            value: { type: ":Handle", value: "@Unit:3" }
      - name: Out
        args:
          - name: unit
            value: { type: ":Nothing" }
          - name: mass
            value: { type: ":Nothing" }
      - name: Out
        args:
          - name: unit
            value: { type: ":Handle", value: "@Unit:3" }
          - name: label
            value: { type: ":Text", value: "RT" }
```

---

## Test: a Record of the state projects to a view

`c as :UnitDisplay` on a Record of `:Composition` or of a projection between them gives the Record of the view; any
other value gives `nothing`. The cast reads no object, but like a state read it links to the host's registration of a
handle type with that projection.

### Case description

```yaml
gesBlock: case
id: record-projection
sources:
  - name: record-projection.ges
    program: main
handles:
  schemas: ["schema :Composition as { name: :Text max 32, icon: :Text max 16, mass: :Number integer between 0 and 1000, label: :Text max 8 }\nprojection :UnitDisplay of :Composition as { name, icon, label }\nprojection :UnitLabel of :UnitDisplay as { label }\nhandle @Unit of :Composition with id :Number integer between 0 and 255\nhandle @Squad of :Composition with id :Number integer between 0 and 255\n"]
```

### Source code under test

```ges
module main
on Shown(item, other) {
  emit Out(view: item as :UnitDisplay, label: item as :UnitLabel, other: other as :UnitDisplay)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| shown | Shown | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  shown:
    input:
      args:
        - name: item
          value: { type: ":Composition", entries: [{ key: name, value: { type: ":Text", value: "Radar tower" } }, { key: icon, value: { type: ":Text", value: "radar" } }, { key: mass, value: { type: ":Number.int64", value: "400" } }, { key: label, value: { type: ":Text", value: "RT" } }] }
        - name: other
          value: { type: ":Number.int64", value: "5" }
    local:
      - name: Out
        args:
          - name: view
            value: { type: ":UnitDisplay", entries: [{ key: name, value: { type: ":Text", value: "Radar tower" } }, { key: icon, value: { type: ":Text", value: "radar" } }, { key: label, value: { type: ":Text", value: "RT" } }] }
          - name: label
            value: { type: ":UnitLabel", entries: [{ key: label, value: { type: ":Text", value: "RT" } }] }
          - name: other
            value: { type: ":Nothing" }

```

---

## Test: a batch keeps each element's projection

A List of a full handle and a projected one resolves in groups of type, projection and part shape
([batches](../../../specs/HostRuntime.md#handles)): reading the full element resolves it without the projected one,
whose valid answer, a Record of `:UnitDisplay`, would not pass the full view.

### Case description

```yaml
gesBlock: case
id: batch-keeps-projection
sources:
  - name: batch-keeps-projection.ges
    program: main
handles:
  schemas: ["schema :Composition as { name: :Text max 32, icon: :Text max 16, mass: :Number integer between 0 and 1000, label: :Text max 8 }\nprojection :UnitDisplay of :Composition as { name, icon, label }\nhandle @Unit of :Composition with id :Number integer between 0 and 255\n"]
  answers:
    - { handle: "@Unit:3", record: ":Record(\"Composition\", [name: 'Radar tower', icon: 'radar', mass: 400, label: 'RT'])" }
    - { handle: "@Unit:4", record: ":Record(\"UnitDisplay\", [name: 'Depot', icon: 'box', label: 'DP'])" }
```

### Source code under test

```ges
module main
on Listed(full as @Unit, shown as @Unit(:UnitDisplay)) {
  emit Pair(units: [full, shown])
}
on Pair(units as :List) {
  let first be units[1]
  let second be units[2]
  emit Out(first: first.name, second: second.name)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| pair | Listed | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  pair:
    input:
      args:
        - name: full
          value: { type: ":Handle", value: "@Unit:3" }
        - name: shown
          value: { type: ":Handle", value: "@Unit:4" }
    local:
      - name: Pair
        args:
          - name: units
            value: { type: ":List", items: [{ type: ":Handle", value: "@Unit:3" }, { type: ":Handle", value: "@Unit:4" }] }
      - name: Out
        args:
          - name: first
            value: { type: ":Text", value: "Radar tower" }
          - name: second
            value: { type: ":Text", value: "Depot" }
```

---

## Test: a resolved argument holds the message until its state is current

A cache resolver answers pending: the message waits outside the queue, and so does every later message of its route. Once the answer arrives the host releases them in route order, and the handler reads the current state.

### Case description

```yaml
gesBlock: case
id: resolved-held-until-current
sources:
  - name: resolved-held-until-current.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  caches: [Target]
  answers:
    - { handle: "@Target:3", pending: true }
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target resolved) {
  emit Out(label: target.label, resolved: target.@resolved, missing: target.@missing)
}
on Ping() {
  emit Pong()
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |
| ping | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
      route: { source: 1, route: 0, latest: false }
    waiting: true
    local: []
  ping:
    input:
      route: { source: 1, route: 0, latest: false }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
          - name: resolved
            value: { type: ":Boolean", value: "true" }
          - name: missing
            value: { type: ":Boolean", value: "false" }
      - name: Pong
```

---

## Test: an unrouted held message does not hold back others

Without a route a held message waits alone: a later message is queued at once and its handlers run first.

### Case description

```yaml
gesBlock: case
id: resolved-unrouted-held
sources:
  - name: resolved-unrouted-held.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  caches: [Target]
  answers:
    - { handle: "@Target:3", pending: true }
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target resolved) {
  emit Out(label: target.label)
}
on Ping() {
  emit Pong()
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |
| ping | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    waiting: true
    local: []
  ping:
    local:
      - name: Pong
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
```

---

## Test: the latest message of a route replaces a held one

With latest-replaces a message drops the held messages of its route and signature; the dropped message is reported as discarded.

### Case description

```yaml
gesBlock: case
id: resolved-latest-replaces
sources:
  - name: resolved-latest-replaces.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  caches: [Target]
  answers:
    - { handle: "@Target:3", pending: true }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 7\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target resolved) {
  emit Out(label: target.label)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Seen | completion | |
| second | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
      route: { source: 1, route: 2, latest: true }
    waiting: true
    local: []
  second:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:4" }
      route: { source: 1, route: 2, latest: true }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Beta" }
    trace:
      - event: discarded
        id: "1"
      - event: dispatchStarted
        id: "2"
        message: { name: Seen, args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(target)"
      - event: emit
        id: "0"
        message: { name: Out, args: [{ name: label, value: { type: ":Text", value: "Beta" } }] }
        accepted: false
      - event: dispatchCompleted
        id: "2"
        message: { name: Seen, args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(target)"
```

---

## Test: the latest message of a route replaces a held one in a full queue

The replacement happens before the queue limit is checked, so a replacing message finds room even when the held message fills the queue.

### Case description

```yaml
gesBlock: case
id: resolved-latest-replaces-full-queue
sources:
  - name: resolved-latest-replaces-full-queue.ges
    program: main
runtimeLimits:
  maxQueuedMessages: 1
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  caches: [Target]
  answers:
    - { handle: "@Target:3", pending: true }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 7\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target resolved) {
  emit Out(label: target.label)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Seen | completion | |
| second | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
      route: { source: 1, route: 2, latest: true }
    waiting: true
    local: []
  second:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:4" }
      route: { source: 1, route: 2, latest: true }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Beta" }
    trace:
      - event: discarded
        id: "1"
      - event: dispatchStarted
        id: "2"
        message: { name: Seen, args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(target)"
      - event: emit
        id: "0"
        message: { name: Out, args: [{ name: label, value: { type: ":Text", value: "Beta" } }] }
        accepted: false
      - event: dispatchCompleted
        id: "2"
        message: { name: Seen, args: [{ name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(target)"
```

---

## Test: replacing the only waiting message releases the resolved messages after it

A latest message that drops the only waiting message of its route, whose arrival is never reported, releases the resolved messages of other signatures held behind it, in their order, before it is admitted.

### Case description

```yaml
gesBlock: case
id: resolved-latest-replaces-releases-route
sources:
  - name: resolved-latest-replaces-releases-route.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  caches: [Target]
  answers:
    - { handle: "@Target:3", stalled: true }
    - { handle: "@Target:4", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 7\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target resolved) {
  emit Out(label: target.label)
}
on Note(text as :Text) {
  emit Out(label: text)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Seen | completion | |
| second | Note | completion | |
| third | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
      route: { source: 1, route: 2, latest: true }
    waiting: true
    local: []
  second:
    input:
      args:
        - name: text
          value: { type: ":Text", value: "Alpha" }
      route: { source: 1, route: 2, latest: true }
    waiting: true
    local: []
  third:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:4" }
      route: { source: 1, route: 2, latest: true }
    local:
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Alpha" }
      - name: Out
        args:
          - name: label
            value: { type: ":Text", value: "Beta" }
```

---

## Test: a missing resolved argument skips only its handler

When a `resolved` argument is missing the handlers that mark it do not run and are reported as skipped; the other handlers of the message run.

### Case description

```yaml
gesBlock: case
id: resolved-missing-skips
sources:
  - name: resolved-missing-skips.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  answers:
    - { handle: "@Target:9", missing: true }
```

### Source code under test

```ges
module main
on Seen(target as @Target resolved) {
  emit Out(label: target.label)
}
on Seen(target as @Target) {
  emit Other(id: target.@id, missing: target.@missing)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:9" }
    local:
      - name: Other
        args:
          - name: id
            value: { type: ":Number.int64", value: "9" }
          - name: missing
            value: { type: ":Boolean", value: "true" }
    trace:
      - event: dispatchSkipped
        id: "1"
        message: { name: Seen, args: [{ name: target, value: { type: ":Handle", value: "@Target:9" } }] }
        signatureId: "Seen(target)"
        argument: 0
      - event: dispatchStarted
        id: "1"
        message: { name: Seen, args: [{ name: target, value: { type: ":Handle", value: "@Target:9" } }] }
        signatureId: "Seen(target)"
      - event: emit
        id: "0"
        message: { name: Other, args: [{ name: id, value: { type: ":Number.int64", value: "9" } }, { name: missing, value: { type: ":Boolean", value: "true" } }] }
        accepted: false
      - event: dispatchCompleted
        id: "1"
        message: { name: Seen, args: [{ name: target, value: { type: ":Handle", value: "@Target:9" } }] }
        signatureId: "Seen(target)"
```

---

## Test: a cache resolver failing at receive skips only its handlers

A cache resolver that fails while a message is received does not escape `Receive` and drops nothing: each handler that marks the argument `resolved` records `runtime.handleResolveFailed` and is skipped, naming the argument's position; the other handlers run and the route continues.

### Case description

```yaml
gesBlock: case
id: resolved-cache-failure-skips
sources:
  - name: resolved-cache-failure-skips.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  caches: [Target]
  answers:
    - { handle: "@Target:4", fail: true }
```

### Source code under test

```ges
module main
on Seen(note as :Text, target as @Target resolved) {
  emit Out(label: target.label)
}
on Seen(note as :Text, target as @Target) {
  emit Other(note: note)
}
on Ping() {
  emit Pong()
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |
| ping | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: note
          value: { type: ":Text", value: "n" }
        - name: target
          value: { type: ":Handle", value: "@Target:4" }
      route: { source: 1, route: 0, latest: false }
    local:
      - name: Other
        args:
          - name: note
            value: { type: ":Text", value: "n" }
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Target:4"
        programName: "main"
        handlerName: "Seen(note,target)"
    trace:
      - event: diagnostic
        diagnostic: { phase: runtime, code: runtime.handleResolveFailed, symbol: "@Target:4", programName: main, handlerName: "Seen(note,target)" }
      - event: dispatchSkipped
        id: "1"
        message: { name: Seen, args: [{ name: note, value: { type: ":Text", value: "n" } }, { name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(note,target)"
        argument: 1
      - event: dispatchStarted
        id: "1"
        message: { name: Seen, args: [{ name: note, value: { type: ":Text", value: "n" } }, { name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(note,target)"
      - event: emit
        id: "0"
        message: { name: Other, args: [{ name: note, value: { type: ":Text", value: "n" } }] }
        accepted: false
      - event: dispatchCompleted
        id: "1"
        message: { name: Seen, args: [{ name: note, value: { type: ":Text", value: "n" } }, { name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(note,target)"
  ping:
    input:
      route: { source: 1, route: 0, latest: false }
    local:
      - name: Pong
```

---

## Test: an authoritative resolver failing at dispatch skips only its handlers

An authoritative resolver that fails for a `resolved` argument records the failure for each handler that marks it and skips that handler; the other handlers run.

### Case description

```yaml
gesBlock: case
id: resolved-authoritative-failure-skips
sources:
  - name: resolved-authoritative-failure-skips.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  answers:
    - { handle: "@Target:4", fail: true }
```

### Source code under test

```ges
module main
on Seen(note as :Text, target as @Target resolved) {
  emit Out(label: target.label)
}
on Seen(note as :Text, target as @Target) {
  emit Other(note: note)
}
on Ping() {
  emit Pong()
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |
| ping | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: note
          value: { type: ":Text", value: "n" }
        - name: target
          value: { type: ":Handle", value: "@Target:4" }
      route: { source: 1, route: 0, latest: false }
    local:
      - name: Other
        args:
          - name: note
            value: { type: ":Text", value: "n" }
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Target:4"
        programName: "main"
        handlerName: "Seen(note,target)"
    trace:
      - event: diagnostic
        diagnostic: { phase: runtime, code: runtime.handleResolveFailed, symbol: "@Target:4", programName: main, handlerName: "Seen(note,target)" }
      - event: dispatchSkipped
        id: "1"
        message: { name: Seen, args: [{ name: note, value: { type: ":Text", value: "n" } }, { name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(note,target)"
        argument: 1
      - event: dispatchStarted
        id: "1"
        message: { name: Seen, args: [{ name: note, value: { type: ":Text", value: "n" } }, { name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(note,target)"
      - event: emit
        id: "0"
        message: { name: Other, args: [{ name: note, value: { type: ":Text", value: "n" } }] }
        accepted: false
      - event: dispatchCompleted
        id: "1"
        message: { name: Seen, args: [{ name: note, value: { type: ":Text", value: "n" } }, { name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(note,target)"
  ping:
    input:
      route: { source: 1, route: 0, latest: false }
    local:
      - name: Pong
```

---

## Test: a message whose handlers are all skipped counts as delivered

When the resolver fails for every handler of a message, each is skipped and the message still counts as delivered, so no `undeliverable` handler runs.

### Case description

```yaml
gesBlock: case
id: resolved-all-skipped-delivered
sources:
  - name: resolved-all-skipped-delivered.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  resolvers: [Target]
  caches: [Target]
  answers:
    - { handle: "@Target:4", fail: true }
```

### Source code under test

```ges
module main
on Seen(note as :Text, target as @Target resolved) {
  emit Out(label: target.label)
}
on undeliverable as rejected {
  emit Unexpected()
}
on Ping() {
  emit Pong()
}
on Pong() {}
on Unexpected() {}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seen | Seen | completion | |
| ping | Ping | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  seen:
    input:
      args:
        - name: note
          value: { type: ":Text", value: "n" }
        - name: target
          value: { type: ":Handle", value: "@Target:4" }
      route: { source: 1, route: 0, latest: false }
    local: []
    diagnostics:
      - phase: runtime
        code: runtime.handleResolveFailed
        symbol: "@Target:4"
        programName: "main"
        handlerName: "Seen(note,target)"
    trace:
      - event: diagnostic
        diagnostic: { phase: runtime, code: runtime.handleResolveFailed, symbol: "@Target:4", programName: main, handlerName: "Seen(note,target)" }
      - event: dispatchSkipped
        id: "1"
        message: { name: Seen, args: [{ name: note, value: { type: ":Text", value: "n" } }, { name: target, value: { type: ":Handle", value: "@Target:4" } }] }
        signatureId: "Seen(note,target)"
        argument: 1
  ping:
    input:
      route: { source: 1, route: 0, latest: false }
    local:
      - name: Pong
```

---

## Test: all handlers of a message read one resolved state

An authoritative resolver answers a `resolved` argument once per message; every handler of the message reads that state, and the next message reads again.

### Case description

```yaml
gesBlock: case
id: resolved-shared-snapshot
sources:
  - name: resolved-shared-snapshot.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nhandle @Target of :Contact with id :Number integer between 0 and 65535\n"]
  answers:
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Alpha'\nstrength: 42\n" }
    - { handle: "@Target:3", document: ":Schema(:Contact)\nlabel: 'Beta'\nstrength: 7\n" }
```

### Source code under test

```ges
module main
on Seen(target as @Target resolved) {
  emit First(strength: target.strength)
}
on Seen(target as @Target resolved) {
  emit Second(strength: target.strength)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| first | Seen | completion | |
| second | Seen | completion | |

### Expectation

```yaml
gesBlock: expect
steps:
  first:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: First
        args:
          - name: strength
            value: { type: ":Number.int64", value: "42" }
      - name: Second
        args:
          - name: strength
            value: { type: ":Number.int64", value: "42" }
  second:
    input:
      args:
        - name: target
          value: { type: ":Handle", value: "@Target:3" }
    local:
      - name: First
        args:
          - name: strength
            value: { type: ":Number.int64", value: "7" }
      - name: Second
        args:
          - name: strength
            value: { type: ":Number.int64", value: "7" }
```
