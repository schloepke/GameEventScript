---
formatVersion: 1
suiteId: compile.schema-types
title: Schema types in scripts
kind: compileError
level: atomic
categories: [conformance, compiler]
tags: [handles, schemas, diagnostics]
---

# Schema types in scripts

> [!CAUTION]
> **Executable Conformance Test Markdown**
>
> - This file controls executable conformance tests; it is not free-form documentation.
> - Keep its structural elements in the form required by the Conformance Test Markdown syntax.
> - Validate every edit with a conforming parser and runner.

> **Since: Unreleased**

These cases verify the [schema types in scripts](../../../specs/Schemas.md#schema-types-in-scripts): the schema types
the declared handle types reach read as records of their fields with their script types, without a constructor. Each
case declares its handle types in a `handles` block ([Markdown format](../../../specs/Conformance/MarkdownFormat.md#handle-setup)).

---

## Test: a schema type no handle type reaches is unknown

`:Lonely` is declared in the schema set, but no handle type reaches it, so a script cannot name it.

### Case description

```yaml
gesBlock: case
id: unreachable-type
sources:
  - name: unreachable-type.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
on Go(value as :Lonely) { emit Out(value: value) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidTypeConstructor
  symbol: "Lonely"
  sourceName: unreachable-type.ges
  line: 2
  column: 7
  endLine: 2
  endColumn: 23
```

---

## Test: a schema type has no constructor

A schema type serves as a hint, cast and test only; a script does not construct its Records.

### Case description

```yaml
gesBlock: case
id: no-constructor
sources:
  - name: no-constructor.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
on Go { emit Out(value: :SensorContact(range: 1m, hostile: true)) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidTypeConstructor
  symbol: "SensorContact"
  sourceName: no-constructor.ges
  line: 2
  column: 25
  endLine: 2
  endColumn: 65
```

---

## Test: a script record named like a schema type is a duplicate

A script record may not reuse the name of a known schema type.

### Case description

```yaml
gesBlock: case
id: record-duplicate
sources:
  - name: record-duplicate.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
record :SensorContact as { range: :Number }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.duplicateType
  symbol: "SensorContact"
  sourceName: record-duplicate.ges
  line: 2
  column: 1
  endLine: 2
  endColumn: 44
```

---

## Test: fields keep their script types

The validator knows the fields with their script types: a predicate over a Quantity field fails as over a script
record's.

### Case description

```yaml
gesBlock: case
id: field-types
sources:
  - name: field-types.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
predicate far(contact as :SensorContact) be contact.range
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidPredicate
  symbol: "far"
  sourceName: field-types.ges
  line: 2
  column: 45
  endLine: 2
  endColumn: 52
```

---

## Test: a projection is a schema type with its fields

A projection reads as a record of only the fields it takes, here a Number.

### Case description

```yaml
gesBlock: case
id: projection-fields
sources:
  - name: projection-fields.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
predicate slow(view as :ShipView) be view.speed
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidPredicate
  symbol: "slow"
  sourceName: projection-fields.ges
  line: 2
  column: 38
  endLine: 2
  endColumn: 42
```

---

## Test: a schema type reached as a Map value is known

`:Escort` is reached only as the value of a Map field; its handle field `scout` reads as `@Ship(:ShipView)`, so a
member outside the projection is `validate.invalidProjection`.

### Case description

```yaml
gesBlock: case
id: map-value-type
sources:
  - name: map-value-type.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
on Go(escort as :Escort) { emit Out(value: escort.scout.radar) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidProjection
  symbol: "radar"
  sourceName: map-value-type.ges
  line: 2
  column: 44
  endLine: 2
  endColumn: 50
```

---

## Test: a List of handles has no identity members

A field of type `:List(@Ship)` reads as a List, which has no `.@id`.

### Case description

```yaml
gesBlock: case
id: list-of-handles
sources:
  - name: list-of-handles.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
on Go(escort as :Escort) { emit Out(value: escort.wingmen.@id) }
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidHandleUse
  symbol: "@id"
  sourceName: list-of-handles.ges
  line: 2
  column: 44
  endLine: 2
  endColumn: 50
```

---

## Test: a stored schema type needs bounded fields

A field of an internal store's record may have a schema type only when its fields have a bounded size: `:Ship` holds a
Map, so the store is rejected as for a script record holding one.

### Case description

```yaml
gesBlock: case
id: stored-unbounded
sources:
  - name: stored-unbounded.ges
    program: main
handles:
  schemas: ["schema :SensorContact as { range: :Quantity(m) between 0m and 1000m step 1cm, hostile: :Boolean }\nschema :Radar as { contacts: :List(:SensorContact) max 8 }\nschema :Escort as { leader: @Ship, scout: @Ship(:ShipView), wingmen: :List(@Ship) max 4 }\nschema :Ship as { speed: :Number integer between 0 and 100, radar: :Radar, escorts: :Map(@Ship -> :Escort) max 2, fast: :Boolean computed by speed > 50 }\nprojection :ShipView of :Ship as { speed }\nschema :Lonely as { value: :Number integer between 0 and 9 }\nhandle @Ship of :Ship with id :Number integer between 0 and 65535\n"]
```

### Source code under test

```ges
module main
record :Slot as { ship: :Ship }
handle @Slot of :Slot with id :Number integer between 0 and 9
```

### Expectation

```yaml
gesBlock: expect
error:
  phase: validate
  code: validate.invalidHandleDeclaration
  sourceName: stored-unbounded.ges
  line: 3
  column: 1
  endLine: 3
  endColumn: 62
```
