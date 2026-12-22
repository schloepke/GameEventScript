---
formatVersion: 1
suiteId: "runtime.tag-names"
title: "Tag names"
kind: scriptApi
level: scenario
categories: [conformance]
tags: [tags]
---

# Tag names

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

A tag is its name, whatever the name's length. Names of up to ten characters and longer ones, which a runtime may keep
differently, compare, order, collect, filter and key Maps by the same rules, also where they share their first characters
([text and tags](../../../specs/Language.md#text-and-tags), [text ordering](../../../specs/Semantics/Text.md#runtime-text-values)).

---

## Test: tags of ten and eleven characters are equal by name

A name of ten characters, its extension by one character and two names of equal length that share the first ten are different tags; a Tag never equals a Text, and a Tag made from a Text equals the literal.

### Case description

```yaml
gesBlock: case
id: equality
sources:
  - name: equality.ges
    program: main
```

### Source code under test

```ges
module main
on Go { emit Check(ten: "contactabc" as :Tag, eleven: "contactabcd" as :Tag, other: "contactabce" as :Tag) }
on Check(ten, eleven, other) {
  let tags be [ten, eleven, other]
  emit Same(
    names: ten = #contactabc and eleven = #contactabcd and other = #contactabce,
    differs: ten <> eleven and eleven <> other,
    text: eleven as :Text = "#contactabcd",
    types: ten is :Tag and eleven is :Tag,
    found: #contactabc in tags and #contactabcd in tags
  )
  emit Different(
    names: ten = eleven or eleven = other or eleven = #contactabcde,
    texts: ten = "contactabc" or eleven = "contactabcd",
    found: #contactabcde in tags or "contactabcd" in tags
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
      - name: Check
        args:
          - { name: ten, value: { type: ":Tag", value: contactabc } }
          - { name: eleven, value: { type: ":Tag", value: contactabcd } }
          - { name: other, value: { type: ":Tag", value: contactabce } }
      - name: Same
        args:
          - { name: names, value: { type: ":Boolean", value: true } }
          - { name: differs, value: { type: ":Boolean", value: true } }
          - { name: text, value: { type: ":Boolean", value: true } }
          - { name: types, value: { type: ":Boolean", value: true } }
          - { name: found, value: { type: ":Boolean", value: true } }
      - name: Different
        args:
          - { name: names, value: { type: ":Boolean", value: false } }
          - { name: texts, value: { type: ":Boolean", value: false } }
          - { name: found, value: { type: ":Boolean", value: false } }
```

---

## Test: tags are ordered by their names across both lengths

Sorting compares Unicode scalar values: digits before uppercase before lowercase letters, a prefix before its extension, and ten characters among longer names.

### Case description

```yaml
gesBlock: case
id: order
sources:
  - name: order.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let tags be [#b, #az, #abcdefghijk, #a, #abcdefghij, #aZ, #a9, #abcdefghijA, #a0, #aA, #abcdefghij0, #aa, #abcdefghi, #abcdefghija]
  emit Out(ascending: tags[:sort ascending] as :Text, descending: tags[:sort descending] as :Text)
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
          - { name: ascending, value: { type: ":Text", value: '[#a, #a0, #a9, #aA, #aZ, #aa, #abcdefghi, #abcdefghij, #abcdefghij0, #abcdefghijA, #abcdefghija, #abcdefghijk, #az, #b]' } }
          - { name: descending, value: { type: ":Text", value: '[#b, #az, #abcdefghijk, #abcdefghija, #abcdefghijA, #abcdefghij0, #abcdefghij, #abcdefghi, #aa, #aZ, #aA, #a9, #a0, #a]' } }
```

---

## Test: tags of both lengths are collected by name

Distinct keeps the first of each name and grouping puts equal names together, whether a tag is a literal or was made from a Text.

### Case description

```yaml
gesBlock: case
id: collecting
sources:
  - name: collecting.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let tags be [#contactabcd, #contactabc, "contactabcd" as :Tag, #contactabce, "contactabc" as :Tag]
  let groups be tags[:group by tag => tag]
  emit Out(distinct: tags[:distinct] as :Text, groups: groups as :Text, group: groups[#contactabcd] as :Text)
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
          - { name: distinct, value: { type: ":Text", value: '[#contactabcd, #contactabc, #contactabce]' } }
          - { name: groups, value: { type: ":Text", value: '[contactabc: [#contactabc, #contactabc], contactabcd: [#contactabcd, #contactabcd], contactabce: [#contactabce]]' } }
          - { name: group, value: { type: ":Text", value: '[#contactabcd, #contactabcd]' } }
```

---

## Test: a tag and the Text of its name are the same Map key

A Tag looks up the entry of the Text with its name although the two values are not equal, and a Map built by both keeps one entry.

### Case description

```yaml
gesBlock: case
id: map-keys
sources:
  - name: map-keys.ges
    program: main
```

### Source code under test

```ges
module main
on Go { emit Read(ten: #contactabc, eleven: #contactabcd, missing: #contactabcde, text: "contactabcd") }
on Read(ten, eleven, missing, text) {
  let map be [contactabc: 1, contactabcd: 2, contactabce: 3]
  let built be [ten, eleven, text][:map key by key => key is :Tag]
  emit Out(
    constants: [map[#contactabc], map[#contactabcd], map[#contactabcde]] as :Text,
    values: [map[ten], map[eleven], map[missing], map[text]] as :Text,
    built: built as :Text,
    equal: eleven = text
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
      - name: Read
        args:
          - { name: ten, value: { type: ":Tag", value: contactabc } }
          - { name: eleven, value: { type: ":Tag", value: contactabcd } }
          - { name: missing, value: { type: ":Tag", value: contactabcde } }
          - { name: text, value: { type: ":Text", value: contactabcd } }
      - name: Out
        args:
          - { name: constants, value: { type: ":Text", value: '[1, 2, nothing]' } }
          - { name: values, value: { type: ":Text", value: '[1, 2, nothing, 2]' } }
          - { name: built, value: { type: ":Text", value: '[contactabc: true, contactabcd: false]' } }
          - { name: equal, value: { type: ":Boolean", value: false } }
```

---

## Test: handler filters tell long tags apart

Required, alternative and excluded tags that share their first characters, and even their length, with the message's tags do not match them.

### Case description

```yaml
gesBlock: case
id: filters
sources:
  - name: filters.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  emit Contact(n: 1) with #contactstatetracked
  emit Contact(n: 2) with #contactstatedropped
  emit Contact(n: 3) with #contactstate
  emit Contact(n: 4) with #contactstatelost, #contactsilenced
  emit Contact(n: 5) with [#one, #two, #three, #four, "contactstatetracked" as :Tag]
}
on Contact(n) matching #contactstatetracked without #contactsilenced { emit Tracked(n: n) }
on Contact(n) matching #contactstatedropped | #contactstatelost without #contactsilencer { emit Gone(n: n) }
on Contact(n) matching #contactst { emit Never(n: n) }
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
      - name: Contact
        tags: [contactstatetracked]
        args:
          - { name: n, value: { type: ":Number.int64", value: "1" } }
      - name: Contact
        tags: [contactstatedropped]
        args:
          - { name: n, value: { type: ":Number.int64", value: "2" } }
      - name: Contact
        tags: [contactstate]
        args:
          - { name: n, value: { type: ":Number.int64", value: "3" } }
      - name: Contact
        tags: [contactstatelost, contactsilenced]
        args:
          - { name: n, value: { type: ":Number.int64", value: "4" } }
      - name: Contact
        tags: [one, two, three, four, contactstatetracked]
        args:
          - { name: n, value: { type: ":Number.int64", value: "5" } }
      - name: Tracked
        args:
          - { name: n, value: { type: ":Number.int64", value: "1" } }
      - name: Gone
        args:
          - { name: n, value: { type: ":Number.int64", value: "2" } }
      - name: Gone
        args:
          - { name: n, value: { type: ":Number.int64", value: "4" } }
      - name: Tracked
        args:
          - { name: n, value: { type: ":Number.int64", value: "5" } }
```

---

## Test: repeated long tags are sent once and replace the tags of a message

A tag clause keeps the first occurrence of each name, and a clause on an existing message replaces its tags.

### Case description

```yaml
gesBlock: case
id: clause
sources:
  - name: clause.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let ready be :Message(Done(value: 1) with #first, #contactstatetracked)
  emit ready
  emit ready with #contactabcd, #contactabc, ["contactabcd" as :Tag, #contactabce, "contactabc"]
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
      - name: Done
        tags: [first, contactstatetracked]
        args:
          - { name: value, value: { type: ":Number.int64", value: "1" } }
      - name: Done
        tags: [contactabcd, contactabc, contactabce]
        args:
          - { name: value, value: { type: ":Number.int64", value: "1" } }
```

---

## Test: long tags that differ only in the middle are different

Two names of equal length that share their first ten and their last eleven characters are told apart in comparison, sorting, collecting and filtering.

### Case description

```yaml
gesBlock: case
id: middle
sources:
  - name: middle.ges
    program: main
```

### Source code under test

```ges
module main
on Go {
  let tags be [#collidingtag2sharedending, #collidingtag1sharedending, "collidingtag2sharedending" as :Tag, "collidingtag1sharedending" as :Tag]
  emit Out(equal: tags[1] = tags[2], distinct: tags[:distinct] as :Text, sorted: tags[:sort ascending] as :Text, groups: (tags[:group by tag => tag])[:count])
  emit Contact(n: 1) with #collidingtag1sharedending
  emit Contact(n: 2) with #collidingtag2sharedending
}
on Contact(n) matching #collidingtag2sharedending without #collidingtag1sharedending { emit Second(n: n) }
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
          - { name: equal, value: { type: ":Boolean", value: false } }
          - { name: distinct, value: { type: ":Text", value: '[#collidingtag2sharedending, #collidingtag1sharedending]' } }
          - { name: sorted, value: { type: ":Text", value: '[#collidingtag1sharedending, #collidingtag1sharedending, #collidingtag2sharedending, #collidingtag2sharedending]' } }
          - { name: groups, value: { type: ":Number.int64", value: "2" } }
      - name: Contact
        tags: [collidingtag1sharedending]
        args:
          - { name: n, value: { type: ":Number.int64", value: "1" } }
      - name: Contact
        tags: [collidingtag2sharedending]
        args:
          - { name: n, value: { type: ":Number.int64", value: "2" } }
      - name: Second
        args:
          - { name: n, value: { type: ":Number.int64", value: "2" } }
```
