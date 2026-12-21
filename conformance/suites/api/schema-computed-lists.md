---
formatVersion: 1
suiteId: api.schema-computed-lists
title: GES computed fields over other schemas and their Lists
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES computed fields over other schemas and their Lists

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies that a computed field reads the computed fields of another schema whatever the order of declarations
and files, that one which needs itself through a recursive List is a cycle, and that an aggregate within a selector reads
a List of the element.

---

## Test: a schema declared after the one that reads it

The sum and the path read computed fields of `:Step`, which stands behind `:Flow`.

### Case description

```yaml
gesBlock: case
id: element-after
schemaApi: {"sources": ["schema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "main", "value": {"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "4"}}]}]}}]}, "decode": "1a2a"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "1a2a"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "first", "value": {"type": ":Number.int64", "value": "21"}}, {"key": "main", "value": {"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "11"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "10"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "6"}}]}, {"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "8"}}]}]}}, {"key": "total", "value": {"type": ":Number.int64", "value": "14"}}]}, "byteCount": 2}}
```

---

## Test: a schema declared before the one that reads it

The same schemas in the other order give the same bytes and values.

### Case description

```yaml
gesBlock: case
id: element-before
schemaApi: {"sources": ["schema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\nschema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "main", "value": {"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "4"}}]}]}}]}, "decode": "1a2a"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "1a2a"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "first", "value": {"type": ":Number.int64", "value": "21"}}, {"key": "main", "value": {"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "11"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "10"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "6"}}]}, {"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "8"}}]}]}}, {"key": "total", "value": {"type": ":Number.int64", "value": "14"}}]}, "byteCount": 2}}
```

---

## Test: a schema in a later file

The order of files is no order of declarations either.

### Case description

```yaml
gesBlock: case
id: element-later-file
schemaApi: {"sources": ["schema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\n", "schema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "main", "value": {"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "4"}}]}]}}]}, "decode": "1a2a"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "1a2a"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "first", "value": {"type": ":Number.int64", "value": "21"}}, {"key": "main", "value": {"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "11"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "10"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "6"}}]}, {"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "8"}}]}]}}, {"key": "total", "value": {"type": ":Number.int64", "value": "14"}}]}, "byteCount": 2}}
```

---

## Test: a schema in an earlier file

The same files in the other order.

### Case description

```yaml
gesBlock: case
id: element-earlier-file
schemaApi: {"sources": ["schema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\n", "schema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\n"], "root": "Flow", "encode": {"type": ":Flow", "entries": [{"key": "main", "value": {"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "5"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":Step", "entries": [{"key": "points", "value": {"type": ":Number.int64", "value": "4"}}]}]}}]}, "decode": "1a2a"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "1a2a"}, "decoded": {"value": {"type": ":Flow", "entries": [{"key": "first", "value": {"type": ":Number.int64", "value": "21"}}, {"key": "main", "value": {"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "11"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "10"}}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "7"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "6"}}]}, {"type": ":Step", "entries": [{"key": "next", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "points", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "twice", "value": {"type": ":Number.int64", "value": "8"}}]}]}}, {"key": "total", "value": {"type": ":Number.int64", "value": "14"}}]}, "byteCount": 2}}
```

---

## Test: the canonical form with the schema after

The order of declarations is no part of the canonical form and the hash.

### Case description

```yaml
gesBlock: case
id: order-canonical-after
schemaApi: {"sources": ["schema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\n"], "root": "Flow", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Flow\nfield steps List(Step) max 4\nfield main Step\ncomputed total Number (sum (field steps) (item twice))\ncomputed first Number (add (field main twice) (field main next))\nschema Step\nfield points Number integer between 0e0 9e0\ncomputed twice Number (multiply (field points) (number 2e0))\ncomputed next Number (add (field twice) (number 1e0))\n", "hash": "d364669c84071353"}
```

---

## Test: the canonical form with the schema before

The order of declarations is no part of the canonical form and the hash.

### Case description

```yaml
gesBlock: case
id: order-canonical-before
schemaApi: {"sources": ["schema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\nschema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\n"], "root": "Flow", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Flow\nfield steps List(Step) max 4\nfield main Step\ncomputed total Number (sum (field steps) (item twice))\ncomputed first Number (add (field main twice) (field main next))\nschema Step\nfield points Number integer between 0e0 9e0\ncomputed twice Number (multiply (field points) (number 2e0))\ncomputed next Number (add (field twice) (number 1e0))\n", "hash": "d364669c84071353"}
```

---

## Test: a filtered projection before the schemas it reads

The rule reads a computed field of a schema that stands behind the projection, in a sum, on a path and from the source.

### Case description

```yaml
gesBlock: case
id: filter-before
schemaApi: {"sources": ["projection :Busy of :Flow where total > 10 and main.next > 2 and steps[:sum s => s.next] > 5\nschema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\n"], "root": "Busy", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Busy\nfield steps List(Step) max 4\nfield main Step\nwhere (and (and (greater (field total) (number 1e1)) (greater (field main next) (number 2e0))) (greater (sum (field steps) (item next)) (number 5e0)))\nreads field steps List(Step) max 4\nreads field main Step\nreads computed total Number (sum (field steps) (item twice))\nschema Step\nfield points Number integer between 0e0 9e0\ncomputed twice Number (multiply (field points) (number 2e0))\ncomputed next Number (add (field twice) (number 1e0))\n", "hash": "c975e0f143d806a2"}
```

---

## Test: a visibility rule before the schemas it reads

The network stands before the schemas, whose computed fields its rule reads in a sum and on a path.

### Case description

```yaml
gesBlock: case
id: visibility-before
schemaApi: {"sources": ["network :Work as {\n  party limit: :Number integer between 0 and 99\n  server publishes :Tick reliable\n  server owns @Flow visible where steps[:sum s => s.twice] > 10 or main.next > 10\n}\nwire schema :Tick as { count: :Number integer between 0 and 99 }\nhandle @Flow of :Flow with id :Text max 16\nschema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\n"], "network": "Work"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"network": {"canonical": "gesn1\nnetwork Work\nroute server publishes Tick reliable 0 4f6aa305c0751c29\nparty limit Number integer between 0e0 99e0\nowns server Flow 0dd5c3ae94e4276f d364669c84071353 visible (or (greater (sum (field steps) (item twice)) (number 1e1)) (greater (field main next) (number 1e1)))\nstore Flow server Flow 0afd2a5d1a0cab4b\n", "hash": "e6ac6a9be93fc5d8"}}
```

---

## Test: a rule reads computed fields that the entries of a store leave out

A document writes no computed field, so the rules derive those of the records on the way and of the elements as they do those of the entry: `small` passes neither rule, `big` both.

### Case description

```yaml
gesBlock: case
id: filter-derives-nested
schemaApi: {"sources": ["projection :Busy of :Flow where steps[:sum s => s.twice] > 10\nprojection :Late of :Flow where main.next > 10\nschema :Flow as {\n  steps: :List(:Step) max 4\n  main: :Step\n  total: :Number computed by steps[:sum s => s.twice]\n  first: :Number computed by main.twice + main.next\n}\nschema :Step as {\n  points: :Number integer between 0 and 9\n  twice: :Number computed by points * 2\n  next: :Number computed by twice + 1\n}\nhandle @Flow of :Flow with id :Text max 16\nschema :Use as { busy: @Flow in :Busy optional, late: @Flow in :Late optional }\nhandle @Use of :Use with id :Text max 16\n"], "store": {"files": [{"root": "content", "path": "flows.gesd", "text": ":Store(@Flow)\nsmall: [steps: [[points: 1]], main: [points: 1]]\nbig: [steps: [[points: 2], [points: 4]], main: [points: 5]]\n"}, {"root": "content", "path": "uses.gesd", "text": ":Store(@Use)\na: [busy: @big, late: @big]\nb: [busy: @small]\nc: [late: @small]\n"}], "stores": [{"type": "Flow", "roots": [{"name": "content", "path": "flows.gesd"}]}, {"type": "Use", "roots": [{"name": "content", "path": "uses.gesd"}]}]}}
```

### Expectation

```yaml
gesBlock: expect
schema: {"store": {"errors": [{"code": "document.invalidEntry", "location": {"root": "content", "path": "uses.gesd", "line": 3, "column": 11}, "fieldPath": "busy", "other": {"root": "content", "path": "flows.gesd", "line": 2, "column": 1}}, {"code": "document.invalidEntry", "location": {"root": "content", "path": "uses.gesd", "line": 4, "column": 11}, "fieldPath": "late", "other": {"root": "content", "path": "flows.gesd", "line": 2, "column": 1}}]}}
```

---

## Test: aggregates over a List of the element

`s.notes` is the List of the step, although the workflow has a List of that name too, which `notes` reads. The second step lacks `extra`, which makes `partly` nothing.

### Case description

```yaml
gesBlock: case
id: nested-lists
schemaApi: {"sources": ["schema :Workflow as {\n  notes: :List(:Number integer between 0 and 9) max 5\n  steps: :List(:Step) max 4\n  counted: :Number computed by steps[:sum s => s.notes[:count]]\n  summed: :Number computed by steps[:sum s => s.notes[:sum] + s.points + notes[:sum]]\n  chosen: :Number computed by steps[:sum s => s.notes[:sum] when s.open, otherwise s.ticks[:count]]\n  ticked: :Number computed by steps[:sum s => s.ticks[:sum]]\n  weighted: :Number computed by steps[:sum s => (s.extra default 2) * s.notes[:count]]\n  partly: :Number optional computed by steps[:sum s => s.extra * s.notes[:count]]\n  pooled: :Number computed by steps[:sum s => s.card.notes[:sum]]\n}\nschema :Step as {\n  notes: :List(:Number integer between 0 and 9) max 3\n  ticks: :List(:Number integer) max 3\n  open: :Boolean\n  extra: :Number integer between 0 and 9 optional\n  card: :Card\n  points: :Number computed by notes[:sum] * 2\n}\nschema :Card as {\n  notes: :List(:Number integer between 0 and 9) max 2\n}\n"], "root": "Workflow", "encode": {"type": ":Workflow", "entries": [{"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "card", "value": {"type": ":Card", "entries": [{"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "open", "value": {"type": ":Boolean", "value": true}}, {"key": "ticks", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "6"}, {"type": ":Number.int64", "value": "7"}]}}]}, {"type": ":Step", "entries": [{"key": "card", "value": {"type": ":Card", "entries": [{"key": "notes", "value": {"type": ":List", "items": []}}]}}, {"key": "notes", "value": {"type": ":List", "items": []}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "ticks", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "8"}]}}]}, {"type": ":Step", "entries": [{"key": "card", "value": {"type": ":Card", "entries": [{"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "ticks", "value": {"type": ":List", "items": []}}]}]}}]}, "decode": "0a9943170000000000000018000000000000001c000000000000003c0521000000000000004089a00c"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "0a9943170000000000000018000000000000001c000000000000003c0521000000000000004089a00c"}, "decoded": {"value": {"type": ":Workflow", "entries": [{"key": "chosen", "value": {"type": ":Number.int64", "value": "8"}}, {"key": "counted", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}]}}, {"key": "partly", "value": {"type": ":Nothing"}}, {"key": "pooled", "value": {"type": ":Number.int64", "value": "6"}}, {"key": "steps", "value": {"type": ":List", "items": [{"type": ":Step", "entries": [{"key": "card", "value": {"type": ":Card", "entries": [{"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "3"}, {"type": ":Number.int64", "value": "4"}]}}, {"key": "open", "value": {"type": ":Boolean", "value": true}}, {"key": "points", "value": {"type": ":Number.int64", "value": "14"}}, {"key": "ticks", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "5"}, {"type": ":Number.int64", "value": "6"}, {"type": ":Number.int64", "value": "7"}]}}]}, {"type": ":Step", "entries": [{"key": "card", "value": {"type": ":Card", "entries": [{"key": "notes", "value": {"type": ":List", "items": []}}]}}, {"key": "extra", "value": {"type": ":Nothing"}}, {"key": "notes", "value": {"type": ":List", "items": []}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "points", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "ticks", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "8"}]}}]}, {"type": ":Step", "entries": [{"key": "card", "value": {"type": ":Card", "entries": [{"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}}]}}, {"key": "extra", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}}, {"key": "open", "value": {"type": ":Boolean", "value": false}}, {"key": "points", "value": {"type": ":Number.int64", "value": "18"}}, {"key": "ticks", "value": {"type": ":List", "items": []}}]}]}}, {"key": "summed", "value": {"type": ":Number.int64", "value": "57"}}, {"key": "ticked", "value": {"type": ":Number.int64", "value": "26"}}, {"key": "weighted", "value": {"type": ":Number.int64", "value": "6"}}]}, "byteCount": 41}}
```

---

## Test: aggregates over the Lists of no element

Without steps every sum is 0.

### Case description

```yaml
gesBlock: case
id: nested-lists-empty
schemaApi: {"sources": ["schema :Workflow as {\n  notes: :List(:Number integer between 0 and 9) max 5\n  steps: :List(:Step) max 4\n  counted: :Number computed by steps[:sum s => s.notes[:count]]\n  summed: :Number computed by steps[:sum s => s.notes[:sum] + s.points + notes[:sum]]\n  chosen: :Number computed by steps[:sum s => s.notes[:sum] when s.open, otherwise s.ticks[:count]]\n  ticked: :Number computed by steps[:sum s => s.ticks[:sum]]\n  weighted: :Number computed by steps[:sum s => (s.extra default 2) * s.notes[:count]]\n  partly: :Number optional computed by steps[:sum s => s.extra * s.notes[:count]]\n  pooled: :Number computed by steps[:sum s => s.card.notes[:sum]]\n}\nschema :Step as {\n  notes: :List(:Number integer between 0 and 9) max 3\n  ticks: :List(:Number integer) max 3\n  open: :Boolean\n  extra: :Number integer between 0 and 9 optional\n  card: :Card\n  points: :Number computed by notes[:sum] * 2\n}\nschema :Card as {\n  notes: :List(:Number integer between 0 and 9) max 2\n}\n"], "root": "Workflow", "encode": {"type": ":Workflow", "entries": [{"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "decode": "0900"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "0900"}, "decoded": {"value": {"type": ":Workflow", "entries": [{"key": "chosen", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "counted", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "notes", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}]}}, {"key": "partly", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "pooled", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "steps", "value": {"type": ":List", "items": []}}, {"key": "summed", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "ticked", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "weighted", "value": {"type": ":Number.int64", "value": "0"}}]}, "byteCount": 2}}
```

---

## Test: aggregates over an element that is a List

The variable of a List of Lists is a List itself.

### Case description

```yaml
gesBlock: case
id: list-elements
schemaApi: {"sources": ["schema :Grid as {\n  rows: :List(:List(:Number integer between 0 and 9) max 3) max 4\n  cells: :Number computed by rows[:sum row => row[:count]]\n  total: :Number computed by rows[:sum row => row[:sum]]\n  mixed: :Number computed by rows[:sum row => row[:sum] * row[:count] + rows[:count]]\n}\n"], "root": "Grid", "encode": {"type": ":Grid", "entries": [{"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}, {"type": ":List", "items": []}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}]}}]}, "decode": "3b642801"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "3b642801"}, "decoded": {"value": {"type": ":Grid", "entries": [{"key": "cells", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "mixed", "value": {"type": ":Number.int64", "value": "36"}}, {"key": "rows", "value": {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Number.int64", "value": "2"}, {"type": ":Number.int64", "value": "3"}]}, {"type": ":List", "items": []}, {"type": ":List", "items": [{"type": ":Number.int64", "value": "9"}]}]}}, {"key": "total", "value": {"type": ":Number.int64", "value": "15"}}]}, "byteCount": 4}}
```

---

## Test: the points of a Poly from a List of the element

`:Poly(points: leg.points)` takes the List of the element, whose points `[:count]` counts.

### Case description

```yaml
gesBlock: case
id: element-poly
schemaApi: {"sources": ["schema :Route as {\n  legs: :List(:Leg) max 3\n  corners: :Number computed by legs[:sum leg => :Poly(points: leg.points).points[:count]]\n}\nschema :Leg as {\n  points: :List(:Point(m) {\n    x between 0m and 10m step 1m\n    y between 0m and 10m step 1m\n  }) max 4\n}\n"], "root": "Route", "encode": {"type": ":Route", "entries": [{"key": "legs", "value": {"type": ":List", "items": [{"type": ":Leg", "entries": [{"key": "points", "value": {"type": ":List", "items": [{"type": ":Point", "x": "0", "y": "0", "z": "0", "unit": ":meter"}, {"type": ":Point", "x": "4", "y": "0", "z": "0", "unit": ":meter"}, {"type": ":Point", "x": "4", "y": "3", "z": "0", "unit": ":meter"}]}}]}, {"type": ":Leg", "entries": [{"key": "points", "value": {"type": ":List", "items": []}}]}, {"type": ":Leg", "entries": [{"key": "points", "value": {"type": ":List", "items": [{"type": ":Point", "x": "1", "y": "2", "z": "0", "unit": ":meter"}]}}]}]}}]}, "decode": "0f8080060901"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "0f8080060901"}, "decoded": {"value": {"type": ":Route", "entries": [{"key": "corners", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "legs", "value": {"type": ":List", "items": [{"type": ":Leg", "entries": [{"key": "points", "value": {"type": ":List", "items": [{"type": ":Point", "x": "0", "y": "0", "z": "0", "unit": ":meter"}, {"type": ":Point", "x": "4", "y": "0", "z": "0", "unit": ":meter"}, {"type": ":Point", "x": "4", "y": "3", "z": "0", "unit": ":meter"}]}}]}, {"type": ":Leg", "entries": [{"key": "points", "value": {"type": ":List", "items": []}}]}, {"type": ":Leg", "entries": [{"key": "points", "value": {"type": ":List", "items": [{"type": ":Point", "x": "1", "y": "2", "z": "0", "unit": ":meter"}]}}]}]}}]}, "byteCount": 6}}
```

---

## Test: a recursive List without a cycle

`below` reads `size` of the elements, which is declared behind it and reads no element, so every record has its values.

### Case description

```yaml
gesBlock: case
id: recursion
schemaApi: {"sources": ["schema :Branch as {\n  own: :Number integer between 0 and 9\n  branches: :List(:Branch) max 3 depth 3\n  below: :Number computed by branches[:sum b => b.size]\n  grand: :Number computed by branches[:sum b => b.branches[:count]]\n  size: :Number computed by own * 2\n}\n"], "root": "Branch", "encode": {"type": ":Branch", "entries": [{"key": "branches", "value": {"type": ":List", "items": [{"type": ":Branch", "entries": [{"key": "branches", "value": {"type": ":List", "items": [{"type": ":Branch", "entries": [{"key": "branches", "value": {"type": ":List", "items": []}}, {"key": "own", "value": {"type": ":Number.int64", "value": "3"}}]}, {"type": ":Branch", "entries": [{"key": "branches", "value": {"type": ":List", "items": []}}, {"key": "own", "value": {"type": ":Number.int64", "value": "4"}}]}]}}, {"key": "own", "value": {"type": ":Number.int64", "value": "2"}}]}, {"type": ":Branch", "entries": [{"key": "branches", "value": {"type": ":List", "items": []}}, {"key": "own", "value": {"type": ":Number.int64", "value": "5"}}]}]}}, {"key": "own", "value": {"type": ":Number.int64", "value": "1"}}]}, "decode": "a1385400"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"encoded": {"bytes": "a1385400"}, "decoded": {"value": {"type": ":Branch", "entries": [{"key": "below", "value": {"type": ":Number.int64", "value": "14"}}, {"key": "branches", "value": {"type": ":List", "items": [{"type": ":Branch", "entries": [{"key": "below", "value": {"type": ":Number.int64", "value": "14"}}, {"key": "branches", "value": {"type": ":List", "items": [{"type": ":Branch", "entries": [{"key": "below", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "branches", "value": {"type": ":List", "items": []}}, {"key": "grand", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "own", "value": {"type": ":Number.int64", "value": "3"}}, {"key": "size", "value": {"type": ":Number.int64", "value": "6"}}]}, {"type": ":Branch", "entries": [{"key": "below", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "branches", "value": {"type": ":List", "items": []}}, {"key": "grand", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "own", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "size", "value": {"type": ":Number.int64", "value": "8"}}]}]}}, {"key": "grand", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "own", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "size", "value": {"type": ":Number.int64", "value": "4"}}]}, {"type": ":Branch", "entries": [{"key": "below", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "branches", "value": {"type": ":List", "items": []}}, {"key": "grand", "value": {"type": ":Number.int64", "value": "0"}}, {"key": "own", "value": {"type": ":Number.int64", "value": "5"}}, {"key": "size", "value": {"type": ":Number.int64", "value": "10"}}]}]}}, {"key": "grand", "value": {"type": ":Number.int64", "value": "2"}}, {"key": "own", "value": {"type": ":Number.int64", "value": "1"}}, {"key": "size", "value": {"type": ":Number.int64", "value": "2"}}]}, "byteCount": 4}}
```

---

## Test: a computed field that reads itself through its elements

The error stands where the field is read.

### Case description

```yaml
gesBlock: case
id: error-cycle
schemaApi: {"sources": ["schema :Branch as {\n  own: :Number\n  branches: :List(:Branch) max 3 depth 3\n  total: :Number computed by own + branches[:sum b => b.total]\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.cycle", "line": 4, "column": 57}}
```

---

## Test: a cycle through another computed field

`size` reads `below`, which reads `size` of the elements.

### Case description

```yaml
gesBlock: case
id: error-cycle-through
schemaApi: {"sources": ["schema :Branch as {\n  own: :Number\n  branches: :List(:Branch) max 3 depth 3\n  below: :Number computed by branches[:sum b => b.size]\n  size: :Number computed by below + own\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.cycle", "line": 5, "column": 29}}
```

---

## Test: a later computed field of the own record

Within a schema the order stays.

### Case description

```yaml
gesBlock: case
id: error-own-order
schemaApi: {"sources": ["schema :Branch as {\n  own: :Number\n  branches: :List(:Branch) max 3 depth 3\n  below: :Number computed by size\n  size: :Number computed by own\n}\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 4, "column": 30}}
```

---

## Test: a variable within a selector

An aggregate over a List of the element takes no variable of its own.

### Case description

```yaml
gesBlock: case
id: error-second-variable
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, sum: :Number computed by bs[:sum b => b.ns[:sum n => n * 2]] }\nschema :B as { ns: :List(:Number) max 2 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 79}}
```

---

## Test: an optional List of the element

An aggregate reads a List that is always there, in an element too.

### Case description

```yaml
gesBlock: case
id: error-optional-list
schemaApi: {"sources": ["schema :A as { bs: :List(:B) max 2, sum: :Number computed by bs[:sum b => b.ns[:count]] }\nschema :B as { ns: :List(:Number) max 2 optional }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidExpression", "line": 1, "column": 77}}
```

---

## Test: an unknown field of a later schema

The check of another schema's fields still names a wrong one.

### Case description

```yaml
gesBlock: case
id: error-unknown
schemaApi: {"sources": ["schema :A as { b: :B, x: :Number computed by b.twice }\nschema :B as { n: :Number, double: :Number computed by n * 2 }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 1, "column": 48}}
```
