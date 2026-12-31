---
formatVersion: 1
suiteId: api.message-check
title: Message check
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas, messages]
---

# Message check

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the [message check](../../../specs/Schemas.md#message-check): messages are checked against their schema as they
were sent, and every issue has its code and place. An expectation has the path only where it is not the place without its numbers.
*Since: Unreleased.*

---

## Test: numbers, ranges and steps

The range is checked before a value is rounded to its step or its precision, a wrapping value has none, and a bound of a Percentage is one.

### Case description

```yaml
gesBlock: case
id: numbers
requires:
  optional: [message-check]
schemaApi:
  sources: ["message Set(level: :Number integer between 0 and 100, x: :Quantity(m) between -10m and 10m step 0.5m, turn: :Quantity(°) wrapping between 0° and 360° step 0.5°, share: :Percentage between 0% and 50%, any: :Number)\n"]
  root: Set
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Set", "args": [{"name": "level", "value": {"type": ":Number.int64", "value": "100"}}, {"name": "x", "value": {"type": ":Quantity.binary64", "value": "9.9", "unit": ":meter"}}, {"name": "turn", "value": {"type": ":Quantity.binary64", "value": "725.2", "unit": ":degree"}}, {"name": "share", "value": {"type": ":Percentage", "value": "0.5"}}, {"name": "any", "value": {"type": ":Number.binary64", "value": "1e300"}}]}}
    - {"type": ":Message", "message": {"name": "Set", "args": [{"name": "level", "value": {"type": ":Number.int64", "value": "101"}}, {"name": "x", "value": {"type": ":Quantity.binary64", "value": "10.1", "unit": ":meter"}}, {"name": "turn", "value": {"type": ":Quantity.binary64", "value": "-1", "unit": ":degree"}}, {"name": "share", "value": {"type": ":Percentage", "value": "0.51"}}, {"name": "any", "value": {"type": ":Number.int64", "value": "1"}}]}}
    - {"type": ":Message", "message": {"name": "Set", "args": [{"name": "level", "value": {"type": ":Number.binary64", "value": "2.5"}}, {"name": "x", "value": {"type": ":Quantity.binary64", "value": "1", "unit": ":second"}}, {"name": "turn", "value": {"type": ":Number.binary64", "value": "3"}}, {"name": "share", "value": {"type": ":Number.binary64", "value": "0.5"}}, {"name": "any", "value": {"type": ":Text", "value": "1"}}]}}
    - {"type": ":Message", "message": {"name": "Set", "args": [{"name": "level", "value": {"type": ":Number.binary64", "value": "3"}}, {"name": "x", "value": {"type": ":Quantity.binary64", "value": "Infinity", "unit": ":meter"}}, {"name": "turn", "value": {"type": ":Quantity.binary64", "value": "Infinity", "unit": ":degree"}}, {"name": "share", "value": {"type": ":Nothing"}}, {"name": "any", "value": {"type": ":Number.binary64", "value": "-Infinity"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.outOfRange", "place": "level"}, {"code": "wire.outOfRange", "place": "x"}, {"code": "wire.outOfRange", "place": "share"}]
    - [{"code": "wire.notRepresentable", "place": "level"}, {"code": "wire.typeMismatch", "place": "x"}, {"code": "wire.typeMismatch", "place": "turn"}, {"code": "wire.typeMismatch", "place": "share"}, {"code": "wire.typeMismatch", "place": "any"}]
    - [{"code": "wire.outOfRange", "place": "x"}, {"code": "wire.outOfRange", "place": "turn"}, {"code": "wire.nothingValue", "place": "share"}]
```

---

## Test: every other kind of value

Texts count the bytes of their UTF-8 form, Tags of a set must be its members, and flags, dice, bytes, points and dates follow their own limits.

### Case description

```yaml
gesBlock: case
id: kinds
requires:
  optional: [message-check]
schemaApi:
  sources: ["tags :Mood as (#calm, #angry)\nmessage Kinds(on: :Boolean, mood: :Mood, tag: :Tag max 4, text: :Text max 3, flags: :Flags(#a, #b), dice: :Dice max 2, day: :Date between '2026-01-01' and '2026-12-31', span: :Duration, at: :Point(m) {\n  x between 0m and 10m\n  y between 0m and 10m\n})\n"]
  root: Kinds
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Kinds", "args": [{"name": "on", "value": {"type": ":Boolean", "value": "true"}}, {"name": "mood", "value": {"type": ":Tag", "value": "calm"}}, {"name": "tag", "value": {"type": ":Tag", "value": "blue"}}, {"name": "text", "value": {"type": ":Text", "value": "éx"}}, {"name": "flags", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Boolean", "value": "true"}}]}}, {"name": "dice", "value": {"type": ":Dice", "rolls": [6, 2]}}, {"name": "day", "value": {"type": ":Date", "value": "2026-02-14"}}, {"name": "span", "value": {"type": ":Duration", "value": "PT3S"}}, {"name": "at", "value": {"type": ":Point", "x": "1", "y": "2", "z": "0", "unit": ":meter"}}]}}
    - {"type": ":Message", "message": {"name": "Kinds", "args": [{"name": "on", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "mood", "value": {"type": ":Tag", "value": "sad"}}, {"name": "tag", "value": {"type": ":Tag", "value": "green"}}, {"name": "text", "value": {"type": ":Text", "value": "éé"}}, {"name": "flags", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Boolean", "value": "true"}}, {"key": "c", "value": {"type": ":Boolean", "value": "true"}}]}}, {"name": "dice", "value": {"type": ":Dice", "rolls": [6, 2, 1]}}, {"name": "day", "value": {"type": ":Date", "value": "2027-01-01"}}, {"name": "span", "value": {"type": ":Text", "value": "PT3S"}}, {"name": "at", "value": {"type": ":Point", "x": "11", "y": "-1", "z": "1", "unit": ":meter"}}]}}
    - {"type": ":Message", "message": {"name": "Kinds", "args": [{"name": "on", "value": {"type": ":Nothing"}}, {"name": "mood", "value": {"type": ":Text", "value": "calm"}}, {"name": "tag", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "text", "value": {"type": ":Tag", "value": "a"}}, {"name": "flags", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "dice", "value": {"type": ":Number.int64", "value": "6"}}, {"name": "day", "value": {"type": ":Time", "value": "12:00"}}, {"name": "span", "value": {"type": ":Number.int64", "value": "3"}}, {"name": "at", "value": {"type": ":Point", "x": "1", "y": "2", "z": "0", "unit": ":second"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.typeMismatch", "place": "on"}, {"code": "wire.unknownTag", "place": "mood"}, {"code": "wire.tooLong", "place": "tag"}, {"code": "wire.tooLong", "place": "text"}, {"code": "wire.unknownTag", "place": "flags"}, {"code": "wire.tooLong", "place": "dice"}, {"code": "wire.outOfRange", "place": "day"}, {"code": "wire.typeMismatch", "place": "span"}, {"code": "wire.outOfRange", "place": "at.x"}, {"code": "wire.outOfRange", "place": "at.y"}, {"code": "wire.typeMismatch", "place": "at"}]
    - [{"code": "wire.nothingValue", "place": "on"}, {"code": "wire.typeMismatch", "place": "mood"}, {"code": "wire.typeMismatch", "place": "tag"}, {"code": "wire.typeMismatch", "place": "text"}, {"code": "wire.typeMismatch", "place": "flags"}, {"code": "wire.typeMismatch", "place": "dice"}, {"code": "wire.typeMismatch", "place": "day"}, {"code": "wire.typeMismatch", "place": "span"}, {"code": "wire.typeMismatch", "place": "at"}]
```

---

## Test: labels and left-out arguments

A left-out argument with a default or the word `optional` is no issue. Missing arguments follow the declared order, and labels that fit nowhere stand after them.

### Case description

```yaml
gesBlock: case
id: labels
requires:
  optional: [message-check]
schemaApi:
  sources: ["message Fire(level: :Number integer between 0 and 9, _ target: :Text max 3, note: :Text max 3 optional, power: :Number integer between 0 and 9 default 5)\n"]
  root: Fire
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Fire", "args": [{"name": "level", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "_", "value": {"type": ":Text", "value": "ab"}}]}}
    - {"type": ":Message", "message": {"name": "Fire", "args": [{"name": "level", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "_", "value": {"type": ":Text", "value": "ab"}}, {"name": "note", "value": {"type": ":Nothing"}}, {"name": "power", "value": {"type": ":Number.int64", "value": "9"}}]}}
    - {"type": ":Message", "message": {"name": "Fire", "args": []}}
    - {"type": ":Message", "message": {"name": "Fire", "args": [{"name": "power", "value": {"type": ":Number.int64", "value": "10"}}, {"name": "extra", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "_", "value": {"type": ":Text", "value": "abcd"}}]}}
    - {"type": ":Message", "message": {"name": "Fire", "args": [{"name": "level", "value": {"type": ":Number.int64", "value": "12"}}, {"name": "_", "value": {"type": ":Text", "value": "ab"}}, {"name": "_", "value": {"type": ":Text", "value": "cd"}}, {"name": "power", "value": {"type": ":Nothing"}}]}}
    - {"type": ":Message", "message": {"name": "Fire", "args": [{"name": "_", "value": {"type": ":Text", "value": "abcd"}}, {"name": "level", "value": {"type": ":Number.int64", "value": "10"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - []
    - [{"code": "wire.missingField", "place": "level"}, {"code": "wire.missingField", "place": "target"}]
    - [{"code": "wire.missingField", "place": "level"}, {"code": "wire.missingField", "place": "target"}, {"code": "wire.outOfRange", "place": "power"}, {"code": "wire.typeMismatch", "place": "extra"}, {"code": "wire.typeMismatch", "place": "_"}]
    - [{"code": "wire.outOfRange", "place": "level"}, {"code": "wire.nothingValue", "place": "power"}, {"code": "wire.typeMismatch", "place": "_"}]
    - [{"code": "wire.missingField", "place": "level"}, {"code": "wire.tooLong", "place": "target"}, {"code": "wire.typeMismatch", "place": "level"}, {"code": "wire.outOfRange", "place": "level"}]
```

---

## Test: a message the schema does not declare

The one issue has an empty place; nothing else of the message is checked. A message set takes each of its messages.

### Case description

```yaml
gesBlock: case
id: undeclared-message
requires:
  optional: [message-check]
schemaApi:
  sources: ["message Go(to: :Number integer between 0 and 9)\nmessage Stop()\nmessages All as (Go, Stop)\n"]
  root: All
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Go", "args": [{"name": "to", "value": {"type": ":Number.int64", "value": "1"}}]}}
    - {"type": ":Message", "message": {"name": "Stop", "args": []}}
    - {"type": ":Message", "message": {"name": "Halt", "args": [{"name": "to", "value": {"type": ":Number.int64", "value": "99"}}]}}
    - {"type": ":Message", "message": {"name": "Go", "args": [{"name": "to", "value": {"type": ":Number.int64", "value": "10"}}]}}
    - {"type": ":Message", "message": {"name": "Stop", "args": [{"name": "to", "value": {"type": ":Number.int64", "value": "1"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - []
    - [{"code": "wire.typeMismatch", "place": ""}]
    - [{"code": "wire.outOfRange", "place": "to"}]
    - [{"code": "wire.typeMismatch", "place": "to"}]
```

---

## Test: tags of a message

A tag the message does not declare is one issue, whose place is empty.

### Case description

```yaml
gesBlock: case
id: tags
requires:
  optional: [message-check]
schemaApi:
  sources: ["message Fire(level: :Number integer between 0 and 9) tags (#fast, #slow)\n"]
  root: Fire
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Fire", "args": [{"name": "level", "value": {"type": ":Number.int64", "value": "1"}}], "tags": ["slow"]}}
    - {"type": ":Message", "message": {"name": "Fire", "args": [{"name": "level", "value": {"type": ":Number.int64", "value": "1"}}], "tags": ["loud"]}}
    - {"type": ":Message", "message": {"name": "Fire", "args": [{"name": "level", "value": {"type": ":Number.int64", "value": "11"}}], "tags": ["fast", "loud"]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.unknownTag", "place": ""}]
    - [{"code": "wire.unknownTag", "place": ""}, {"code": "wire.outOfRange", "place": "level"}]
```

---

## Test: places inside records, Lists and handle Maps

A place counts List elements and the entries of a handle Map in key order from 1; the path leaves the numbers out. Defaults inside records apply as in the lenient read, and a member no field has is an issue of the record.

### Case description

```yaml
gesBlock: case
id: places
requires:
  optional: [message-check]
schemaApi:
  sources: ["handle @Bot with id :Number integer between 0 and 99\nschema :Entry as { level: :Number integer between 0 and 9, name: :Text max 4 default \"x\" }\nmessage Sort(entries: :List(:Entry) max 3, grid: :List(:List(:Number integer between 0 and 9) max 3) max 2, seen: :Map(@Bot → :Entry) max 2)\n"]
  root: Sort
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Sort", "args": [{"name": "entries", "value": {"type": ":List", "items": [{"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":Map", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "name", "value": {"type": ":Text", "value": "ab"}}]}]}}, {"name": "grid", "value": {"type": ":List", "items": [{"type": ":List", "items": []}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}]}}, {"name": "seen", "value": {"type": ":Map", "entries": [{"handle": "@Bot:7", "value": {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "0"}}]}}]}}]}}
    - {"type": ":Message", "message": {"name": "Sort", "args": [{"name": "entries", "value": {"type": ":List", "items": [{"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "10"}}, {"key": "name", "value": {"type": ":Text", "value": "abcde"}}]}, {"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}]}]}}, {"name": "grid", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Text", "value": "3"}]}]}}, {"name": "seen", "value": {"type": ":Map", "entries": [{"handle": "@Bot:50", "value": {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "10"}}]}}, {"handle": "@Bot:6", "value": {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Nothing"}}]}}]}}]}}
    - {"type": ":Message", "message": {"name": "Sort", "args": [{"name": "entries", "value": {"type": ":List", "items": [{"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}]}}, {"name": "grid", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}]}]}}, {"name": "seen", "value": {"type": ":Map", "entries": [{"handle": "@Bot:100", "value": {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"handle": "@Bot:1", "value": {"type": ":Number.int64", "value": "1"}}, {"handle": "@Bot:2", "value": {"type": ":Entry", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}}]}}]}}
    - {"type": ":Message", "message": {"name": "Sort", "args": [{"name": "entries", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "2"}}]}, {"type": ":Other", "entries": [{"key": "level", "value": {"type": ":Number.int64", "value": "1"}}]}]}}, {"name": "grid", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "seen", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "1"}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.outOfRange", "place": "entries[2].level"}, {"code": "wire.tooLong", "place": "entries[2].name"}, {"code": "wire.missingField", "place": "entries[3].level"}, {"code": "wire.typeMismatch", "place": "grid[2][3]"}, {"code": "wire.nothingValue", "place": "seen[1].value.level"}, {"code": "wire.outOfRange", "place": "seen[2].value.level"}]
    - [{"code": "wire.tooLong", "place": "entries"}, {"code": "wire.tooLong", "place": "grid[1]"}, {"code": "wire.tooLong", "place": "seen"}, {"code": "wire.typeMismatch", "place": "seen[1].value"}, {"code": "wire.outOfRange", "place": "seen[3].key.id"}]
    - [{"code": "wire.typeMismatch", "place": "entries[2]"}, {"code": "wire.typeMismatch", "place": "grid"}, {"code": "wire.typeMismatch", "place": "seen"}]
```

---

## Test: unions

The kind of a value selects its alternative, whose issues stand in the list. A record that fits none of several schemas has the one issue of the last of them.

### Case description

```yaml
gesBlock: case
id: unions
requires:
  optional: [message-check]
schemaApi:
  sources: ["schema :Move as { x: :Number integer between 0 and 9, y: :Number integer between 0 and 9 }\nschema :Wait as { time: :Number integer between 0 and 9 }\nmessage Do(what: :Move | :Wait, or: :Move | :Text max 2 | :Nothing)\n"]
  root: Do
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Do", "args": [{"name": "what", "value": {"type": ":Map", "entries": [{"key": "time", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"name": "or", "value": {"type": ":Nothing"}}]}}
    - {"type": ":Message", "message": {"name": "Do", "args": [{"name": "what", "value": {"type": ":Wait", "entries": [{"key": "time", "value": {"type": ":Number.int64", "value": "10"}}]}}, {"name": "or", "value": {"type": ":Text", "value": "abc"}}]}}
    - {"type": ":Message", "message": {"name": "Do", "args": [{"name": "what", "value": {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "y", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "z", "value": {"type": ":Number.int64", "value": "3"}}]}}, {"name": "or", "value": {"type": ":Map", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "10"}}, {"key": "y", "value": {"type": ":Number.int64", "value": "11"}}]}}]}}
    - {"type": ":Message", "message": {"name": "Do", "args": [{"name": "what", "value": {"type": ":Nothing"}}, {"name": "or", "value": {"type": ":Boolean", "value": "true"}}]}}
    - {"type": ":Message", "message": {"name": "Do", "args": [{"name": "what", "value": {"type": ":Text", "value": "a"}}, {"name": "or", "value": {"type": ":Move", "entries": [{"key": "x", "value": {"type": ":Number.int64", "value": "1"}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.outOfRange", "place": "what:Wait.time"}, {"code": "wire.tooLong", "place": "or:Text"}]
    - [{"code": "wire.typeMismatch", "place": "what:Wait"}, {"code": "wire.outOfRange", "place": "or:Move.x"}, {"code": "wire.outOfRange", "place": "or:Move.y"}]
    - [{"code": "wire.nothingValue", "place": "what"}, {"code": "wire.typeMismatch", "place": "or"}]
    - [{"code": "wire.typeMismatch", "place": "what"}, {"code": "wire.missingField", "place": "or:Move.y"}]
```

---

## Test: handles

A handle must name its type, its id must fit and a pinned one needs its version.

### Case description

```yaml
gesBlock: case
id: handles
requires:
  optional: [message-check]
schemaApi:
  sources: ["schema :State as { n: :Number integer between 0 and 9 }\nhandle @Bot of :State with id :Number integer between 0 and 99 versioned by revision max 1000\nhandle @File of :State with id :Text max 4 versioned by hash(#ges)\nmessage Take(bot: @Bot, pin: @Bot~, file: @File~, any: @Bot | @File)\n"]
  root: Take
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Take", "args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:7"}}, {"name": "pin", "value": {"type": ":Handle", "value": "@Bot:7~3"}}, {"name": "file", "value": {"type": ":Handle", "value": "@File:ab~a2951261887894b7bc7f72d4af023c7b7576677f76283d8a524f2496b19cdc50"}}, {"name": "any", "value": {"type": ":Handle", "value": "@File:cd"}}]}}
    - {"type": ":Message", "message": {"name": "Take", "args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:100"}}, {"name": "pin", "value": {"type": ":Handle", "value": "@Bot:7"}}, {"name": "file", "value": {"type": ":Handle", "value": "@File:abcde~a2951261887894b7bc7f72d4af023c7b7576677f76283d8a524f2496b19cdc50"}}, {"name": "any", "value": {"type": ":Handle", "value": "@Other:1"}}]}}
    - {"type": ":Message", "message": {"name": "Take", "args": [{"name": "bot", "value": {"type": ":Handle", "value": "@File:ab"}}, {"name": "pin", "value": {"type": ":Handle", "value": "@Bot:7~1001"}}, {"name": "file", "value": {"type": ":Handle", "value": "@File:ab"}}, {"name": "any", "value": {"type": ":Number.int64", "value": "7"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.outOfRange", "place": "bot.id"}, {"code": "wire.missingVersion", "place": "pin.version"}, {"code": "wire.tooLong", "place": "file.id"}, {"code": "wire.typeMismatch", "place": "any"}]
    - [{"code": "wire.typeMismatch", "place": "bot"}, {"code": "wire.outOfRange", "place": "pin.version"}, {"code": "wire.missingVersion", "place": "file.version"}, {"code": "wire.typeMismatch", "place": "any"}]
```

---

## Test: fixed and recursive Lists

A List with `exactly` and a default may be shorter. A recursive List deeper than its depth is one issue at the List that goes on.

### Case description

```yaml
gesBlock: case
id: lists
requires:
  optional: [message-check]
schemaApi:
  sources: ["schema :Tree as { name: :Text max 2, kids: :List(:Tree) max 2 depth 2 }\nschema :Row as { three: :List(:Number integer between 0 and 9) exactly 3 default 0, two: :List(:Number integer between 0 and 9) exactly 2 }\nmessage Plant(tree: :Tree, row: :Row)\n"]
  root: Plant
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Plant", "args": [{"name": "tree", "value": {"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "kids", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Text", "value": "b"}}, {"key": "kids", "value": {"type": ":List", "items": []}}]}]}}]}}, {"name": "row", "value": {"type": ":Map", "entries": [{"key": "three", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}, {"key": "two", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}]}}]}}
    - {"type": ":Message", "message": {"name": "Plant", "args": [{"name": "tree", "value": {"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Text", "value": "a"}}, {"key": "kids", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Text", "value": "bcd"}}, {"key": "kids", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Text", "value": "c"}}, {"key": "kids", "value": {"type": ":List", "items": [{"type": ":Map", "entries": [{"key": "name", "value": {"type": ":Text", "value": "d"}}, {"key": "kids", "value": {"type": ":List", "items": []}}]}]}}]}]}}]}]}}]}}, {"name": "row", "value": {"type": ":Map", "entries": [{"key": "three", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "two", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "10"}]}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.tooLong", "place": "tree.kids[1].name"}, {"code": "wire.tooDeep", "place": "tree.kids[1].kids"}, {"code": "wire.tooLong", "place": "row.three"}, {"code": "wire.tooShort", "place": "row.two"}, {"code": "wire.outOfRange", "place": "row.two[1]"}]
```

---

## Test: failures

A failure needs the alternative `:Failure` with its reason; elsewhere it is a plain nothing. The open form takes any reason, but no
details without `with`.

### Case description

```yaml
gesBlock: case
id: failures
requires:
  optional: [message-check]
schemaApi:
  sources: ["schema :Why as { cell: :Number integer between 0 and 5 }\nmessage Answer(one: :Number integer | :Failure(#full), two: :Number integer | :Failure(#full) with :Why, three: :Number integer optional, four: :Number integer, five: :Boolean | :Failure optional)\n"]
  root: Answer
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Answer", "args": [{"name": "one", "value": {"type": ":Failure", "tag": "full"}}, {"name": "two", "value": {"type": ":Failure", "tag": "full", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "1"}}]}}}, {"name": "three", "value": {"type": ":Failure", "tag": "odd"}}, {"name": "four", "value": {"type": ":Number.int64", "value": "1"}}]}}
    - {"type": ":Message", "message": {"name": "Answer", "args": [{"name": "one", "value": {"type": ":Failure", "tag": "odd"}}, {"name": "two", "value": {"type": ":Failure", "tag": "full", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "6"}}]}}}, {"name": "three", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "four", "value": {"type": ":Failure", "tag": "full"}}]}}
    - {"type": ":Message", "message": {"name": "Answer", "args": [{"name": "one", "value": {"type": ":Nothing"}}, {"name": "two", "value": {"type": ":Failure", "tag": "odd", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "1"}}]}}}, {"name": "three", "value": {"type": ":Text", "value": "a"}}, {"name": "four", "value": {"type": ":Nothing"}}]}}
    - {"type": ":Message", "message": {"name": "Answer", "args": [{"name": "one", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "two", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "four", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "five", "value": {"type": ":Failure", "tag": "any", "details": {"type": ":Map", "entries": [{"key": "n", "value": {"type": ":Number.int64", "value": "1"}}]}}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.unknownTag", "place": "one:Failure"}, {"code": "wire.outOfRange", "place": "two:Failure.details.cell"}, {"code": "wire.nothingValue", "place": "four"}]
    - [{"code": "wire.nothingValue", "place": "one"}, {"code": "wire.unknownTag", "place": "two:Failure.tag"}, {"code": "wire.typeMismatch", "place": "three"}, {"code": "wire.nothingValue", "place": "four"}]
    - [{"code": "wire.typeMismatch", "place": "five:Failure"}]
```

---

## Test: data without a wire form

A field without a wire form is checked like a document and has the wire code of the same meaning.

### Case description

```yaml
gesBlock: case
id: free-data
requires:
  optional: [message-check]
schemaApi:
  sources: ["message Note(data: :Map, list: :List, text: :Text, many: :List(:Number integer between 0 and 9))\n"]
  root: Note
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Note", "args": [{"name": "data", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Nothing"}]}}]}}, {"name": "list", "value": {"type": ":List", "items": [{"type": ":Text", "value": "a"}, {"type": ":Number.int64", "value": "1"}]}}, {"name": "text", "value": {"type": ":Text", "value": "a long text without a maximum"}}, {"name": "many", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}]}}]}}
    - {"type": ":Message", "message": {"name": "Note", "args": [{"name": "data", "value": {"type": ":List", "items": []}}, {"name": "list", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "text", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "many", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Nothing"}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.typeMismatch", "place": "data"}, {"code": "wire.typeMismatch", "place": "list"}, {"code": "wire.typeMismatch", "place": "text"}, {"code": "wire.outOfRange", "place": "many[2]"}, {"code": "wire.nothingValue", "place": "many[3]"}]
```

---

## Test: defaults and the fields they read

A left-out field whose default is another field stands for that value, so both places have its issue, as in the completed message. Without that other field only the missing one counts.

### Case description

```yaml
gesBlock: case
id: defaults
requires:
  optional: [message-check]
schemaApi:
  sources: ["schema :Zone as { from: :Number integer between 0 and 9, to: :Number integer between 0 and 9 default from }\nmessage Mark(zone: :Zone)\n"]
  root: Mark
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Mark", "args": [{"name": "zone", "value": {"type": ":Map", "entries": [{"key": "from", "value": {"type": ":Number.int64", "value": "3"}}]}}]}}
    - {"type": ":Message", "message": {"name": "Mark", "args": [{"name": "zone", "value": {"type": ":Map", "entries": [{"key": "from", "value": {"type": ":Number.int64", "value": "10"}}]}}]}}
    - {"type": ":Message", "message": {"name": "Mark", "args": [{"name": "zone", "value": {"type": ":Map", "entries": [{"key": "to", "value": {"type": ":Number.int64", "value": "3"}}]}}]}}
    - {"type": ":Message", "message": {"name": "Mark", "args": [{"name": "zone", "value": {"type": ":Map", "entries": [{"key": "from", "value": {"type": ":Number.int64", "value": "10"}}, {"key": "to", "value": {"type": ":Number.int64", "value": "11"}}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.outOfRange", "place": "zone.from"}, {"code": "wire.outOfRange", "place": "zone.to"}]
    - [{"code": "wire.missingField", "place": "zone.from"}]
    - [{"code": "wire.outOfRange", "place": "zone.from"}, {"code": "wire.outOfRange", "place": "zone.to"}]
```

---

## Test: sets with parameters

The arguments of the set stand at their names and those of the carried message below `message`. A missing message is a missing argument.

### Case description

```yaml
gesBlock: case
id: set-parameters
requires:
  optional: [message-check]
schemaApi:
  sources: ["message Hit(target: :Number integer between 0 and 15) tags (#crit)\nmessage Stop()\nmessages Cmd(ids: :List(:Number integer between 0 and 7) max 2 default [], urgent: :Boolean optional) as (Hit, Stop)\n"]
  root: Cmd
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Cmd", "args": [{"name": "message", "value": {"type": ":Message", "message": {"name": "Hit", "args": [{"name": "target", "value": {"type": ":Number.int64", "value": "9"}}], "tags": ["crit"]}}}]}}
    - {"type": ":Message", "message": {"name": "Cmd", "args": [{"name": "ids", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "8"}]}}, {"name": "message", "value": {"type": ":Message", "message": {"name": "Hit", "args": [{"name": "target", "value": {"type": ":Number.int64", "value": "16"}}], "tags": ["odd"]}}}]}}
    - {"type": ":Message", "message": {"name": "Cmd", "args": [{"name": "ids", "value": {"type": ":List", "items": []}}]}}
    - {"type": ":Message", "message": {"name": "Cmd", "args": [{"name": "urgent", "value": {"type": ":Number.int64", "value": "1"}}, {"name": "message", "value": {"type": ":Message", "message": {"name": "Other", "args": []}}}]}}
    - {"type": ":Message", "message": {"name": "Cmd", "args": [{"name": "message", "value": {"type": ":Number.int64", "value": "1"}}]}}
    - {"type": ":Message", "message": {"name": "Hit", "args": [{"name": "target", "value": {"type": ":Number.int64", "value": "9"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.outOfRange", "place": "ids[2]"}, {"code": "wire.unknownTag", "place": "message"}, {"code": "wire.outOfRange", "place": "message.target"}]
    - [{"code": "wire.missingField", "place": "message"}]
    - [{"code": "wire.typeMismatch", "place": "urgent"}, {"code": "wire.typeMismatch", "place": "message"}]
    - [{"code": "wire.typeMismatch", "place": "message"}]
    - [{"code": "wire.typeMismatch", "place": ""}]
```

---

## Test: bounds from parameters

A bound that names a parameter counts with its value.

### Case description

```yaml
gesBlock: case
id: parameters
requires:
  optional: [message-check]
schemaApi:
  sources: ["parameter most: :Number\nmessage Set(value: :Number integer between 0 and most)\n"]
  root: Set
  bind: false
  parameters: {"most": "10"}
  checkMessages:
    - {"type": ":Message", "message": {"name": "Set", "args": [{"name": "value", "value": {"type": ":Number.int64", "value": "10"}}]}}
    - {"type": ":Message", "message": {"name": "Set", "args": [{"name": "value", "value": {"type": ":Number.int64", "value": "11"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.outOfRange", "place": "value"}]
```

---

## Test: bounds of parameters without a value

A bound whose parameter has no value is not checked; the other bound is.

### Case description

```yaml
gesBlock: case
id: parameters-absent
requires:
  optional: [message-check]
schemaApi:
  sources: ["parameter most: :Number\nmessage Set(value: :Number integer between 0 and most)\n"]
  root: Set
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Set", "args": [{"name": "value", "value": {"type": ":Number.int64", "value": "1000000"}}]}}
    - {"type": ":Message", "message": {"name": "Set", "args": [{"name": "value", "value": {"type": ":Number.int64", "value": "-1"}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - []
    - [{"code": "wire.outOfRange", "place": "value"}]
```

---

## Test: at most one hundred issues

The list ends with its hundredth issue; the argument after the List is not reached.

### Case description

```yaml
gesBlock: case
id: limit
requires:
  optional: [message-check]
schemaApi:
  sources: ["message Many(values: :List(:Number integer between 0 and 9) max 200, last: :Boolean)\n"]
  root: Many
  bind: false
  checkMessages:
    - {"type": ":Message", "message": {"name": "Many", "args": [{"name": "values", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.int64", "value": "10"}]}}]}}
```

### Expectation

```yaml
gesBlock: expect
schema:
  messageIssues:
    - [{"code": "wire.outOfRange", "place": "values[1]"}, {"code": "wire.outOfRange", "place": "values[2]"}, {"code": "wire.outOfRange", "place": "values[3]"}, {"code": "wire.outOfRange", "place": "values[4]"}, {"code": "wire.outOfRange", "place": "values[5]"}, {"code": "wire.outOfRange", "place": "values[6]"}, {"code": "wire.outOfRange", "place": "values[7]"}, {"code": "wire.outOfRange", "place": "values[8]"}, {"code": "wire.outOfRange", "place": "values[9]"}, {"code": "wire.outOfRange", "place": "values[10]"}, {"code": "wire.outOfRange", "place": "values[11]"}, {"code": "wire.outOfRange", "place": "values[12]"}, {"code": "wire.outOfRange", "place": "values[13]"}, {"code": "wire.outOfRange", "place": "values[14]"}, {"code": "wire.outOfRange", "place": "values[15]"}, {"code": "wire.outOfRange", "place": "values[16]"}, {"code": "wire.outOfRange", "place": "values[17]"}, {"code": "wire.outOfRange", "place": "values[18]"}, {"code": "wire.outOfRange", "place": "values[19]"}, {"code": "wire.outOfRange", "place": "values[20]"}, {"code": "wire.outOfRange", "place": "values[21]"}, {"code": "wire.outOfRange", "place": "values[22]"}, {"code": "wire.outOfRange", "place": "values[23]"}, {"code": "wire.outOfRange", "place": "values[24]"}, {"code": "wire.outOfRange", "place": "values[25]"}, {"code": "wire.outOfRange", "place": "values[26]"}, {"code": "wire.outOfRange", "place": "values[27]"}, {"code": "wire.outOfRange", "place": "values[28]"}, {"code": "wire.outOfRange", "place": "values[29]"}, {"code": "wire.outOfRange", "place": "values[30]"}, {"code": "wire.outOfRange", "place": "values[31]"}, {"code": "wire.outOfRange", "place": "values[32]"}, {"code": "wire.outOfRange", "place": "values[33]"}, {"code": "wire.outOfRange", "place": "values[34]"}, {"code": "wire.outOfRange", "place": "values[35]"}, {"code": "wire.outOfRange", "place": "values[36]"}, {"code": "wire.outOfRange", "place": "values[37]"}, {"code": "wire.outOfRange", "place": "values[38]"}, {"code": "wire.outOfRange", "place": "values[39]"}, {"code": "wire.outOfRange", "place": "values[40]"}, {"code": "wire.outOfRange", "place": "values[41]"}, {"code": "wire.outOfRange", "place": "values[42]"}, {"code": "wire.outOfRange", "place": "values[43]"}, {"code": "wire.outOfRange", "place": "values[44]"}, {"code": "wire.outOfRange", "place": "values[45]"}, {"code": "wire.outOfRange", "place": "values[46]"}, {"code": "wire.outOfRange", "place": "values[47]"}, {"code": "wire.outOfRange", "place": "values[48]"}, {"code": "wire.outOfRange", "place": "values[49]"}, {"code": "wire.outOfRange", "place": "values[50]"}, {"code": "wire.outOfRange", "place": "values[51]"}, {"code": "wire.outOfRange", "place": "values[52]"}, {"code": "wire.outOfRange", "place": "values[53]"}, {"code": "wire.outOfRange", "place": "values[54]"}, {"code": "wire.outOfRange", "place": "values[55]"}, {"code": "wire.outOfRange", "place": "values[56]"}, {"code": "wire.outOfRange", "place": "values[57]"}, {"code": "wire.outOfRange", "place": "values[58]"}, {"code": "wire.outOfRange", "place": "values[59]"}, {"code": "wire.outOfRange", "place": "values[60]"}, {"code": "wire.outOfRange", "place": "values[61]"}, {"code": "wire.outOfRange", "place": "values[62]"}, {"code": "wire.outOfRange", "place": "values[63]"}, {"code": "wire.outOfRange", "place": "values[64]"}, {"code": "wire.outOfRange", "place": "values[65]"}, {"code": "wire.outOfRange", "place": "values[66]"}, {"code": "wire.outOfRange", "place": "values[67]"}, {"code": "wire.outOfRange", "place": "values[68]"}, {"code": "wire.outOfRange", "place": "values[69]"}, {"code": "wire.outOfRange", "place": "values[70]"}, {"code": "wire.outOfRange", "place": "values[71]"}, {"code": "wire.outOfRange", "place": "values[72]"}, {"code": "wire.outOfRange", "place": "values[73]"}, {"code": "wire.outOfRange", "place": "values[74]"}, {"code": "wire.outOfRange", "place": "values[75]"}, {"code": "wire.outOfRange", "place": "values[76]"}, {"code": "wire.outOfRange", "place": "values[77]"}, {"code": "wire.outOfRange", "place": "values[78]"}, {"code": "wire.outOfRange", "place": "values[79]"}, {"code": "wire.outOfRange", "place": "values[80]"}, {"code": "wire.outOfRange", "place": "values[81]"}, {"code": "wire.outOfRange", "place": "values[82]"}, {"code": "wire.outOfRange", "place": "values[83]"}, {"code": "wire.outOfRange", "place": "values[84]"}, {"code": "wire.outOfRange", "place": "values[85]"}, {"code": "wire.outOfRange", "place": "values[86]"}, {"code": "wire.outOfRange", "place": "values[87]"}, {"code": "wire.outOfRange", "place": "values[88]"}, {"code": "wire.outOfRange", "place": "values[89]"}, {"code": "wire.outOfRange", "place": "values[90]"}, {"code": "wire.outOfRange", "place": "values[91]"}, {"code": "wire.outOfRange", "place": "values[92]"}, {"code": "wire.outOfRange", "place": "values[93]"}, {"code": "wire.outOfRange", "place": "values[94]"}, {"code": "wire.outOfRange", "place": "values[95]"}, {"code": "wire.outOfRange", "place": "values[96]"}, {"code": "wire.outOfRange", "place": "values[97]"}, {"code": "wire.outOfRange", "place": "values[98]"}, {"code": "wire.outOfRange", "place": "values[99]"}, {"code": "wire.outOfRange", "place": "values[100]"}]
```
