---
formatVersion: 1
suiteId: api.schema-computed-selectors
title: GES selectors with a condition in computed fields
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES selectors with a condition in computed fields

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies `[:count item where condition]`, `[:any item where condition]` and `[:all item where condition]` over
the Lists of a schema: only a condition that is true passes, so an absent field or `0 / 0` in it neither counts nor passes.

---

## Test: counts and tests with a condition

The condition reads fields and computed fields of the element, or the element itself where it is a number, a tag or a Boolean.

### Case description

```yaml
gesBlock: case
id: selectors
schemaApi: {"sources": ["tags :Rank as (#none, #item, #boss)\nhandle @Owner of :Owner with id :Number integer between 0 and 99\nschema :Owner as { n: :Number }\nschema :Flow as {\n  limit: :Number integer between 0 and 9 optional\n  viewer: @Owner optional\n  rank: :Rank\n  open: :Boolean\n  steps: :List(:Step) max 4\n  levels: :List(:Number between 0 and 10 step 0.5) max 5\n  big: :List(:Number integer) max 3\n  ranks: :List(:Rank) max 3\n  flags: :List(:Boolean) max 3\n  owners: :List(@Owner) max 3\n  rows: :List(:List(:Number integer between 0 and 9) max 3) max 4\n  stepCount: :Number computed by steps[:count step where step.counted]\n  anyOff: :Boolean computed by steps[:any s where not s.active]\n  allOn: :Boolean computed by steps[:all s where s.active]\n  high: :Number computed by levels[:count l where l > 3]\n  anyHigh: :Boolean computed by levels[:any l where l > 9.5]\n  allHigh: :Boolean computed by levels[:all l where l > 3]\n  sameRank: :Number computed by ranks[:count r where r = rank]\n  boss: :Boolean computed by ranks[:any r where r = #boss]\n  noItem: :Boolean computed by ranks[:all r where r <> #item]\n  flagged: :Number computed by flags[:count f where f]\n  anyFlag: :Boolean computed by flags[:any f where f]\n  allFlags: :Boolean computed by flags[:all f where f]\n  share: :Number computed by steps[:count s where s.counted] / steps[:count] default 0\n  halves: :Number computed by steps[:count s where s.counted] * 2 when steps[:any s where s.counted], otherwise -1\n  both: :Boolean computed by not steps[:any s where s.n > 8] and steps[:all s where s.n > 0]\n}\nschema :Step as {\n  n: :Number integer between 0 and 9\n  active: :Boolean\n  extra: :Number integer between 0 and 9 optional\n  notes: :List(:Number integer between 0 and 9) max 3\n  bigs: :List(:Number integer) max 3\n  counted: :Boolean computed by active and n > 2\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740992"}, {"type": ":Number.int64", "value": "9007199254740993"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": false}]}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.binary64", "value": "0.5"}]}}, {"key": "limit", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "open", "value": {"type": ":Boolean", "value": true}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:3"}, {"type": ":Handle", "value": "@Owner:7"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "boss"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "boss"}, {"type": ":Tag", "value": "none"}, {"type": ":Tag", "value": "boss"}]}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}]}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": []}}, {"key": "n", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": false}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}]}}]}]}}, {"key": "viewer", "value": {"type": ":Handle", "value": "@Owner:7"}}]}, "decode": "e9c1abc7900200000000004000204863223a000000000000004000000000000000600000000000000060878601000000000040000200000000004000080000000000000016cdc1618694cf0c"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "e9c1abc7900200000000004000204863223a000000000000004000000000000000600000000000000060878601000000000040000200000000004000080000000000000016cdc1618694cf0c"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "allFlags", "value": {"type": ":Boolean", "value": false}}, {"key": "allHigh", "value": {"type": ":Boolean", "value": false}}, {"key": "allOn", "value": {"type": ":Boolean", "value": false}}, {"key": "anyFlag", "value": {"type": ":Boolean", "value": true}}, {"key": "anyHigh", "value": {"type": ":Boolean", "value": true}}, {"key": "anyOff", "value": {"type": ":Boolean", "value": true}}, {"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740992"}, {"type": ":Number.int64", "value": "9007199254740993"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "boss", "value": {"type": ":Boolean", "value": true}}, {"key": "both", "value": {"type": ":Boolean", "value": false}}, {"key": "flagged", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": false}]}}, {"key": "halves", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "high", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.binary64", "value": "0.5"}]}}, {"key": "limit", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "noItem", "value": {"type": ":Boolean", "value": true}}, {"key": "open", "value": {"type": ":Boolean", "value": true}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:3"}, {"type": ":Handle", "value": "@Owner:7"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "boss"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "boss"}, {"type": ":Tag", "value": "none"}, {"type": ":Tag", "value": "boss"}]}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}]}]}}, {"key": "sameRank", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "share", "value": {"type": ":Number.binary64", "value": "0.3333333333333333"}}, {"key": "stepCount", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": true}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": []}}, {"key": "counted", "value": {"type": ":Boolean", "value": false}}, {"key": "extra", "value": {"type": ":Nothing"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": false}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": false}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}]}}]}]}}, {"key": "viewer", "value": {"type": ":Handle", "value": "@Owner:7"}}]}, "byteCount": 76}}
```

---

## Test: counts and tests over empty Lists

No element passes: a count is 0, `:any` false and `:all` true.

### Case description

```yaml
gesBlock: case
id: selectors-empty
schemaApi: {"sources": ["tags :Rank as (#none, #item, #boss)\nhandle @Owner of :Owner with id :Number integer between 0 and 99\nschema :Owner as { n: :Number }\nschema :Flow as {\n  limit: :Number integer between 0 and 9 optional\n  viewer: @Owner optional\n  rank: :Rank\n  open: :Boolean\n  steps: :List(:Step) max 4\n  levels: :List(:Number between 0 and 10 step 0.5) max 5\n  big: :List(:Number integer) max 3\n  ranks: :List(:Rank) max 3\n  flags: :List(:Boolean) max 3\n  owners: :List(@Owner) max 3\n  rows: :List(:List(:Number integer between 0 and 9) max 3) max 4\n  stepCount: :Number computed by steps[:count step where step.counted]\n  anyOff: :Boolean computed by steps[:any s where not s.active]\n  allOn: :Boolean computed by steps[:all s where s.active]\n  high: :Number computed by levels[:count l where l > 3]\n  anyHigh: :Boolean computed by levels[:any l where l > 9.5]\n  allHigh: :Boolean computed by levels[:all l where l > 3]\n  sameRank: :Number computed by ranks[:count r where r = rank]\n  boss: :Boolean computed by ranks[:any r where r = #boss]\n  noItem: :Boolean computed by ranks[:all r where r <> #item]\n  flagged: :Number computed by flags[:count f where f]\n  anyFlag: :Boolean computed by flags[:any f where f]\n  allFlags: :Boolean computed by flags[:all f where f]\n  share: :Number computed by steps[:count s where s.counted] / steps[:count] default 0\n  halves: :Number computed by steps[:count s where s.counted] * 2 when steps[:any s where s.counted], otherwise -1\n  both: :Boolean computed by not steps[:any s where s.n > 8] and steps[:all s where s.n > 0]\n}\nschema :Step as {\n  n: :Number integer between 0 and 9\n  active: :Boolean\n  extra: :Number integer between 0 and 9 optional\n  notes: :List(:Number integer between 0 and 9) max 3\n  bigs: :List(:Number integer) max 3\n  counted: :Boolean computed by active and n > 2\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "big", "value": {"type": ":List", "items": []}}, {"key": "flags", "value": {"type": ":List", "items": []}}, {"key": "levels", "value": {"type": ":List", "items": []}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "owners", "value": {"type": ":List", "items": []}}, {"key": "rank", "value": {"type": ":Tag", "value": "item"}}, {"key": "ranks", "value": {"type": ":List", "items": []}}, {"key": "rows", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "decode": "040000"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "040000"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "allFlags", "value": {"type": ":Boolean", "value": true}}, {"key": "allHigh", "value": {"type": ":Boolean", "value": true}}, {"key": "allOn", "value": {"type": ":Boolean", "value": true}}, {"key": "anyFlag", "value": {"type": ":Boolean", "value": false}}, {"key": "anyHigh", "value": {"type": ":Boolean", "value": false}}, {"key": "anyOff", "value": {"type": ":Boolean", "value": false}}, {"key": "big", "value": {"type": ":List", "items": []}}, {"key": "boss", "value": {"type": ":Boolean", "value": false}}, {"key": "both", "value": {"type": ":Boolean", "value": true}}, {"key": "flagged", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "flags", "value": {"type": ":List", "items": []}}, {"key": "halves", "value": {"type": ":Number.int64", "value": "-1"}}, {"key": "high", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "levels", "value": {"type": ":List", "items": []}}, {"key": "limit", "value": {"type": ":Nothing"}}, {"key": "noItem", "value": {"type": ":Boolean", "value": true}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "owners", "value": {"type": ":List", "items": []}}, {"key": "rank", "value": {"type": ":Tag", "value": "item"}}, {"key": "ranks", "value": {"type": ":List", "items": []}}, {"key": "rows", "value": {"type": ":List", "items": []}}, {"key": "sameRank", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "share", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "stepCount", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "steps", "value": {"type": ":List", "items": []}}, {"key": "viewer", "value": {"type": ":Nothing"}}]}, "byteCount": 3}}
```

---

## Test: counts and tests where every element passes

`:all` is true where each condition is.

### Case description

```yaml
gesBlock: case
id: selectors-passing
schemaApi: {"sources": ["tags :Rank as (#none, #item, #boss)\nhandle @Owner of :Owner with id :Number integer between 0 and 99\nschema :Owner as { n: :Number }\nschema :Flow as {\n  limit: :Number integer between 0 and 9 optional\n  viewer: @Owner optional\n  rank: :Rank\n  open: :Boolean\n  steps: :List(:Step) max 4\n  levels: :List(:Number between 0 and 10 step 0.5) max 5\n  big: :List(:Number integer) max 3\n  ranks: :List(:Rank) max 3\n  flags: :List(:Boolean) max 3\n  owners: :List(@Owner) max 3\n  rows: :List(:List(:Number integer between 0 and 9) max 3) max 4\n  stepCount: :Number computed by steps[:count step where step.counted]\n  anyOff: :Boolean computed by steps[:any s where not s.active]\n  allOn: :Boolean computed by steps[:all s where s.active]\n  high: :Number computed by levels[:count l where l > 3]\n  anyHigh: :Boolean computed by levels[:any l where l > 9.5]\n  allHigh: :Boolean computed by levels[:all l where l > 3]\n  sameRank: :Number computed by ranks[:count r where r = rank]\n  boss: :Boolean computed by ranks[:any r where r = #boss]\n  noItem: :Boolean computed by ranks[:all r where r <> #item]\n  flagged: :Number computed by flags[:count f where f]\n  anyFlag: :Boolean computed by flags[:any f where f]\n  allFlags: :Boolean computed by flags[:all f where f]\n  share: :Number computed by steps[:count s where s.counted] / steps[:count] default 0\n  halves: :Number computed by steps[:count s where s.counted] * 2 when steps[:any s where s.counted], otherwise -1\n  both: :Boolean computed by not steps[:any s where s.n > 8] and steps[:all s where s.n > 0]\n}\nschema :Step as {\n  n: :Number integer between 0 and 9\n  active: :Boolean\n  extra: :Number integer between 0 and 9 optional\n  notes: :List(:Number integer between 0 and 9) max 3\n  bigs: :List(:Number integer) max 3\n  counted: :Boolean computed by active and n > 2\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": true}]}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:1"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "item"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "item"}]}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}, {"type": ":List", "items": []}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "5"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "6"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}]}}]}]}}]}, "decode": "44f3581501000000000000009d4784050000000000000006000000000000003aa80000000000001080f2022a00"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "44f3581501000000000000009d4784050000000000000006000000000000003aa80000000000001080f2022a00"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "allFlags", "value": {"type": ":Boolean", "value": true}}, {"key": "allHigh", "value": {"type": ":Boolean", "value": true}}, {"key": "allOn", "value": {"type": ":Boolean", "value": true}}, {"key": "anyFlag", "value": {"type": ":Boolean", "value": true}}, {"key": "anyHigh", "value": {"type": ":Boolean", "value": false}}, {"key": "anyOff", "value": {"type": ":Boolean", "value": false}}, {"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "boss", "value": {"type": ":Boolean", "value": false}}, {"key": "both", "value": {"type": ":Boolean", "value": true}}, {"key": "flagged", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": true}]}}, {"key": "halves", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "high", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "limit", "value": {"type": ":Nothing"}}, {"key": "noItem", "value": {"type": ":Boolean", "value": false}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:1"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "item"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "item"}]}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}, {"type": ":List", "items": []}]}}, {"key": "sameRank", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "share", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "stepCount", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": true}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "5"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "6"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": true}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}]}}]}]}}, {"key": "viewer", "value": {"type": ":Nothing"}}]}, "byteCount": 45}}
```

---

## Test: conditions that give nothing

The second step lacks `extra` and has `n` 0, so its conditions give nothing: it does not count, passes no `:any` and makes `:all` false. The fields need no guard.

### Case description

```yaml
gesBlock: case
id: nothing
schemaApi: {"sources": ["tags :Rank as (#none, #item, #boss)\nhandle @Owner of :Owner with id :Number integer between 0 and 99\nschema :Owner as { n: :Number }\nschema :Flow as {\n  limit: :Number integer between 0 and 9 optional\n  viewer: @Owner optional\n  rank: :Rank\n  open: :Boolean\n  steps: :List(:Step) max 4\n  levels: :List(:Number between 0 and 10 step 0.5) max 5\n  big: :List(:Number integer) max 3\n  ranks: :List(:Rank) max 3\n  flags: :List(:Boolean) max 3\n  owners: :List(@Owner) max 3\n  rows: :List(:List(:Number integer between 0 and 9) max 3) max 4\n  over: :Number computed by steps[:count s where s.extra > 0]\n  notOver: :Number computed by steps[:count s where not (s.extra > 0)]\n  anyOver: :Boolean computed by steps[:any s where s.extra > 2]\n  anyNotOver: :Boolean computed by steps[:any s where not (s.extra > 0)]\n  allOver: :Boolean computed by steps[:all s where s.extra > 0]\n  allNotOver: :Boolean computed by steps[:all s where not (s.extra > 9)]\n  lacking: :Number computed by steps[:count s where not (s.extra has value)]\n  allKnown: :Boolean computed by steps[:all s where s.extra has value]\n  fallback: :Number computed by steps[:count s where (s.extra default 5) > 2]\n  known: :Number computed by steps[:count s where (not (s.extra > 2)) has value]\n  ratio: :Number computed by steps[:count s where s.n / s.n = 1]\n  noRatio: :Number computed by steps[:count s where s.n / s.n <> 1]\n  allRatio: :Boolean computed by steps[:all s where s.n / s.n = 1]\n  mine: :Boolean computed by owners[:any o where o = viewer]\n  notMine: :Number computed by owners[:count o where o <> viewer]\n  below: :Number computed by levels[:count l where l < limit]\n  allBelow: :Boolean computed by levels[:all l where l < limit]\n}\nschema :Step as {\n  n: :Number integer between 0 and 9\n  active: :Boolean\n  extra: :Number integer between 0 and 9 optional\n  notes: :List(:Number integer between 0 and 9) max 3\n  bigs: :List(:Number integer) max 3\n  counted: :Boolean computed by active and n > 2\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740992"}, {"type": ":Number.int64", "value": "9007199254740993"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": false}]}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.binary64", "value": "0.5"}]}}, {"key": "limit", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "open", "value": {"type": ":Boolean", "value": true}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:3"}, {"type": ":Handle", "value": "@Owner:7"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "boss"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "boss"}, {"type": ":Tag", "value": "none"}, {"type": ":Tag", "value": "boss"}]}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}]}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": []}}, {"key": "n", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": false}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}]}}]}]}}, {"key": "viewer", "value": {"type": ":Handle", "value": "@Owner:7"}}]}, "decode": "e9c1abc7900200000000004000204863223a000000000000004000000000000000600000000000000060878601000000000040000200000000004000080000000000000016cdc1618694cf0c"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "e9c1abc7900200000000004000204863223a000000000000004000000000000000600000000000000060878601000000000040000200000000004000080000000000000016cdc1618694cf0c"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "allBelow", "value": {"type": ":Boolean", "value": false}}, {"key": "allKnown", "value": {"type": ":Boolean", "value": false}}, {"key": "allNotOver", "value": {"type": ":Boolean", "value": false}}, {"key": "allOver", "value": {"type": ":Boolean", "value": false}}, {"key": "allRatio", "value": {"type": ":Boolean", "value": false}}, {"key": "anyNotOver", "value": {"type": ":Boolean", "value": false}}, {"key": "anyOver", "value": {"type": ":Boolean", "value": true}}, {"key": "below", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740992"}, {"type": ":Number.int64", "value": "9007199254740993"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "fallback", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": false}]}}, {"key": "known", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "lacking", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.binary64", "value": "0.5"}]}}, {"key": "limit", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "mine", "value": {"type": ":Boolean", "value": true}}, {"key": "noRatio", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notMine", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "notOver", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "open", "value": {"type": ":Boolean", "value": true}}, {"key": "over", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:3"}, {"type": ":Handle", "value": "@Owner:7"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "boss"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "boss"}, {"type": ":Tag", "value": "none"}, {"type": ":Tag", "value": "boss"}]}}, {"key": "ratio", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}]}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": true}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": []}}, {"key": "counted", "value": {"type": ":Boolean", "value": false}}, {"key": "extra", "value": {"type": ":Nothing"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": false}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": false}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}]}}]}]}}, {"key": "viewer", "value": {"type": ":Handle", "value": "@Owner:7"}}]}, "byteCount": 76}}
```

---

## Test: conditions over absent fields of the record

Without `viewer` and `limit` the conditions that read them give nothing for every element.

### Case description

```yaml
gesBlock: case
id: nothing-record
schemaApi: {"sources": ["tags :Rank as (#none, #item, #boss)\nhandle @Owner of :Owner with id :Number integer between 0 and 99\nschema :Owner as { n: :Number }\nschema :Flow as {\n  limit: :Number integer between 0 and 9 optional\n  viewer: @Owner optional\n  rank: :Rank\n  open: :Boolean\n  steps: :List(:Step) max 4\n  levels: :List(:Number between 0 and 10 step 0.5) max 5\n  big: :List(:Number integer) max 3\n  ranks: :List(:Rank) max 3\n  flags: :List(:Boolean) max 3\n  owners: :List(@Owner) max 3\n  rows: :List(:List(:Number integer between 0 and 9) max 3) max 4\n  over: :Number computed by steps[:count s where s.extra > 0]\n  notOver: :Number computed by steps[:count s where not (s.extra > 0)]\n  anyOver: :Boolean computed by steps[:any s where s.extra > 2]\n  anyNotOver: :Boolean computed by steps[:any s where not (s.extra > 0)]\n  allOver: :Boolean computed by steps[:all s where s.extra > 0]\n  allNotOver: :Boolean computed by steps[:all s where not (s.extra > 9)]\n  lacking: :Number computed by steps[:count s where not (s.extra has value)]\n  allKnown: :Boolean computed by steps[:all s where s.extra has value]\n  fallback: :Number computed by steps[:count s where (s.extra default 5) > 2]\n  known: :Number computed by steps[:count s where (not (s.extra > 2)) has value]\n  ratio: :Number computed by steps[:count s where s.n / s.n = 1]\n  noRatio: :Number computed by steps[:count s where s.n / s.n <> 1]\n  allRatio: :Boolean computed by steps[:all s where s.n / s.n = 1]\n  mine: :Boolean computed by owners[:any o where o = viewer]\n  notMine: :Number computed by owners[:count o where o <> viewer]\n  below: :Number computed by levels[:count l where l < limit]\n  allBelow: :Boolean computed by levels[:all l where l < limit]\n}\nschema :Step as {\n  n: :Number integer between 0 and 9\n  active: :Boolean\n  extra: :Number integer between 0 and 9 optional\n  notes: :List(:Number integer between 0 and 9) max 3\n  bigs: :List(:Number integer) max 3\n  counted: :Boolean computed by active and n > 2\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": true}]}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:1"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "item"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "item"}]}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}, {"type": ":List", "items": []}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "5"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "6"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}]}}]}]}}]}, "decode": "44f3581501000000000000009d4784050000000000000006000000000000003aa80000000000001080f2022a00"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "44f3581501000000000000009d4784050000000000000006000000000000003aa80000000000001080f2022a00"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "allBelow", "value": {"type": ":Boolean", "value": false}}, {"key": "allKnown", "value": {"type": ":Boolean", "value": true}}, {"key": "allNotOver", "value": {"type": ":Boolean", "value": true}}, {"key": "allOver", "value": {"type": ":Boolean", "value": true}}, {"key": "allRatio", "value": {"type": ":Boolean", "value": true}}, {"key": "anyNotOver", "value": {"type": ":Boolean", "value": false}}, {"key": "anyOver", "value": {"type": ":Boolean", "value": true}}, {"key": "below", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "fallback", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": true}]}}, {"key": "known", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "lacking", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "limit", "value": {"type": ":Nothing"}}, {"key": "mine", "value": {"type": ":Boolean", "value": false}}, {"key": "noRatio", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notMine", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notOver", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "over", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:1"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "item"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "item"}]}}, {"key": "ratio", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}, {"type": ":List", "items": []}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": true}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "5"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "6"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": true}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "1"}]}}]}]}}, {"key": "viewer", "value": {"type": ":Nothing"}}]}, "byteCount": 45}}
```

---

## Test: conditions with aggregates and exact integers

An aggregate without a variable reads a List of the element, the element itself or a List of the record; integers beyond 2^53 stay exact.

### Case description

```yaml
gesBlock: case
id: nested
schemaApi: {"sources": ["tags :Rank as (#none, #item, #boss)\nhandle @Owner of :Owner with id :Number integer between 0 and 99\nschema :Owner as { n: :Number }\nschema :Flow as {\n  limit: :Number integer between 0 and 9 optional\n  viewer: @Owner optional\n  rank: :Rank\n  open: :Boolean\n  steps: :List(:Step) max 4\n  levels: :List(:Number between 0 and 10 step 0.5) max 5\n  big: :List(:Number integer) max 3\n  ranks: :List(:Rank) max 3\n  flags: :List(:Boolean) max 3\n  owners: :List(@Owner) max 3\n  rows: :List(:List(:Number integer between 0 and 9) max 3) max 4\n  wide: :Number computed by rows[:count row where row[:count] > 1 and row[:sum] > limit]\n  long: :Boolean computed by rows[:any row where row[:count] > 2]\n  noted: :Number computed by steps[:count s where s.notes[:count] > 1 and s.active]\n  heavy: :Boolean computed by steps[:all s where s.notes[:sum] < levels[:count] * 5]\n  laden: :Number computed by steps[:count s where s.bigs[:sum] > 9007199254740992]\n  bigNotes: :Boolean computed by steps[:any s where s.bigs[:sum] + s.bigs[:count] = 9]\n  exact: :Number computed by big[:count b where b + 1 > 9007199254740993]\n  exactAny: :Boolean computed by big[:any b where b + 1 > 9007199254740993 or b = limit]\n  exactAll: :Boolean computed by big[:all b where b + 1 > 9007199254740993]\n  exactUse: :Number computed by steps[:count s where s.n > 4] + big[:count b where b + 1 > 5]\n  outside: :Number computed by steps[:count s where open]\n  outsideAny: :Boolean computed by steps[:any s where open]\n  always: :Number computed by steps[:count s where s.n has value]\n  alwaysAny: :Boolean computed by steps[:any s where s.n has value]\n  notAny: :Boolean computed by not steps[:any s where s.n has value]\n  notAll: :Boolean computed by not steps[:all s where not s.active]\n  alwaysAll: :Boolean computed by steps[:all s where s.n has value]\n  never: :Number computed by steps[:count s where not (s.n has value)]\n  neverAny: :Boolean computed by steps[:any s where not (s.n has value)]\n  neverAll: :Boolean computed by steps[:all s where not (s.n has value)]\n}\nschema :Step as {\n  n: :Number integer between 0 and 9\n  active: :Boolean\n  extra: :Number integer between 0 and 9 optional\n  notes: :List(:Number integer between 0 and 9) max 3\n  bigs: :List(:Number integer) max 3\n  counted: :Boolean computed by active and n > 2\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740992"}, {"type": ":Number.int64", "value": "9007199254740993"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": false}]}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.binary64", "value": "0.5"}]}}, {"key": "limit", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "open", "value": {"type": ":Boolean", "value": true}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:3"}, {"type": ":Handle", "value": "@Owner:7"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "boss"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "boss"}, {"type": ":Tag", "value": "none"}, {"type": ":Tag", "value": "boss"}]}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}]}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": []}}, {"key": "n", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": false}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}]}}]}]}}, {"key": "viewer", "value": {"type": ":Handle", "value": "@Owner:7"}}]}, "decode": "e9c1abc7900200000000004000204863223a000000000000004000000000000000600000000000000060878601000000000040000200000000004000080000000000000016cdc1618694cf0c"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "e9c1abc7900200000000004000204863223a000000000000004000000000000000600000000000000060878601000000000040000200000000004000080000000000000016cdc1618694cf0c"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "always", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "alwaysAll", "value": {"type": ":Boolean", "value": true}}, {"key": "alwaysAny", "value": {"type": ":Boolean", "value": true}}, {"key": "big", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740992"}, {"type": ":Number.int64", "value": "9007199254740993"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "bigNotes", "value": {"type": ":Boolean", "value": true}}, {"key": "exact", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "exactAll", "value": {"type": ":Boolean", "value": false}}, {"key": "exactAny", "value": {"type": ":Boolean", "value": true}}, {"key": "exactUse", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "flags", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": true}, {"type": ":Boolean", "value": false}]}}, {"key": "heavy", "value": {"type": ":Boolean", "value": true}}, {"key": "laden", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "levels", "value": {"type": ":List", "items": [{"type": ":Number.binary64", "value": "3.5"}, {"type": ":Number.int64", "value": "10"}, {"type": ":Number.binary64", "value": "0.5"}]}}, {"key": "limit", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "long", "value": {"type": ":Boolean", "value": true}}, {"key": "never", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "neverAll", "value": {"type": ":Boolean", "value": false}}, {"key": "neverAny", "value": {"type": ":Boolean", "value": false}}, {"key": "notAll", "value": {"type": ":Boolean", "value": true}}, {"key": "notAny", "value": {"type": ":Boolean", "value": false}}, {"key": "noted", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "open", "value": {"type": ":Boolean", "value": true}}, {"key": "outside", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "outsideAny", "value": {"type": ":Boolean", "value": true}}, {"key": "owners", "value": {"type": ":List", "items": [{"type": ":Handle", "value": "@Owner:3"}, {"type": ":Handle", "value": "@Owner:7"}]}}, {"key": "rank", "value": {"type": ":Tag", "value": "boss"}}, {"key": "ranks", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "boss"}, {"type": ":Tag", "value": "none"}, {"type": ":Tag", "value": "boss"}]}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "3"}]}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9007199254740993"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": true}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": true}}, {"key": "bigs", "value": {"type": ":List", "items": []}}, {"key": "counted", "value": {"type": ":Boolean", "value": false}}, {"key": "extra", "value": {"type": ":Nothing"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": []}}]}, {"type": ":Step", "entries": [{"key": "active", "value": {"type": ":Boolean", "value": false}}, {"key": "bigs", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}, {"key": "counted", "value": {"type": ":Boolean", "value": false}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "n", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}, {"type": ":Number.int64", "value": "4"}]}}]}]}}, {"key": "viewer", "value": {"type": ":Handle", "value": "@Owner:7"}}, {"key": "wide", "value": {"type": ":Number.int64", "value": "1"}}]}, "byteCount": 76}}
```

---

## Test: the canonical form

The condition follows the List.

### Case description

```yaml
gesBlock: case
id: canonical
schemaApi: {"sources": ["schema :Flow as {\n  steps: :List(:Step) max 4\n  a: :Number computed by steps[:count s where s.twice > 4]\n  b: :Boolean computed by steps[:any s where s.extra has value]\n  c: :Boolean computed by steps[ :all  s  where\n    s.points > 1 ]\n  d: :Number computed by steps[:count]\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  extra: :Number integer between 0 and 9 optional\n  twice: :Number computed by points * 2\n}\n"], "root": "Flow", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Flow\nfield steps List(Step) max 4\ncomputed a Number (count (field steps) (greater (item twice) (number 4e0)))\ncomputed b Boolean (any (field steps) (hasValue (item extra)))\ncomputed c Boolean (all (field steps) (greater (item points) (number 1e0)))\ncomputed d Number (count (field steps))\nschema Step\nfield points Number integer between 0e0 9e0\nfield extra Number integer between 0e0 9e0 optional\ncomputed twice Number (multiply (field points) (number 2e0))\n"}
```

---

## Test: the rule of a filtered projection

A rule reads selectors as a computed field does.

### Case description

```yaml
gesBlock: case
id: filter
schemaApi: {"sources": ["projection :Ready of :Flow where steps[:all s where s.extra has value] and steps[:count s where s.twice > 4] > 0\nschema :Flow as {\n  steps: :List(:Step) max 4\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  extra: :Number integer between 0 and 9 optional\n  twice: :Number computed by points * 2\n}\n"], "root": "Ready", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Ready\nfield steps List(Step) max 4\nwhere (and (all (field steps) (hasValue (item extra))) (greater (count (field steps) (greater (item twice) (number 4e0))) (number 0e0)))\nreads field steps List(Step) max 4\nschema Step\nfield points Number integer between 0e0 9e0\nfield extra Number integer between 0e0 9e0 optional\ncomputed twice Number (multiply (field points) (number 2e0))\n"}
```

---

## Test: entries that pass a rule with selectors

`big` passes both rules, `small` none and `none`, which has no steps, only `:all`.

### Case description

```yaml
gesBlock: case
id: filter-entries
schemaApi: {"sources": ["schema :Flow as {\n  steps: :List(:Step) max 4\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  extra: :Number integer between 0 and 9 optional\n  twice: :Number computed by points * 2\n}\nprojection :Ready of :Flow where steps[:all s where s.twice > 4]\nprojection :Open of :Flow where steps[:any s where s.extra > 2]\nhandle @Flow of :Flow with id :Text max 16\nschema :Use as { ready: @Flow in :Ready optional, open: @Flow in :Open optional }\nhandle @Use of :Use with id :Text max 16\n"], "store": {"files": [{"root": "content", "path": "flows.gesd", "text": ":Store(@Flow)\nsmall: [steps: [[points: 4], [points: 1, extra: 2]]]\nbig: [steps: [[points: 3], [points: 4, extra: 3]]]\nnone: [steps: []]\n"}, {"root": "content", "path": "uses.gesd", "text": ":Store(@Use)\na: [ready: @big, open: @big]\nb: [ready: @small]\nc: [open: @small]\nd: [ready: @none]\ne: [open: @none]\n"}], "stores": [{"type": "Flow", "roots": [{"name": "content", "path": "flows.gesd"}]}, {"type": "Use", "roots": [{"name": "content", "path": "uses.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "uses.gesd", "line": 3, "column": 12}, "fieldPath": "ready", "other": {"root": "content", "path": "flows.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "uses.gesd", "line": 4, "column": 11}, "fieldPath": "open", "other": {"root": "content", "path": "flows.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "uses.gesd", "line": 6, "column": 11}, "fieldPath": "open", "other": {"root": "content", "path": "flows.gesd", "line": 4, "column": 1}}]}}
```

---

## Test: a visibility rule with a selector

A rule of a network tests the elements of the state against a party value.

### Case description

```yaml
gesBlock: case
id: visibility
schemaApi: {"sources": ["network :Work as {\n  party limit: :Number integer between 0 and 99\n  server publishes :Tick reliable\n  server owns @Flow visible where steps[:any s where s.twice > party.limit]\n}\nwire schema :Tick as { count: :Number integer between 0 and 99 }\nhandle @Flow of :Flow with id :Text max 16\nschema :Flow as {\n  steps: :List(:Step) max 4\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  extra: :Number integer between 0 and 9 optional\n  twice: :Number computed by points * 2\n}\n"], "network": "Work"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Work\nroute server publishes Tick reliable 0 4f6aa305c0751c29\nparty limit Number integer between 0e0 99e0\nowns server Flow 0dd5c3ae94e4276f 6fe92c35b9e3bae3 visible (any (field steps) (greater (item twice) (party limit)))\nstore Flow server Flow 6e89c60667deb52e\n", "hash": "de3814dc5f9e615a"}}
```

---

## Test: no filter

A filtered List would only be counted or tested; `[:count item where condition]` does that.

### Case description

```yaml
gesBlock: case
id: error-filter
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:filter b where b.on][:count] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 156}}
```

---

## Test: another selector of scripts

### Case description

```yaml
gesBlock: case
id: error-unknown-selector
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:average b => b.m] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 156}}
```

---

## Test: a test without a variable

As in scripts a test names its element.

### Case description

```yaml
gesBlock: case
id: error-no-variable
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Boolean computed by bs[:any] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 162}}
```

---

## Test: a variable without a condition

### Case description

```yaml
gesBlock: case
id: error-no-condition
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:count b] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 165}}
```

---

## Test: a count with an arrow

A count takes a condition, no projection.

### Case description

```yaml
gesBlock: case
id: error-arrow
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:count b => b.m] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 166}}
```

---

## Test: a sum with a condition

A sum takes a projection, which may be a choice.

### Case description

```yaml
gesBlock: case
id: error-sum-where
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:sum b where b.on] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 164}}
```

---

## Test: a condition that is no Boolean

### Case description

```yaml
gesBlock: case
id: error-condition-type
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:count b where b.m] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 174}}
```

---

## Test: a count is no Boolean

### Case description

```yaml
gesBlock: case
id: error-count-type
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Boolean computed by bs[:count b where b.on] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 157}}
```

---

## Test: a test is no number

### Case description

```yaml
gesBlock: case
id: error-any-type
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:any b where b.on] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 156}}
```

---

## Test: a variable within a selector

An aggregate over a List of the element takes no variable of its own.

### Case description

```yaml
gesBlock: case
id: error-second-variable
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:count b where b.ns[:any n where n > 2]] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 176}}
```

---

## Test: an optional List

A selector reads a List that is always there.

### Case description

```yaml
gesBlock: case
id: error-optional-list
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Boolean computed by ns[:all n where n > 2] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 155}}
```

---

## Test: a List with a union

### Case description

```yaml
gesBlock: case
id: error-union
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by us[:count u where true] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 154}}
```

---

## Test: a number is no List

### Case description

```yaml
gesBlock: case
id: error-number
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by n[:count m where m > 2] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 154}}
```

---

## Test: a variable named as a field

### Case description

```yaml
gesBlock: case
id: error-taken-name
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:count n where n.on] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 156}}
```

---

## Test: the points of a polygon

They take only `[:count]`.

### Case description

```yaml
gesBlock: case
id: error-points
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by p.points[:count q where q.x > 2] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 162}}
```

---

## Test: an unknown field of the element

### Case description

```yaml
gesBlock: case
id: error-unknown-field
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Number computed by bs[:count b where b.off] }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 1, "column": 174}}
```

---

## Test: the variable after the selector

### Case description

```yaml
gesBlock: case
id: error-variable-outside
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, ns: :List(:Number) max 2 optional, us: :List(:B | :Number) max 2, n: :Number, p: :Poly max 3, x: :Boolean computed by bs[:any b where b.on] and b.on }\nschema :B as { ns: :List(:Number) max 2, on: :Boolean, m: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 1, "column": 181}}
```

---

## Test: a test that needs itself through its elements

The error stands where the field is read.

### Case description

```yaml
gesBlock: case
id: error-cycle
schemaApi: {"sources": ["schema :Branch as {\n  own: :Boolean\n  branches: :List(:Branch) max 3 depth 3\n  ready: :Boolean computed by own and branches[:all b where b.ready]\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.cycle", "line": 4, "column": 63}}
```
