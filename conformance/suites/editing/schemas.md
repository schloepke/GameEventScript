---
formatVersion: 1
suiteId: editing.schemas
title: Schemas
categories: [conformance]
tags: [editing]
---

# Schemas

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

What an editor offers in a schema source and what its names mean in the whole set
([help while writing](../../../specs/LanguageServer.md#help-while-writing)).

---


## Test: types behind a colon

The types of all sources of the set, and those of GES. A schema holds itself only as `:Self` in a List.

### Case description

```yaml
gesBlock: case
id: schema-types
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  name: :Text max 20\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
  - "module shop.events\nmessage Sold(article: @Article, count: :Number integer, unit: :Unit)\nmessages ShopEvents as (Sold)\nextension :shop { function price(_ of: :Article) -> :Number }\n"
editing:
  questions:
    - {"completion": "name: :|Text", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": [":ArticleId", ":Unit", ":Number", ":Text"], "lacks": ["@Article", ":Article"]}
```

## Test: the tags of a default

The type of the field gives the tags.

### Case description

```yaml
gesBlock: case
id: schema-tags
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  name: :Text max 20\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
  - "module shop.events\nmessage Sold(article: @Article, count: :Number integer, unit: :Unit)\nmessages ShopEvents as (Sold)\nextension :shop { function price(_ of: :Article) -> :Number }\n"
editing:
  questions:
    - {"completion": "default #|piece", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"replaces": "#piece", "items": ["#meter", "#piece"]}
```

## Test: constants

Behind `$` stand the constants.

### Case description

```yaml
gesBlock: case
id: schema-constants
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  name: :Text max 20\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
  - "module shop.events\nmessage Sold(article: @Article, count: :Number integer, unit: :Unit)\nmessages ShopEvents as (Sold)\nextension :shop { function price(_ of: :Article) -> :Number }\n"
editing:
  questions:
    - {"completion": "and $|limit", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["$limit"]}
```

## Test: handle types behind an at sign

A handle type of another source.

### Case description

```yaml
gesBlock: case
id: schema-handles
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  name: :Text max 20\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
  - "module shop.events\nmessage Sold(article: @Article, count: :Number integer, unit: :Unit)\nmessages ShopEvents as (Sold)\nextension :shop { function price(_ of: :Article) -> :Number }\n"
editing:
  questions:
    - {"completion": "article: @|Article", "in": "schemas-2.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["@Article"]}
```

## Test: a new name is free

Where a name is declared nothing is offered.

### Case description

```yaml
gesBlock: case
id: schema-no-names
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  name: :Text max 20\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
  - "module shop.events\nmessage Sold(article: @Article, count: :Number integer, unit: :Unit)\nmessages ShopEvents as (Sold)\nextension :shop { function price(_ of: :Article) -> :Number }\n"
editing:
  questions:
    - {"completion": "  na|me:", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": []}
```

## Test: only types inside a broken declaration

The declaration is not finished. Behind a colon the types are still known.

### Case description

```yaml
gesBlock: case
id: schema-broken
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  owner: :\n  name: :Text max\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
editing:
  questions:
    - {"completion": "owner: :|", "in": "schemas-1.gess"}
    - {"completion": "  own|er", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"has": [":ArticleId", ":Unit", ":Number"]}
  - {"items": []}
```

## Test: where only some names fit

`keyed by` takes a handle type without a root, `with` a schema, a set its messages, and a field no abstract schema.

### Case description

```yaml
gesBlock: case
id: schema-roots-and-members
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "abstract schema :Base as { a: :Number }\ntags :Color as (#red)\nmessage Went()\nmessage Gone()\nmessages Events as (Went, )\nschema :State as { n: :Number }\nhandle @Root of :State with id :Text max 8\nhandle @Row of :State keyed by @Root\nhandle @Next of :State keyed by \nschema :Own as {\n  with \n  b: \n}\n"
editing:
  questions:
    - {"completion": "keyed by |\n", "in": "schemas-1.gess"}
    - {"completion": "with |\n", "in": "schemas-1.gess"}
    - {"completion": "as (Went, |)", "in": "schemas-1.gess"}
    - {"completion": "b: |\n", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"items": ["@Root"]}
  - {"items": [":Base", ":State"]}
  - {"items": ["Gone"]}
  - {"has": [":State", ":Color", "@Root", "@Row", ":Quantity"], "lacks": [":Base", ":Failure", ":Self", ":Record"], "inserts": {":Quantity": ":Quantity("}}
```

## Test: hover in a schema

A type shows its declaration with the comment above it.

### Case description

```yaml
gesBlock: case
id: schema-hover
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  name: :Text max 20\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
  - "module shop.events\nmessage Sold(article: @Article, count: :Number integer, unit: :Unit)\nmessages ShopEvents as (Sold)\nextension :shop { function price(_ of: :Article) -> :Number }\n"
editing:
  questions:
    - {"hover": ":Un|it)", "in": "schemas-2.gess"}
    - {"hover": "and $lim|it", "in": "schemas-1.gess"}
    - {"hover": "#pie|ce\n", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"text": "tags :Unit as (#piece, #meter)", "comment": "How a thing is sold."}
  - {"text": "constant $limit be 20"}
  - {"text": "#piece", "owner": ":Unit"}
```

## Test: definitions across sources

Each name leads to the source that declares it.

### Case description

```yaml
gesBlock: case
id: schema-definition
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  name: :Text max 20\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
  - "module shop.events\nmessage Sold(article: @Article, count: :Number integer, unit: :Unit)\nmessages ShopEvents as (Sold)\nextension :shop { function price(_ of: :Article) -> :Number }\n"
editing:
  questions:
    - {"definition": "@Art|icle", "in": "schemas-2.gess"}
    - {"definition": "(So|ld)", "in": "schemas-2.gess"}
    - {"definition": "twin: :Arti|cleId", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["schemas-1.gess:13:8"]}
  - {"places": ["schemas-2.gess:2:9"]}
  - {"places": ["schemas-1.gess:12:6"]}
```

## Test: uses across sources

The declaration and every source that names it.

### Case description

```yaml
gesBlock: case
id: schema-uses
kind: editing
level: atomic
requires:
  optional: [editing]
schemas:
  - "module shop\n// How a thing is sold.\ntags :Unit as (#piece, #meter)\nconstant $limit be 20\n// A thing to buy.\nschema :Article as {\n  name: :Text max 20\n  unit: :Unit default #piece\n  twin: :ArticleId optional\n  stock: :Number integer between 0 and $limit\n}\ntype :ArticleId as :Text max 8\nhandle @Article of :Article with id :ArticleId\n"
  - "module shop.events\nmessage Sold(article: @Article, count: :Number integer, unit: :Unit)\nmessages ShopEvents as (Sold)\nextension :shop { function price(_ of: :Article) -> :Number }\n"
editing:
  questions:
    - {"uses": "tags :Un|it", "in": "schemas-1.gess"}
    - {"uses": "schema :Arti|cle as", "in": "schemas-1.gess"}
```

### Expectation

```yaml
gesBlock: expect
answers:
  - {"places": ["schemas-1.gess:3:6 declaration", "schemas-1.gess:8:9", "schemas-2.gess:2:63"]}
  - {"places": ["schemas-1.gess:6:8 declaration", "schemas-1.gess:13:20", "schemas-2.gess:4:40"]}
```
