---
formatVersion: 1
suiteId: runtime.failures-states
title: Failures in states
kind: scriptApi
level: scenario
categories: [conformance]
tags: [failures, handles, stores, transactions, change-requests]
---

# Failures in states

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify states whose type has a [`:Failure` alternative](../../../specs/Schemas.md#failures): what a transaction stores and rejects, that a
commit compares the reason of a failure and its details, and what a load, an answer and a change request bring in.

---

## Test: a commit compares the reason and the details

An entry changes with its reason, with the details of the reason and between a failure and `nothing`: the revision grows, store listeners, the commit writer and a send on change hear it. The same failure again changes nothing. `=` still takes all of them as `nothing`.

### Case description

```yaml
gesBlock: case
id: reasons-change-entries
requires:
  optional: ["commit-writer"]
sources:
  - name: reasons-change-entries.ges
    program: main
handles: {"schemas": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional, inner: :Number | :Failure(#deep) optional }\nschema :Goal as { target: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why, weight: :Number default 0 }\nschema :Bot as {\n  goal: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why optional\n  mark: :Text max 8 | :Nothing | :Failure(#lost)\n  plan: :Goal optional\n  steps: :List(:Boolean | :Failure(#blocked)) max 4 default []\n  names: :List(:Text max 8) max 3 default []\n  name: :Text max 8 optional\n  free: :Map optional\n}\nhandle @Bot of :Bot with id :Number integer between 0 and 99 versioned by revision\n"], "resolvers": [], "storage": ["Bot"], "access": {"Bot": "writable"}, "listeners": {"Bot": "record"}, "commitWriter": ["write"]}
stepActions: {"none": [{"printStores": {"committed": true}, "expectResult": false}], "tag": [{"printStores": {"committed": true}, "expectResult": true}], "same": [{"printStores": {"committed": true}, "expectResult": true}], "other": [{"printStores": {"committed": true}, "expectResult": true}], "details": [{"printStores": {"committed": true}, "expectResult": true}], "equal": [{"printStores": {"committed": true}, "expectResult": true}], "cells": [{"printStores": {"committed": true}, "expectResult": true}], "without": [{"printStores": {"committed": true}, "expectResult": true}], "value": [{"printStores": {"committed": true}, "expectResult": true}], "back": [{"printStores": {"committed": true}, "expectResult": true}], "cleared": [{"printStores": {"committed": true}, "expectResult": true}], "plain": [{"printStores": {"committed": true}, "expectResult": true}], "unmarked": [{"printStores": {"committed": true}, "expectResult": true}], "again": [{"printStores": {"committed": true}, "expectResult": true}]}
```

### Source code under test

```ges
module main
on Changed(step) {}
on None(bot as @Bot) {
  emit on change of bot Changed(step: #none)
  let t be transaction { set bot.goal to nothing }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Tag(bot as @Bot) {
  emit on change of bot Changed(step: #tag)
  let t be transaction { set bot.goal to :Failure(#noGroup) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Same(bot as @Bot) {
  emit on change of bot Changed(step: #same)
  let t be transaction { set bot.goal to :Failure(#noGroup) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Other(bot as @Bot) {
  emit on change of bot Changed(step: #other)
  let t be transaction { set bot.goal to :Failure(#expired) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Details(bot as @Bot) {
  emit on change of bot Changed(step: #details)
  let t be transaction { set bot.goal to :Failure(#expired, [cell: 7]) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Equal(bot as @Bot) {
  emit on change of bot Changed(step: #equal)
  let t be transaction { set bot.goal to :Failure(#expired, [cell: 7]) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Cells(bot as @Bot) {
  emit on change of bot Changed(step: #cells)
  let t be transaction { set bot.goal to :Failure(#expired, [cell: 8]) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Without(bot as @Bot) {
  emit on change of bot Changed(step: #without)
  let t be transaction { set bot.goal to :Failure(#expired) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Value(bot as @Bot) {
  emit on change of bot Changed(step: #value)
  let t be transaction { set bot.goal to 4 }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Back(bot as @Bot) {
  emit on change of bot Changed(step: #back)
  let t be transaction { set bot.goal to :Failure(#noGroup) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Cleared(bot as @Bot) {
  emit on change of bot Changed(step: #cleared)
  let t be transaction { set bot.goal to nothing }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Plain(bot as @Bot) {
  emit on change of bot Changed(step: #plain)
  let t be transaction { set bot.mark to :Failure(#lost) }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Unmarked(bot as @Bot) {
  emit on change of bot Changed(step: #unmarked)
  let t be transaction { set bot.mark to nothing }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
on Again(bot as @Bot) {
  emit on change of bot Changed(step: #again)
  let t be transaction { set bot.mark to nothing }
  emit Out(status: t.status, goal: bot.goal, reason: failure of bot.goal, mark: failure of bot.mark)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| none | None | completion |  |
| tag | Tag | completion |  |
| same | Same | completion |  |
| other | Other | completion |  |
| details | Details | completion |  |
| equal | Equal | completion |  |
| cells | Cells | completion |  |
| without | Without | completion |  |
| value | Value | completion |  |
| back | Back | completion |  |
| cleared | Cleared | completion |  |
| plain | Plain | completion |  |
| unmarked | Unmarked | completion |  |
| again | Again | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  none:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "none"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Nothing"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": ["@Bot:1"], "changed": [], "removed": []}
    commits:
      - {"kind": "block", "id": 1, "author": 0, "types": ["Bot"], "changes": [{"kind": "created", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 1}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  tag:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "tag"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Failure", "tag": "noGroup"}}, {"name": "reason", "value": {"type": ":Tag", "value": "noGroup"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 2, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "noGroup"}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 2}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  same:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Failure", "tag": "noGroup"}}, {"name": "reason", "value": {"type": ":Tag", "value": "noGroup"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
  other:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "same"}}]}
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "other"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Failure", "tag": "expired"}}, {"name": "reason", "value": {"type": ":Tag", "value": "expired"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 4, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired"}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 3}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  details:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "details"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Failure", "tag": "expired", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}]}}}, {"name": "reason", "value": {"type": ":Tag", "value": "expired"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 5, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}]}}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 4}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  equal:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Failure", "tag": "expired", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}]}}}, {"name": "reason", "value": {"type": ":Tag", "value": "expired"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
  cells:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "equal"}}]}
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "cells"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Failure", "tag": "expired", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "8"}}]}}}, {"name": "reason", "value": {"type": ":Tag", "value": "expired"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 7, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "8"}}]}}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 5}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  without:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "without"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Failure", "tag": "expired"}}, {"name": "reason", "value": {"type": ":Tag", "value": "expired"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 8, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired"}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 6}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  value:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "value"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Number.int64", "value": "4"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 9, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Number.int64", "value": "4"}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 7}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  back:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "back"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Failure", "tag": "noGroup"}}, {"name": "reason", "value": {"type": ":Tag", "value": "noGroup"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 10, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "noGroup"}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 8}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  cleared:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "cleared"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Nothing"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 11, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 9}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  plain:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "plain"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Nothing"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "mark", "value": {"type": ":Tag", "value": "lost"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 12, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "mark", "value": {"type": ":Failure", "tag": "lost"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 10}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  unmarked:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Changed", "tags": [], "args": [{"name": "step", "value": {"type": ":Tag", "value": "unmarked"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Nothing"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": [], "changed": ["@Bot:1"], "removed": []}
    commits:
      - {"kind": "block", "id": 13, "author": 0, "types": ["Bot"], "changes": [{"kind": "changed", "entry": "@Bot:1", "state": {"type": ":Bot", "entries": [{"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "revision": 11}]}
    changeSends: []
    changeAnswers: []
    changeChecks: []
  again:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "goal", "value": {"type": ":Nothing"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "mark", "value": {"type": ":Nothing"}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
```

---

## Test: failures inside written values

A failure is stored wherever the type of its place has the alternative: in a whole Record, a nested Record and a List, by a `set` of any of them.

### Case description

```yaml
gesBlock: case
id: taken-values
sources:
  - name: taken-values.ges
    program: main
handles: {"schemas": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional, inner: :Number | :Failure(#deep) optional }\nschema :Goal as { target: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why, weight: :Number default 0 }\nschema :Bot as {\n  goal: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why optional\n  mark: :Text max 8 | :Nothing | :Failure(#lost)\n  plan: :Goal optional\n  steps: :List(:Boolean | :Failure(#blocked)) max 4 default []\n  names: :List(:Text max 8) max 3 default []\n  name: :Text max 8 optional\n  free: :Map optional\n}\nhandle @Bot of :Bot with id :Number integer between 0 and 99 versioned by revision\n"], "resolvers": [], "storage": ["Bot"], "access": {"Bot": "writable"}}
```

### Source code under test

```ges
module main
function show(t) be [t.status, t.reason, t.detail, failure of t.failure, failure details of t.failure, t.issues[:select i => [i.entry, i.path, i.detail]]]
on Write(bot as @Bot) {
  let a be transaction { set bot to :Record('Bot', [goal: :Failure(#noGroup, [cell: 1]), mark: :Failure(#lost), plan: [target: :Failure(#expired), weight: 2], steps: [true, :Failure(#blocked)]]) }
  emit Out(a: show(t: a), goal: bot.goal, plan: bot.plan, steps: bot.steps, mark: bot.mark)
  let c be transaction {
    set bot.steps to [:Failure(#blocked), true]
    set bot.plan.target to :Failure(#noGroup, [cell: 9, inner: :Failure(#deep)])
  }
  emit Out(c: show(t: c), steps: bot.steps, target: bot.plan.target, inner: failure of (failure details of bot.plan.target).inner)
  let d be transaction { set bot.plan.target to bot.goal }
  emit Out(status: d.status, target: bot.plan.target)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "a", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "applied"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}, {"name": "goal", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "1"}}]}}}, {"name": "plan", "value": {"type": ":Goal", "entries": [{"key": "target", "value": {"type": ":Failure", "tag": "expired"}}, {"key": "weight", "value": {"type": ":Number.int64", "value": "2"}}]}}, {"name": "steps", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": "true"}, {"type": ":Failure", "tag": "blocked"}]}}, {"name": "mark", "value": {"type": ":Failure", "tag": "lost"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "c", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "applied"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}, {"name": "steps", "value": {"type": ":List", "items": [{"type": ":Failure", "tag": "blocked"}, {"type": ":Boolean", "value": "true"}]}}, {"name": "target", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "9"}}, {"key": "inner", "value": {"type": ":Failure", "tag": "deep"}}]}}}, {"name": "inner", "value": {"type": ":Tag", "value": "deep"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "target", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "1"}}]}}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
```

---

## Test: a failure its place does not take

A tag outside the set, details that the alternative does not name, a field without the alternative, a free Map and an arithmetic verb reject the block with `#failedValue`; the issue names the place. Details that break their schema are `#fieldRule`, as any other value.

### Case description

```yaml
gesBlock: case
id: refused-values
sources:
  - name: refused-values.ges
    program: main
handles: {"schemas": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional, inner: :Number | :Failure(#deep) optional }\nschema :Goal as { target: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why, weight: :Number default 0 }\nschema :Bot as {\n  goal: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why optional\n  mark: :Text max 8 | :Nothing | :Failure(#lost)\n  plan: :Goal optional\n  steps: :List(:Boolean | :Failure(#blocked)) max 4 default []\n  names: :List(:Text max 8) max 3 default []\n  name: :Text max 8 optional\n  free: :Map optional\n}\nhandle @Bot of :Bot with id :Number integer between 0 and 99 versioned by revision\n"], "resolvers": [], "storage": ["Bot"], "access": {"Bot": "writable"}}
```

### Source code under test

```ges
module main
function show(t) be [t.status, t.reason, t.detail, failure of t.failure, failure details of t.failure, t.issues[:select i => [i.entry, i.path, i.detail]]]
on Seed(bot as @Bot) { transaction { set bot to :Record('Bot', [goal: 1, mark: 'm', steps: [true], plan: [target: 2], names: ['a']]) } }
on Reject(bot as @Bot) {
  let t0 be transaction { set bot.goal to :Failure(#other) }
  emit Out(result: show(t: t0))
  let t1 be transaction { set bot.steps to [true, :Failure(#gone)] }
  emit Out(result: show(t: t1))
  let t2 be transaction { set bot.mark to :Failure(#lost, [a: 1]) }
  emit Out(result: show(t: t2))
  let t3 be transaction { set bot.name to :Failure(#noGroup) }
  emit Out(result: show(t: t3))
  let t4 be transaction { set bot.free to [a: :Failure(#lost)] }
  emit Out(result: show(t: t4))
  let t5 be transaction { append :Failure(#noGroup) to bot.names }
  emit Out(result: show(t: t5))
  let t6 be transaction { set bot.names[1] to :Failure(#noGroup) }
  emit Out(result: show(t: t6))
  let t7 be transaction { set bot.plan.target to :Failure(#lost) }
  emit Out(result: show(t: t7))
  let t8 be transaction { set bot.plan.weight to :Failure(#lost) }
  emit Out(result: show(t: t8))
  let t9 be transaction { set bot.goal to :Failure(#noGroup, [cell: 1, inner: :Failure(#lost)]) }
  emit Out(result: show(t: t9))
  let t10 be transaction { set bot to :Record('Bot', [mark: :Failure(#noGroup), steps: []]) }
  emit Out(result: show(t: t10))
  let t11 be transaction { add :Failure(#noGroup) to bot.plan.weight }
  emit Out(result: show(t: t11))
  let t12 be transaction { set bot.goal to 0 / 0 }
  emit Out(result: show(t: t12))
  let t13 be transaction { set bot.goal to :Failure(#noGroup, [cell: 900]) }
  emit Out(result: show(t: t13))
  let t14 be transaction { set bot.goal to :Failure(#noGroup, [cell: 1, gone: 1]) }
  emit Out(result: show(t: t14))
  emit Out(state: [bot.goal, bot.mark, bot.steps])
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| seed | Seed | completion |  |
| reject | Reject | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  seed:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local: []
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
  reject:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "other"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "goal"}, {"type": ":Tag", "value": "other"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "gone"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "steps[2]"}, {"type": ":Tag", "value": "gone"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "lost"}, {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "mark"}, {"type": ":Tag", "value": "lost"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGroup"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "name"}, {"type": ":Tag", "value": "noGroup"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "lost"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "free.a"}, {"type": ":Tag", "value": "lost"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGroup"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "names"}, {"type": ":Tag", "value": "noGroup"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGroup"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "names[1]"}, {"type": ":Tag", "value": "noGroup"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "lost"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "plan.target"}, {"type": ":Tag", "value": "lost"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "lost"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "plan.weight"}, {"type": ":Tag", "value": "lost"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "lost"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "goal.details.inner"}, {"type": ":Tag", "value": "lost"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGroup"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "mark"}, {"type": ":Tag", "value": "noGroup"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "noGroup"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "plan.weight"}, {"type": ":Tag", "value": "noGroup"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "invalidMath"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "goal"}, {"type": ":Tag", "value": "invalidMath"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "fieldRule"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "fieldRule"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "state", "value": {"type": ":List", "items": [{"type": ":Number.int64", "value": "1"}, {"type": ":Text", "value": "m"}, {"type": ":List", "items": [{"type": ":Boolean", "value": "true"}]}]}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
```

---

## Test: a load and an answer

The type decides: a failure stays where the alternative takes it and is a plain `nothing` where there is none.

### Case description

```yaml
gesBlock: case
id: loaded
requires:
  optional: ["lazy-records"]
sources:
  - name: loaded.ges
    program: main
handles: {"schemas": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional, inner: :Number | :Failure(#deep) optional }\nschema :Goal as { target: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why, weight: :Number default 0 }\nschema :Bot as {\n  goal: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why optional\n  mark: :Text max 8 | :Nothing | :Failure(#lost)\n  plan: :Goal optional\n  steps: :List(:Boolean | :Failure(#blocked)) max 4 default []\n  names: :List(:Text max 8) max 3 default []\n  name: :Text max 8 optional\n  free: :Map optional\n}\nhandle @Bot of :Bot with id :Number integer between 0 and 99 versioned by revision\nhandle @Other of :Bot with id :Number integer between 0 and 9\n"], "storage": ["Bot"], "resolvers": ["Other"], "answers": [{"handle": "@Other:1", "document": ":Schema(:Bot)\ngoal: :Failure(#expired, [cell: 5])\nmark: :Failure(#lost)\nname: :Failure(#gone)\nfree: [a: :Failure(#x)]\n"}, {"handle": "@Other:2", "model": ":Record('Bot', [goal: :Failure(#expired, [cell: 6]), mark: :Failure(#lost), plan: :Record('Goal', [target: :Failure(#noGroup), weight: 1]), steps: []])"}]}
stepActions: {"read": [{"loadStores": {"document": ":Store(@Bot)\n3: [goal: :Failure(#noGroup, [cell: 7]), mark: nothing, name: :Failure(#gone), free: [a: :Failure(#x)], steps: [:Failure(#blocked)]]\n"}, "expectResult": true}]}
```

### Source code under test

```ges
module main
on Read(bot as @Bot, other as @Other, model as @Other) {
  emit Out(goal: bot.goal, name: bot.name, isName: bot.name is failure, free: bot.free, steps: bot.steps)
  emit Out(goal: other.goal, name: other.name, isName: other.name is failure, free: other.free, mark: other.mark)
  emit Out(goal: model.goal, name: model.name, isName: model.name is failure, plan: model.plan, mark: model.mark)
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| read | Read | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  read:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:3"}}, {"name": "other", "value": {"type": ":Handle", "value": "@Other:1"}}, {"name": "model", "value": {"type": ":Handle", "value": "@Other:2"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "goal", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}]}}}, {"name": "name", "value": {"type": ":Nothing"}}, {"name": "isName", "value": {"type": ":Boolean", "value": "false"}}, {"name": "free", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Nothing"}}]}}, {"name": "steps", "value": {"type": ":List", "items": [{"type": ":Failure", "tag": "blocked"}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "goal", "value": {"type": ":Failure", "tag": "expired", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "5"}}]}}}, {"name": "name", "value": {"type": ":Nothing"}}, {"name": "isName", "value": {"type": ":Boolean", "value": "false"}}, {"name": "free", "value": {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Nothing"}}]}}, {"name": "mark", "value": {"type": ":Failure", "tag": "lost"}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "goal", "value": {"type": ":Failure", "tag": "expired", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "6"}}]}}}, {"name": "name", "value": {"type": ":Nothing"}}, {"name": "isName", "value": {"type": ":Boolean", "value": "false"}}, {"name": "plan", "value": {"type": ":Goal", "entries": [{"key": "target", "value": {"type": ":Failure", "tag": "noGroup"}}, {"key": "weight", "value": {"type": ":Number.int64", "value": "1"}}]}}, {"name": "mark", "value": {"type": ":Failure", "tag": "lost"}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
```

---

## Test: a change request with failures

The owner takes what the type takes and rejects the rest with `#failedValue`; the change is compared with the reason.

### Case description

```yaml
gesBlock: case
id: requests
sources:
  - name: requests.ges
    program: main
handles: {"schemas": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional, inner: :Number | :Failure(#deep) optional }\nschema :Goal as { target: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why, weight: :Number default 0 }\nschema :Bot as {\n  goal: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why optional\n  mark: :Text max 8 | :Nothing | :Failure(#lost)\n  plan: :Goal optional\n  steps: :List(:Boolean | :Failure(#blocked)) max 4 default []\n  names: :List(:Text max 8) max 3 default []\n  name: :Text max 8 optional\n  free: :Map optional\n}\nhandle @Bot of :Bot with id :Number integer between 0 and 99 versioned by revision\n"], "resolvers": [], "storage": ["Bot"], "access": {"Bot": "writable"}, "listeners": {"Bot": "record"}}
stepActions: {"write": [{"loadStores": {"document": ":Store(@Bot)\n3: [goal: 1, mark: 'm', plan: [target: 1]]\n"}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 1, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "goal", "value": ":Failure(#noGroup, [cell: 7])"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 2, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "append", "path": "steps", "value": ":Failure(#blocked)"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 3, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "goal", "value": ":Failure(#other)"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 4, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "mark", "value": ":Failure(#lost, [a: 1])"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 5, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "plan.target", "value": ":Failure(#expired)"}]}, "expectResult": true}, {"submitChangeRequest": {"author": 2, "transaction": 6, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "goal", "value": ":Failure(#noGroup, [cell: 700])"}]}, "expectResult": true}]}
```

### Source code under test

```ges
module main
on Read(bot as @Bot) { emit Out(goal: bot.goal, steps: bot.steps, mark: bot.mark, plan: bot.plan) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:3"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "goal", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Why", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}]}}}, {"name": "steps", "value": {"type": ":List", "items": [{"type": ":Failure", "tag": "blocked"}]}}, {"name": "mark", "value": {"type": ":Text", "value": "m"}}, {"name": "plan", "value": {"type": ":Goal", "entries": [{"key": "target", "value": {"type": ":Failure", "tag": "expired"}}, {"key": "weight", "value": {"type": ":Number.int64", "value": "0"}}]}}]}
    diagnostics: []
    storeChanges:
      - {"type": "Bot", "created": ["@Bot:3"], "changed": [], "removed": []}
      - {"type": "Bot", "created": [], "changed": ["@Bot:3"], "removed": []}
      - {"type": "Bot", "created": [], "changed": ["@Bot:3"], "removed": []}
      - {"type": "Bot", "created": [], "changed": ["@Bot:3"], "removed": []}
    commits: []
    changeSends: []
    changeAnswers:
      - {"id": 2, "author": 2, "transaction": 1, "status": "applied"}
      - {"id": 3, "author": 2, "transaction": 2, "status": "applied"}
      - {"id": 4, "author": 2, "transaction": 3, "status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "other"}]}
      - {"id": 5, "author": 2, "transaction": 4, "status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "lost"}]}
      - {"id": 6, "author": 2, "transaction": 5, "status": "applied"}
      - {"id": 7, "author": 2, "transaction": 6, "status": "rejected", "reason": "fieldRule", "issues": [{"operation": 0, "detail": "fieldRule"}]}
    changeChecks: []
```

---

## Test: a block for the store of another host

A failure that its place takes is sent; another rejects the block at once.

### Case description

```yaml
gesBlock: case
id: routed
sources:
  - name: routed.ges
    program: main
handles: {"schemas": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional, inner: :Number | :Failure(#deep) optional }\nschema :Goal as { target: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why, weight: :Number default 0 }\nschema :Bot as {\n  goal: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why optional\n  mark: :Text max 8 | :Nothing | :Failure(#lost)\n  plan: :Goal optional\n  steps: :List(:Boolean | :Failure(#blocked)) max 4 default []\n  names: :List(:Text max 8) max 3 default []\n  name: :Text max 8 optional\n  free: :Map optional\n}\nhandle @Bot of :Bot with id :Number integer between 0 and 99 versioned by revision\n"], "access": {"Bot": "acceptsChanges"}, "routes": {"Bot": "owner"}}
```

### Source code under test

```ges
module main
function show(t) be [t.status, t.reason, t.detail, failure of t.failure, failure details of t.failure, t.issues[:select i => [i.entry, i.path, i.detail]]]
on Write(bot as @Bot) {
  let t be transaction {
    set bot.goal to :Failure(#noGroup, [cell: 7])
    set bot.steps to [true, :Failure(#blocked)]
    set bot.plan.target to :Failure(#expired)
  }
  emit Out(result: show(t: t))
  let u be transaction { set bot.goal to :Failure(#other) }
  emit Out(result: show(t: u))
  let v be transaction { set bot.mark to :Failure(#lost, [a: 1]) }
  emit Out(result: show(t: v))
}
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:1"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "pending"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":Nothing"}, {"type": ":List", "items": []}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "other"}, {"type": ":Nothing"}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "goal"}, {"type": ":Tag", "value": "other"}]}]}]}}]}
      - {"name": "Out", "tags": [], "args": [{"name": "result", "value": {"type": ":List", "items": [{"type": ":Tag", "value": "rejected"}, {"type": ":Tag", "value": "failedValue"}, {"type": ":Nothing"}, {"type": ":Tag", "value": "lost"}, {"type": ":Map", "entries": [{"key": "a", "value": {"type": ":Number.int64", "value": "1"}}]}, {"type": ":List", "items": [{"type": ":List", "items": [{"type": ":Handle", "value": "@Bot:1"}, {"type": ":Text", "value": "mark"}, {"type": ":Tag", "value": "lost"}]}]}]}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends:
      - {"id": 1, "route": "owner", "operations": [{"verb": "set", "type": "Bot", "entry": "@Bot:1", "path": "goal", "value": {"type": ":Failure", "tag": "noGroup", "details": {"type": ":Map", "entries": [{"key": "cell", "value": {"type": ":Number.int64", "value": "7"}}]}}}, {"verb": "set", "type": "Bot", "entry": "@Bot:1", "path": "steps", "value": {"type": ":List", "items": [{"type": ":Boolean", "value": "true"}, {"type": ":Failure", "tag": "blocked"}]}}, {"verb": "set", "type": "Bot", "entry": "@Bot:1", "path": "plan.target", "value": {"type": ":Failure", "tag": "expired"}}]}
    changeAnswers: []
    changeChecks: []
```

---

## Test: the check of a request

The check without a script host decides alike and compares the reason.

### Case description

```yaml
gesBlock: case
id: checked
sources:
  - name: checked.ges
    program: main
handles: {"schemas": ["schema :Why as { cell: :Number integer between 0 and 255, note: :Text max 8 optional, inner: :Number | :Failure(#deep) optional }\nschema :Goal as { target: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why, weight: :Number default 0 }\nschema :Bot as {\n  goal: :Number integer between 0 and 99 | :Failure(#noGroup, #expired) with :Why optional\n  mark: :Text max 8 | :Nothing | :Failure(#lost)\n  plan: :Goal optional\n  steps: :List(:Boolean | :Failure(#blocked)) max 4 default []\n  names: :List(:Text max 8) max 3 default []\n  name: :Text max 8 optional\n  free: :Map optional\n}\nhandle @Bot of :Bot with id :Number integer between 0 and 99\n"], "resolvers": ["Bot"], "access": {"Bot": "readOnly"}, "participants": {"Bot": {"reject": "refused"}}, "answers": [{"handle": "@Bot:3", "document": ":Schema(:Bot)\ngoal: :Failure(#expired)\nmark: nothing\nsteps: []\n"}]}
stepActions: {"write": [{"checkChangeRequest": {"author": 2, "transaction": 1, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "goal", "value": ":Failure(#noGroup)"}]}, "expectResult": true}, {"checkChangeRequest": {"author": 2, "transaction": 2, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "goal", "value": ":Failure(#expired)"}]}, "expectResult": true}, {"checkChangeRequest": {"author": 2, "transaction": 3, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "mark", "value": ":Failure(#lost)"}]}, "expectResult": true}, {"checkChangeRequest": {"author": 2, "transaction": 4, "operations": [{"type": "Bot", "entry": "@Bot:3", "verb": "set", "path": "goal", "value": ":Failure(#other)"}]}, "expectResult": true}]}
```

### Source code under test

```ges
module main
on Read(bot as @Bot) { emit Out(goal: bot.goal) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Read | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Bot:3"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "goal", "value": {"type": ":Failure", "tag": "expired"}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks:
      - {"status": "accepted", "entries": [{"entry": "@Bot:3", "current": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired"}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "proposed": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "noGroup"}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "fields": ["goal"]}]}
      - {"status": "accepted", "entries": []}
      - {"status": "accepted", "entries": [{"entry": "@Bot:3", "current": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired"}}, {"key": "mark", "value": {"type": ":Nothing"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "proposed": {"type": ":Bot", "entries": [{"key": "goal", "value": {"type": ":Failure", "tag": "expired"}}, {"key": "mark", "value": {"type": ":Failure", "tag": "lost"}}, {"key": "names", "value": {"type": ":List", "items": []}}, {"key": "steps", "value": {"type": ":List", "items": []}}]}, "fields": ["mark"]}]}
      - {"status": "rejected", "reason": "failedValue", "issues": [{"operation": 0, "detail": "other"}], "entries": []}
```

---

## Test: a projection and a computed field

A view keeps the failure of a field it takes. A computed field that reads nothing through it holds a plain `nothing`.

### Case description

```yaml
gesBlock: case
id: projections
sources:
  - name: projections.ges
    program: main
handles: {"schemas": ["schema :Unit as { state: :Boolean | :Failure(#late, #gone), hits: :Number, shots: :Number, rate: :Number optional computed by hits / shots }\nprojection :Card of :Unit as { state }\nhandle @Unit of :Unit with id :Number integer between 0 and 99\n"], "resolvers": [], "storage": ["Unit"], "access": {"Unit": "writable"}}
```

### Source code under test

```ges
module main
on Write(bot as @Unit) {
  let t be transaction { set bot to :Record('Unit', [state: :Failure(#late), hits: 0, shots: 0]) }
  emit Out(status: t.status, reason: t.reason, state: bot.state, rate: bot.rate, isRate: bot.rate is failure)
}
on Show(bot as @Unit(:Card)) { emit Out(state: bot.state, reason: failure of bot.state) }
```

### Steps

| step | receive | pump | budget |
| --- | --- | --- | --- |
| write | Write | completion |  |
| show | Show | completion |  |

### Expectation

```yaml
gesBlock: expect
steps:
  write:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Unit:1"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "status", "value": {"type": ":Tag", "value": "applied"}}, {"name": "reason", "value": {"type": ":Nothing"}}, {"name": "state", "value": {"type": ":Failure", "tag": "late"}}, {"name": "rate", "value": {"type": ":Nothing"}}, {"name": "isRate", "value": {"type": ":Boolean", "value": "false"}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
  show:
    input: {"args": [{"name": "bot", "value": {"type": ":Handle", "value": "@Unit:1"}}]}
    local:
      - {"name": "Out", "tags": [], "args": [{"name": "state", "value": {"type": ":Failure", "tag": "late"}}, {"name": "reason", "value": {"type": ":Tag", "value": "late"}}]}
    diagnostics: []
    storeChanges: []
    commits: []
    changeSends: []
    changeAnswers: []
    changeChecks: []
```
