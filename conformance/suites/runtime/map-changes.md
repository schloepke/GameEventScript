---
formatVersion: 1
suiteId: "runtime.map-changes"
title: "Changed Maps"
kind: scriptApi
level: scenario
categories: [conformance]
tags: [maps]
---

# Changed Maps

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

A changed Map holds the entries [collection union, intersection and subtraction](../../../specs/Language.md) give, and the Maps it
comes from stay as they are. That a runtime may share what both hold never shows.

---

## Test: keys the Map has take the values on the right

One key, several and all of them; the Map on the left keeps its values, and a change of a change starts from the changed one.

### Case description

```yaml
gesBlock: case
id: existing-keys
sources:
  - name: existing-keys.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let map be [d: 4, a: 1, c: 3, b: 2]
  let one be map | [c: 30]
  let several be map | [d: 40, a: 10]
  let all be map | [a: 5, b: 6, c: 7, d: 8]
  let again be one | [c: 31] | [a: 11]
  emit Out(one: one as :Text, several: several as :Text, all: all as :Text, again: again as :Text, after: one as :Text, map: map as :Text, count: again[:count])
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: one, value: { type: ":Text", value: '[a: 1, b: 2, c: 30, d: 4]' } }
          - { name: several, value: { type: ":Text", value: '[a: 10, b: 2, c: 3, d: 40]' } }
          - { name: all, value: { type: ":Text", value: '[a: 5, b: 6, c: 7, d: 8]' } }
          - { name: again, value: { type: ":Text", value: '[a: 11, b: 2, c: 31, d: 4]' } }
          - { name: after, value: { type: ":Text", value: '[a: 1, b: 2, c: 30, d: 4]' } }
          - { name: map, value: { type: ":Text", value: '[a: 1, b: 2, c: 3, d: 4]' } }
          - { name: count, value: { type: ":Number.int64", value: "4" } }
```

---

## Test: new keys stand in the order of all keys

New keys come before, between and behind those of the Map, alone and beside keys it has; keys order by Unicode scalar values, so upper case and an empty key come first.

### Case description

```yaml
gesBlock: case
id: new-keys
sources:
  - name: new-keys.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let map be [b: 1, d: 2]
  let odd be parse '["": 5, "Z": 6, "ä": 7]'
  emit Out(
    first: (map | [a: 9]) as :Text, middle: (map | [c: 9]) as :Text, last: (map | [f: 9]) as :Text,
    mixed: (map | [a: 7, b: 8, c: 9, f: 10]) as :Text, odd: (map | odd) as :Text, reversed: (odd | map)[:keys] as :Text, map: map as :Text
  )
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: first, value: { type: ":Text", value: '[a: 9, b: 1, d: 2]' } }
          - { name: middle, value: { type: ":Text", value: '[b: 1, c: 9, d: 2]' } }
          - { name: last, value: { type: ":Text", value: '[b: 1, d: 2, f: 9]' } }
          - { name: mixed, value: { type: ":Text", value: '[a: 7, b: 8, c: 9, d: 2, f: 10]' } }
          - { name: odd, value: { type: ":Text", value: '["": 5, "Z": 6, b: 1, d: 2, "ä": 7]' } }
          - { name: reversed, value: { type: ":Text", value: '["", "Z", "b", "d", "ä"]' } }
          - { name: map, value: { type: ":Text", value: '[b: 1, d: 2]' } }
```

---

## Test: one instruction changes Maps of different keys

The same change finds its key at another place in each Map, adds it to one that lacks it and finds it again; so does a change by a Map in a variable.

### Case description

```yaml
gesBlock: case
id: one-instruction
sources:
  - name: one-instruction.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let rows be [[speed: 1], [armour: 7, speed: 2], [speed: 3, zoom: 1], [armour: 8], [:], [armour: 9, speed: 4], [speed: 5]]
  let patches be [[speed: 1], [armour: 2], [crew: 3], [:]]
  emit Out(
    changed: rows[:select row => row | [speed: 0]] as :Text,
    patched: patches[:select patch => [armour: 1, speed: 1] | patch] as :Text,
    rows: rows as :Text
  )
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: changed, value: { type: ":Text", value: '[[speed: 0], [armour: 7, speed: 0], [speed: 0, zoom: 1], [armour: 8, speed: 0], [speed: 0], [armour: 9, speed: 0], [speed: 0]]' } }
          - { name: patched, value: { type: ":Text", value: '[[armour: 1, speed: 1], [armour: 2, speed: 1], [armour: 1, crew: 3, speed: 1], [armour: 1, speed: 1]]' } }
          - { name: rows, value: { type: ":Text", value: '[[speed: 1], [armour: 7, speed: 2], [speed: 3, zoom: 1], [armour: 8], [:], [armour: 9, speed: 4], [speed: 5]]' } }
```

---

## Test: Texts and Tags of one name change one entry

A key read from Text, made in a Map or written in a literal is the same key, whether its name is short, longer than ten characters or no Tag name at all.

### Case description

```yaml
gesBlock: case
id: texts-and-tags
sources:
  - name: texts-and-tags.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let map be [a: 1, contactabc: 2, contactabcd: 3]
  let made be [#a, "contactabcd"][:map key by key => 9]
  let read be parse '["contactabc": 8, "contactabce": 7, "Upper": 6]'
  emit Out(
    made: (map | made) as :Text, read: (map | read) as :Text, back: (read | map) as :Text, both: (map | made | read)[#contactabcd],
    flags: (map | [#a, "contactabce", "a", "contactabce", #b]) as :Text, less: (map - #contactabcd - "a") as :Text, few: (map & [#a, "contactabcd", "a", #b]) as :Text
  )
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: made, value: { type: ":Text", value: '[a: 9, contactabc: 2, contactabcd: 9]' } }
          - { name: read, value: { type: ":Text", value: '["Upper": 6, a: 1, contactabc: 8, contactabcd: 3, contactabce: 7]' } }
          - { name: back, value: { type: ":Text", value: '["Upper": 6, a: 1, contactabc: 2, contactabcd: 3, contactabce: 7]' } }
          - { name: both, value: { type: ":Number.int64", value: "9" } }
          - { name: flags, value: { type: ":Text", value: '[a: 1, b: true, contactabc: 2, contactabcd: 3, contactabce: true]' } }
          - { name: less, value: { type: ":Text", value: '[contactabc: 2]' } }
          - { name: few, value: { type: ":Text", value: '[a: 1, contactabcd: 3]' } }
```

---

## Test: nothing is a value of an entry, not its end

A key whose new value is `nothing` stays in the Map; an empty Map changes nothing, and a change of an empty Map is the other one.

### Case description

```yaml
gesBlock: case
id: nothing-and-empty
sources:
  - name: nothing-and-empty.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let map be [a: 1, b: 2]
  let gone be map | [a: nothing]
  emit Out(
    gone: gone as :Text, member: #a in gone, fallback: gone.a default 5, back: (gone | [a: 3]) as :Text, added: (map | [c: nothing])[:count],
    right: (map | [:]) as :Text, left: ([:] | map) as :Text, none: ([:] | [:]) as :Text, invalid: map | nothing, equal: (map | [:]) = map
  )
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: gone, value: { type: ":Text", value: '[a: nothing, b: 2]' } }
          - { name: member, value: { type: ":Boolean", value: true } }
          - { name: fallback, value: { type: ":Number.int64", value: "5" } }
          - { name: back, value: { type: ":Text", value: '[a: 3, b: 2]' } }
          - { name: added, value: { type: ":Number.int64", value: "3" } }
          - { name: right, value: { type: ":Text", value: '[a: 1, b: 2]' } }
          - { name: left, value: { type: ":Text", value: '[a: 1, b: 2]' } }
          - { name: none, value: { type: ":Text", value: '[:]' } }
          - { name: invalid, value: { type: ":Nothing" } }
          - { name: equal, value: { type: ":Boolean", value: true } }
```

---

## Test: a change replaces a nested value as a whole

The new value is not merged into the old one, and the other nested values stay.

### Case description

```yaml
gesBlock: case
id: nested
sources:
  - name: nested.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let map be [list: [1, [2]], inner: [x: 1, y: 2], number: 3]
  let changed be map | [inner: [x: 5]]
  let deeper be map | [inner: map.inner | [x: 5]]
  emit Out(changed: changed as :Text, deeper: deeper as :Text, flat: (map | [list: 0, inner: 0]) as :Text, wrapped: ([a: 1, b: 2] | [a: map]) as :Text, map: map as :Text)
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: changed, value: { type: ":Text", value: '[inner: [x: 5], list: [1, [2]], number: 3]' } }
          - { name: deeper, value: { type: ":Text", value: '[inner: [x: 5, y: 2], list: [1, [2]], number: 3]' } }
          - { name: flat, value: { type: ":Text", value: '[inner: 0, list: 0, number: 3]' } }
          - { name: wrapped, value: { type: ":Text", value: '[a: [inner: [x: 1, y: 2], list: [1, [2]], number: 3], b: 2]' } }
          - { name: map, value: { type: ":Text", value: '[inner: [x: 1, y: 2], list: [1, [2]], number: 3]' } }
```

---

## Test: taking entries away leaves the rest in order

Subtraction and intersection by a Map, a List of keys that repeat and one key, with none, some and all of the keys found.

### Case description

```yaml
gesBlock: case
id: fewer-entries
sources:
  - name: fewer-entries.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let map be [a: 1, b: 2, c: 3, d: 4]
  emit Out(
    one: (map - [c: 9]) as :Text, two: (map - ["d", #a, #a, "x"]) as :Text, none: (map - "x") as :Text, all: (map - map) as :Text,
    kept: (map & [b: 9, d: 9, f: 9]) as :Text, same: (map & (map | [b: 7])) as :Text, listed: (map & ["d", "d", #a]) as :Text, apart: (map & [x: 1]) as :Text, map: map as :Text
  )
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: one, value: { type: ":Text", value: '[a: 1, b: 2, d: 4]' } }
          - { name: two, value: { type: ":Text", value: '[b: 2, c: 3]' } }
          - { name: none, value: { type: ":Text", value: '[a: 1, b: 2, c: 3, d: 4]' } }
          - { name: all, value: { type: ":Text", value: '[:]' } }
          - { name: kept, value: { type: ":Text", value: '[b: 2, d: 4]' } }
          - { name: same, value: { type: ":Text", value: '[a: 1, b: 2, c: 3, d: 4]' } }
          - { name: listed, value: { type: ":Text", value: '[a: 1, d: 4]' } }
          - { name: apart, value: { type: ":Text", value: '[:]' } }
          - { name: map, value: { type: ":Text", value: '[a: 1, b: 2, c: 3, d: 4]' } }
```

---

## Test: a large Map takes many changes

Three hundred keys, changed by one, by every second one, by all and by as many new ones, and by a fold that changes one entry again and again.

### Case description

```yaml
gesBlock: case
id: many-entries
sources:
  - name: many-entries.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let map be :Range(1, 300)[:map n by ("k" + (1000 + n)) => n]
  let half be :Range(1, 150)[:map n by ("k" + (1000 + 2 * n)) => 0]
  let fresh be :Range(1, 300)[:map n by ("k" + (1000 + n) + "x") => 1]
  let folded be :Range(1, 50)[:fold acc be map, n => acc | [k1007: acc.k1007 + n]]
  emit Out(
    one: (map | [k1300: 0])[:values][:sum], half: (map | half)[:values][:sum], over: (half | map)[:values][:sum], twice: (map | map)[:values][:sum],
    fresh: (map | fresh)[:count], second: (map | fresh)[:keys][2], folded: folded.k1007, map: map[:values][:sum], rest: (map - half)[:count], common: (map & half)[:count]
  )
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
    input: { args: [] }
    local:
      - name: Out
        args:
          - { name: one, value: { type: ":Number.int64", value: "44850" } }
          - { name: half, value: { type: ":Number.int64", value: "22500" } }
          - { name: over, value: { type: ":Number.int64", value: "45150" } }
          - { name: twice, value: { type: ":Number.int64", value: "45150" } }
          - { name: fresh, value: { type: ":Number.int64", value: "600" } }
          - { name: second, value: { type: ":Text", value: 'k1001x' } }
          - { name: folded, value: { type: ":Number.int64", value: "1282" } }
          - { name: map, value: { type: ":Number.int64", value: "45150" } }
          - { name: rest, value: { type: ":Number.int64", value: "150" } }
          - { name: common, value: { type: ":Number.int64", value: "150" } }
```

---

## Test: a union merges Text keys and handle keys

Text keys stand first and handles follow in handle order. A handle on the right replaces an equal one on the left with its value and its version; both Maps stay as they are.

### Case description

```yaml
gesBlock: case
id: handle-union
sources:
  - name: handle-union.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(old, new, other) {
  let map be [["b", 1], [old, 2]][:map entry by entry[1] => entry[2]]
  let changes be [[new, 3], [other, 4], ["a", 5]][:map entry by entry[1] => entry[2]]
  let both be map | changes
  let back be changes | map
  emit Out(
    both: both as :Text, seven: both[old], two: both[other], member: other in both, version: both[:keys][4].@version, texts: (map | [b: 6, c: 7]) as :Text,
    back: back as :Text, backVersion: back[:keys][4].@version, unchanged: (map | [:]) as :Text, map: map as :Text, changes: changes as :Text
  )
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
        - { name: old, value: { type: ":Handle", value: "@Drone:7~1" } }
        - { name: new, value: { type: ":Handle", value: "@Drone:7~2" } }
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
    local:
      - name: Out
        args:
          - { name: both, value: { type: ":Text", value: '[a: 5, b: 1, @Drone:2: 4, @Drone:7~2: 3]' } }
          - { name: seven, value: { type: ":Number.int64", value: "3" } }
          - { name: two, value: { type: ":Number.int64", value: "4" } }
          - { name: member, value: { type: ":Boolean", value: "true" } }
          - { name: version, value: { type: ":Number.int64", value: "2" } }
          - { name: texts, value: { type: ":Text", value: '[b: 6, c: 7, @Drone:7~1: 2]' } }
          - { name: back, value: { type: ":Text", value: '[a: 5, b: 1, @Drone:2: 4, @Drone:7~1: 2]' } }
          - { name: backVersion, value: { type: ":Number.int64", value: "1" } }
          - { name: unchanged, value: { type: ":Text", value: '[b: 1, @Drone:7~1: 2]' } }
          - { name: map, value: { type: ":Text", value: '[b: 1, @Drone:7~1: 2]' } }
          - { name: changes, value: { type: ":Text", value: '[a: 5, @Drone:2: 4, @Drone:7~2: 3]' } }
```

---

## Test: a handle key and the Text of its characters are different keys

A Text with the characters of a handle neither replaces, keeps nor removes the entry of the handle, and a handle not that of the Text.

### Case description

```yaml
gesBlock: case
id: handle-and-text
sources:
  - name: handle-and-text.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(other) {
  let map be [[other, 1], ["a", 2]][:map entry by entry[1] => entry[2]]
  let texts be [["@Drone:2", 3]][:map entry by entry[1] => entry[2]]
  let both be map | texts
  let name be texts[:keys][:first]
  emit Out(
    both: both as :Text, handle: both[other], text: name in both, common: (map & texts) as :Text, rest: (map - texts) as :Text, restHandle: (map - texts)[other],
    withoutText: (both - "@Drone:2") as :Text, withoutHandle: (both - other) as :Text, listed: (both & ["@Drone:2"]) as :Text, unlisted: (both - ["@Drone:2"]) as :Text
  )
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
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
    local:
      - name: Out
        args:
          - { name: both, value: { type: ":Text", value: '["@Drone:2": 3, a: 2, @Drone:2: 1]' } }
          - { name: handle, value: { type: ":Number.int64", value: "1" } }
          - { name: text, value: { type: ":Boolean", value: "true" } }
          - { name: common, value: { type: ":Text", value: '[:]' } }
          - { name: rest, value: { type: ":Text", value: '[a: 2, @Drone:2: 1]' } }
          - { name: restHandle, value: { type: ":Number.int64", value: "1" } }
          - { name: withoutText, value: { type: ":Text", value: '[a: 2, @Drone:2: 1]' } }
          - { name: withoutHandle, value: { type: ":Text", value: '["@Drone:2": 3, a: 2]' } }
          - { name: listed, value: { type: ":Text", value: '["@Drone:2": 3]' } }
          - { name: unlisted, value: { type: ":Text", value: '[a: 2, @Drone:2: 1]' } }
```

---

## Test: a constant Text key with the characters of a handle

A constant key is a Text also where it starts with `@` and an uppercase letter or a digit: it compiles, finds no handle key and reads
`nothing` on every Map, Record and handle, exactly like the same key in a variable.

### Case description

```yaml
gesBlock: case
id: constant-handle-text
sources:
  - name: constant-handle-text.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
constant $name be "@Drone:2"
record :Row as { a: :Number }
on Go(other, file as @RepoFile) {
  let map be [[other, 1], ["a", 2]][:map entry by entry[1] => entry[2]]
  let texts be [["@Drone:2", 3], ["@Drone", 4], ["@9", 5], ["@", 6]][:map entry by entry[1] => entry[2]]
  let key be texts[:keys][3]
  let row be :Row(a: 1)
  let none be nothing
  let files be ["@Repository"][1]
  emit Out(
    handles: [map["@Drone:2"], map["@Drone"], map["@9"], map["@"], map[$name], map["a"], map[other]] as :Text,
    texts: [texts["@Drone:2"], texts["@Drone"], texts["@9"], texts["@"], texts[$name], texts[key]] as :Text,
    others: [row["@Drone:2"], none["@Drone:2"], [1]["@Drone:2"], "x"["@Drone:2"], other["@Drone:2"], other["@Repository"]] as :Text,
    attached: [file["@Repository"], file["@Drone:2"], file[$name], file[files]] as :Text, root: file.@root
  )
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
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
        - { name: file, value: { type: ":Handle", value: "@RepoFile:r/p" } }
    local:
      - name: Out
        args:
          - { name: handles, value: { type: ":Text", value: '[nothing, nothing, nothing, nothing, nothing, 2, 1]' } }
          - { name: texts, value: { type: ":Text", value: '[nothing, nothing, nothing, nothing, nothing, nothing]' } }
          - { name: others, value: { type: ":Text", value: '[nothing, nothing, nothing, nothing, nothing, nothing]' } }
          - { name: attached, value: { type: ":Text", value: '[nothing, nothing, nothing, nothing]' } }
          - { name: root, value: { type: ":Handle", value: "@Repository:r" } }
```

---

## Test: intersection and subtraction keep the handle keys on the left

Both compare handles without their versions and keep the keys and values of the Map on the left.

### Case description

```yaml
gesBlock: case
id: handle-intersect-subtract
sources:
  - name: handle-intersect-subtract.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(old, new, other, target) {
  let map be [["a", 1], ["b", 2], [old, 3], [target, 4]][:map entry by entry[1] => entry[2]]
  let right be [["b", 5], [new, 6], [other, 7]][:map entry by entry[1] => entry[2]]
  let common be map & right
  let rest be map - right
  emit Out(
    common: common as :Text, seven: common[new], version: common[:keys][2].@version, rest: rest as :Text, target: rest[target], gone: old in rest,
    all: (map & map) as :Text, none: (map - map) as :Text, texts: (map - [a: 1]) as :Text, map: map as :Text, right: right as :Text
  )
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
        - { name: old, value: { type: ":Handle", value: "@Drone:7~1" } }
        - { name: new, value: { type: ":Handle", value: "@Drone:7~2" } }
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
        - { name: target, value: { type: ":Handle", value: "@Target:1" } }
    local:
      - name: Out
        args:
          - { name: common, value: { type: ":Text", value: '[b: 2, @Drone:7~1: 3]' } }
          - { name: seven, value: { type: ":Number.int64", value: "3" } }
          - { name: version, value: { type: ":Number.int64", value: "1" } }
          - { name: rest, value: { type: ":Text", value: '[a: 1, @Target:1: 4]' } }
          - { name: target, value: { type: ":Number.int64", value: "4" } }
          - { name: gone, value: { type: ":Boolean", value: "false" } }
          - { name: all, value: { type: ":Text", value: '[a: 1, b: 2, @Drone:7~1: 3, @Target:1: 4]' } }
          - { name: none, value: { type: ":Text", value: '[:]' } }
          - { name: texts, value: { type: ":Text", value: '[b: 2, @Drone:7~1: 3, @Target:1: 4]' } }
          - { name: map, value: { type: ":Text", value: '[a: 1, b: 2, @Drone:7~1: 3, @Target:1: 4]' } }
          - { name: right, value: { type: ":Text", value: '[b: 5, @Drone:2: 7, @Drone:7~2: 6]' } }
```

---

## Test: a list of keys may hold handles

A handle in the List means the handle key, beside Texts and Tags. A flag is added under the handle itself, the last of equal ones, and an entry already there keeps its key and value. Any other item gives `nothing`.

### Case description

```yaml
gesBlock: case
id: handle-key-lists
sources:
  - name: handle-key-lists.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(old, new, other, target) {
  let map be [["a", 1], [old, 2]][:map entry by entry[1] => entry[2]]
  let added be map | [new, target, #b, "a"]
  emit Out(
    added: added as :Text, flag: added[target], seven: added[new], repeated: ([a: 1] | [old, new]) as :Text, plain: ([a: 1] | [other])[other], first: ([:] | [other]) as :Text,
    listed: (added & [new, #a, other]) as :Text, unlisted: (added - [new, #a, other]) as :Text, plainListed: ([a: 1] & [other]) as :Text, plainUnlisted: ([a: 1] - [other]) as :Text,
    invalidUnion: map | [old, 5], invalidIntersection: map & [old, 5], invalidSubtraction: map - [old, 5], map: map as :Text
  )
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
        - { name: old, value: { type: ":Handle", value: "@Drone:7~1" } }
        - { name: new, value: { type: ":Handle", value: "@Drone:7~2" } }
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
        - { name: target, value: { type: ":Handle", value: "@Target:1" } }
    local:
      - name: Out
        args:
          - { name: added, value: { type: ":Text", value: '[a: 1, b: true, @Drone:7~1: 2, @Target:1: true]' } }
          - { name: flag, value: { type: ":Boolean", value: "true" } }
          - { name: seven, value: { type: ":Number.int64", value: "2" } }
          - { name: repeated, value: { type: ":Text", value: '[a: 1, @Drone:7~2: true]' } }
          - { name: plain, value: { type: ":Boolean", value: "true" } }
          - { name: first, value: { type: ":Text", value: '[@Drone:2: true]' } }
          - { name: listed, value: { type: ":Text", value: '[a: 1, @Drone:7~1: 2]' } }
          - { name: unlisted, value: { type: ":Text", value: '[b: true, @Target:1: true]' } }
          - { name: plainListed, value: { type: ":Text", value: '[:]' } }
          - { name: plainUnlisted, value: { type: ":Text", value: '[a: 1]' } }
          - { name: invalidUnion, value: { type: ":Nothing" } }
          - { name: invalidIntersection, value: { type: ":Nothing" } }
          - { name: invalidSubtraction, value: { type: ":Nothing" } }
          - { name: map, value: { type: ":Text", value: '[a: 1, @Drone:7~1: 2]' } }
```

---

## Test: a handle is taken away from a Map

`map - handle` removes the entry of the handle, whatever its version, and leaves a Map without it as it is.

### Case description

```yaml
gesBlock: case
id: handle-subtract-one
sources:
  - name: handle-subtract-one.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(old, new, other) {
  let map be [["a", 1], [old, 2], [other, 3]][:map entry by entry[1] => entry[2]]
  let rest be map - new
  emit Out(rest: rest as :Text, gone: old in rest, kept: rest[other], text: (map - "a") as :Text, tag: (map - #a)[old], absent: (rest - old) as :Text, last: (rest - #a - other) as :Text, plain: ([a: 1] - old) as :Text, map: map as :Text)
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
        - { name: old, value: { type: ":Handle", value: "@Drone:7~1" } }
        - { name: new, value: { type: ":Handle", value: "@Drone:7~2" } }
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
    local:
      - name: Out
        args:
          - { name: rest, value: { type: ":Text", value: '[a: 1, @Drone:2: 3]' } }
          - { name: gone, value: { type: ":Boolean", value: "false" } }
          - { name: kept, value: { type: ":Number.int64", value: "3" } }
          - { name: text, value: { type: ":Text", value: '[@Drone:2: 3, @Drone:7~1: 2]' } }
          - { name: tag, value: { type: ":Number.int64", value: "2" } }
          - { name: absent, value: { type: ":Text", value: '[a: 1, @Drone:2: 3]' } }
          - { name: last, value: { type: ":Text", value: '[:]' } }
          - { name: plain, value: { type: ":Text", value: '[a: 1]' } }
          - { name: map, value: { type: ":Text", value: '[a: 1, @Drone:2: 3, @Drone:7~1: 2]' } }
```

---

## Test: combined sources treat handle keys like the operators

`:union`, `:intersect` and `:difference` apply the operand rules of the infix operators, standalone and as the source of a further selector, which iterates the values in key order.

### Case description

```yaml
gesBlock: case
id: handle-combined-sources
sources:
  - name: handle-combined-sources.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(old, new, other) {
  let map be [["@Drone:2", 1], [old, 2]][:map entry by entry[1] => entry[2]]
  let right be [[new, 3], [other, 4], ["a", 5]][:map entry by entry[1] => entry[2]]
  let last be [["z", 6], [other, 7]][:map entry by entry[1] => entry[2]]
  emit Out(
    union: [:union map, right, last] as :Text, unionValues: [:union map, right, last][:select value => value] as :Text, flagValues: [:union map, [other, new, #a]][:select value => value] as :Text,
    intersect: [:intersect map, right] as :Text, intersectValues: [:intersect map, right][:select value => value] as :Text, listedValues: [:intersect map, [new, other]][:select value => value] as :Text,
    difference: [:difference map, right] as :Text, differenceValues: [:difference map, right][:select value => value] as :Text, handleValues: [:difference map, new][:select value => value] as :Text,
    invalid: [:union map, [old, 5]][:select value => value]
  )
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
        - { name: old, value: { type: ":Handle", value: "@Drone:7~1" } }
        - { name: new, value: { type: ":Handle", value: "@Drone:7~2" } }
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
    local:
      - name: Out
        args:
          - { name: union, value: { type: ":Text", value: '["@Drone:2": 1, a: 5, z: 6, @Drone:2: 7, @Drone:7~2: 3]' } }
          - { name: unionValues, value: { type: ":Text", value: '[1, 5, 6, 7, 3]' } }
          - { name: flagValues, value: { type: ":Text", value: '[1, true, true, 2]' } }
          - { name: intersect, value: { type: ":Text", value: '[@Drone:7~1: 2]' } }
          - { name: intersectValues, value: { type: ":Text", value: '[2]' } }
          - { name: listedValues, value: { type: ":Text", value: '[2]' } }
          - { name: difference, value: { type: ":Text", value: '["@Drone:2": 1]' } }
          - { name: differenceValues, value: { type: ":Text", value: '[1]' } }
          - { name: handleValues, value: { type: ":Text", value: '[1]' } }
          - { name: invalid, value: { type: ":Nothing" } }
```

---

## Test: two names for an entry keep a handle key

`for key, value in map[:entries]` binds the handle, as `entry.key` does, so the key finds its entry again.

### Case description

```yaml
gesBlock: case
id: handle-entry-names
sources:
  - name: handle-entry-names.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(old, other) {
  let map be [["a", 1], [old, 2], [other, 3]][:map entry by entry[1] => entry[2]]
  let again be map[:entries][:map key, value by key => value]
  emit Out(kinds: map[:entries][:select key, value => key is @Drone] as :Text, found: map[:entries][:select key, value => map[key]] as :Text, again: again as :Text, version: map[:entries][:select key, value => key][3].@version)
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
        - { name: old, value: { type: ":Handle", value: "@Drone:7~1" } }
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
    local:
      - name: Out
        args:
          - { name: kinds, value: { type: ":Text", value: '[false, true, true]' } }
          - { name: found, value: { type: ":Text", value: '[1, 3, 2]' } }
          - { name: again, value: { type: ":Text", value: '[a: 1, @Drone:2: 3, @Drone:7~1: 2]' } }
          - { name: version, value: { type: ":Number.int64", value: "1" } }
```

---

## Test: any and all of several handles are looked up

`:contains any` and `:contains all` look for each handle among the handle keys, like `in`.

### Case description

```yaml
gesBlock: case
id: handle-contains-several
sources:
  - name: handle-contains-several.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(old, new, other) {
  let map be [["a", 1], [old, 2], ["@Drone:2", 3]][:map entry by entry[1] => entry[2]]
  emit Out(any: map[:contains any [other, new]], none: map[:contains any [other]], all: map[:contains all [new, "a", #a]], missing: map[:contains all [new, other]])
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
        - { name: old, value: { type: ":Handle", value: "@Drone:7~1" } }
        - { name: new, value: { type: ":Handle", value: "@Drone:7~2" } }
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
    local:
      - name: Out
        args:
          - { name: any, value: { type: ":Boolean", value: "true" } }
          - { name: none, value: { type: ":Boolean", value: "false" } }
          - { name: all, value: { type: ":Boolean", value: "true" } }
          - { name: missing, value: { type: ":Boolean", value: "false" } }
```

---

## Test: Records compare handle keys without their versions

The fields a Record takes from a Map with handle keys compare like the entries of the Map.

### Case description

```yaml
gesBlock: case
id: handle-record-equality
sources:
  - name: handle-record-equality.ges
    program: main
handles:
  schemas: ["schema :Contact as { label: :Text max 16, strength: :Number integer between 0 and 100 }\nschema :DroneState as { altitude: :Number integer between 0 and 1000, callsign: :Text max 16 }\nschema :Source as { text: :Text }\nhandle @Drone of :DroneState with id :Number integer between 0 and 255 versioned by revision max 1000\nhandle @Target of :Contact with id :Number integer between 0 and 65535\nhandle @Contacted of :Contact with id :Number integer between 0 and 65535 versioned by hash(#ges)\nhandle @Repository of :Source with id :Text max 64 versioned by hash(#sha1)\nhandle @RepoFile of :Contact attached to @Repository with part :Text max 256\n"]
  resolvers: []
```

### Source code under test

```ges
module main
on Go(old, new, other) {
  let left be [["a", 1], [old, 2]][:map entry by entry[1] => entry[2]]
  let right be [["a", 1], [new, 2]][:map entry by entry[1] => entry[2]]
  let text be [["@Drone:2", other]][:map entry by entry[1] => entry[2]]
  let handle be [[other, other]][:map entry by entry[1] => entry[2]]
  let pairs be [:Record("Pair", left), :Record("Pair", handle)]
  emit Out(
    maps: left = right, records: :Record("Pair", left) = :Record("Pair", right), textMaps: text = handle, textRecords: :Record("Pair", text) = :Record("Pair", handle),
    listed: :Record("Pair", right) in pairs, textListed: :Record("Pair", text) in pairs, distinct: (pairs + :Record("Pair", right))[:distinct][:count]
  )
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
        - { name: old, value: { type: ":Handle", value: "@Drone:7~1" } }
        - { name: new, value: { type: ":Handle", value: "@Drone:7~2" } }
        - { name: other, value: { type: ":Handle", value: "@Drone:2" } }
    local:
      - name: Out
        args:
          - { name: maps, value: { type: ":Boolean", value: "true" } }
          - { name: records, value: { type: ":Boolean", value: "true" } }
          - { name: textMaps, value: { type: ":Boolean", value: "false" } }
          - { name: textRecords, value: { type: ":Boolean", value: "false" } }
          - { name: listed, value: { type: ":Boolean", value: "true" } }
          - { name: textListed, value: { type: ":Boolean", value: "false" } }
          - { name: distinct, value: { type: ":Number.int64", value: "2" } }
```
