---
formatVersion: 1
suiteId: api.schema-shared-constants
title: GES shared schema constants
kind: schemaApi
level: atomic
categories: [conformance]
tags: [portable-api, schemas]
---

# GES shared schema constants

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

This suite verifies constants shared by the sources of a schema set: their visibility, and the errors of a repeated or shadowed name, which name both locations. The adapters name the sources `schema0.gess`, `schema1.gess` and so on.

---

## Test: a shared constant in another file

A `shared constant` is visible in every source of the set; the field takes its value as if written in place.

### Case description

```yaml
gesBlock: case
id: shared-constant-other-file
schemaApi: {"sources": ["shared constant $maxWeight be 500kg\n", "schema :Cargo as {\n  weight: :Quantity(kg) between 0kg and $maxWeight step 1kg\n}\n"], "root": "Cargo"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Cargo\nfield weight Quantity(kilogram) between 0e0 5e2 step 1e0\n", "hash": "99cb4a7007a05a56"}
```

---

## Test: a shared constant is its value

The hash is that of the same schema with the literal in place.

### Case description

```yaml
gesBlock: case
id: shared-constant-literal
schemaApi: {"sources": ["schema :Cargo as {\n  weight: :Quantity(kg) between 0kg and 500kg step 1kg\n}\n"], "root": "Cargo"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Cargo\nfield weight Quantity(kilogram) between 0e0 5e2 step 1e0\n", "hash": "99cb4a7007a05a56"}
```

---

## Test: a shared constant in its own file and in a let

The declaring source sees it like a file constant, and a `let` of another source may name it.

### Case description

```yaml
gesBlock: case
id: shared-constant-let
schemaApi: {"sources": ["shared constant $slots be 4\nschema :Bag as { n: :Number integer between 0 and $slots }\n", "schema :Crate as {\n  let cap be $slots\n  items: :List(:Number integer between 0 and 9) max cap\n}\n"], "root": "Crate"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema Crate\nlet cap Number 4e0\nfield items List(Number integer between 0e0 9e0) max 4\n", "hash": "e0edf925e78683ee"}
```

---

## Test: file constants of one name in two files

A plain constant stays private to its source, so two sources may each declare one of a name.

### Case description

```yaml
gesBlock: case
id: file-constants-two-files
schemaApi: {"sources": ["constant $cap be 3\nschema :A as { n: :Number integer between 0 and $cap }\n", "constant $cap be 7\nschema :B as { n: :Number integer between 0 and $cap }\n"], "root": "B"}
```

### Expectation

```yaml
gesBlock: expect
schema: {"canonical": "gess1\nschema B\nfield n Number integer between 0e0 7e0\n", "hash": "e7fa5f2a92eea121"}
```

---

## Test: a file constant is not visible in another file

Without `shared`, another source cannot name the constant.

### Case description

```yaml
gesBlock: case
id: error-file-constant-other-file
schemaApi: {"sources": ["constant $cap be 3\n", "schema :B as { n: :Number integer between 0 and $cap }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.unknownName", "line": 1, "column": 49, "source": "schema1.gess"}}
```

---

## Test: two shared constants of one name

The error is at the later declaration and names the first.

### Case description

```yaml
gesBlock: case
id: error-shared-constant-twice
schemaApi: {"sources": ["shared constant $cap be 3\n", "\nshared constant $cap be 3\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema1.gess", "other": {"source": "schema0.gess", "line": 1, "column": 1}}}
```

---

## Test: a file constant shadows a shared constant

The error is at the file constant and names the shared one.

### Case description

```yaml
gesBlock: case
id: error-shared-constant-shadowed
schemaApi: {"sources": ["shared constant $cap be 3\n", "schema :B as { n: :Number }\nconstant $cap be 5\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema1.gess", "other": {"source": "schema0.gess", "line": 1, "column": 1}}}
```

---

## Test: a file constant in an earlier file shadows a shared constant

The order of the sources does not matter.

### Case description

```yaml
gesBlock: case
id: error-shared-constant-shadowed-earlier
schemaApi: {"sources": ["constant $cap be 5\n", "shared constant $cap be 3\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 1, "column": 1, "source": "schema0.gess", "other": {"source": "schema1.gess", "line": 1, "column": 1}}}
```

---

## Test: a shared and a file constant of one name in one file

The error is at the later declaration and names the first.

### Case description

```yaml
gesBlock: case
id: error-shared-constant-local-twice
schemaApi: {"sources": ["constant $cap be 5\nshared constant $cap be 3\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 1, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 1, "column": 1}}}
```

---

## Test: a file constant declared twice

The error names the first declaration too.

### Case description

```yaml
gesBlock: case
id: error-constant-twice
schemaApi: {"sources": ["constant $cap be 5\n  constant $cap be 6\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.duplicateName", "line": 2, "column": 3, "source": "schema0.gess", "other": {"source": "schema0.gess", "line": 1, "column": 1}}}
```

---

## Test: a shared constant takes no role

Only a schema, message or message set can be a root.

### Case description

```yaml
gesBlock: case
id: error-shared-constant-role
schemaApi: {"sources": ["wire shared constant $cap be 3\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.invalidRole", "line": 1, "column": 1, "source": "schema0.gess"}}
```

---

## Test: shared marks only a constant

`shared` stands only before `constant`.

### Case description

```yaml
gesBlock: case
id: error-shared-schema
schemaApi: {"sources": ["shared schema :S as { n: :Number }\n"]}
```

### Expectation

```yaml
gesBlock: expect
schema: {"error": {"code": "schema.syntax", "line": 1, "column": 8, "source": "schema0.gess"}}
```
