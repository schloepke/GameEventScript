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
