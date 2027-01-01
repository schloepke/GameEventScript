---
formatVersion: 1
suiteId: api.schema-import-sets
title: Named sets of imports in schemas
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# Named sets of imports in schemas

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies the [`imports` blocks](../../../specs/Schemas.md#sets-of-imports) of schema sources: their entries, the word `open`, their
names, inclusion without cycles, their description and formatting, and that no hash contains them. What a compiler makes of a set
belongs to [compile.import-sets](../compile/import-sets.md). *Since: Unreleased.*

---

## Test: the described model

A set lists the texts of its imports and of what it opens, each in one spelling and in source order, with its module. Two spaces, comments and the
layout of a list do not show.

### Case description

```yaml
gesBlock: case
id: set-model
schemaApi: {"sources": ["module game.scripts\n\nimports Common {\n  game.world   // everything\n  inbound   DamageEvents  leading( drone ,by )\n}\nimports DroneScripts {\n  Common\n  inbound Ping,\n    Hit partial from game.world\n  :Size, @Unit, :navigation.core, :area from game.maps\n  open game.maps\n  open outbound Ping\n}\n"], "importSets": true, "modules": true, "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSets": [{"module": "game.scripts", "name": "Common", "imports": ["game.world", "inbound DamageEvents leading (drone, by)"], "open": []}, {"module": "game.scripts", "name": "DroneScripts", "imports": ["Common", "inbound Ping, Hit partial from game.world", ":Size, @Unit, :navigation.core, :area from game.maps"], "open": ["game.maps", "outbound Ping"]}], "formatted": ["module game.scripts\n\nimports Common {\n  game.world\n  inbound DamageEvents leading (drone, by)\n}\n\nimports DroneScripts {\n  Common\n  inbound Ping, Hit partial from game.world\n  :Size, @Unit, :navigation.core, :area from game.maps\n  open game.maps\n  open outbound Ping\n}\n"], "modules": {"names": ["game.scripts"], "declarations": {"imports Common": "game.scripts", "imports DroneScripts": "game.scripts"}}}
```

---

## Test: entries behind commas

A comma ends an entry, unless a list goes on: another name with an uppercase letter, `:` or `@` follows it, and the list has neither `from` nor a form yet.
A module is no list.

### Case description

```yaml
gesBlock: case
id: commas
schemaApi: {"sources": ["imports A { game.world, game.maps, Common, :Size, @Unit from game.world, inbound Ping partial, outbound Hit, Ping, game.net, B, }\nimports B {}\n"], "importSets": true, "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSets": [{"module": "", "name": "A", "imports": ["game.world", "game.maps", "Common, :Size, @Unit from game.world", "inbound Ping partial", "outbound Hit, Ping", "game.net", "B"], "open": []}, {"module": "", "name": "B", "imports": [], "open": []}], "formatted": ["imports A {\n  game.world\n  game.maps\n  Common, :Size, @Unit from game.world\n  inbound Ping partial\n  outbound Hit, Ping\n  game.net\n  B\n}\n\nimports B {\n}\n"]}
```

---

## Test: open holds for its line

The word opens every entry that starts after it on its line, also one that goes on in the next line; what starts there needs its own.

### Case description

```yaml
gesBlock: case
id: open-to-the-line-end
schemaApi: {"sources": ["imports A {\n  game.world, open game.maps, outbound Ping, game.net\n  open :Size,\n    @Unit\n  open inbound Hit leading (\n    a), B\n  game.host\n}\nimports B { open game.maps }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSets": [{"module": "", "name": "A", "imports": ["game.world", "B", "game.host"], "open": ["game.maps", "outbound Ping", "game.net", ":Size, @Unit", "inbound Hit leading (a)"]}, {"module": "", "name": "B", "imports": [], "open": ["game.maps"]}]}
```

---

## Test: a module named open

`open` is a word only where an import follows on its line.

### Case description

```yaml
gesBlock: case
id: open-as-a-module
schemaApi: {"sources": ["imports A {\n  open\n  open.core\n  open open\n  open open.core\n  open // a module\n  :Size\n  outbound Ping from open\n}\n"], "importSets": true, "format": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSets": [{"module": "", "name": "A", "imports": ["open", "open.core", "open", ":Size", "outbound Ping from open"], "open": ["open", "open.core"]}], "formatted": ["imports A {\n  open\n  open.core\n  open open\n  open open.core\n  open\n  :Size\n  outbound Ping from open\n}\n"]}
```

---

## Test: imports and open as names

Both are words only in their places.

### Case description

```yaml
gesBlock: case
id: words-as-names
schemaApi: {"sources": ["schema :A as { imports: :Text, open: :Boolean }\nmessage B(imports: :Text max 4, open: :Boolean)\nimports C { inbound B leading (open, imports, from, partial) }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSets": [{"module": "", "name": "C", "imports": ["inbound B leading (open, imports, from, partial)"], "open": []}]}
```

---

## Test: names are read by a compiler

A set may name what the schemas do not declare, also a set or module: a load reads only the form.

### Case description

```yaml
gesBlock: case
id: unknown-names
schemaApi: {"sources": ["imports A { game.nowhere, Nope, inbound Nope, :Nope\n open B from other }\nimports B { A from other }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSets": [{"module": "", "name": "A", "imports": ["game.nowhere", "Nope", "inbound Nope, :Nope"], "open": ["B from other"]}, {"module": "", "name": "B", "imports": ["A from other"], "open": []}]}
```

---

## Test: a schema may have the name of a set

Sets share the namespace of messages, which is not that of schemas, handle types and networks.

### Case description

```yaml
gesBlock: case
id: set-beside-a-schema
schemaApi: {"sources": ["imports Unit { game.world }\nschema :Unit as { a: :Text }\nhandle @Unit of :Unit with id :Text max 4\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSets": [{"module": "", "name": "Unit", "imports": ["game.world"], "open": []}]}
```

---

## Test: a set enters no hash

The canonical form of a schema beside sets is that of the schema alone, also of one with added fields.

### Case description

```yaml
gesBlock: case
id: set-in-no-hash
schemaApi: {"sources": ["module game.world\nimports A { game.world }\nopen schema :Size as { width: :Boolean }\nextend schema :Size with { depth: :Boolean optional }\nimports B { A }\n"], "root": ":Size", "bind": false}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Size\nfield width Boolean\n"}
```

---

## Test: a set declared twice

Also in another source and module.

### Case description

```yaml
gesBlock: case
id: declared-twice
schemaApi: {"sources": ["module a\nimports A { }\n", "module b\n\nimports A { }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 3, "column": 1, "source": "schema1.gess"}}
```

---

## Test: a set and a message of one name

The later one is refused.

### Case description

```yaml
gesBlock: case
id: named-as-a-message
schemaApi: {"sources": ["message Ping()\nimports Ping { }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a message set and a set of one name

In the other order too.

### Case description

```yaml
gesBlock: case
id: message-named-as-a-set
schemaApi: {"sources": ["imports Pings { }\nmessage Ping()\nmessages Pings as (Ping)\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 3, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a set with the name of a built-in type

As for a message.

### Case description

```yaml
gesBlock: case
id: built-in-name
schemaApi: {"sources": ["imports Text { }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a reserved name

Names with `Ges` and an uppercase letter belong to GES.

### Case description

```yaml
gesBlock: case
id: reserved-name
schemaApi: {"sources": ["imports GesCommon { }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.reservedName", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a set takes no role

It is never encoded.

### Case description

```yaml
gesBlock: case
id: role
schemaApi: {"sources": ["wire imports A { }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRole", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a set is no root

It is no schema, message or message set.

### Case description

```yaml
gesBlock: case
id: as-a-root
schemaApi: {"sources": ["imports A { }\n"], "importSets": true, "root": "A"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName"}}
```

---

## Test: a set that includes itself

The error stands at the name.

### Case description

```yaml
gesBlock: case
id: cycle-itself
schemaApi: {"sources": ["imports A {\n  game.world\n  A\n}\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.cycle", "line": 3, "column": 3, "source": "schema0.gess"}}
```

---

## Test: a cycle over other sets

It stands at the name that leads back, whatever the source.

### Case description

```yaml
gesBlock: case
id: cycle-over-others
schemaApi: {"sources": ["imports A { game.world, B }\n", "module b\nimports C { A }\nimports B {\n  C from b\n}\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.cycle", "line": 1, "column": 25, "source": "schema0.gess"}}
```

---

## Test: a cycle through open

What a set opens is part of it.

### Case description

```yaml
gesBlock: case
id: cycle-through-open
schemaApi: {"sources": ["imports A { open B }\nimports B { :Size, A }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.cycle", "line": 1, "column": 18, "source": "schema0.gess"}}
```

---

## Test: a lowercase name

A set is named like a message.

### Case description

```yaml
gesBlock: case
id: name-lowercase
schemaApi: {"sources": ["imports common { }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 9, "source": "schema0.gess"}}
```

---

## Test: a set without a block

### Case description

```yaml
gesBlock: case
id: no-brace
schemaApi: {"sources": ["imports A\nschema :A as { }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 2, "column": 1, "source": "schema0.gess"}}
```

---

## Test: a block without an end

### Case description

```yaml
gesBlock: case
id: not-closed
schemaApi: {"sources": ["imports A {\n  game.world\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 3, "column": 1, "source": "schema0.gess"}}
```

---

## Test: an entry that is no import

The error stands where the text stops being an import, or at its end.

### Case description

```yaml
gesBlock: case
id: entry-syntax
schemaApi: {"sources": ["imports A {\n  game.world\n  :Size frm game.world\n}\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 3, "column": 9, "source": "schema0.gess"}}
```

---

## Test: an entry that stops too early

### Case description

```yaml
gesBlock: case
id: entry-ends-early
schemaApi: {"sources": ["imports A {\n  inbound Ping from // nothing\n}\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 2, "column": 20, "source": "schema0.gess"}}
```

---

## Test: an error on a later line of a list

### Case description

```yaml
gesBlock: case
id: entry-later-line
schemaApi: {"sources": ["imports A {\n  inbound Ping,\n    Hit partial 3\n}\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 3, "column": 17, "source": "schema0.gess"}}
```

---

## Test: the word import

An entry has none.

### Case description

```yaml
gesBlock: case
id: entry-with-import
schemaApi: {"sources": ["imports A { import game.world }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 20, "source": "schema0.gess"}}
```

---

## Test: open before no name

### Case description

```yaml
gesBlock: case
id: open-nothing
schemaApi: {"sources": ["imports A { open : }\n"], "importSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 18, "source": "schema0.gess"}}
```

---

## Test: what sets of imports name

Every entry names something that the set, a module of GES or another source declares, so a host can use each set.

### Case description

```yaml
gesBlock: case
id: check-sound
schemaApi: {"sources": ["module engine.world\nschema :Size as { width: :Boolean }\nmessage Ping()\nhandle @Unit of :Size with id :Text max 8\n", "imports Common {\n  :Size, @Unit from engine.world\n  ges.geometry\n  open engine.world\n}\nimports Scripts { Common, inbound Ping leading (a) }\n"], "checkImportSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSetIssues": []}
```

---

## Test: no sets of imports to check

### Case description

```yaml
gesBlock: case
id: check-none
schemaApi: {"sources": ["module engine.world\nschema :Size as { width: :Boolean }\nmessage Ping()\nhandle @Unit of :Size with id :Text max 8\n"], "checkImportSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSetIssues": []}
```

---

## Test: errors in sets of imports

Each set is resolved as a host that names it alone. An error in a set that others include is one error, and the order is that of the sources, whatever set
found it first. What an entry after `open` names is checked too.

### Case description

```yaml
gesBlock: case
id: check-errors
schemaApi: {"sources": ["module engine.world\nschema :Size as { width: :Boolean }\nmessage Ping()\nhandle @Unit of :Size with id :Text max 8\nimports First {\n  Later\n  :Sice\n}\n", "module game\nimports Later {\n  @Unti\n  Ping\n  open engine.nowhere, inbound Pong\n}\n"], "checkImportSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSetIssues": [{"code": "validate.unknownImport", "source": "schema0.gess", "line": 7, "column": 3, "endLine": 7, "endColumn": 8}, {"code": "validate.unknownImport", "source": "schema1.gess", "line": 3, "column": 3, "endLine": 3, "endColumn": 8}, {"code": "validate.invalidImport", "source": "schema1.gess", "line": 4, "column": 3, "endLine": 4, "endColumn": 7}, {"code": "validate.unknownImport", "source": "schema1.gess", "line": 5, "column": 8, "endLine": 5, "endColumn": 22}, {"code": "validate.unknownImport", "source": "schema1.gess", "line": 5, "column": 32, "endLine": 5, "endColumn": 36}]}
```

---

## Test: the other entries behind a wrong one

Every wrong name of a list is an error, and the form of an import one for the whole entry.

### Case description

```yaml
gesBlock: case
id: check-entry-items
schemaApi: {"sources": ["module engine.world\nschema :Size as { width: :Boolean }\nmessage Ping()\nhandle @Unit of :Size with id :Text max 8\nimports A {\n  :Size, :Mass, @Unit, @Team\n  outbound Ping partial\n  :Size from engine.sea\n}\n"], "checkImportSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSetIssues": [{"code": "validate.unknownImport", "source": "schema0.gess", "line": 6, "column": 10, "endLine": 6, "endColumn": 15}, {"code": "validate.unknownImport", "source": "schema0.gess", "line": 6, "column": 24, "endLine": 6, "endColumn": 29}, {"code": "validate.invalidImport", "source": "schema0.gess", "line": 7, "column": 17, "endLine": 7, "endColumn": 24}, {"code": "validate.unknownImport", "source": "schema0.gess", "line": 8, "column": 14, "endLine": 8, "endColumn": 24}]}
```

---

## Test: a set of another module

### Case description

```yaml
gesBlock: case
id: check-origin
schemaApi: {"sources": ["module a\nimports A { B from b, B from a }\nimports B { }\n"], "checkImportSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSetIssues": [{"code": "validate.unknownImport", "source": "schema0.gess", "line": 2, "column": 20, "endLine": 2, "endColumn": 21}]}
```

---

## Test: the module of the command-line tools

`ges.cli` is a module of the tools, which only `ges schema check` knows.

### Case description

```yaml
gesBlock: case
id: check-host-module
schemaApi: {"sources": ["imports A { inbound Main from ges.cli }\n"], "checkImportSets": true}
```

### Expectation

```yaml
gesBlock: expect
schema: {"importSetIssues": [{"code": "validate.unknownImport", "source": "schema0.gess", "line": 1, "column": 31, "endLine": 1, "endColumn": 38}]}
```
