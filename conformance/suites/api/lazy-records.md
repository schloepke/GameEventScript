---
formatVersion: 1
suiteId: "api.lazy-records"
title: "Lazy Records"
categories: [conformance]
tags: [portable-api]
---

# Lazy Records

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies that a lazy Record, whose fields a source reads on demand, is an ordinary Record to every API: equal to
and hashed like the eager Record of the same fields, with the same length, members, entries and JSON
([lazy Records](../../../specs/PublicApi.md#lazy-records)). The adapter builds the lazy form over a source of the given
entries; `absent` names declared fields without a value.

---

## Test: a lazy Record equals the eager Record of its fields

### Case description

```yaml
gesBlock: case
id: lazy-equals-eager
kind: valueApi
level: atomic
requires:
  optional: [lazy-records]
valueApi:
  value:
    type: ":Contact"
    form: lazy
    entries:
      - { key: strength, value: { type: ":Number.int64", value: "7" } }
      - { key: label, value: { type: ":Text", value: "rock" } }
      - { key: position, value: { type: ":Point", x: "1", y: "2", z: "0", unit: m } }
  equalTo:
    type: ":Contact"
    entries:
      - { key: label, value: { type: ":Text", value: "rock" } }
      - { key: position, value: { type: ":Point", x: "1", y: "2", z: "0", unit: m } }
      - { key: strength, value: { type: ":Number.int64", value: "7" } }
  notEqualTo:
    type: ":Contact"
    entries:
      - { key: label, value: { type: ":Text", value: "rock" } }
      - { key: position, value: { type: ":Point", x: "1", y: "2", z: "0", unit: m } }
      - { key: strength, value: { type: ":Number.int64", value: "8" } }
```

### Expectation

```yaml
gesBlock: expect
value:
  normalized:
    type: ":Contact"
    entries:
      - { key: label, value: { type: ":Text", value: "rock" } }
      - { key: position, value: { type: ":Point", x: "1", y: "2", z: "0", unit: m } }
      - { key: strength, value: { type: ":Number.int64", value: "7" } }
  hasValue: true
  isNothing: false
  length: 3
  equal: true
  equalHash: true
  notEqual: true
```

---

## Test: an absent field is left out like a field the eager Record never had

### Case description

```yaml
gesBlock: case
id: lazy-absent-fields
kind: valueApi
level: atomic
requires:
  optional: [lazy-records]
valueApi:
  value:
    type: ":Contact"
    form: lazy
    entries:
      - { key: label, value: { type: ":Text", value: "rock" } }
    absent: [range, target]
  equalTo:
    type: ":Contact"
    entries:
      - { key: label, value: { type: ":Text", value: "rock" } }
```

### Expectation

```yaml
gesBlock: expect
value:
  normalized:
    type: ":Contact"
    entries:
      - { key: label, value: { type: ":Text", value: "rock" } }
  hasValue: true
  length: 1
  equal: true
  equalHash: true
```

---

## Test: a lazy Record without a present field has no value

### Case description

```yaml
gesBlock: case
id: lazy-all-absent
kind: valueApi
level: atomic
requires:
  optional: [lazy-records]
valueApi:
  value:
    type: ":Contact"
    form: lazy
    entries: []
    absent: [label]
  equalTo:
    type: ":Contact"
    entries: []
```

### Expectation

```yaml
gesBlock: expect
value:
  normalized:
    type: ":Contact"
    entries: []
  hasValue: false
  length: 0
  equal: true
  equalHash: true
```

---

## Test: nested lazy Records equal their eager form

A field may hold another lazy Record, and a List or Map field lazy Records; the whole value equals and hashes like the
eager one.

### Case description

```yaml
gesBlock: case
id: lazy-nested
kind: valueApi
level: atomic
requires:
  optional: [lazy-records]
valueApi:
  value:
    type: ":Scan"
    form: lazy
    entries:
      - key: first
        value:
          type: ":Contact"
          form: lazy
          entries:
            - { key: label, value: { type: ":Text", value: "rock" } }
      - key: all
        value:
          type: ":List"
          items:
            - { type: ":Contact", form: lazy, entries: [{ key: label, value: { type: ":Text", value: "rock" } }] }
            - { type: ":Contact", form: lazy, entries: [{ key: label, value: { type: ":Text", value: "tree" } }], absent: [range] }
  equalTo:
    type: ":Scan"
    entries:
      - key: all
        value:
          type: ":List"
          items:
            - { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "rock" } }] }
            - { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "tree" } }] }
      - key: first
        value: { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "rock" } }] }
```

### Expectation

```yaml
gesBlock: expect
value:
  normalized:
    type: ":Scan"
    entries:
      - key: all
        value:
          type: ":List"
          items:
            - { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "rock" } }] }
            - { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "tree" } }] }
      - key: first
        value: { type: ":Contact", entries: [{ key: label, value: { type: ":Text", value: "rock" } }] }
  length: 2
  equal: true
  equalHash: true
```

---

## Test: members, entries and JSON of a lazy Record

Members read one field each, a missing or absent name gives Nothing; the traversal and the JSON are those of the eager
Record.

### Case description

```yaml
gesBlock: case
id: lazy-access
kind: valueApi
level: atomic
requires:
  optional: [lazy-records]
valueApi:
  access:
    value:
      type: ":Contact"
      form: lazy
      entries:
        - { key: strength, value: { type: ":Number.int64", value: "7" } }
        - { key: label, value: { type: ":Tag", value: "rock" } }
      absent: [range]
    members: [[label], [strength], [range], [missing]]
    toJson: true
```

### Expectation

```yaml
gesBlock: expect
access:
  length: 2
  members:
    - { type: ":Tag", value: "rock" }
    - { type: ":Number.int64", value: "7" }
    - { type: ":Nothing" }
    - { type: ":Nothing" }
  traversal:
    - { key: label, value: { type: ":Tag", value: "rock" } }
    - { key: strength, value: { type: ":Number.int64", value: "7" } }
  json: "{\"value\":{\"entries\":[{\"key\":\"label\",\"value\":{\"type\":\"Tag\",\"value\":\"rock\"}},{\"key\":\"strength\",\"value\":{\"type\":\"Number\",\"unit\":\"\",\"value\":\"7\"}}],\"name\":\"Contact\",\"type\":\"Record\"},\"version\":1}"
```
