---
formatVersion: 1
suiteId: editing.documents
title: GES documents
categories: [conformance]
tags: [editing]
---

# GES documents

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

What an editor offers in a document and what its names mean, by the schema that its header names
([help while writing](../../../specs/LanguageServer.md#help-while-writing)).

---


## Test: the fields that are still missing

A key takes a field of the schema in the header. Required ones come first; those already written and computed ones are not offered.

### Case description

```yaml
gesBlock: case
id: document-keys
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\ntitle: \"Start\"\n\nkind: #panel\n"}
  questions:
    - {"completion": "\n|\nkind", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["size:", "data:", "start:", "state:"], "details": {"start:": ":StateName optional"}}
```

## Test: required fields first

Nothing is written yet.

### Case description

```yaml
gesBlock: case
id: document-required-first
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\n"}
  questions:
    - {"completion": ")\n|", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"first": ["kind:", "size:", "title:"], "lacks": ["area:"]}
```

## Test: the schema of a header

The header takes a schema that a document can have.

### Case description

```yaml
gesBlock: case
id: document-header
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:)\n"}
  questions:
    - {"completion": ":Schema(:|)", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"replaces": ":", "items": [":Size", ":State", ":View"]}
```

## Test: the tags of a closed set

Only the tags of the field's type fit.

### Case description

```yaml
gesBlock: case
id: document-tags
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\nkind: \nother: 1\nkind: #panel\n"}
  questions:
    - {"completion": "kind: |\n", "in": "view.gesd"}
    - {"completion": "#pan|el", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["#button", "#panel"]}
  - {"replaces": "#panel", "items": ["#button", "#panel"]}
```

## Test: keys of a nested record

The type of `size` has its own fields.

### Case description

```yaml
gesBlock: case
id: document-nested
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\nsize: [width: 3, ]\n"}
  questions:
    - {"completion": "[width: 3, |]", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["height:"]}
```

## Test: names that the document itself declares

`start` names an entry of the keyed List `state`.

### Case description

```yaml
gesBlock: case
id: document-names
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\ntitle: \"Start\"\nkind: #panel\nsize: [width: 3, height: 4]\nstate: [[name: \"open\", initial: 1], [name: \"closed\"]]\nstart: #\ndata: [@View:a: 1]\n"}
  questions:
    - {"completion": "start: #|\n", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"replaces": "#", "items": ["#closed", "#open"]}
```

## Test: a Map has no fields

Its keys are handles, whose type leads to the schema.

### Case description

```yaml
gesBlock: case
id: document-map-keys
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\ntitle: \"Start\"\nkind: #panel\nsize: [width: 3, height: 4]\nstate: [[name: \"open\", initial: 1], [name: \"closed\"]]\nstart: #open\ndata: [@View:a: 1]\n"}
  questions:
    - {"completion": "[|@View", "in": "view.gesd"}
    - {"definition": "@Vi|ew:a", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": []}
  - {"places": ["schemas-1.gess:23:8"]}
```

## Test: hover of keys, tags and types

A key shows its field, with the comment in the schema.

### Case description

```yaml
gesBlock: case
id: document-hover
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\ntitle: \"Start\"\nkind: #panel\nsize: [width: 3, height: 4]\nstate: [[name: \"open\", initial: 1], [name: \"closed\"]]\nstart: #open\ndata: [@View:a: 1]\n"}
  questions:
    - {"hover": "ti|tle", "in": "view.gesd"}
    - {"hover": "#pan|el", "in": "view.gesd"}
    - {"hover": ":Vi|ew", "in": "view.gesd"}
    - {"hover": "wid|th", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"text": "title: :Text max 20", "owner": ":View", "comment": "Shown above the view."}
  - {"text": "#panel", "owner": ":Kind"}
  - {"comment": "A view of the page."}
  - {"text": "width: :Number", "owner": ":Size"}
```

## Test: definitions in the schema and in the document

A key leads to the schema, a name to the entry that declares it.

### Case description

```yaml
gesBlock: case
id: document-definition
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\ntitle: \"Start\"\nkind: #panel\nsize: [width: 3, height: 4]\nstate: [[name: \"open\", initial: 1], [name: \"closed\"]]\nstart: #open\ndata: [@View:a: 1]\n"}
  questions:
    - {"definition": "ki|nd", "in": "view.gesd"}
    - {"definition": "#pan|el", "in": "view.gesd"}
    - {"definition": "#op|en", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["schemas-1.gess:16:3"]}
  - {"places": ["schemas-1.gess:3:16"]}
  - {"places": ["view.gesd:5:16"]}
```

## Test: several fields in one line

A comma ends a name.

### Case description

```yaml
gesBlock: case
id: document-line
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\nstate: [[name: \"open\"]]\nstart: #open, kind: #panel, title: \"a\"\n"}
  questions:
    - {"definition": "#op|en,", "in": "view.gesd"}
    - {"hover": "#pan|el,", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["view.gesd:2:16"]}
  - {"text": "#panel", "owner": ":Kind"}
```

## Test: messages and their arguments

A set of messages gives the handlers, and a handler the labels that another field may name.

### Case description

```yaml
gesBlock: case
id: document-messages
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "message Hit(part: :Text max 8, force: :Number optional)\nmessage Gone()\nmessages Commands as (Hit, Gone)\nschema :Row as { events: :HandlerSet, send: :Handler in events optional, from: :Text max 8 argument of send optional }\nschema :Panel as { events: :HandlerSet, rows: :List(:Row) max 9 }\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:Panel)\nevents: \nrows: [\n  [events: Commands, send: Hit(part), from: part],\n  [events: Commands, send: , from: 1],\n  [events: Commands, send: Hit(part), from: \n]\n"}
  questions:
    - {"completion": "events: |\n", "in": "view.gesd"}
    - {"completion": "send: |Hit(part), from: part", "in": "view.gesd"}
    - {"completion": "send: |, from", "in": "view.gesd"}
    - {"completion": "from: |\n", "in": "view.gesd"}
    - {"definition": "from: pa|rt", "in": "view.gesd"}
    - {"hover": "send: Hi|t(part), from: part", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["Commands"]}
  - {"items": ["Gone", "Hit"], "inserts": {"Hit": "Hit"}}
  - {"inserts": {"Hit": "Hit(part, force)"}}
  - {"items": ["part"], "details": {"part": "Hit"}}
  - {"places": ["schemas-1.gess:1:13"]}
  - {"text": "message Hit(part: :Text max 8, force: :Number optional)"}
```

## Test: uses of a name of the document

The entry that declares the name and each place that takes it.

### Case description

```yaml
gesBlock: case
id: document-uses
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\ntitle: \"Start\"\nkind: #panel\nsize: [width: 3, height: 4]\nstate: [[name: \"open\", initial: 1], [name: \"closed\"]]\nstart: #open\ndata: [@View:a: 1]\n"}
  questions:
    - {"uses": "#op|en", "in": "view.gesd"}
    - {"uses": "ki|nd", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["view.gesd:5:16 declaration", "view.gesd:6:8"]}
  - {"places": ["view.gesd:3:1", "schemas-1.gess:16:3 declaration"]}
```

## Test: help behind an error

The line before has no value and the bracket is not closed.

### Case description

```yaml
gesBlock: case
id: document-broken
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:View)\ntitle:\nsize: [width: 2, "}
  questions:
    - {"completion": "width: 2, |", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["height:"]}
```

## Test: a header without a known schema

Without a schema nothing has a meaning.

### Case description

```yaml
gesBlock: case
id: document-without-schema
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Schema(:Nope)\ntitle: \"Start\"\nkind: #panel\nsize: [width: 3, height: 4]\nstate: [[name: \"open\", initial: 1], [name: \"closed\"]]\nstart: #open\ndata: [@View:a: 1]\n"}
  questions:
    - {"completion": "\n|title", "in": "view.gesd"}
    - {"hover": "ti|tle", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": []}
  - {"none": true}
```

## Test: the states of a store file

A store file names its handle types in the header; each entry has the state of its type.

### Case description

```yaml
gesBlock: case
id: store-document
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module ui\n// What a view is made of.\ntags :Kind as (#panel, #button)\ntype :StateName as :Tag max 16 name in state\n// A variable of a view.\nschema :State as {\n  name: :Text max 16 key\n  initial: :Number optional\n}\n// How large something is.\nschema :Size as { width: :Number, height: :Number }\n// A view of the page.\nschema :View as {\n  // Shown above the view.\n  title: :Text max 20\n  kind: :Kind\n  size: :Size\n  state: :List(:State) max 4 optional\n  start: :StateName optional\n  area: :Number computed by size.width * size.height\n  data: :Map(@View → :Number) max 4 optional\n}\nhandle @View of :View with id :Text max 8\n"
editing:
  documents:
    - {"name": "view.gesd", "text": ":Store(@View)\nstart: [title: \"Start\", kind: #]\n"}
  questions:
    - {"completion": "kind: #|", "in": "view.gesd"}
    - {"hover": "ti|tle", "in": "view.gesd"}
    - {"definition": "@Vi|ew)", "in": "view.gesd"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["#button", "#panel"]}
  - {"text": "title: :Text max 20", "owner": ":View"}
  - {"places": ["schemas-1.gess:23:8"]}
```
