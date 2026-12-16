---
formatVersion: 1
suiteId: "api.message-derivation"
title: "Message derivation"
categories: [conformance]
tags: [portable-api]
---

# Message derivation

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

This suite verifies messages derived from checked parts ([message derivation](../../../specs/PublicApi.md#message-derivation)):
checked tags created once from tag names, merged into a message, a leading argument put in front of a message's
arguments, and a signature that binds values with checked tags. The adapter creates the checked tags from `derive.tags`
first, then adds `derive.leading` to the message, binds `derive.arguments` to the signature, or, with neither, merges
the tags into the message. A derived message equals, hashes and serializes like `compareMessage`, the message created
the ordinary way with the same content.

---

## Test: tags are normalized and deduplicated once

Checked tags drop a leading `#` and surrounding whitespace, skip empty tags and keep the first occurrence of a repeated tag.

### Case description

```yaml
gesBlock: case
id: tags-normalized
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Ping, parameters: [amount] }
  message:
    name: Ping
    tags: [radio]
    args:
      - { name: amount, value: { type: ":Number.int64", value: "7" } }
  derive:
    tags: ["#urgent", " radio ", "urgent", "", " # "]
  compareMessage:
    name: Ping
    tags: [radio, urgent]
    args:
      - { name: amount, value: { type: ":Number.int64", value: "7" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Ping(amount)"
  derivedTags: [radio, urgent]
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: merged tags keep the first occurrence order

The message's own tags come first; the checked tags follow without repeating a tag the message already has.

### Case description

```yaml
gesBlock: case
id: tags-merge-order
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Ping, parameters: [] }
  message: { name: Ping, tags: [b, a], args: [] }
  derive:
    tags: [c, a, b, d]
  compareMessage: { name: Ping, tags: [b, a, c, d], args: [] }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedTags: [b, a, c, d]
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: merging only present tags changes nothing

Tags the message already has leave it equal to itself.

### Case description

```yaml
gesBlock: case
id: tags-already-present
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Ping, parameters: [] }
  message: { name: Ping, tags: [b, a], args: [] }
  derive:
    tags: ["#a"]
  compareMessage: { name: Ping, tags: [b, a], args: [] }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedTags: [b, a]
  derivedEquals: true
  derivedHashEquals: true
```

---

## Test: an upper-case tag is rejected when the tags are created

Tags are checked once, when they are created; an invalid tag fails there.

### Case description

```yaml
gesBlock: case
id: tags-invalid
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Ping, parameters: [] }
  message: { name: Ping, args: [] }
  derive:
    tags: [radio, "#Urgent"]
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedError: invalidTag
```

---

## Test: a non-ASCII tag is rejected when the tags are created

Tag names use the portable lowercase ASCII grammar.

### Case description

```yaml
gesBlock: case
id: tags-non-ascii
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Ping, parameters: [] }
  message: { name: Ping, args: [] }
  derive:
    tags: ["#réady"]
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedError: invalidTag
```

---

## Test: a leading argument gives the ordinary message

The new argument comes first, the signature id names its label first, and the tags merge.

### Case description

```yaml
gesBlock: case
id: leading-argument
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Sensed, parameters: [part, contact] }
  message:
    name: Sensed
    tags: [radar]
    args:
      - { name: part, value: { type: ":Text", value: "nose" } }
      - { name: contact, value: { type: ":Number.int64", value: "3" } }
  derive:
    leading: { name: " bot ", value: { type: ":Number.int64", value: "7" } }
    tags: ["#part", radar]
  compareMessage:
    name: Sensed
    tags: [radar, part]
    args:
      - { name: bot, value: { type: ":Number.int64", value: "7" } }
      - { name: part, value: { type: ":Text", value: "nose" } }
      - { name: contact, value: { type: ":Number.int64", value: "3" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Sensed(bot,part,contact)"
  derivedTags: [radar, part]
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: a leading argument without tags keeps the message tags

Without checked tags the derived message has exactly the tags of the original.

### Case description

```yaml
gesBlock: case
id: leading-argument-keeps-tags
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Sensed, parameters: [part] }
  message:
    name: Sensed
    tags: [radar]
    args:
      - { name: part, value: { type: ":Text", value: "nose" } }
  derive:
    leading: { name: bot, value: { type: ":Number.int64", value: "7" } }
  compareMessage:
    name: Sensed
    tags: [radar]
    args:
      - { name: bot, value: { type: ":Number.int64", value: "7" } }
      - { name: part, value: { type: ":Text", value: "nose" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Sensed(bot,part)"
  derivedTags: [radar]
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: a leading argument may lead a message without arguments

The signature id of a message without arguments gains the one label.

### Case description

```yaml
gesBlock: case
id: leading-argument-first
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Ping, parameters: [] }
  message: { name: Ping, args: [] }
  derive:
    leading: { name: first, value: { type: ":Boolean", value: "true" } }
  compareMessage:
    name: Ping
    args:
      - { name: first, value: { type: ":Boolean", value: "true" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Ping(first)"
  derivedTags: []
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: a positional leading argument may repeat the positional label

An empty label becomes the positional label `_`, which may occur more than once.

### Case description

```yaml
gesBlock: case
id: leading-argument-positional
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Pair, parameters: [_] }
  message:
    name: Pair
    args:
      - { name: _, value: { type: ":Number.int64", value: "2" } }
  derive:
    leading: { name: "", value: { type: ":Number.int64", value: "1" } }
  compareMessage:
    name: Pair
    args:
      - { name: _, value: { type: ":Number.int64", value: "1" } }
      - { name: _, value: { type: ":Number.int64", value: "2" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Pair(_,_)"
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: a leading label the message already has is rejected

A named label must differ from every label of the message after normalization.

### Case description

```yaml
gesBlock: case
id: leading-argument-duplicate
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Sensed, parameters: [part, contact] }
  message:
    name: Sensed
    args:
      - { name: part, value: { type: ":Text", value: "nose" } }
      - { name: contact, value: { type: ":Number.int64", value: "3" } }
  derive:
    leading: { name: " contact\t", value: { type: ":Number.int64", value: "7" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedError: duplicateArgumentName
```

---

## Test: an invalid leading label is rejected

The new label follows the portable lowercase argument label grammar.

### Case description

```yaml
gesBlock: case
id: leading-argument-invalid-label
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Sensed, parameters: [part] }
  message:
    name: Sensed
    args:
      - { name: part, value: { type: ":Text", value: "nose" } }
  derive:
    leading: { name: Bot, value: { type: ":Number.int64", value: "7" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedError: invalidArgument
```

---

## Test: invalid tags fail before a leading argument is added

The tags are created first, so an invalid tag fails even with a valid leading argument.

### Case description

```yaml
gesBlock: case
id: leading-argument-invalid-tag
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Sensed, parameters: [part] }
  message:
    name: Sensed
    args:
      - { name: part, value: { type: ":Text", value: "nose" } }
  derive:
    leading: { name: bot, value: { type: ":Number.int64", value: "7" } }
    tags: ["bad tag"]
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedError: invalidTag
```

---

## Test: a lazy Record leads like the eager Record of its fields

A lazy Record argument stays a Record: the derived message equals the message with the eager Record.

### Case description

```yaml
gesBlock: case
id: leading-argument-lazy-record
kind: messageApi
level: atomic
requires:
  optional: [message-derivation, lazy-records]
messageApi:
  signature: { name: Sensed, parameters: [part] }
  message:
    name: Sensed
    args:
      - { name: part, value: { type: ":Text", value: "nose" } }
  derive:
    leading:
      name: contact
      value:
        type: ":Contact"
        form: lazy
        entries:
          - { key: label, value: { type: ":Text", value: "rock" } }
          - { key: strength, value: { type: ":Number.int64", value: "7" } }
        absent: [range]
  compareMessage:
    name: Sensed
    args:
      - name: contact
        value:
          type: ":Contact"
          entries:
            - { key: label, value: { type: ":Text", value: "rock" } }
            - { key: strength, value: { type: ":Number.int64", value: "7" } }
      - { name: part, value: { type: ":Text", value: "nose" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Sensed(contact,part)"
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: a signature binds values with checked tags

The signature's name and labels and the checked tags make the ordinary message.

### Case description

```yaml
gesBlock: case
id: signature-tags
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Sensed, parameters: [part, contact] }
  message: { name: Sensed, args: [] }
  derive:
    arguments:
      - { type: ":Text", value: "nose" }
      - { type: ":Number.int64", value: "3" }
    tags: [radar, "#radar", urgent]
  compareMessage:
    name: Sensed
    tags: [radar, urgent]
    args:
      - { name: part, value: { type: ":Text", value: "nose" } }
      - { name: contact, value: { type: ":Number.int64", value: "3" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Sensed(part,contact)"
  derivedTags: [radar, urgent]
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: a signature binds values without tags

Without checked tags the bound message has no tags.

### Case description

```yaml
gesBlock: case
id: signature-no-tags
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Ready, parameters: [] }
  message: { name: Ready, args: [] }
  derive:
    arguments: []
  compareMessage: { name: Ready, args: [] }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Ready()"
  derivedTags: []
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: a signature binds a lazy Record like the eager Record

A lazy Record value stays a Record: the bound message equals the message with the eager Record.

### Case description

```yaml
gesBlock: case
id: signature-lazy-record
kind: messageApi
level: atomic
requires:
  optional: [message-derivation, lazy-records]
messageApi:
  signature: { name: Sensed, parameters: [contact] }
  message: { name: Sensed, args: [] }
  derive:
    arguments:
      - type: ":Contact"
        form: lazy
        entries:
          - { key: label, value: { type: ":Text", value: "rock" } }
    tags: [radar]
  compareMessage:
    name: Sensed
    tags: [radar]
    args:
      - name: contact
        value:
          type: ":Contact"
          entries:
            - { key: label, value: { type: ":Text", value: "rock" } }
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedSignatureId: "Sensed(contact)"
  derivedTags: [radar]
  derivedEquals: true
  derivedHashEquals: true
  derivedJsonEquals: true
```

---

## Test: a signature binds no message for a wrong number of values

Binding needs one value per parameter; otherwise no message results.

### Case description

```yaml
gesBlock: case
id: signature-arity
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Sensed, parameters: [part, contact] }
  message: { name: Sensed, args: [] }
  derive:
    arguments:
      - { type: ":Text", value: "nose" }
    tags: [radar]
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedError: noMessage
```

---

## Test: a signature of a system endpoint binds no message

Only the host uses `undeliverable`, so binding values to its signature gives no message.

### Case description

```yaml
gesBlock: case
id: signature-system-endpoint
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: undeliverable, parameters: [] }
  message: { name: Ping, args: [] }
  derive:
    arguments: []
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedError: noMessage
```

---

## Test: invalid tags fail before values are bound

The tags are created first, so an invalid tag fails even with values that fit the signature.

### Case description

```yaml
gesBlock: case
id: signature-invalid-tag
kind: messageApi
level: atomic
requires:
  optional: [message-derivation]
messageApi:
  signature: { name: Ready, parameters: [] }
  message: { name: Ready, args: [] }
  derive:
    arguments: []
    tags: [Radio]
```

### Expectation

```yaml
gesBlock: expect
message:
  derivedError: invalidTag
```
