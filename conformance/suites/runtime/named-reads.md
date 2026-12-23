---
formatVersion: 1
suiteId: "runtime.named-reads"
title: "Reads by name"
kind: scriptApi
level: scenario
categories: [conformance]
tags: [maps, records]
---

# Reads by name

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

One expression reads Maps and Records of different keys in turn. What it found before, which a runtime may remember to look
there first, never changes what it finds next ([collections](../../../specs/Language.md)).

---

## Test: one instruction reads layouts in turn

`speed` stands at another place in each Map and Record, is missing in one and names nothing in a Number or a Text; the constant name, the constant key and the key in a variable read the same.

### Case description

```yaml
gesBlock: case
id: layouts-in-turn
sources:
  - name: layouts-in-turn.ges
    program: main
```

### Source code under test

```ges
module main
record :Slow as { name: :Text, speed: :Number }
record :Fast as { armour: :Number, crew: :Number, name: :Text, speed: :Number }
on Go {
  let key be "speed"
  let tag be #speed
  let rows be [
    [speed: 1], [armour: 7, speed: 2], [speed: 3], [speed: 4], :Slow(name: "a", speed: 5), [armour: 8, crew: 2], 6, "speed",
    :Fast(armour: 1, crew: 2, name: "b", speed: 7), :Slow(name: "c", speed: 8), :Record("Slow", [speed: 9]), [zoom: 1, speed: 10]
  ]
  emit Out(
    name: rows[:select row => row.speed] as :Text,
    literal: rows[:select row => row["speed"]] as :Text,
    text: rows[:select row => row[key]] as :Text,
    tag: rows[:select row => row[tag]] as :Text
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
          - { name: name, value: { type: ":Text", value: '[1, 2, 3, 4, 5, nothing, nothing, nothing, 7, 8, 9, 10]' } }
          - { name: literal, value: { type: ":Text", value: '[1, 2, 3, 4, 5, nothing, nothing, nothing, 7, 8, 9, 10]' } }
          - { name: text, value: { type: ":Text", value: '[1, 2, 3, 4, 5, nothing, nothing, nothing, 7, 8, 9, 10]' } }
          - { name: tag, value: { type: ":Text", value: '[1, 2, 3, 4, 5, nothing, nothing, nothing, 7, 8, 9, 10]' } }
```

---

## Test: a missing key is found when it appears

The first Maps lack the key or hold it elsewhere, the later ones have it, and the last one lacks it again; a stored `nothing` reads like a missing key, but the key is there.

### Case description

```yaml
gesBlock: case
id: absent-then-present
sources:
  - name: absent-then-present.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let rows be [[a: 1], [a: 1, b: 2], [b: 3, c: 1], [b: nothing, c: 4], [a: 1, aa: 1, b: 5], [a: 1, b: 6], [c: 7]]
  emit Out(
    found: rows[:select row => row.b] as :Text,
    fallback: rows[:select row => (row.b default 0)] as :Text,
    members: rows[:select row => #b in row] as :Text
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
          - { name: found, value: { type: ":Text", value: '[nothing, 2, 3, nothing, 5, 6, nothing]' } }
          - { name: fallback, value: { type: ":Text", value: '[0, 2, 3, 0, 5, 6, 0]' } }
          - { name: members, value: { type: ":Text", value: '[false, true, true, true, true, true, false]' } }
```

---

## Test: Texts and Tags of one name are one key

Short and long names, names that no Tag can have and names that share their first ten characters find the same entries of a Map literal, a read Map and a Record.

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
  let keys be ["a", #a, "contactabc", #contactabc, "contactabcd", #contactabcd, #contactabce, "Upper", "ä", "", #zz, "zz", #b, #a]
  let short be [a: 1, b: 2, contactabc: 3, zz: 4]
  let long be [a: 1, b: 2, contactabc: 3, contactabcd: 5, zz: 4]
  let read be parse '["": 7, "Upper": 6, a: 1, b: 2, contactabc: 3, contactabcd: 5, zz: 4, "ä": 8]'
  let whole be :Record("Whole", long)
  emit Out(
    short: keys[:select key => short[key]] as :Text,
    long: keys[:select key => long[key]] as :Text,
    read: keys[:select key => read[key]] as :Text,
    whole: keys[:select key => whole[key]] as :Text,
    members: keys[:select key => key in short] as :Text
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
          - { name: short, value: { type: ":Text", value: '[1, 1, 3, 3, nothing, nothing, nothing, nothing, nothing, nothing, 4, 4, 2, 1]' } }
          - { name: long, value: { type: ":Text", value: '[1, 1, 3, 3, 5, 5, nothing, nothing, nothing, nothing, 4, 4, 2, 1]' } }
          - { name: read, value: { type: ":Text", value: '[1, 1, 3, 3, 5, 5, nothing, 6, 8, 7, 4, 4, 2, 1]' } }
          - { name: whole, value: { type: ":Text", value: '[1, 1, 3, 3, 5, 5, nothing, nothing, nothing, nothing, 4, 4, 2, 1]' } }
          - { name: members, value: { type: ":Text", value: '[true, true, true, true, false, false, false, false, false, false, true, true, true, true]' } }
```

---

## Test: a key with @ is no meta member of a Map

A meta member belongs to a handle only, so reading one of a Map that has such a Text key gives `nothing`, whether the key is constant or not; the key stays in the Map.

### Case description

```yaml
gesBlock: case
id: meta-member-keys
sources:
  - name: meta-member-keys.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let key be "@id"
  let map be ["@id", "a", "b"][:map name by name => 1]
  emit Out(
    literal: [map, map, [a: 1]][:select row => row["@id"]] as :Text,
    text: [map, map, [a: 1]][:select row => row[key]] as :Text,
    member: key in map,
    printed: map as :Text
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
          - { name: literal, value: { type: ":Text", value: '[nothing, nothing, nothing]' } }
          - { name: text, value: { type: ":Text", value: '[nothing, nothing, nothing]' } }
          - { name: member, value: { type: ":Boolean", value: true } }
          - { name: printed, value: { type: ":Text", value: '["@id": 1, a: 1, b: 1]' } }
```
